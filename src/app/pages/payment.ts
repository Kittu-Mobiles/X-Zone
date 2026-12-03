import { Component, NgZone, OnDestroy, OnInit, computed, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import * as QRCode from 'qrcode';
import { ApiService, EXPIRED_REASON, errMsg, saveBlob } from '../core/api.service';
import { ConfigService } from '../core/config.service';
import { Booking, REFUND_STATUS_LABEL } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, Time12Pipe } from '../shared/pipes';
import { RazorpayOrder, RazorpayResult, loadRazorpay, openRazorpay } from '../shared/razorpay';
import { ImgFallback, BookingStatusBadge } from '../shared/ui';

/** POST /bookings/{id}/razorpay/order */
interface BookingOrder extends RazorpayOrder {
  /** decimal amount paid now, e.g. 150.00 */
  amountDue: number;
  advanceAmount: number;
  balanceAtVenue: number;
  /** UTC end of the slot hold */
  expiresAt: string;
}

interface PaymentInfo {
  bookingId: number;
  bookingNumber: string;
  providerName: string;
  facilityName: string;
  currencyCode: string;
  finalAmount: number;
  advanceAmount: number;
  balanceAmount: number;
  advancePercent: number;
  upiId: string | null;
  upiUri: string | null;
  upiQrUrl: string | null;
  accountHolderName: string | null;
  bankName: string | null;
  accountNumber: string | null;
  ifscCode: string | null;
  branchName: string | null;
  paymentInstructions: string | null;
  paymentNote: string;
  holdMinutes: number;
  expiresAt: string;
}

/**
 * Payment screen for a booking:
 *  - Online    -> Razorpay Checkout for the advance (or the full amount); the balance is paid at the venue
 *  - DirectUpi -> older bookings only: pay the venue's UPI ID / bank account directly, then submit the receipt for verification
 */
@Component({
  selector: 'app-payment',
  imports: [FormsModule, RouterLink, DatePipe, MoneyPipe, Time12Pipe, ImgFallback, BookingStatusBadge],
  template: `
    <div class="container page" style="max-width:820px">
      @if (!b()) {
        <div class="loading">Loading booking…</div>
      } @else {
        @let bk = b()!;
        <div class="page-head">
          <div>
            <h1>{{ title() }}</h1>
            <p class="muted">#{{ bk.bookingNumber }} · {{ bk.facilityName }}@if (bk.guests) { · {{ bk.guests }} guest{{ bk.guests === 1 ? '' : 's' }} } · {{ bk.providerName }}</p>
          </div>
          <div class="btn-row"><app-booking-status [booking]="bk" /></div>
        </div>

        <!-- booking summary -->
        <div class="card soft mb">
          <div class="summary-row"><span>Venue</span><strong>{{ bk.providerName }}</strong></div>
          <div class="summary-row"><span>Court</span><strong>{{ bk.categoryIcon }} {{ bk.facilityName }}</strong></div>
          <div class="summary-row"><span>When</span><strong>{{ bk.bookingDate | date: 'EEE, d MMM y' }} · {{ bk.startTime | time12 }} – {{ bk.endTime | time12 }}</strong></div>
          <div class="summary-row"><span>Amount</span><span>{{ bk.amount | money: bk.currencyCode }}</span></div>
          @if (bk.discountAmount > 0) {
            <div class="summary-row text-cyan"><span>Discount ({{ bk.couponCode }})</span><span>− {{ bk.discountAmount | money: bk.currencyCode }}</span></div>
          }
          <div class="summary-row total"><span>Total</span><span>{{ bk.finalAmount | money: bk.currencyCode }}</span></div>
          @if (state() === 'online') {
            <div class="summary-row"><span>Pay now online</span><strong class="text-cyan">{{ dueNow() | money: bk.currencyCode }}</strong></div>
            @if (atVenue() > 0) {
              <div class="summary-row"><span>Balance at the venue</span><strong class="text-orange">{{ atVenue() | money: bk.currencyCode }}</strong></div>
            }
          } @else if (bk.paidAmount > 0 && bk.balanceAmount > 0) {
            <div class="summary-row"><span>Paid</span><strong class="text-cyan">{{ bk.paidAmount | money: bk.currencyCode }}</strong></div>
            <div class="summary-row"><span>Balance at venue</span><strong class="text-orange">{{ bk.balanceAmount | money: bk.currencyCode }}</strong></div>
          }
        </div>

        @switch (state()) {
          @case ('paid') {
            <div class="card center">
              <div class="receipt-ok">✅</div>
              <h2>Booking confirmed!</h2>
              @if (bk.paymentStatus === 'AdvancePaid') {
                <p class="muted"><strong class="text-cyan">{{ bk.paidAmount | money: bk.currencyCode }}</strong> paid, <strong class="text-orange">{{ bk.balanceAmount | money: bk.currencyCode }}</strong> to pay at the venue.</p>
              } @else if (bk.paymentStatus === 'Paid') {
                <p class="muted">{{ bk.paidAmount > 0 ? (bk.paidAmount | money: bk.currencyCode) + ' paid' : 'Nothing to pay' }}{{ bk.transactionRef ? ' · Ref ' + bk.transactionRef : '' }}</p>
              } @else {
                <p class="muted">Pay <strong class="text-orange">{{ bk.finalAmount | money: bk.currencyCode }}</strong> at the venue.</p>
              }
              <div class="btn-row mt" style="justify-content:center">
                <button class="btn outline" (click)="receipt()">⬇ Download receipt</button>
                <a routerLink="/bookings" class="btn primary">My bookings</a>
              </div>
            </div>
          }
          @case ('verifying') {
            <div class="card center">
              <div class="receipt-ok">⏳</div>
              <h2>Payment submitted</h2>
              <p class="muted">{{ bk.providerName }} is verifying your payment receipt. You'll get a notification once it is confirmed.</p>
              <a routerLink="/bookings" class="btn primary mt">My bookings</a>
            </div>
          }
          @case ('cancelled') {
            @if (bk.cancelReason === expiredReason) {
              <div class="alert error">The payment window expired, so the slot was released. Please book again.</div>
            } @else {
              <div class="alert error">This booking was cancelled{{ bk.cancelReason ? ' (' + bk.cancelReason + ')' : '' }}.</div>
            }
            @if (bk.refundStatus) {
              <div class="alert info">{{ refundLabel[bk.refundStatus] }}@if (bk.refundedAmount) { · {{ bk.refundedAmount | money: bk.currencyCode }} }</div>
            }
            <div class="btn-row">
              <a [routerLink]="['/courts', bk.facilityId]" class="btn primary">Book again</a>
              <a routerLink="/bookings" class="btn outline">My bookings</a>
            </div>
          }
          @case ('confirming') {
            <div class="card center">
              <div class="receipt-ok">⏳</div>
              <h2>Payment received, confirming</h2>
              <p class="muted">We could not confirm it with Razorpay just now. Your booking is confirmed automatically in a few minutes — check My Bookings.</p>
              @if (lastPaymentId()) { <p class="small muted">Razorpay payment ID: <code>{{ lastPaymentId() }}</code></p> }
              <div class="btn-row mt" style="justify-content:center">
                <button class="btn outline" (click)="recheck()">Check again</button>
                <a routerLink="/bookings" class="btn primary">My bookings</a>
              </div>
            </div>
          }
          @case ('upi') {
            @if (info(); as pi) {
              @if (late() || remaining() === 'expired') {
                <div class="alert warn">
                  <strong>The slot hold time has ended.</strong> Already paid? Upload your payment receipt below — if the slot is still free your booking is kept,
                  otherwise {{ pi.providerName }} gets your receipt to refund you. Not paid yet? Please book again instead of paying now.
                </div>
              }
              @if (late() && (bk.paymentReference || bk.hasPaymentProof)) {
                <div class="alert info">Your payment receipt was sent to {{ pi.providerName }} for a refund because the slot was taken. Call them on {{ bk.providerMobile }} if you need help.</div>
              }
              @if (bk.paymentRejectReason) {
                <div class="alert error">The venue could not verify your last payment: {{ bk.paymentRejectReason }}. Please check and submit again.</div>
              }
              <div class="card mb">
                <div class="card-head">
                  <h3>Pay {{ pi.advancePercent >= 100 ? 'the full amount' : 'advance' }} to {{ pi.providerName }}</h3>
                  @if (remaining() && remaining() !== 'expired') { <span class="small muted">Slot held for <span class="timer">{{ remaining() }}</span></span> }
                </div>
                <div class="upi-box">
                  <div class="qr">
                    @if (qrData()) { <img [src]="qrData()" alt="UPI QR code" /> }
                    @else if (pi.upiQrUrl) { <img xFallback [src]="api.fileUrl(pi.upiQrUrl)" alt="Venue UPI QR" /> }
                    @else { <span class="muted small" style="color:var(--faint)">No UPI QR</span> }
                  </div>
                  <div>
                    <div class="small muted">Amount to pay now</div>
                    <div class="amount-big">{{ pi.advanceAmount | money: pi.currencyCode }}</div>
                    @if (pi.balanceAmount > 0) {
                      <p class="small muted">Balance <strong class="text-orange">{{ pi.balanceAmount | money: pi.currencyCode }}</strong> payable at the venue.</p>
                    }
                    @if (pi.upiId) {
                      <div class="copy-line"><span>UPI ID: <strong class="text-cyan">{{ pi.upiId }}</strong></span><button class="btn xs outline" (click)="copy(pi.upiId)">Copy</button></div>
                    }
                    <div class="copy-line"><span>Note: {{ pi.paymentNote }}</span><button class="btn xs outline" (click)="copy(pi.paymentNote)">Copy</button></div>
                    @if (pi.upiUri) {
                      <a class="btn accent sm" [href]="pi.upiUri">📲 Open UPI app (GPay / PhonePe / Paytm)</a>
                    }
                  </div>
                </div>

                @if (pi.accountNumber) {
                  <div class="divider"></div>
                  <h3>Or pay by bank transfer (IMPS / NEFT)</h3>
                  <dl class="kv">
                    <dt>Account name</dt><dd>{{ pi.accountHolderName }}</dd>
                    <dt>Bank</dt><dd>{{ pi.bankName }}{{ pi.branchName ? ', ' + pi.branchName : '' }}</dd>
                    <dt>Account no.</dt><dd><strong>{{ pi.accountNumber }}</strong> <button class="btn xs outline" (click)="copy(pi.accountNumber)">Copy</button></dd>
                    <dt>IFSC / Code</dt><dd><strong>{{ pi.ifscCode }}</strong> <button class="btn xs outline" (click)="copy(pi.ifscCode)">Copy</button></dd>
                  </dl>
                }
                @if (pi.paymentInstructions) { <div class="alert info mt">{{ pi.paymentInstructions }}</div> }
              </div>

              <div class="card">
                <h3>2. Confirm your payment</h3>
                <p class="small muted">After paying, upload the payment receipt or a screenshot from your UPI or bank app showing the amount and transaction ID (UTR). The venue verifies it and your booking is confirmed.</p>
                <form (ngSubmit)="submitAdvance()">
                  <div class="field">
                    <label for="pay-proof">Payment receipt <span class="text-orange">*</span></label>
                    <input id="pay-proof" type="file" accept="image/*,.pdf" (change)="pickProof($event)" />
                    @if (proof) {
                      <span class="small text-cyan">📎 {{ proof.name }}</span>
                    } @else if (proofTouched) {
                      <span class="small" style="color:var(--red)">Please upload your payment receipt.</span>
                    } @else {
                      <span class="small muted">Image (JPG, PNG, WEBP) or PDF, up to 5 MB.</span>
                    }
                  </div>
                  <button class="btn primary block lg" [disabled]="busy() || !proof">{{ busy() ? 'Submitting…' : 'I have paid — submit for verification' }}</button>
                </form>
              </div>
            } @else {
              <div class="loading">Loading venue payment details…</div>
            }
          }
          @case ('online') {
            @if (remaining() === 'expired') {
              <div class="alert error">The payment window expired, so the slot was released. Please book again.</div>
              <div class="btn-row">
                <a [routerLink]="['/courts', bk.facilityId]" class="btn primary">Book again</a>
                <a routerLink="/bookings" class="btn outline">My bookings</a>
              </div>
            } @else {
              <div class="card">
                <div class="card-head">
                  <h3>{{ atVenue() > 0 ? 'Pay the advance online' : 'Pay online' }}</h3>
                  @if (remaining()) { <span class="small muted">Slot held for <span class="timer">{{ remaining() }}</span></span> }
                </div>
                @if (orderError()) { <div class="alert error">{{ orderError() }}</div> }
                @if (config.ready() && !config.razorpay()) {
                  <div class="alert warn">Online payment isn't available right now. Please try again in a few minutes.</div>
                }
                <button type="button" class="btn primary block lg" [disabled]="busy()" (click)="payOnline()">
                  {{ busy() ? 'Please wait…' : 'Pay ' + (dueNow() | money: bk.currencyCode) + ' with Razorpay' }}
                </button>
                @if (order()?.converted) {
                  <div class="alert info mt-sm small">
                    You'll be charged <strong>{{ order()!.chargedAmount | money: order()!.currency }}</strong> in Indian rupees
                    (= {{ dueNow() | money: bk.currencyCode }}). Your bank converts it at its own rate.
                  </div>
                }
                <p class="small muted center mt-sm">
                  UPI, cards, net banking and wallets.@if (atVenue() > 0) { The balance of {{ atVenue() | money: bk.currencyCode }} is paid at the venue. }
                </p>
                <p class="small center mt"><a routerLink="/bookings">Pay later from My Bookings</a> (before the hold ends)</p>
              </div>
            }
          }
          @default {
            <div class="loading">Loading…</div>
          }
        }
      }
    </div>
  `,
})
export class PaymentPage implements OnInit, OnDestroy {
  api = inject(ApiService);
  config = inject(ConfigService);
  private toast = inject(ToastService);

  id = input.required<string>();
  b = signal<Booking | null>(null);
  info = signal<PaymentInfo | null>(null);
  qrData = signal<string>('');
  remaining = signal('');
  busy = signal(false);
  /** Razorpay order for this booking (made when the page opens, reused for retries). */
  order = signal<BookingOrder | null>(null);
  orderError = signal('');
  /** Razorpay took the payment but the server could not confirm it yet (HTTP 502); the webhook will. */
  confirming = signal(false);
  lastPaymentId = signal('');
  readonly expiredReason = EXPIRED_REASON;
  readonly refundLabel = REFUND_STATUS_LABEL;

  proof: File | null = null;
  proofTouched = false;
  private timer?: ReturnType<typeof setInterval>;
  private zone = inject(NgZone);

  state = computed(() => {
    const b = this.b();
    if (!b) return 'loading';
    if (this.late()) return 'upi'; // paid after the window ran out: still accept the UTR
    if (b.bookingStatus === 'Cancelled') return 'cancelled';
    if (b.paymentStatus === 'Paid' || b.paymentStatus === 'AdvancePaid') return 'paid';
    if (b.paymentStatus === 'Verifying') return 'verifying';
    if (b.paymentMethod === 'DirectUpi') return 'upi';
    if (b.paymentMethod === 'Cash') return 'paid';
    if (this.confirming()) return 'confirming';
    return 'online';
  });

  /** Paid online now: the venue's advance (or the full amount). */
  dueNow = computed(() => {
    const o = this.order();
    if (o) return o.amountDue;
    const b = this.b();
    if (!b) return 0;
    return Math.max(0, (b.advanceAmount > 0 ? b.advanceAmount : b.finalAmount) - b.paidAmount);
  });

  /** Paid at the venue after the online payment. */
  atVenue = computed(() => {
    const o = this.order();
    if (o) return o.balanceAtVenue;
    const b = this.b();
    if (!b) return 0;
    return Math.max(0, Math.round((b.finalAmount - b.paidAmount - this.dueNow()) * 100) / 100);
  });

  /** UPI booking released because the payment window ran out (the customer may already have paid). */
  late = computed(() => {
    const b = this.b();
    return !!b && b.paymentMethod === 'DirectUpi' && b.bookingStatus === 'Cancelled' && b.paymentStatus === 'Failed' && b.cancelReason === EXPIRED_REASON;
  });

  title = computed(() => {
    switch (this.state()) {
      case 'paid': return 'Booking confirmed';
      case 'verifying': return 'Waiting for venue';
      case 'upi': return 'Pay the venue';
      case 'cancelled': return 'Booking cancelled';
      case 'confirming': return 'Confirming payment';
      default: return 'Complete payment';
    }
  });

  ngOnInit(): void {
    this.config.load();
    this.load();
  }

  ngOnDestroy(): void {
    if (this.timer) clearInterval(this.timer);
  }

  load(): void {
    this.api.get<Booking>(`/bookings/${this.id()}`).subscribe({
      next: (r) => {
        this.b.set(r);
        if (this.state() === 'upi') this.loadInfo();
        else if (this.state() === 'online' && !this.order()) this.makeOrder();
        else if (this.state() !== 'online' && this.timer) clearInterval(this.timer);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  /** Creates the Razorpay order (amount due now + hold end); then = open Checkout straight away. */
  private makeOrder(then?: (o: BookingOrder) => void): void {
    this.orderError.set('');
    this.api.post<BookingOrder>(`/bookings/${this.id()}/razorpay/order`).subscribe({
      next: (o) => {
        this.order.set(o);
        if (o.expiresAt) this.startTimer(o.expiresAt);
        then?.(o);
      },
      error: (e) => {
        this.busy.set(false);
        this.orderError.set(errMsg(e));
        // the booking may have expired or been paid meanwhile
        if (e instanceof HttpErrorResponse && e.status >= 400 && e.status < 500) this.reloadBooking();
      },
    });
  }

  private reloadBooking(): void {
    this.api.get<Booking>(`/bookings/${this.id()}`).subscribe({ next: (r) => this.b.set(r), error: () => {} });
  }

  async payOnline(): Promise<void> {
    this.busy.set(true);
    try {
      await loadRazorpay();
    } catch {
      this.busy.set(false);
      this.toast.error('Could not load Razorpay. Check your internet connection and try again.');
      return;
    }
    const o = this.order();
    if (o) this.openCheckout(o);
    else this.makeOrder((fresh) => this.openCheckout(fresh));
  }

  private openCheckout(o: BookingOrder): void {
    openRazorpay(this.zone, o, {
      success: (r) => this.verify(r),
      dismiss: () => this.busy.set(false),
      failed: (msg) => this.toast.error(msg),
    });
  }

  private verify(r: RazorpayResult): void {
    this.busy.set(true);
    this.lastPaymentId.set(r.paymentId);
    this.api.post<{ message: string; booking: Booking }>(`/bookings/${this.id()}/razorpay/verify`, r).subscribe({
      next: (res) => {
        this.busy.set(false);
        this.b.set(res.booking);
        if (this.timer) clearInterval(this.timer);
        this.toast.success(res.message || 'Payment successful. Booking confirmed!');
      },
      error: (e) => {
        this.busy.set(false);
        if (e instanceof HttpErrorResponse && e.status === 502) {
          this.confirming.set(true);
          if (this.timer) clearInterval(this.timer);
        } else {
          this.toast.error(`${errMsg(e)} (Razorpay payment ID: ${r.paymentId})`);
          this.reloadBooking();
        }
      },
    });
  }

  /** After a 502: see whether the webhook has confirmed the booking yet. */
  recheck(): void {
    this.api.get<Booking>(`/bookings/${this.id()}`).subscribe({
      next: (r) => {
        this.b.set(r);
        if (r.paymentStatus === 'Pending' && r.bookingStatus !== 'Cancelled') this.toast.show('Not confirmed yet. Please check again in a minute.');
        else this.confirming.set(false);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  private loadInfo(): void {
    this.api.get<PaymentInfo>(`/bookings/${this.id()}/payment-info`).subscribe({
      next: (pi) => {
        this.info.set(pi);
        if (pi.upiUri) {
          QRCode.toDataURL(pi.upiUri, { width: 360, margin: 1, color: { dark: '#000000', light: '#ffffff' } })
            .then((url: string) => this.qrData.set(url))
            .catch(() => this.qrData.set(''));
        }
        this.startTimer(pi.expiresAt);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  private startTimer(expiresAt: string): void {
    const end = new Date(/Z$|[+-]\d\d:\d\d$/.test(expiresAt) ? expiresAt : expiresAt + 'Z').getTime();
    const tick = () => {
      const ms = end - Date.now();
      if (ms <= 0) {
        this.remaining.set('expired');
        if (this.timer) clearInterval(this.timer);
        return;
      }
      const m = Math.floor(ms / 60000);
      const s = Math.floor((ms % 60000) / 1000);
      this.remaining.set(`${m}:${String(s).padStart(2, '0')}`);
    };
    tick();
    if (this.timer) clearInterval(this.timer);
    this.timer = setInterval(tick, 1000);
  }

  copy(text: string | null): void {
    if (!text) return;
    navigator.clipboard?.writeText(text).then(
      () => this.toast.success('Copied'),
      () => this.toast.error('Copy failed'),
    );
  }

  pickProof(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.proofTouched = true;
    if (file && !/\.(jpe?g|png|webp|pdf)$/i.test(file.name)) {
      this.toast.error('Please choose an image (jpg, png, webp) or a PDF.');
      input.value = '';
      this.proof = null;
      return;
    }
    if (file && file.size === 0) {
      this.toast.error('That file is empty. Please choose the receipt again.');
      input.value = '';
      this.proof = null;
      return;
    }
    if (file && file.size > 5_000_000) {
      this.toast.error('The receipt is over 5 MB. Please crop it or choose a smaller file.');
      input.value = '';
      this.proof = null;
      return;
    }
    this.proof = file;
  }

  submitAdvance(): void {
    if (!this.proof) {
      this.proofTouched = true;
      this.toast.error('Please upload your payment receipt.');
      return;
    }
    const fd = new FormData();
    fd.append('proof', this.proof);
    this.busy.set(true);
    this.api.upload<Booking>(`/bookings/${this.id()}/advance`, fd).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.b.set(r);
        if (this.timer) clearInterval(this.timer);
        this.toast.success('Payment submitted. The venue will verify it shortly.');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
        this.load();
      },
    });
  }

  receipt(): void {
    const b = this.b();
    if (!b) return;
    this.api.download(`/bookings/${b.id}/receipt`).subscribe((blob) => saveBlob(blob, `receipt-${b.bookingNumber}.html`));
  }
}

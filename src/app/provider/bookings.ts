import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { DatePipe, LowerCasePipe } from '@angular/common';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { FormsModule } from '@angular/forms';
import { ApiService, blobErrMsg, errMsg, isoDate, saveBlob } from '../core/api.service';
import { Booking, PAYMENT_METHOD_LABEL, REFUND_STATUS_CLS, REFUND_STATUS_LABEL } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, Time12Pipe, UtcPipe } from '../shared/pipes';
import { BookingStatusBadge } from '../shared/ui';

@Component({
  selector: 'app-provider-bookings',
  imports: [FormsModule, DatePipe, LowerCasePipe, MoneyPipe, Time12Pipe, UtcPipe, BookingStatusBadge],
  template: `
    <div class="page-head"><div><h1>Bookings</h1><p class="muted">Customers pay online when booking. Collect any balance at the venue, complete and cancel bookings.</p></div></div>

    @if (toVerify().length) {
      <div class="card mb" style="border-color:rgba(251,146,60,.4)">
        <div class="card-head"><h3 class="text-orange">⏳ {{ toVerify().length }} UPI / bank payment{{ toVerify().length === 1 ? '' : 's' }} waiting for your verification</h3></div>
        <p class="small muted">Open the customer's payment receipt and match the amount and transaction ID (UTR) in your bank / UPI app. Approve when the money is received — the booking is then confirmed automatically.</p>
        @for (b of toVerify(); track b.id) {
          <div class="copy-line" style="font-family:inherit">
            <span>
              <strong>{{ b.userName }}</strong> · {{ b.facilityName }} · {{ b.bookingDate | date: 'EEE d MMM' }} {{ b.startTime | time12 }}<br />
              <span class="small">Paid <strong class="text-cyan">{{ b.advanceAmount | money: b.currencyCode }}</strong>@if (b.paymentReference) { · UTR <strong>{{ b.paymentReference }}</strong> } · {{ b.paymentSubmittedAt | utc | date: 'd MMM, h:mm a' }}</span>
              @if (b.hasPaymentProof) { · <button class="btn xs outline" (click)="openProof(b)">📎 View receipt</button> }
              @else { <span class="small muted"> · no receipt</span> }
              @if (b.bookingStatus !== 'Pending') { <span class="small muted"> · booking {{ b.bookingStatus | lowercase }}</span> }
            </span>
            <span class="btn-row">
              <button class="btn xs primary" (click)="verify(b, true)">✔ Received</button>
              <button class="btn xs danger-outline" (click)="rejectTarget.set(b)">Not received</button>
            </span>
          </div>
        }
      </div>
    }

    <div class="card mb">
      <div class="inline-form">
        <div class="field"><label>Date</label><input type="date" [(ngModel)]="date" (change)="load()" /></div>
        <div class="field">
          <label>Status</label>
          <select [(ngModel)]="status" (ngModelChange)="load()">
            <option value="">All</option>
            <option>Pending</option><option>Confirmed</option><option>Completed</option><option>Cancelled</option>
          </select>
        </div>
        <div class="field">
          <label>Facility</label>
          <select [(ngModel)]="facilityId" (ngModelChange)="load()">
            <option [ngValue]="null">All facilities</option>
            @for (f of facilities(); track f.id) { <option [ngValue]="f.id">{{ f.name }}</option> }
          </select>
        </div>
        <button class="btn outline" (click)="setToday()">Today</button>
        <button class="btn outline" (click)="clear()">Clear</button>
      </div>
    </div>

    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Booking</th><th>Customer</th><th>Facility</th><th>When</th><th>Amount</th><th>Payment</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (b of list(); track b.id) {
              <tr>
                <td class="small">#{{ b.bookingNumber }}@if (b.notes) {<div class="muted" [title]="b.notes">📝 {{ b.notes }}</div>}</td>
                <td>{{ b.userName }}<div class="small muted">{{ b.userMobile }}</div></td>
                <td>{{ b.facilityName }}@if (b.guests) {<div class="small muted">👥 {{ b.guests }} guest{{ b.guests === 1 ? '' : 's' }}</div>}</td>
                <td class="nowrap">{{ b.bookingDate | date: 'EEE d MMM' }}<div class="small muted">{{ b.startTime | time12 }} – {{ b.endTime | time12 }}</div></td>
                <td class="nowrap">
                  <strong>{{ b.finalAmount | money: b.currencyCode }}</strong>
                  @if (b.paidAmount > 0 && b.balanceAmount > 0) {
                    <div class="small"><span class="text-cyan">paid {{ b.paidAmount | money: b.currencyCode }}</span> · <span class="text-orange">due {{ b.balanceAmount | money: b.currencyCode }}</span></div>
                  }
                  <div class="small muted">you get {{ b.providerEarning | money: b.currencyCode }}</div>
                </td>
                <td>
                  <span class="small">{{ methodLabel[b.paymentMethod] }}</span>
                  @if (b.paymentReference) { <div class="small muted">UTR {{ b.paymentReference }}</div> }
                  @if (b.hasPaymentProof) { <button class="btn xs outline mt-sm" (click)="openProof(b)">📎 Receipt</button> }
                </td>
                <td>
                  <app-booking-status [booking]="b" />
                  @if (b.bookingStatus === 'Cancelled' && b.refundStatus) {
                    <div class="mt-sm"><span class="badge" [class]="'badge ' + refundCls[b.refundStatus]">{{ refundLabel[b.refundStatus] }}</span></div>
                    @if (b.refundedAmount) { <div class="small muted">{{ b.refundedAmount | money: b.currencyCode }} refunded</div> }
                  }
                </td>
                <td class="right nowrap">
                  @if (b.paymentStatus === 'Verifying' && b.paymentMethod === 'DirectUpi') {
                    <button class="btn xs primary" (click)="verify(b, true)">✔ Verify</button>
                    <button class="btn xs danger-outline" (click)="rejectTarget.set(b)">✕</button>
                  }
                  @if (b.bookingStatus === 'Pending' && b.paymentMethod === 'Cash') { <button class="btn xs primary" (click)="setStatus(b, 'Confirmed')">Confirm</button> }
                  @if (canCollect(b)) {
                    <button class="btn xs accent" (click)="markPaid(b)">{{ b.paidAmount > 0 ? 'Balance received' : 'Cash received' }}</button>
                  }
                  @if (canComplete(b)) { <button class="btn xs outline" (click)="setStatus(b, 'Completed')">Complete</button> }
                  @if (b.bookingStatus === 'Confirmed' || b.bookingStatus === 'Pending') { <button class="btn xs danger-outline" (click)="cancelTarget.set(b)">Cancel</button> }
                  <button class="btn xs outline" (click)="receipt(b)" title="Receipt">⬇</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="muted center">No bookings for these filters.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (cancelTarget(); as c) {
      <div class="modal-backdrop" (click)="cancelTarget.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>Cancel booking #{{ c.bookingNumber }}</h2><button class="x-btn" (click)="cancelTarget.set(null)">×</button></div>
          <p>{{ c.userName }} · {{ c.facilityName }} · {{ c.bookingDate | date: 'mediumDate' }} {{ c.startTime | time12 }}</p>
          @if (c.paymentMethod === 'Online' && c.paidAmount > 0) {
            <div class="alert info">The customer gets a full refund of their online payment automatically via Razorpay.</div>
          }
          @if (c.paymentMethod === 'DirectUpi' && c.paidAmount > 0) {
            <div class="alert warn">The customer paid you {{ c.paidAmount | money: c.currencyCode }} directly — refund it to them yourself and mark it done under Payments → Refunds.</div>
          }
          <div class="field"><label>Reason (sent to the customer)</label><input [(ngModel)]="reason" placeholder="e.g. Ground maintenance" /></div>
          <button class="btn danger" (click)="cancel(c)">Cancel booking</button>
        </div>
      </div>
    }

    @if (proofView(); as pv) {
      <div class="modal-backdrop" (click)="closeProof()">
        <div class="modal wide" (click)="$event.stopPropagation()">
          <div class="modal-head">
            <h2>Payment receipt</h2>
            <button class="x-btn" (click)="closeProof()">×</button>
          </div>
          <p class="muted small">
            #{{ pv.booking.bookingNumber }} · {{ pv.booking.userName }} · {{ pv.booking.advanceAmount | money: pv.booking.currencyCode }}
            @if (pv.booking.paymentReference) { · UTR <strong>{{ pv.booking.paymentReference }}</strong> }
          </p>
          @if (pv.isPdf) {
            <iframe class="proof-pdf" [src]="pv.safeUrl" title="Payment receipt PDF"></iframe>
          } @else {
            <img class="proof-img" [src]="pv.safeUrl" alt="Payment screenshot" />
          }
          <div class="btn-row mt">
            <a class="btn outline sm" [href]="pv.safeUrl" [attr.download]="'payment-' + pv.booking.bookingNumber + pv.ext">⬇ Download</a>
            @if (pv.booking.paymentStatus === 'Verifying' && pv.booking.paymentMethod === 'DirectUpi') {
              <button class="btn primary sm" (click)="verify(pv.booking, true); closeProof()">✔ Received</button>
              <button class="btn danger-outline sm" (click)="rejectTarget.set(pv.booking); closeProof()">Not received</button>
            }
          </div>
        </div>
      </div>
    }

    @if (rejectTarget(); as r) {
      <div class="modal-backdrop" (click)="rejectTarget.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>Payment not received?</h2><button class="x-btn" (click)="rejectTarget.set(null)">×</button></div>
          <p class="muted">#{{ r.bookingNumber }}@if (r.paymentReference) { · UTR {{ r.paymentReference }} } · {{ r.advanceAmount | money: r.currencyCode }}</p>
          <p class="small">The customer is notified and can submit the payment again. The slot stays held for a new payment window.</p>
          <div class="field"><label>Reason</label><input [(ngModel)]="rejectReason" placeholder="e.g. No credit found for this receipt" /></div>
          <button class="btn danger" (click)="verify(r, false)">Mark as not received</button>
        </div>
      </div>
    }
  `,
})
export class ProviderBookingsPage implements OnInit, OnDestroy {
  api = inject(ApiService);
  private toast = inject(ToastService);
  private sanitizer = inject(DomSanitizer);

  /** Screenshot opened from the API with the login token (payment proofs are not public files). */
  proofView = signal<{ booking: Booking; url: string; safeUrl: SafeResourceUrl; isPdf: boolean; ext: string } | null>(null);

  list = signal<Booking[]>([]);
  facilities = signal<any[]>([]);
  cancelTarget = signal<Booking | null>(null);
  rejectTarget = signal<Booking | null>(null);
  /** Every direct payment waiting for the owner, whatever the booking status. */
  toVerify = signal<Booking[]>([]);
  methodLabel = PAYMENT_METHOD_LABEL;
  refundLabel = REFUND_STATUS_LABEL;
  refundCls = REFUND_STATUS_CLS;
  today = isoDate(new Date());
  date = '';
  status = '';
  facilityId: number | null = null;
  reason = '';
  rejectReason = '';

  ngOnInit(): void {
    this.api.get<any[]>('/provider/facilities').subscribe((r) => this.facilities.set(r));
    this.load();
  }

  load(): void {
    this.api
      .get<Booking[]>('/provider/bookings', { date: this.date, status: this.status, facilityId: this.facilityId })
      .subscribe((r) => this.list.set(r));
    this.api.get<Booking[]>('/provider/bookings', { paymentStatus: 'Verifying' }).subscribe((r) => this.toVerify.set(r.filter((b) => b.paymentMethod === 'DirectUpi')));
  }

  canCollect(b: Booking): boolean {
    if (b.bookingStatus === 'Cancelled') return false;
    return (b.paymentMethod === 'Cash' && b.paymentStatus === 'Pending') || b.paymentStatus === 'AdvancePaid';
  }

  canComplete(b: Booking): boolean {
    return b.bookingStatus === 'Confirmed' && b.bookingDate <= this.today;
  }

  setToday(): void {
    this.date = this.today;
    this.load();
  }

  clear(): void {
    this.date = '';
    this.status = '';
    this.facilityId = null;
    this.load();
  }

  setStatus(b: Booking, status: string, reason: string | null = null): void {
    this.api.post(`/provider/bookings/${b.id}/status`, { status, reason }).subscribe({
      next: () => {
        this.toast.success(`Booking ${status.toLowerCase()}.`);
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  verify(b: Booking, approve: boolean): void {
    this.api.post(`/provider/bookings/${b.id}/verify-advance`, { approve, reason: approve ? null : this.rejectReason || null }).subscribe({
      next: () => {
        this.toast.success(approve ? 'Payment verified — booking confirmed.' : 'Customer asked to pay again.');
        this.rejectTarget.set(null);
        this.rejectReason = '';
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  cancel(b: Booking): void {
    this.setStatus(b, 'Cancelled', this.reason || null);
    this.cancelTarget.set(null);
    this.reason = '';
  }

  markPaid(b: Booking): void {
    this.api.post(`/provider/bookings/${b.id}/mark-paid`).subscribe({
      next: () => {
        this.toast.success('Marked as fully paid.');
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  ngOnDestroy(): void {
    this.closeProof();
  }

  openProof(b: Booking): void {
    this.api.download(`/bookings/${b.id}/payment-proof`).subscribe({
      next: (blob) => {
        this.closeProof();
        const url = URL.createObjectURL(blob);
        const isPdf = blob.type === 'application/pdf';
        const ext = isPdf ? '.pdf' : blob.type === 'image/png' ? '.png' : blob.type === 'image/webp' ? '.webp' : '.jpg';
        this.proofView.set({ booking: b, url, safeUrl: this.sanitizer.bypassSecurityTrustResourceUrl(url), isPdf, ext });
      },
      error: async (e) => this.toast.error(await blobErrMsg(e)),
    });
  }

  closeProof(): void {
    const pv = this.proofView();
    if (pv) URL.revokeObjectURL(pv.url);
    this.proofView.set(null);
  }

  receipt(b: Booking): void {
    this.api.download(`/bookings/${b.id}/receipt`).subscribe((blob) => saveBlob(blob, `receipt-${b.bookingNumber}.html`));
  }
}

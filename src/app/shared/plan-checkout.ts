import { Component, NgZone, effect, inject, input, output, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import * as QRCode from 'qrcode';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, UtcPipe } from './pipes';
import { RazorpayOrder, loadRazorpay, openRazorpay } from './razorpay';

interface Checkout {
  planId: number;
  planName: string;
  activeDays: number;
  amount: number;
  currencyCode: string;
  rupeeAmount: number | null;
  payeeName: string;
  upiId: string | null;
  upiUri: string | null;
  bank: { bankName: string | null; accountHolderName: string | null; accountNumber: string; ifscCode: string | null; branchName: string | null; swiftCode: string | null } | null;
  paymentInstructions: string | null;
  note: string;
  /** Pay online with Razorpay (the plan is activated at once) instead of UPI / bank transfer with a receipt. */
  razorpay?: boolean;
  pending: { planName: string; amount: number; currencyCode: string; reference: string; submittedAt: string } | null;
}


/**
 * Pay for a plan: online with Razorpay when the server has it set up (activated at once), otherwise UPI QR (rupees) or bank transfer to the platform, then upload the payment receipt
 * (it shows the transaction ID / UTR). The X-Zone team checks it and activates the plan within 1 hour.
 */
@Component({
  selector: 'app-plan-checkout',
  imports: [FormsModule, DatePipe, MoneyPipe, UtcPipe],
  template: `
    <div class="modal-backdrop" (click)="close()">
      <div class="modal wide" role="dialog" aria-modal="true" aria-labelledby="pc-title" (click)="$event.stopPropagation()">
        <div class="modal-head">
          <h2 id="pc-title">{{ c()?.planName ? 'Pay for ' + c()!.planName : 'Payment' }}</h2>
          <button class="x-btn" aria-label="Close" (click)="close()">×</button>
        </div>

        @if (error()) {
          <div class="alert error">{{ error() }}</div>
        } @else if (c(); as c) {
          @if (c.pending; as p) {
            <div class="alert info">⏳ Your payment of <strong>{{ p.amount | money: p.currencyCode }}</strong> for <strong>{{ p.planName }}</strong>
              @if (p.reference) { (ref {{ p.reference }}) } was sent on {{ p.submittedAt | utc | date: 'd MMM, h:mm a' }}. The X-Zone team will activate it within 1 hour.</div>
          } @else {
            <div class="pay-amount">
              <div class="small muted">Amount to pay</div>
              <div class="plan-price">{{ c.amount | money: c.currencyCode }}</div>
              @if (c.rupeeAmount) { <div class="small muted">≈ ₹{{ c.rupeeAmount }} (our account is in India; your bank converts it)</div> }
              @if (c.activeDays) { <div class="small muted">{{ c.planName }} · active for {{ c.activeDays }} days</div> }
            </div>

            @if (c.razorpay) {
              <button type="button" class="btn primary block lg" [disabled]="busy()" (click)="payOnline(c)">
                {{ busy() ? 'Please wait…' : 'Pay ' + (c.amount | money: c.currencyCode) + ' securely' }}
              </button>
              <p class="small muted center mt-sm">UPI, cards, net banking and wallets through Razorpay. Your plan is activated as soon as the payment goes through.</p>
            } @else {

            <h3>1. Pay</h3>
            <div class="grid g2">
              @if (c.upiUri) {
                <div class="card soft center">
                  <strong>Scan &amp; pay with UPI</strong>
                  @if (qr()) { <img class="qr" [src]="qr()" alt="UPI QR code for {{ c.amount }} rupees to {{ c.payeeName }}" width="220" height="220" /> }
                  <div class="small muted">Google Pay, PhonePe, Paytm, BHIM or any UPI app</div>
                  <div class="mt-sm"><code>{{ c.upiId }}</code> <button type="button" class="btn xs outline" (click)="copy(c.upiId!, 'UPI ID')">Copy</button></div>
                  <a class="btn outline sm mt-sm only-mobile" [href]="c.upiUri">Open UPI app</a>
                </div>
              }
              @if (c.bank; as b) {
                <div class="card soft">
                  <strong>Bank transfer</strong>
                  <p class="small muted">Also for card and net-banking: send the amount from your bank app to this account.</p>
                  <dl class="kv small">
                    @if (b.accountHolderName) { <dt>Name</dt><dd>{{ b.accountHolderName }}</dd> }
                    @if (b.bankName) { <dt>Bank</dt><dd>{{ b.bankName }}</dd> }
                    <dt>Account no.</dt><dd><code>{{ b.accountNumber }}</code> <button type="button" class="btn xs outline" (click)="copy(b.accountNumber, 'Account number')">Copy</button></dd>
                    @if (b.ifscCode) { <dt>IFSC</dt><dd><code>{{ b.ifscCode }}</code> <button type="button" class="btn xs outline" (click)="copy(b.ifscCode, 'IFSC')">Copy</button></dd> }
                    @if (b.branchName) { <dt>Branch</dt><dd>{{ b.branchName }}</dd> }
                    @if (b.swiftCode) { <dt>SWIFT</dt><dd><code>{{ b.swiftCode }}</code></dd> }
                  </dl>
                </div>
              }
            </div>
            <p class="small">Please write <code>{{ c.note }}</code> in the payment remarks. <button type="button" class="btn xs outline" (click)="copy(c.note, 'Remark')">Copy</button></p>
            @if (c.paymentInstructions) { <div class="alert info">{{ c.paymentInstructions }}</div> }

            <h3>2. Upload your payment receipt</h3>
            <p class="small muted">Upload the receipt or a screenshot from your UPI or bank app showing the amount and transaction ID (UTR).</p>
            <form (ngSubmit)="submit(c)">
              <div class="field">
                <label for="pc-receipt">Payment receipt <span class="text-orange">*</span></label>
                <input id="pc-receipt" type="file" accept="image/*,.pdf" (change)="pick($event)" />
                @if (receipt) {
                  <span class="small text-cyan">📎 {{ receipt.name }}</span>
                } @else if (receiptTouched) {
                  <span class="small" style="color:var(--red)">Please upload your payment receipt.</span>
                } @else {
                  <span class="small muted">Image (JPG, PNG, WEBP) or PDF, up to 5 MB.</span>
                }
              </div>
              <button class="btn primary block lg" [disabled]="busy() || !receipt">{{ busy() ? 'Sending…' : 'I have paid — send for verification' }}</button>
              <p class="small muted center mt-sm">The X-Zone team checks your payment and activates the plan within 1 hour.</p>
            </form>
            }
          }
        } @else {
          <div class="loading">Loading payment details…</div>
        }
      </div>
    </div>
  `,
})
export class PlanCheckout {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  private zone = inject(NgZone);

  planId = input.required<number>();
  closed = output<void>();
  submitted = output<void>();

  c = signal<Checkout | null>(null);
  qr = signal('');
  error = signal('');
  busy = signal(false);
  receipt: File | null = null;
  receiptTouched = false;

  constructor() {
    effect(() => {
      const id = this.planId();
      untracked(() => this.load(id));
    });
  }

  private load(planId: number): void {
    this.c.set(null);
    this.qr.set('');
    this.error.set('');
    this.api.get<Checkout>('/plan-payments/checkout', { planId }).subscribe({
      next: (r) => {
        this.c.set(r);
        if (r.upiUri)
          QRCode.toDataURL(r.upiUri, { width: 440, margin: 1, color: { dark: '#000000', light: '#ffffff' } })
            .then((url) => this.qr.set(url))
            .catch(() => this.qr.set(''));
      },
      error: (e) => this.error.set(errMsg(e)),
    });
  }

  pick(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.receiptTouched = true;
    const problem = !file ? null
      : !/\.(jpe?g|png|webp|pdf)$/i.test(file.name) ? 'Please choose an image (jpg, png, webp) or a PDF.'
      : file.size === 0 ? 'That file is empty. Please choose the receipt again.'
      : file.size > 5_000_000 ? 'The receipt must be under 5 MB.'
      : null;
    if (problem) {
      this.toast.error(problem);
      input.value = '';
      this.receipt = null;
      return;
    }
    this.receipt = file;
  }

  /** Razorpay Checkout: the server makes the order, Razorpay takes the payment, the server checks it and activates the plan. */
  async payOnline(c: Checkout): Promise<void> {
    this.busy.set(true);
    try {
      await loadRazorpay();
    } catch {
      this.busy.set(false);
      this.toast.error('Could not load Razorpay. Check your internet connection and try again.');
      return;
    }
    this.api.post<RazorpayOrder>('/plan-payments/razorpay/order', { planId: c.planId }).subscribe({
      next: (o) => {
        // payer's currency not enabled on the Razorpay account: tell them it is charged in rupees
        if (o.converted && o.chargedAmount != null)
          this.toast.success(`You'll be charged ₹${o.chargedAmount.toLocaleString('en-IN', { minimumFractionDigits: 2 })} in Indian rupees ` +
            `(the same value as ${c.amount} ${c.currencyCode}). Your bank converts it.`);
        this.openRazorpay(o);
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  private openRazorpay(o: RazorpayOrder): void {
    openRazorpay(this.zone, o, {
      success: (r) => this.verify(r.orderId, r.paymentId, r.signature),
      dismiss: () => this.busy.set(false),
      failed: (msg) => this.toast.error(msg),
    });
  }

  private verify(orderId: string, paymentId: string, signature: string): void {
    this.busy.set(true);
    this.api.post<{ message: string; planName: string }>('/plan-payments/razorpay/verify', { orderId, paymentId, signature }).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.toast.success(`Payment successful 🎉 ${r.planName} is now active.`);
        this.submitted.emit();
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(`${errMsg(e)} (Razorpay payment ID: ${paymentId})`);
        this.submitted.emit();
      },
    });
  }

  copy(text: string, what: string): void {
    navigator.clipboard?.writeText(text).then(
      () => this.toast.success(`${what} copied.`),
      () => this.toast.error('Could not copy. Please select and copy it.'),
    );
  }

  submit(c: Checkout): void {
    if (!this.receipt) {
      this.receiptTouched = true;
      this.toast.error('Please upload your payment receipt.');
      return;
    }
    const fd = new FormData();
    fd.append('planId', String(c.planId));
    fd.append('receipt', this.receipt);
    this.busy.set(true);
    this.api.upload('/plan-payments/submit', fd).subscribe({
      next: () => {
        this.busy.set(false);
        this.toast.success('Payment sent. We will activate your plan within 1 hour.');
        this.submitted.emit();
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  close(): void {
    if (this.busy()) return;
    this.closed.emit();
  }
}

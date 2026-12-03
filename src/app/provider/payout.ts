import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { refundPolicyText } from '../core/models';
import { ToastService } from '../core/toast.service';
import { formatMoney } from '../shared/pipes';

interface Payout {
  /** Only for older direct-UPI bookings: hidden here but sent back unchanged. */
  acceptsDirectPayment: boolean;
  advancePercent: number;
  upiId: string | null;
  upiQrUrl: string | null;
  accountHolderName: string | null;
  bankName: string | null;
  accountNumber: string | null;
  ifscCode: string | null;
  branchName: string | null;
  /** Only for older direct-UPI bookings: hidden here but sent back unchanged. */
  paymentInstructions: string | null;
  currencyCode: string;
  countryCode: string | null;
  fullRefundHours: number;
  partialRefundHours: number;
  partialRefundPercent: number;
  /** Ready-made policy text from the API. */
  refundPolicy?: string;
}

/**
 * Venue payment settings: the advance customers pay online (Razorpay) when booking, the cancellation
 * policy for customer cancellations, and the bank / UPI account where X-Zone pays the venue its share.
 */
@Component({
  selector: 'app-payout',
  imports: [FormsModule],
  template: `
    <div class="page-head">
      <div>
        <h1>Payments &amp; refunds settings</h1>
        <p class="muted">Customers pay online with Razorpay when they book. X-Zone keeps its commission and pays you your share.</p>
      </div>
    </div>

    @if (f(); as f) {
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      <div class="split">
        <div>
          <div class="card mb">
            <h3>💳 Advance paid online</h3>
            <div class="inline-form">
              <div class="field" style="max-width:260px">
                <label for="po-adv">Customers pay online when booking</label>
                <select id="po-adv" [(ngModel)]="f.advancePercent">
                  @for (pct of percents; track pct) { <option [ngValue]="pct">{{ pct === 100 ? 'Full amount (100%)' : pct + '% advance' }}</option> }
                </select>
              </div>
              <p class="small muted" style="flex:2">
                e.g. on a {{ example() }} booking the customer pays <strong class="text-cyan">{{ exampleNow() }}</strong> online{{ f.advancePercent >= 100 ? '' : ' and ' + exampleLater() + ' at the venue' }}.
              </p>
            </div>
            @if (f.advancePercent < 100) {
              <p class="small muted">Tap “Balance received” on the booking when the customer pays the rest at the venue.</p>
            }
          </div>

          <div class="card mb">
            <h3>↩️ Cancellation policy</h3>
            <p class="small muted">When a customer cancels, they get back this share of what they paid online. If you cancel, they always get a full refund.</p>
            <div class="form-grid">
              <div class="field">
                <label for="po-full">Full refund if cancelled at least (hours before)</label>
                <input id="po-full" type="number" min="0" max="720" step="1" inputmode="numeric" [(ngModel)]="f.fullRefundHours" />
              </div>
              <div class="field">
                <label for="po-pct">Partial refund %</label>
                <input id="po-pct" type="number" min="0" max="100" step="5" inputmode="numeric" [(ngModel)]="f.partialRefundPercent" />
                <span class="small muted">0 = no partial refund</span>
              </div>
              @if (f.partialRefundPercent > 0) {
                <div class="field">
                  <label for="po-part">Partial refund if cancelled at least (hours before)</label>
                  <input id="po-part" type="number" min="0" max="720" step="1" inputmode="numeric" [(ngModel)]="f.partialRefundHours" />
                  @if (f.partialRefundHours >= f.fullRefundHours) {
                    <span class="small text-orange">Must be fewer hours than the full-refund time.</span>
                  }
                </div>
              }
            </div>
            <div class="alert info mt-sm"><strong>Customers see:</strong> {{ policy() }}</div>
          </div>

          <div class="card mb">
            <h3>🏦 Where X-Zone pays you</h3>
            <p class="small muted">Your share of online payments is sent here.</p>
            <div class="form-grid">
              <div class="field full"><label for="po-upi">UPI ID</label><input id="po-upi" [(ngModel)]="f.upiId" placeholder="yourbusiness@okhdfcbank" /></div>
              <div class="field full"><label for="po-holder">Account holder name</label><input id="po-holder" [(ngModel)]="f.accountHolderName" placeholder="ABC Sports Arena" /></div>
              <div class="field"><label for="po-bank">Bank name</label><input id="po-bank" [(ngModel)]="f.bankName" placeholder="HDFC Bank" /></div>
              <div class="field"><label for="po-branch">Branch</label><input id="po-branch" [(ngModel)]="f.branchName" placeholder="KPHB Colony" /></div>
              <div class="field"><label for="po-acc">Account number</label><input id="po-acc" [(ngModel)]="f.accountNumber" placeholder="50100123456789" /></div>
              <div class="field">
                <label for="po-ifsc">{{ f.countryCode === 'IN' ? 'IFSC code' : 'SWIFT / IBAN / Routing code' }}</label>
                <input id="po-ifsc" [(ngModel)]="f.ifscCode" [placeholder]="f.countryCode === 'IN' ? 'HDFC0001234' : 'SWIFT / routing'" style="text-transform:uppercase" />
              </div>
            </div>
          </div>

          <button class="btn primary lg" [disabled]="busy()" (click)="save()">{{ busy() ? 'Saving…' : 'Save settings' }}</button>
        </div>

        <aside class="card sticky">
          <h3>Summary</h3>
          <dl class="kv small">
            <dt>Paid online</dt><dd>{{ f.advancePercent >= 100 ? 'Full amount' : f.advancePercent + '% advance' }}</dd>
            <dt>At the venue</dt><dd>{{ f.advancePercent >= 100 ? 'Nothing' : (100 - f.advancePercent) + '%' }}</dd>
            <dt>Paid out to</dt><dd>{{ payoutTo() || 'Not set yet' }}</dd>
          </dl>
          @if (!payoutTo()) { <div class="alert warn mt">Add a UPI ID or bank account so X-Zone can pay you.</div> }
          <p class="small muted mt"><strong>Cancellation policy:</strong> {{ policy() }}</p>
          <p class="small muted">🔒 Your bank and UPI details are only seen by the X-Zone team.</p>
        </aside>
      </div>
    } @else {
      <div class="loading">Loading…</div>
    }
  `,
})
export class PayoutPage implements OnInit {
  api = inject(ApiService);
  private toast = inject(ToastService);

  f = signal<Payout | null>(null);
  busy = signal(false);
  error = signal('');
  percents = [10, 20, 25, 30, 40, 50, 60, 75, 100];

  /** Re-reads the form each change detection (fields are edited in place with ngModel). */
  policy = () => refundPolicyText(this.f());
  example = () => formatMoney(1000, this.f()?.currencyCode);
  exampleNow = () => formatMoney((1000 * (this.f()?.advancePercent ?? 100)) / 100, this.f()?.currencyCode);
  exampleLater = () => formatMoney(1000 - (1000 * (this.f()?.advancePercent ?? 100)) / 100, this.f()?.currencyCode);

  /** "UPI abc@okhdfc · HDFC Bank •••• 6789" */
  payoutTo = (): string => {
    const f = this.f();
    if (!f) return '';
    const parts: string[] = [];
    if (f.upiId) parts.push('UPI ' + f.upiId);
    if (f.accountNumber) parts.push(`${f.bankName || 'Bank'} •••• ${f.accountNumber.slice(-4)}`);
    return parts.join(' · ');
  };

  ngOnInit(): void {
    this.api.get<Payout>('/provider/payout').subscribe({
      next: (r) => this.setForm(r),
      error: (e) => this.error.set(errMsg(e)),
    });
  }

  private setForm(r: Payout): void {
    const pct = Number(r.advancePercent);
    if (!this.percents.includes(pct)) this.percents = [...this.percents, pct].sort((a, b) => a - b);
    this.f.set({
      ...r,
      advancePercent: pct,
      fullRefundHours: r.fullRefundHours ?? 24,
      partialRefundHours: r.partialRefundHours ?? 6,
      partialRefundPercent: r.partialRefundPercent ?? 50,
    });
  }

  save(): void {
    const f = this.f();
    if (!f) return;
    this.error.set('');
    this.busy.set(true);
    const body = {
      acceptsDirectPayment: f.acceptsDirectPayment, // unchanged: only for older direct-UPI bookings
      advancePercent: f.advancePercent,
      upiId: f.upiId,
      accountHolderName: f.accountHolderName,
      bankName: f.bankName,
      accountNumber: f.accountNumber,
      ifscCode: f.ifscCode,
      branchName: f.branchName,
      paymentInstructions: f.paymentInstructions, // unchanged
      fullRefundHours: f.fullRefundHours,
      partialRefundHours: f.partialRefundHours,
      partialRefundPercent: f.partialRefundPercent,
    };
    this.api.post<Payout>('/provider/payout', body).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.setForm(r);
        this.toast.success('Settings saved.');
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errMsg(e));
        this.toast.error(errMsg(e));
      },
    });
  }
}

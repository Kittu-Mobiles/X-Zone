import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';

export interface RazorpayStatus {
  enabled: boolean;
  mode: 'LIVE' | 'TEST' | null;
  keyId: string | null;
  source: string | null;
  webhookUrl: string;
  webhookSecret: string | null;
  /** currencies Razorpay refused lately (currency → reason): those payers are charged in rupees meanwhile */
  refusedCurrencies?: Record<string, string>;
}

/**
 * Super Admin: Razorpay keys and webhook (online payments for bookings and plans).
 * Shown on Admin > Integrations.
 */
@Component({
  selector: 'app-razorpay-card',
  imports: [FormsModule],
  template: `
    <div class="card mb">
      <div class="card-head">
        <h3>💳 Razorpay · online payments (bookings and plans)</h3>
        @if (rzp(); as r) {
          @if (r.enabled) {
            <span class="badge cyan">✔ ON · {{ r.mode }} key {{ r.keyId }}</span>
          } @else {
            <span class="badge red">OFF</span>
          }
        }
      </div>
      @if (rzp(); as r) {
        @if (!r.enabled) {
          <div class="alert warn">⚠ Razorpay is off, so nothing can be paid online: providers and users pay for plans by UPI / bank transfer and upload a receipt.
            Enter your Razorpay keys below to turn on online payments (bookings are confirmed and plans activated automatically when the payment is received).</div>
        } @else {
          <p class="small muted">Bookings and plans are paid online and confirmed / activated automatically. Keys from: {{ r.source }}.</p>
        }
        @if (editRzp() || !r.enabled) {
          <p class="small muted">Razorpay Dashboard → Account &amp; Settings → API Keys. The keys are checked with Razorpay before they are saved.</p>
          <div class="form-grid">
            <div class="field"><label for="rz-id">Key ID</label><input id="rz-id" [(ngModel)]="rzpKeyId" placeholder="rzp_live_XXXXXXXXXXXXXX" autocomplete="off" /></div>
            <div class="field"><label for="rz-secret">Key Secret</label><input id="rz-secret" type="password" [(ngModel)]="rzpSecret" autocomplete="new-password"
              [placeholder]="r.enabled ? 'Leave empty to keep the saved secret' : 'Key Secret'" /></div>
          </div>
          <div class="btn-row">
            <button class="btn primary" [disabled]="savingRzp()" (click)="saveRazorpay()">{{ savingRzp() ? 'Checking with Razorpay…' : 'Save & turn on' }}</button>
            @if (r.enabled) { <button class="btn outline" [disabled]="savingRzp()" (click)="editRzp.set(false)">Cancel</button> }
          </div>
        } @else {
          <div class="btn-row"><button class="btn outline sm" (click)="startEditRzp(r)">Change keys</button>
            @if (r.source?.startsWith('website')) {
              <button class="btn danger-outline sm" [disabled]="savingRzp()" (click)="removeRazorpay()">{{ savingRzp() ? 'Removing…' : 'Remove keys' }}</button>
            }</div>
        }
        @if (r.enabled && refused(r).length) {
          <div class="alert warn mt-sm">
            ⚠ Razorpay refused payments in <strong>{{ refused(r).join(', ') }}</strong>, so payers in those countries are charged the same
            value in Indian rupees for now. To let them pay in their own currency, turn on <strong>International Payments</strong>
            (and those currencies) in Razorpay Dashboard → Account &amp; Settings.
          </div>
        }
        <p class="small muted mt-sm">Any country: each payer is charged in their own currency when your Razorpay account accepts it,
          otherwise the same value in rupees (with the country's exchange rate). Payers outside India need International Payments on.</p>
        @if (r.enabled) {
          <h4 class="mt">Webhook (do once in Razorpay)</h4>
          <p class="small muted">Confirms bookings and activates plans even if the payer closes the browser right after paying, and keeps refunds up to date.
            Razorpay Dashboard → Account &amp; Settings → Webhooks → Add new webhook, with the events below:</p>
          <dl class="kv small">
            <dt>Webhook URL</dt><dd><code>{{ r.webhookUrl }}</code> <button type="button" class="btn xs outline" (click)="copy(r.webhookUrl, 'Webhook URL')">Copy</button></dd>
            @if (r.webhookSecret) {
              <dt>Secret</dt><dd><code>{{ r.webhookSecret }}</code> <button type="button" class="btn xs outline" (click)="copy(r.webhookSecret, 'Webhook secret')">Copy</button></dd>
            }
            <dt>Active events</dt><dd><code>order.paid</code>, <code>refund.processed</code>, <code>refund.failed</code></dd>
          </dl>
        }
      } @else {
        <p class="muted">Loading…</p>
      }
    </div>
  `,
})
export class RazorpayCard implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  rzp = signal<RazorpayStatus | null>(null);
  editRzp = signal(false);
  savingRzp = signal(false);
  rzpKeyId = '';
  rzpSecret = '';

  ngOnInit(): void {
    this.loadRazorpay();
  }

  loadRazorpay(): void {
    this.api.get<RazorpayStatus>('/admin/plan-payments/razorpay').subscribe({
      next: (r) => {
        this.rzp.set(r);
        if (!r.enabled) this.rzpKeyId = r.keyId ?? '';
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  startEditRzp(r: RazorpayStatus): void {
    this.rzpKeyId = r.keyId ?? '';
    this.rzpSecret = '';
    this.editRzp.set(true);
  }

  saveRazorpay(): void {
    this.savingRzp.set(true);
    this.api.post<RazorpayStatus>('/admin/plan-payments/razorpay', { keyId: this.rzpKeyId.trim(), keySecret: this.rzpSecret.trim() }).subscribe({
      next: (r) => {
        this.savingRzp.set(false);
        this.rzp.set(r);
        this.rzpSecret = '';
        this.editRzp.set(false);
        this.toast.success(`Razorpay is on (${r.mode} key). Now add the webhook in the Razorpay Dashboard.`);
      },
      error: (e) => {
        this.savingRzp.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  /** Currencies Razorpay refused lately (their payers are charged in rupees meanwhile). */
  refused(r: RazorpayStatus): string[] {
    return Object.keys(r.refusedCurrencies ?? {});
  }

  removeRazorpay(): void {
    if (!confirm('Remove the Razorpay keys? Online payments stop; plans are paid by UPI / bank transfer with a receipt again.')) return;
    this.savingRzp.set(true);
    this.api.post<RazorpayStatus>('/admin/plan-payments/razorpay/remove').subscribe({
      next: (r) => {
        this.savingRzp.set(false);
        this.rzp.set(r);
        if (!r.enabled) this.rzpKeyId = r.keyId ?? '';
        this.toast.show(r.enabled ? 'Keys removed; the keys in the server settings file are used.' : 'Razorpay keys removed.');
      },
      error: (e) => {
        this.savingRzp.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  copy(text: string, what: string): void {
    navigator.clipboard?.writeText(text).then(
      () => this.toast.success(`${what} copied.`),
      () => this.toast.error('Could not copy. Please select and copy it.'),
    );
  }
}

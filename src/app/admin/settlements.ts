import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { SettlementDetail, SettlementSummary } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, UtcPipe } from '../shared/pipes';

/**
 * Super Admin: what X-Zone owes each venue from online booking money (collected - refunds - commission - payouts),
 * with each venue's bank / UPI details and payout history, and a form to record a transfer made outside the app.
 */
@Component({
  selector: 'app-admin-settlements',
  imports: [FormsModule, DatePipe, MoneyPipe, UtcPipe],
  template: `
    <div class="page-head">
      <div>
        <h1>Venue payouts</h1>
        <p class="muted">Online payments come to X-Zone. Pay each venue its share by bank / UPI, then record the payout here. Highest balance first.</p>
      </div>
    </div>

    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead>
            <tr>
              <th>Venue</th><th class="right">Collected online</th><th class="right">Refunded</th><th class="right">Commission</th>
              <th class="right">Available</th><th class="right">Held (upcoming)</th><th class="right">Paid out</th><th class="right">Balance due</th><th></th>
            </tr>
          </thead>
          <tbody>
            @for (s of list(); track s.providerId) {
              <tr style="cursor:pointer" (click)="open(s)">
                <td><strong>{{ s.providerName }}</strong></td>
                <td class="right nowrap">{{ s.collectedOnline | money: s.currencyCode }}</td>
                <td class="right nowrap">{{ s.refunded | money: s.currencyCode }}</td>
                <td class="right nowrap">{{ s.commission | money: s.currencyCode }}</td>
                <td class="right nowrap">{{ s.venueShareAvailable | money: s.currencyCode }}</td>
                <td class="right nowrap muted">{{ s.venueShareHeld | money: s.currencyCode }}</td>
                <td class="right nowrap">{{ s.settled | money: s.currencyCode }}</td>
                <td class="right nowrap strong" [class.text-cyan]="s.balanceDue > 0" [class.text-orange]="s.balanceDue < 0">{{ s.balanceDue | money: s.currencyCode }}</td>
                <td class="right"><button class="btn xs outline" (click)="$event.stopPropagation(); open(s)">Details</button></td>
              </tr>
            } @empty {
              <tr><td colspan="9" class="muted center">{{ loaded() ? 'No online payments yet.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>
    <p class="small muted mt-sm">Available = venue share of bookings whose date has passed (or completed / cancelled). Held = upcoming bookings that may still be refunded. A negative balance means the venue owes X-Zone (e.g. a small advance below the commission).</p>

    @if (sel(); as s) {
      <div class="modal-backdrop" (click)="close()">
        <div class="modal wide" role="dialog" aria-modal="true" aria-labelledby="st-title" (click)="$event.stopPropagation()">
          <div class="modal-head">
            <h2 id="st-title">{{ s.providerName }}</h2>
            <button class="x-btn" aria-label="Close" (click)="close()">×</button>
          </div>

          <div class="summary-row"><span>Collected online</span><span>{{ s.collectedOnline | money: s.currencyCode }}</span></div>
          <div class="summary-row"><span>Refunded</span><span>− {{ s.refunded | money: s.currencyCode }}</span></div>
          <div class="summary-row"><span>Commission</span><span>− {{ s.commission | money: s.currencyCode }}</span></div>
          <div class="summary-row"><span>Available (past bookings)</span><span>{{ s.venueShareAvailable | money: s.currencyCode }}</span></div>
          <div class="summary-row"><span>Held for upcoming bookings</span><span class="muted">{{ s.venueShareHeld | money: s.currencyCode }}</span></div>
          <div class="summary-row"><span>Paid out</span><span>− {{ s.settled | money: s.currencyCode }}</span></div>
          <div class="summary-row total"><span>Balance due</span><span>{{ s.balanceDue | money: s.currencyCode }}</span></div>

          @if (detail(); as d) {
            <h3 class="mt">Pay to</h3>
            @if (d.payoutTo.upiId || d.payoutTo.accountNumber) {
              <dl class="kv small">
                @if (d.payoutTo.upiId) { <dt>UPI ID</dt><dd><code>{{ d.payoutTo.upiId }}</code> <button type="button" class="btn xs outline" (click)="copy(d.payoutTo.upiId)">Copy</button></dd> }
                @if (d.payoutTo.accountHolderName) { <dt>Account name</dt><dd>{{ d.payoutTo.accountHolderName }}</dd> }
                @if (d.payoutTo.bankName) { <dt>Bank</dt><dd>{{ d.payoutTo.bankName }}{{ d.payoutTo.branchName ? ', ' + d.payoutTo.branchName : '' }}</dd> }
                @if (d.payoutTo.accountNumber) { <dt>Account no.</dt><dd><code>{{ d.payoutTo.accountNumber }}</code> <button type="button" class="btn xs outline" (click)="copy(d.payoutTo.accountNumber)">Copy</button></dd> }
                @if (d.payoutTo.ifscCode) { <dt>IFSC / code</dt><dd><code>{{ d.payoutTo.ifscCode }}</code> <button type="button" class="btn xs outline" (click)="copy(d.payoutTo.ifscCode)">Copy</button></dd> }
              </dl>
            } @else {
              <div class="alert warn">This venue has not added a UPI ID or bank account yet.</div>
            }

            <h3 class="mt">Record a payout</h3>
            <p class="small muted">After sending the money by bank / UPI, record it here. The venue is notified.</p>
            <form (ngSubmit)="record(s)">
              <div class="form-grid">
                <div class="field">
                  <label for="st-amount">Amount ({{ s.currencyCode }})</label>
                  <input id="st-amount" name="amount" type="number" min="0.01" step="0.01" inputmode="decimal" [(ngModel)]="amount" required />
                </div>
                <div class="field">
                  <label for="st-ref">Reference (UTR / transaction ID)</label>
                  <input id="st-ref" name="reference" [(ngModel)]="reference" maxlength="100" required />
                </div>
                <div class="field">
                  <label for="st-date">Paid on (optional)</label>
                  <input id="st-date" name="paidAt" type="date" [(ngModel)]="paidAt" />
                </div>
                <div class="field">
                  <label for="st-note">Note (optional)</label>
                  <input id="st-note" name="note" [(ngModel)]="note" maxlength="500" />
                </div>
              </div>
              @if (formError()) { <div class="alert error">{{ formError() }}</div> }
              <button class="btn primary" [disabled]="saving() || !amount || amount <= 0 || !reference.trim()">{{ saving() ? 'Saving…' : 'Record payout' }}</button>
            </form>

            <h3 class="mt">Payout history</h3>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Paid on</th><th>Reference</th><th>Note</th><th class="right">Amount</th></tr></thead>
                <tbody>
                  @for (p of d.payouts; track p.id) {
                    <tr>
                      <td class="small nowrap">{{ p.paidAt | utc | date: 'd MMM y' }}</td>
                      <td class="small">{{ p.reference }}</td>
                      <td class="small muted">{{ p.note || '—' }}</td>
                      <td class="right strong nowrap">{{ p.amount | money: p.currencyCode }}</td>
                    </tr>
                  } @empty {
                    <tr><td colspan="4" class="muted center">No payouts yet.</td></tr>
                  }
                </tbody>
              </table>
            </div>
          } @else if (detailError()) {
            <div class="alert error mt">{{ detailError() }}</div>
          } @else {
            <div class="loading">Loading details…</div>
          }
        </div>
      </div>
    }
  `,
})
export class AdminSettlementsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  list = signal<SettlementSummary[]>([]);
  loaded = signal(false);
  sel = signal<SettlementSummary | null>(null);
  detail = signal<SettlementDetail | null>(null);
  detailError = signal('');
  saving = signal(false);
  formError = signal('');

  amount: number | null = null;
  reference = '';
  note = '';
  paidAt = '';

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get<SettlementSummary[]>('/admin/settlements').subscribe({
      next: (r) => {
        this.list.set(r);
        this.loaded.set(true);
      },
      error: (e) => {
        this.loaded.set(true);
        this.toast.error(errMsg(e));
      },
    });
  }

  open(s: SettlementSummary): void {
    this.sel.set(s);
    this.amount = s.balanceDue > 0 ? s.balanceDue : null;
    this.reference = '';
    this.note = '';
    this.paidAt = '';
    this.formError.set('');
    this.loadDetail(s.providerId);
  }

  private loadDetail(providerId: number): void {
    this.detail.set(null);
    this.detailError.set('');
    this.api.get<SettlementDetail>(`/admin/settlements/${providerId}`).subscribe({
      next: (d) => {
        if (this.sel()?.providerId !== providerId) return;
        this.detail.set(d);
        this.sel.set(d.summary);
      },
      error: (e) => this.detailError.set(errMsg(e)),
    });
  }

  close(): void {
    if (this.saving()) return;
    this.sel.set(null);
    this.detail.set(null);
  }

  record(s: SettlementSummary): void {
    if (!this.amount || this.amount <= 0 || !this.reference.trim()) return;
    this.formError.set('');
    this.saving.set(true);
    const body = {
      providerId: s.providerId,
      amount: this.amount,
      reference: this.reference.trim(),
      note: this.note.trim() || null,
      paidAt: this.paidAt || null,
    };
    this.api.post('/admin/settlements', body).subscribe({
      next: () => {
        this.saving.set(false);
        this.toast.success(`Payout recorded for ${s.providerName}. The venue has been notified.`);
        this.amount = null;
        this.reference = '';
        this.note = '';
        this.paidAt = '';
        this.load();
        this.loadDetail(s.providerId);
      },
      error: (e) => {
        this.saving.set(false);
        this.formError.set(errMsg(e));
      },
    });
  }

  copy(text: string | null): void {
    if (!text) return;
    navigator.clipboard?.writeText(text).then(
      () => this.toast.success('Copied.'),
      () => this.toast.error('Could not copy. Please select and copy it.'),
    );
  }
}

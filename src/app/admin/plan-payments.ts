import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, UtcPipe } from '../shared/pipes';
import { Paged, Pager } from '../shared/pager';
import { RazorpayStatus } from './razorpay-card';

type Status = 'Submitted' | 'Approved' | 'Rejected' | 'All';

/**
 * Super Admin: where providers and users pay for plans (UPI / bank), and the payments they submitted.
 * Waiting payments are oldest first with a timer, because activation is promised within 1 hour.
 */
@Component({
  selector: 'app-admin-plan-payments',
  imports: [FormsModule, RouterLink, DatePipe, MoneyPipe, UtcPipe, Pager],
  template: `
    <div class="page-head">
      <div>
        <h1>Plan payments</h1>
        <p class="muted">Online (Razorpay) payments activate the plan at once and are listed under Approved. Payments by UPI or bank transfer come with a receipt: check each one and activate it within 1 hour.</p>
      </div>
      <button class="btn outline" (click)="showDetails.set(!showDetails())">{{ showDetails() ? 'Hide' : '🏦 Payment details' }}</button>
    </div>

    <p class="small muted mb">💳 Online payments (Razorpay)
      @if (rzp(); as r) { <span class="badge" [class.cyan]="r.enabled" [class.red]="!r.enabled">{{ r.enabled ? 'ON' : 'OFF' }}</span> }
      · Razorpay keys are under <a routerLink="/admin/integrations">Integrations →</a></p>

    @if (showDetails() || detailsMissing()) {
      <div class="card mb">
        <h3>Where customers pay</h3>
        @if (detailsMissing()) {
          <div class="alert warn">⚠ No UPI ID or bank account yet: providers and users can't pay for plans until you add one.</div>
        }
        <p class="small muted">The UPI ID makes a QR code with the amount filled in (India, rupees). Bank details are shown for transfers, including card / net-banking payments and payments from other countries.</p>
        @if (d(); as d) {
          <div class="form-grid">
            <div class="field"><label for="pd-payee">Payee name (shown in UPI apps)</label><input id="pd-payee" [(ngModel)]="d.payeeName" placeholder="X-Zone Sports Pvt Ltd" /></div>
            <div class="field"><label for="pd-upi">UPI ID</label><input id="pd-upi" [(ngModel)]="d.upiId" placeholder="xzone@okhdfcbank" /></div>
            <div class="field"><label for="pd-holder">Account holder name</label><input id="pd-holder" [(ngModel)]="d.accountHolderName" /></div>
            <div class="field"><label for="pd-bank">Bank name</label><input id="pd-bank" [(ngModel)]="d.bankName" /></div>
            <div class="field"><label for="pd-acc">Account number</label><input id="pd-acc" [(ngModel)]="d.accountNumber" /></div>
            <div class="field"><label for="pd-ifsc">IFSC code</label><input id="pd-ifsc" [(ngModel)]="d.ifscCode" placeholder="HDFC0001234" /></div>
            <div class="field"><label for="pd-branch">Branch</label><input id="pd-branch" [(ngModel)]="d.branchName" /></div>
            <div class="field"><label for="pd-swift">SWIFT code (payments from abroad)</label><input id="pd-swift" [(ngModel)]="d.swiftCode" /></div>
            <div class="field full"><label for="pd-note">Instructions shown on the payment screen (optional)</label><textarea id="pd-note" [(ngModel)]="d.paymentInstructions" placeholder="e.g. Add your registered email in the payment remarks."></textarea></div>
          </div>
          <button class="btn primary" [disabled]="savingDetails()" (click)="saveDetails(d)">{{ savingDetails() ? 'Saving…' : 'Save payment details' }}</button>
        }
      </div>
    }

    <div class="tabs" role="tablist">
      @for (s of statuses; track s.value) {
        <button role="tab" [attr.aria-selected]="status() === s.value" [class.active]="status() === s.value" (click)="setStatus(s.value)">{{ s.label }}</button>
      }
    </div>

    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Submitted</th><th>Paid by</th><th>Plan</th><th class="right">Amount</th><th>Reference</th><th>Receipt</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (p of list(); track p.id) {
              <tr>
                <td class="small nowrap">
                  {{ p.submittedAt | utc | date: 'd MMM, h:mm a' }}
                  @if (p.status === 'Submitted') {
                    <div><span class="badge" [class.red]="waitingMinutes(p) >= 60" [class.amber]="waitingMinutes(p) < 60">⏱ {{ waitingText(p) }}</span></div>
                  }
                </td>
                <td>
                  <strong>{{ p.businessName || p.payerName }}</strong>
                  <div class="small muted">{{ p.audience === 'Provider' ? 'Provider · ' + p.payerName : 'User' }}</div>
                  <div class="small muted">{{ p.payerEmail }} · {{ p.payerMobile }}</div>
                </td>
                <td>{{ p.planName }}</td>
                <td class="right strong nowrap">{{ p.amount | money: p.currencyCode }}</td>
                <td class="small">{{ p.reference || "In receipt" }}</td>
                <td>
                  @if (p.hasReceipt) { <button class="btn xs outline" (click)="openReceipt(p)">📄 Open</button> }
                  @else if (p.gateway) { <span class="badge cyan">💳 {{ p.gateway }}</span> }
                  @else { <span class="small muted">—</span> }
                </td>
                <td>
                  <span class="badge" [class.amber]="p.status === 'Submitted'" [class.cyan]="p.status === 'Approved'" [class.red]="p.status === 'Rejected'">
                    {{ p.status === 'Submitted' ? 'Waiting' : p.status }}
                  </span>
                  @if (p.rejectReason) { <div class="small muted">{{ p.rejectReason }}</div> }
                  @if (p.reviewedAt) { <div class="small muted">{{ p.reviewedBy }} · {{ p.reviewedAt | utc | date: 'd MMM, h:mm a' }}</div> }
                </td>
                <td class="nowrap">
                  @if (p.status === 'Submitted') {
                    <button class="btn xs primary" [disabled]="busy() === p.id" (click)="approve(p)">✔ Approve</button>
                    <button class="btn xs danger-outline" [disabled]="busy() === p.id" (click)="reject(p)">Reject</button>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="muted center">{{ loaded() ? (status() === 'Submitted' ? 'Nothing waiting. 🎉' : 'No payments.') : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminPlanPaymentsPage implements OnInit, OnDestroy {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  statuses: { value: Status; label: string }[] = [
    { value: 'Submitted', label: '⏳ Waiting' },
    { value: 'Approved', label: 'Approved' },
    { value: 'Rejected', label: 'Rejected' },
    { value: 'All', label: 'All' },
  ];
  status = signal<Status>('Submitted');
  list = signal<any[]>([]);
  loaded = signal(false);
  busy = signal<number | null>(null);
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  d = signal<any>(null);
  showDetails = signal(false);
  savingDetails = signal(false);
  /** Razorpay on/off (keys are set under Admin > Integrations); when off, UPI / bank details are required. */
  rzp = signal<RazorpayStatus | null>(null);
  /** ticks every 30 s so the waiting timers stay current */
  now = signal(Date.now());
  private timer?: ReturnType<typeof setInterval>;

  ngOnInit(): void {
    this.load();
    this.loadRazorpay();
    this.api.get('/admin/plan-payments/details').subscribe({ next: (r) => this.d.set(r), error: (e) => this.toast.error(errMsg(e)) });
    this.timer = setInterval(() => this.now.set(Date.now()), 30_000);
  }

  ngOnDestroy(): void {
    if (this.timer) clearInterval(this.timer);
  }

  detailsMissing(): boolean {
    const d = this.d();
    return !this.rzp()?.enabled && !!d && !d.upiId && !d.accountNumber;
  }

  waitingMinutes(p: any): number {
    const t = new Date(p.submittedAt + (String(p.submittedAt).endsWith('Z') ? '' : 'Z')).getTime();
    return Math.max(0, Math.floor((this.now() - t) / 60000));
  }

  waitingText(p: any): string {
    const m = this.waitingMinutes(p);
    if (m < 60) return `${m} min`;
    const h = Math.floor(m / 60);
    return h < 24 ? `${h} h ${m % 60} min — overdue` : `${Math.floor(h / 24)} d — overdue`;
  }

  setStatus(s: Status): void {
    this.status.set(s);
    this.page.set(1);
    this.load();
  }

  goPage(p: number): void {
    this.page.set(p);
    this.load();
  }

  setSize(s: number): void {
    this.pageSize.set(s);
    this.page.set(1);
    this.load();
  }

  load(): void {
    this.api.get<Paged<any>>('/admin/plan-payments', { status: this.status(), page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  openReceipt(p: any): void {
    this.api.openProtected(`/admin/plan-payments/${p.id}/receipt`, (e) => this.toast.error(errMsg(e)));
  }

  approve(p: any): void {
    const who = p.businessName || p.payerName;
    if (!confirm(`Approve ${who}'s payment of ${p.currencyCode} ${p.amount} ${p.reference ? '(ref ' + p.reference + ') ' : ''}and activate ${p.planName} now?`)) return;
    this.busy.set(p.id);
    this.api.post(`/admin/plan-payments/${p.id}/approve`).subscribe({
      next: () => {
        this.busy.set(null);
        this.toast.success(`${p.planName} activated for ${who}.`);
        this.load();
      },
      error: (e) => {
        this.busy.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }

  reject(p: any): void {
    const reason = prompt('Why is this payment rejected? The payer sees this.', 'We could not find this payment in our account.');
    if (reason === null) return;
    this.busy.set(p.id);
    this.api.post(`/admin/plan-payments/${p.id}/reject`, { reason }).subscribe({
      next: () => {
        this.busy.set(null);
        this.toast.success('Payment rejected and the payer was told why.');
        this.load();
      },
      error: (e) => {
        this.busy.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }

  loadRazorpay(): void {
    this.api.get<RazorpayStatus>('/admin/plan-payments/razorpay').subscribe({
      next: (r) => this.rzp.set(r),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  saveDetails(d: any): void {
    this.savingDetails.set(true);
    this.api.post('/admin/plan-payments/details', d).subscribe({
      next: (r) => {
        this.savingDetails.set(false);
        this.d.set(r);
        this.toast.success('Payment details saved.');
      },
      error: (e) => {
        this.savingDetails.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }
}

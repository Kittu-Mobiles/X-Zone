import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService, errMsg } from '../core/api.service';
import { REFUND_STATUS_CLS, REFUND_STATUS_LABEL, RefundDto, SettlementDetail } from '../core/models';
import { ToastService } from '../core/toast.service';
import { Paged, Pager } from '../shared/pager';
import { MoneyPipe, Time12Pipe, UtcPipe } from '../shared/pipes';
import { StatusBadge } from '../shared/ui';

type Tab = 'collections' | 'payouts' | 'refunds';

/** Venue money: collections, payouts from X-Zone (the platform collects online payments) and refunds. */
@Component({
  selector: 'app-provider-payments',
  imports: [DatePipe, RouterLink, MoneyPipe, Time12Pipe, UtcPipe, StatusBadge, Pager],
  template: `
    <div class="page-head"><div><h1>Payments</h1><p class="muted">Collections, payouts from X-Zone and refunds.</p></div></div>

    <div class="tabs" role="tablist">
      @for (t of tabs; track t.key) {
        <button role="tab" [attr.aria-selected]="tab() === t.key" [class.active]="tab() === t.key" (click)="setTab(t.key)">{{ t.label }}</button>
      }
    </div>

    @switch (tab()) {
      @case ('collections') {
        @if (d(); as d) {
          <div class="grid g4">
            <div class="stat accent"><div class="label">Net earnings</div><div class="value">{{ d.netEarnings | money: d.currencyCode }}</div><div class="sub">after {{ d.commissionPercent }}% commission</div></div>
            <div class="stat"><div class="label">Gross collected</div><div class="value">{{ d.grossCollected | money: d.currencyCode }}</div></div>
            <div class="stat"><div class="label">Platform commission</div><div class="value">{{ d.platformCommission | money: d.currencyCode }}</div></div>
            <div class="stat orange"><div class="label">Balance to collect</div><div class="value">{{ d.pendingCash | money: d.currencyCode }}</div></div>
          </div>
          <div class="grid g3 mt">
            <div class="stat"><div class="label">💳 Online</div><div class="value">{{ d.onlineCollected | money: d.currencyCode }}</div></div>
            <div class="stat"><div class="label">💵 At the venue</div><div class="value">{{ d.cashCollected | money: d.currencyCode }}</div></div>
            <div class="stat"><div class="label">📲 UPI / bank (older bookings)</div><div class="value">{{ d.directCollected | money: d.currencyCode }}</div></div>
          </div>
          <div class="card flush mt">
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Date</th><th>Booking</th><th>Customer</th><th>Facility</th><th>Method</th><th>Reference</th><th class="right">Amount</th><th>Status</th></tr></thead>
                <tbody>
                  @for (p of d.payments; track p.id) {
                    <tr>
                      <td class="nowrap small">{{ p.createdAt | utc | date: 'd MMM y, h:mm a' }}</td>
                      <td class="small">#{{ p.bookingNumber }}</td>
                      <td>{{ p.userName }}</td>
                      <td>{{ p.facilityName }}</td>
                      <td>{{ p.method }}</td>
                      <td class="small muted">{{ p.transactionRef }}</td>
                      <td class="right strong">{{ p.amount | money: p.currencyCode }}</td>
                      <td><app-badge [value]="p.status" /></td>
                    </tr>
                  } @empty {
                    <tr><td colspan="8" class="muted center">No payments yet.</td></tr>
                  }
                </tbody>
              </table>
            </div>
          </div>
        } @else {
          <div class="loading">Loading…</div>
        }
      }

      @case ('payouts') {
        @if (s(); as s) {
          @let m = s.summary;
          <p class="small muted">Customers pay online to X-Zone. X-Zone keeps its commission and pays you your share.</p>
          <div class="grid g4">
            <div class="stat accent">
              <div class="label">Balance due to you</div>
              <div class="value">{{ m.balanceDue | money: m.currencyCode }}</div>
              @if (m.balanceDue < 0) { <div class="sub">You owe X-Zone this amount (e.g. commission above a small advance).</div> }
            </div>
            <div class="stat"><div class="label">Available</div><div class="value">{{ m.venueShareAvailable | money: m.currencyCode }}</div><div class="sub">your share of past bookings</div></div>
            <div class="stat orange"><div class="label">Held for upcoming</div><div class="value">{{ m.venueShareHeld | money: m.currencyCode }}</div><div class="sub">may still be refunded</div></div>
            <div class="stat"><div class="label">Paid out</div><div class="value">{{ m.settled | money: m.currencyCode }}</div></div>
          </div>
          <div class="grid g3 mt">
            <div class="stat"><div class="label">Collected online</div><div class="value">{{ m.collectedOnline | money: m.currencyCode }}</div></div>
            <div class="stat"><div class="label">Refunded</div><div class="value">{{ m.refunded | money: m.currencyCode }}</div></div>
            <div class="stat"><div class="label">Commission</div><div class="value">{{ m.commission | money: m.currencyCode }}</div></div>
          </div>

          <div class="card mt">
            <div class="card-head"><h3>Where you are paid</h3><a routerLink="/provider/payout" class="btn outline sm">Change</a></div>
            @if (s.payoutTo.upiId || s.payoutTo.accountNumber) {
              <dl class="kv small">
                @if (s.payoutTo.upiId) { <dt>UPI ID</dt><dd>{{ s.payoutTo.upiId }}</dd> }
                @if (s.payoutTo.accountHolderName) { <dt>Name</dt><dd>{{ s.payoutTo.accountHolderName }}</dd> }
                @if (s.payoutTo.bankName) { <dt>Bank</dt><dd>{{ s.payoutTo.bankName }}</dd> }
                @if (s.payoutTo.accountNumber) { <dt>Account</dt><dd>•••• {{ s.payoutTo.accountNumber.slice(-4) }}</dd> }
                @if (s.payoutTo.ifscCode) { <dt>IFSC / code</dt><dd>{{ s.payoutTo.ifscCode }}</dd> }
              </dl>
            } @else {
              <div class="alert warn">No UPI ID or bank account yet. <a routerLink="/provider/payout">Add one</a> so X-Zone can pay you.</div>
            }
          </div>

          <div class="card flush mt">
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Paid on</th><th>Reference</th><th>Note</th><th class="right">Amount</th></tr></thead>
                <tbody>
                  @for (p of s.payouts; track p.id) {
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
          </div>
        } @else if (sError()) {
          <div class="alert error">{{ sError() }}</div>
        } @else {
          <div class="loading">Loading…</div>
        }
      }

      @case ('refunds') {
        <p class="small muted">Online payments are refunded automatically via Razorpay. Older UPI / bank advances paid to you directly: refund the customer yourself, then tap “Mark refunded”.</p>
        <div class="card flush">
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Date</th><th>Booking</th><th>Customer</th><th class="right">Amount</th><th>Status</th><th>Razorpay refund ID</th><th></th></tr></thead>
              <tbody>
                @for (r of refunds(); track r.id) {
                  <tr>
                    <td class="small nowrap">{{ r.createdAt | utc | date: 'd MMM y, h:mm a' }}</td>
                    <td>
                      #{{ r.bookingNumber }} · {{ r.facilityName }}
                      <div class="small muted">{{ r.bookingDate | date: 'd MMM y' }} {{ r.startTime | time12 }} · by {{ r.initiatedBy }}</div>
                      @if (r.reason) { <div class="small muted">{{ r.reason }}</div> }
                    </td>
                    <td>{{ r.userName }}</td>
                    <td class="right nowrap">
                      <strong>{{ r.amount | money: r.currencyCode }}</strong>
                      <div class="small muted">{{ r.percent }}%</div>
                    </td>
                    <td>
                      <span class="badge" [class]="'badge ' + refundCls[r.status]">{{ refundLabel[r.status] }}</span>
                      @if (r.processedAt) { <div class="small muted">{{ r.processedAt | utc | date: 'd MMM y' }}</div> }
                    </td>
                    <td class="small muted">{{ r.gatewayRefundId || '—' }}</td>
                    <td class="right nowrap">
                      @if (r.status === 'Manual') {
                        <button class="btn xs primary" [disabled]="busy() === r.id" (click)="markDone(r)">Mark refunded</button>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="7" class="muted center">{{ rLoaded() ? 'No refunds.' : 'Loading…' }}</td></tr>
                }
              </tbody>
            </table>
          </div>
          <app-pager [page]="rPage()" [pageSize]="rPageSize()" [total]="rTotal()" (pageChange)="rGoPage($event)" (sizeChange)="rSetSize($event)" />
        </div>
      }
    }
  `,
})
export class ProviderPaymentsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  private route = inject(ActivatedRoute);

  tabs: { key: Tab; label: string }[] = [
    { key: 'collections', label: 'Collections' },
    { key: 'payouts', label: 'Payouts from X-Zone' },
    { key: 'refunds', label: 'Refunds' },
  ];
  tab = signal<Tab>('collections');
  refundLabel = REFUND_STATUS_LABEL;
  refundCls = REFUND_STATUS_CLS;

  d = signal<any>(null);
  s = signal<SettlementDetail | null>(null);
  sError = signal('');
  refunds = signal<RefundDto[]>([]);
  rLoaded = signal(false);
  rPage = signal(1);
  rPageSize = signal(20);
  rTotal = signal(0);
  busy = signal<number | null>(null);

  ngOnInit(): void {
    this.api.get('/provider/payments').subscribe({ next: (r) => this.d.set(r), error: (e) => this.toast.error(errMsg(e)) });
    const t = this.route.snapshot.queryParamMap.get('tab') as Tab | null;
    if (t && this.tabs.some((x) => x.key === t)) this.setTab(t);
  }

  setTab(t: Tab): void {
    this.tab.set(t);
    if (t === 'payouts' && !this.s()) this.loadSettlements();
    if (t === 'refunds') this.loadRefunds();
  }

  loadSettlements(): void {
    this.sError.set('');
    this.api.get<SettlementDetail>('/provider/settlements').subscribe({
      next: (r) => this.s.set(r),
      error: (e) => this.sError.set(errMsg(e)),
    });
  }

  loadRefunds(): void {
    this.api.get<Paged<RefundDto>>('/provider/refunds', { page: this.rPage(), pageSize: this.rPageSize() }).subscribe({
      next: (r) => {
        this.refunds.set(r.items);
        this.rTotal.set(r.total);
        this.rPage.set(r.page);
        this.rLoaded.set(true);
      },
      error: (e) => {
        this.rLoaded.set(true);
        this.toast.error(errMsg(e));
      },
    });
  }

  rGoPage(p: number): void {
    this.rPage.set(p);
    this.loadRefunds();
  }

  rSetSize(size: number): void {
    this.rPageSize.set(size);
    this.rPage.set(1);
    this.loadRefunds();
  }

  /** Older direct UPI / bank advance: the venue paid the customer back itself. */
  markDone(r: RefundDto): void {
    if (!confirm(`Have you refunded ${r.currencyCode} ${r.amount} to ${r.userName} for booking #${r.bookingNumber}?`)) return;
    this.busy.set(r.id);
    this.api.post<RefundDto>(`/provider/refunds/${r.id}/mark-done`).subscribe({
      next: (u) => {
        this.busy.set(null);
        this.refunds.update((list) => list.map((x) => (x.id === u.id ? u : x)));
        this.toast.success('Marked as refunded. The customer has been told.');
      },
      error: (e) => {
        this.busy.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }
}

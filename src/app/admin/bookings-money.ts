import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { ApiService } from '../core/api.service';
import { AdminBookingsPage } from './bookings';
import { AdminPaymentsPage } from './payments';
import { AdminRefundsPage } from './refunds';
import { AdminSettlementsPage } from './settlements';

type Tab = 'bookings' | 'payments' | 'refunds' | 'payouts';

interface RefundTotals { totals: { status: string; count: number; amount: number }[] }
interface SettlementRow { balanceDue: number }

/**
 * Super Admin: bookings and all the money around them on one screen.
 * Each tab is the existing page (its own title is hidden here); ?tab= keeps the choice in the link.
 */
@Component({
  selector: 'app-admin-bookings-money',
  imports: [AdminBookingsPage, AdminPaymentsPage, AdminRefundsPage, AdminSettlementsPage],
  template: `
    <div class="page-head">
      <div>
        <h1>Bookings &amp; Payments</h1>
        <p class="muted">Every booking, the money paid online with Razorpay, refunds for cancellations, and what X-Zone owes each venue.</p>
      </div>
    </div>

    <div class="money-tiles">
      @for (t of tabs; track t.id) {
        <button type="button" class="money-tile" [class.active]="tab() === t.id" (click)="open(t.id)"
          [attr.aria-pressed]="tab() === t.id" [title]="hint(t.id)">
          <span class="money-tile-icon" aria-hidden="true">{{ t.icon }}</span>
          <span class="money-tile-text">
            <span class="money-tile-label">{{ t.label }}</span>
            <span class="money-tile-hint">{{ hint(t.id) }}</span>
          </span>
          @if (badge(t.id); as b) { <span class="badge amber money-tile-badge">{{ b }}</span> }
        </button>
      }
    </div>

    <div class="embedded">
      @switch (tab()) {
        @case ('bookings') { <app-admin-bookings /> }
        @case ('payments') { <app-admin-payments /> }
        @case ('refunds') { <app-admin-refunds /> }
        @case ('payouts') { <app-admin-settlements /> }
      }
    </div>
  `,
})
export class AdminBookingsMoneyPage implements OnInit {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);

  readonly tabs: { id: Tab; icon: string; label: string }[] = [
    { id: 'bookings', icon: '🧾', label: 'Bookings' },
    { id: 'payments', icon: '💳', label: 'Payments' },
    { id: 'refunds', icon: '↩️', label: 'Refunds' },
    { id: 'payouts', icon: '💸', label: 'Venue payouts' },
  ];

  tab = signal<Tab>('bookings');
  private pendingRefunds = signal(0);
  private failedRefunds = signal(0);
  private venuesOwed = signal(0);

  private counts = computed(() => ({
    refunds: this.failedRefunds() + this.pendingRefunds(),
    payouts: this.venuesOwed(),
  }));

  ngOnInit(): void {
    this.route.queryParamMap.subscribe((q) => {
      const t = q.get('tab') as Tab | null;
      this.tab.set(t && this.tabs.some((x) => x.id === t) ? t : 'bookings');
    });
    // small numbers on the tiles, so waiting work is visible from any tab
    this.api.get<RefundTotals>('/admin/refunds', { page: 1, pageSize: 1 }).subscribe({
      next: (r) => {
        this.pendingRefunds.set(r.totals.find((x) => x.status === 'Pending')?.count ?? 0);
        this.failedRefunds.set(r.totals.find((x) => x.status === 'Failed')?.count ?? 0);
      },
      error: () => {},
    });
    this.api.get<SettlementRow[]>('/admin/settlements').subscribe({
      next: (r) => this.venuesOwed.set(r.filter((s) => s.balanceDue > 0).length),
      error: () => {},
    });
  }

  open(t: Tab): void {
    this.router.navigate([], { relativeTo: this.route, queryParams: { tab: t === 'bookings' ? null : t }, queryParamsHandling: 'merge' });
  }

  hint(t: Tab): string {
    switch (t) {
      case 'bookings': return 'All bookings, newest first';
      case 'payments': return 'Razorpay, cash and refund entries';
      case 'refunds':
        return this.failedRefunds() > 0 ? `${this.failedRefunds()} failed – needs a retry`
          : this.pendingRefunds() > 0 ? `${this.pendingRefunds()} on the way to customers` : 'Money given back for cancellations';
      case 'payouts': return this.venuesOwed() > 0 ? `${this.venuesOwed()} venue(s) to pay` : 'What X-Zone owes each venue';
    }
  }

  badge(t: Tab): number | null {
    const n = t === 'refunds' ? this.counts().refunds : t === 'payouts' ? this.counts().payouts : 0;
    return n > 0 ? n : null;
  }
}

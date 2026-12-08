import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { ApiService } from '../core/api.service';
import { AdminComplaintsPage } from './complaints';
import { AdminCouponsPage } from './coupons';
import { AdminReviewsPage } from './reviews';

type Tab = 'reviews' | 'complaints' | 'coupons';

/**
 * Super Admin: what customers and venues say (reviews, complaints) and the discount coupons, on one screen.
 * Each tab is the existing page (its own title is hidden here); ?tab= keeps the choice in the link.
 */
@Component({
  selector: 'app-admin-feedback',
  imports: [AdminReviewsPage, AdminComplaintsPage, AdminCouponsPage],
  template: `
    <div class="page-head">
      <div>
        <h1>Feedback &amp; Coupons</h1>
        <p class="muted">Ratings and reviews, complaints from customers and venues, and the discount coupons customers can use.</p>
      </div>
    </div>

    <div class="money-tiles three">
      @for (t of tabs; track t.id) {
        <button type="button" class="money-tile" [class.active]="tab() === t.id" (click)="open(t.id)"
          [attr.aria-pressed]="tab() === t.id" [title]="hint(t.id)">
          <span class="money-tile-icon" aria-hidden="true">{{ t.icon }}</span>
          <span class="money-tile-text">
            <span class="money-tile-label">{{ t.label }}</span>
            <span class="money-tile-hint">{{ hint(t.id) }}</span>
          </span>
          @if (t.id === 'complaints' && openComplaints() > 0) {
            <span class="badge amber money-tile-badge" [attr.aria-label]="openComplaints() + ' open complaints'">{{ openComplaints() }}</span>
          }
        </button>
      }
    </div>

    <div class="embedded">
      @switch (tab()) {
        @case ('reviews') { <app-admin-reviews /> }
        @case ('complaints') { <app-admin-complaints /> }
        @case ('coupons') { <app-admin-coupons /> }
      }
    </div>
  `,
})
export class AdminFeedbackPage implements OnInit {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);

  readonly tabs: { id: Tab; icon: string; label: string }[] = [
    { id: 'reviews', icon: '⭐', label: 'Reviews' },
    { id: 'complaints', icon: '⚑', label: 'Complaints' },
    { id: 'coupons', icon: '🎟️', label: 'Coupons' },
  ];

  tab = signal<Tab>('reviews');
  openComplaints = signal(0);
  private reviewCount = signal<number | null>(null);
  private activeCoupons = signal<number | null>(null);

  ngOnInit(): void {
    this.route.queryParamMap.subscribe((q) => {
      const t = q.get('tab') as Tab | null;
      this.tab.set(t && this.tabs.some((x) => x.id === t) ? t : 'reviews');
    });
    // small numbers on the tiles, so open complaints are visible from any tab
    this.api.get<{ openComplaints?: number }>('/admin/dashboard').subscribe({
      next: (d) => this.openComplaints.set(d.openComplaints ?? 0),
      error: () => {},
    });
    this.api.get<{ total: number }>('/admin/reviews', { page: 1, pageSize: 1 }).subscribe({
      next: (r) => this.reviewCount.set(r.total),
      error: () => {},
    });
    this.api.get<{ isActive?: boolean; validTo?: string }[]>('/admin/coupons').subscribe({
      // switched on and not past its end date
      next: (r) => {
        const today = new Date().toISOString().slice(0, 10);
        this.activeCoupons.set(r.filter((c) => c.isActive !== false && (!c.validTo || c.validTo.slice(0, 10) >= today)).length);
      },
      error: () => {},
    });
  }

  open(t: Tab): void {
    this.router.navigate([], { relativeTo: this.route, queryParams: { tab: t === 'reviews' ? null : t }, queryParamsHandling: 'merge' });
  }

  hint(t: Tab): string {
    switch (t) {
      case 'reviews': return this.reviewCount() != null ? `${this.reviewCount()} review(s) to moderate` : 'Moderate ratings and reviews';
      case 'complaints': return this.openComplaints() > 0 ? `${this.openComplaints()} open – needs a reply` : 'Issues from users and venues';
      case 'coupons': return this.activeCoupons() != null ? `${this.activeCoupons()} active coupon(s)` : 'Discount codes for bookings';
    }
  }
}

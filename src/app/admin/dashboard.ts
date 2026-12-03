import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, Time12Pipe, UtcPipe } from '../shared/pipes';
import { BarChart, BarDatum, StatusBadge, BookingStatusBadge } from '../shared/ui';

@Component({
  selector: 'app-admin-dashboard',
  imports: [RouterLink, DatePipe, MoneyPipe, Time12Pipe, UtcPipe, BarChart, StatusBadge, BookingStatusBadge],
  template: `
    @if (d(); as d) {
      <div class="page-head"><div><h1>Platform dashboard</h1><p class="muted">X-Zone at a glance.</p></div></div>
      <div class="grid g4">
        <div class="stat accent"><div class="label">Total bookings</div><div class="value">{{ d.totalBookings }}</div><div class="sub">{{ d.todayBookings }} today</div></div>
        <div class="stat"><div class="label">Users</div><div class="value">{{ d.users }}</div></div>
        <div class="stat"><div class="label">Providers</div><div class="value">{{ d.approvedProviders }}<span class="small muted"> / {{ d.providers }}</span></div><div class="sub">{{ d.pendingProviders }} awaiting approval</div></div>
        <div class="stat"><div class="label">Facilities</div><div class="value">{{ d.facilities }}</div><div class="sub">{{ d.openComplaints }} open complaints</div></div>
      </div>

      <div class="grid g2 mt">
        <div class="card">
          <h3>Revenue &amp; commission (paid bookings)</h3>
          <table class="table">
            <thead><tr><th>Currency</th><th>Bookings</th><th class="right">Gross</th><th class="right">Commission</th></tr></thead>
            <tbody>
              @for (r of d.revenueByCurrency; track r.currency) {
                <tr><td class="strong">{{ r.currency }}</td><td>{{ r.bookings }}</td><td class="right">{{ r.gross | money: r.currency }}</td><td class="right strong">{{ r.commission | money: r.currency }}</td></tr>
              } @empty {
                <tr><td colspan="4" class="muted">No paid bookings yet.</td></tr>
              }
            </tbody>
          </table>
          <p class="small muted mt-sm">Amounts are kept per currency — never mixed.</p>
        </div>
        <div class="card"><h3>Bookings · last 7 days</h3><app-bars [data]="chart()" /></div>
      </div>

      <div class="grid g2 mt">
        <div class="card">
          <div class="card-head"><h3>Pending provider approvals</h3><a routerLink="/admin/providers" class="small">All providers →</a></div>
          <ul class="list-plain">
            @for (p of d.pendingApprovals; track p.id) {
              <li class="btn-row" style="justify-content:space-between">
                <span><strong>{{ p.businessName }}</strong><br /><span class="small muted">{{ p.category }} · {{ p.city }}, {{ p.country }} · {{ p.ownerName }}</span></span>
                <span class="btn-row">
                  <button class="btn xs primary" (click)="approve(p.id)">Approve</button>
                  <a class="btn xs outline" routerLink="/admin/providers">Review</a>
                </span>
              </li>
            } @empty {
              <li class="muted small">Nothing to approve 🎉</li>
            }
          </ul>
        </div>
        <div class="card">
          <h3>Bookings by status</h3>
          @for (s of d.bookingsByStatus; track s.status) { <span class="chip"><app-badge [value]="s.status" /> {{ s.count }}</span> }
        </div>
      </div>

      <div class="card flush mt">
        <div class="card-head" style="padding:16px 20px 0"><h3>Latest bookings</h3><a routerLink="/admin/bookings" class="small">All →</a></div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>#</th><th>Customer</th><th>Venue</th><th>When</th><th>Amount</th><th>Status</th><th>Created</th></tr></thead>
            <tbody>
              @for (b of d.recent; track b.id) {
                <tr>
                  <td class="small">{{ b.bookingNumber }}</td><td>{{ b.userName }}</td>
                  <td>{{ b.providerName }}<div class="small muted">{{ b.facilityName }}</div></td>
                  <td class="nowrap">{{ b.bookingDate | date: 'd MMM' }} {{ b.startTime | time12 }}</td>
                  <td>{{ b.finalAmount | money: b.currencyCode }}</td>
                  <td><app-booking-status [booking]="b" /></td>
                  <td class="small muted nowrap">{{ b.createdAt | utc | date: 'd MMM, h:mm a' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else {
      <div class="loading">Loading…</div>
    }
  `,
})
export class AdminDashboardPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  d = signal<any>(null);
  chart = computed<BarDatum[]>(() =>
    (this.d()?.last7Days ?? []).map((x: any) => ({
      label: new Date(x.date + 'T00:00:00').toLocaleDateString(undefined, { weekday: 'short' }),
      value: x.bookings,
    })),
  );

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get('/admin/dashboard').subscribe((r) => this.d.set(r));
  }

  approve(id: number): void {
    this.api.post(`/admin/providers/${id}/approve`).subscribe({
      next: () => {
        this.toast.success('Provider approved and notified.');
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

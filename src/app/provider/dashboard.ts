import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { Booking } from '../core/models';
import { MoneyPipe, Time12Pipe } from '../shared/pipes';
import { BarChart, BarDatum, BookingStatusBadge } from '../shared/ui';

@Component({
  selector: 'app-provider-dashboard',
  imports: [RouterLink, DatePipe, MoneyPipe, Time12Pipe, BarChart, BookingStatusBadge],
  template: `
    @if (d(); as d) {
      <div class="page-head">
        <div><h1>Dashboard</h1><p class="muted">{{ d.businessName }} · overview</p></div>
        <a routerLink="/provider/bookings" class="btn primary sm">View bookings</a>
      </div>
      <div class="grid g4">
        <div class="stat accent"><div class="label">Today's bookings</div><div class="value">{{ d.todayBookings }}</div><div class="sub">{{ d.upcomingBookings }} upcoming confirmed</div></div>
        <div class="stat"><div class="label">This month earnings</div><div class="value">{{ d.monthEarnings | money: d.currencyCode }}</div><div class="sub">{{ d.monthBookings }} bookings this month</div></div>
        <div class="stat orange"><div class="label">To collect at venue</div><div class="value">{{ d.pendingCash | money: d.currencyCode }}</div><div class="sub">{{ d.awaitingVerification }} UPI payment(s) to verify</div></div>
        <div class="stat"><div class="label">Rating</div><div class="value">{{ d.rating || '—' }} ★</div><div class="sub">{{ d.reviewCount }} reviews · {{ d.customerCount }} customers</div></div>
      </div>
      <div class="grid g2 mt">
        <div class="card">
          <div class="card-head"><h3>Bookings · last 7 days</h3></div>
          <app-bars [data]="chart()" />
        </div>
        <div class="card">
          <div class="card-head"><h3>Facilities</h3><a routerLink="/provider/facilities" class="small">Manage →</a></div>
          <p class="plan-price">{{ d.activeFacilities }} <span class="muted small">active of {{ d.facilityCount }}</span></p>
          <p class="muted small">Total earnings to date: <strong>{{ d.totalEarnings | money: d.currencyCode }}</strong> (after platform commission)</p>
          <div class="btn-row mt">
            <a routerLink="/provider/facilities" class="btn outline sm">+ Add facility</a>
            <a routerLink="/provider/availability" class="btn outline sm">Set hours</a>
            <a routerLink="/provider/photos" class="btn outline sm">Upload photos</a>
          </div>
        </div>
      </div>
      <div class="card mt flush">
        <div class="card-head" style="padding:16px 20px 0"><h3>Latest bookings</h3></div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>#</th><th>Customer</th><th>Facility</th><th>When</th><th>Amount</th><th>Status</th></tr></thead>
            <tbody>
              @for (b of d.recent; track b.id) {
                <tr>
                  <td class="small">{{ b.bookingNumber }}</td>
                  <td>{{ b.userName }}</td>
                  <td>{{ b.facilityName }}</td>
                  <td class="nowrap">{{ b.bookingDate | date: 'd MMM' }} · {{ b.startTime | time12 }}</td>
                  <td>{{ b.finalAmount | money: b.currencyCode }}</td>
                  <td><app-booking-status [booking]="b" /></td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="muted">No bookings yet.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else {
      <div class="loading">Loading dashboard…</div>
    }
  `,
})
export class ProviderDashboardPage implements OnInit {
  private api = inject(ApiService);
  d = signal<any>(null);
  chart = computed<BarDatum[]>(() =>
    (this.d()?.last7Days ?? []).map((x: any) => ({
      label: new Date(x.date + 'T00:00:00').toLocaleDateString(undefined, { weekday: 'short' }),
      value: x.bookings,
    })),
  );

  ngOnInit(): void {
    this.api.get('/provider/dashboard').subscribe((r) => this.d.set(r));
  }
}

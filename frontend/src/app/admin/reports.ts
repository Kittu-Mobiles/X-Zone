import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, isoDate } from '../core/api.service';
import { MoneyPipe } from '../shared/pipes';
import { BarChart, BarDatum } from '../shared/ui';

@Component({
  selector: 'app-admin-reports',
  imports: [FormsModule, MoneyPipe, BarChart],
  template: `
    <div class="page-head">
      <div><h1>Reports</h1><p class="muted">Platform performance for a date range (by booking date).</p></div>
      <div class="inline-form">
        <div class="field"><label>From</label><input type="date" [(ngModel)]="from" /></div>
        <div class="field"><label>To</label><input type="date" [(ngModel)]="to" /></div>
        <button class="btn primary" (click)="load()">Run</button>
      </div>
    </div>
    @if (d(); as d) {
      <div class="grid g4">
        <div class="stat accent"><div class="label">Bookings</div><div class="value">{{ d.totalBookings }}</div></div>
        <div class="stat"><div class="label">Cancelled</div><div class="value">{{ d.cancelled }}</div></div>
        <div class="stat"><div class="label">New users</div><div class="value">{{ d.newUsers }}</div></div>
        <div class="stat"><div class="label">New providers</div><div class="value">{{ d.newProviders }}</div></div>
      </div>

      <div class="card mt">
        <h3>Revenue by currency</h3>
        <table class="table">
          <thead><tr><th>Currency</th><th>Paid bookings</th><th class="right">Gross</th><th class="right">Platform commission</th><th class="right">Provider payout</th></tr></thead>
          <tbody>
            @for (r of d.revenueByCurrency; track r.currency) {
              <tr><td class="strong">{{ r.currency }}</td><td>{{ r.bookings }}</td><td class="right">{{ r.gross | money: r.currency }}</td><td class="right strong">{{ r.commission | money: r.currency }}</td><td class="right">{{ r.providerPayout | money: r.currency }}</td></tr>
            } @empty {
              <tr><td colspan="5" class="muted">No paid bookings in range.</td></tr>
            }
          </tbody>
        </table>
      </div>

      <div class="grid g2 mt">
        <div class="card"><h3>Bookings by category</h3><app-bars [data]="byCategory()" /></div>
        <div class="card">
          <h3>Bookings by country</h3>
          @for (c of d.byCountry; track c.country) { <div class="summary-row"><span>{{ c.country }}</span><strong>{{ c.bookings }}</strong></div> }
        </div>
      </div>

      <div class="card mt">
        <h3>Top providers</h3>
        <table class="table">
          <thead><tr><th>Provider</th><th>Bookings</th><th class="right">Revenue</th><th class="right">Commission</th></tr></thead>
          <tbody>
            @for (p of d.topProviders; track p.providerId) {
              <tr><td>{{ p.providerName }}</td><td>{{ p.bookings }}</td><td class="right">{{ p.revenue | money: p.currency }}</td><td class="right">{{ p.commission | money: p.currency }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class AdminReportsPage implements OnInit {
  private api = inject(ApiService);
  d = signal<any>(null);
  from = isoDate(new Date(Date.now() - 29 * 86400000));
  to = isoDate(new Date(Date.now() + 30 * 86400000));
  byCategory = computed<BarDatum[]>(() => (this.d()?.byCategory ?? []).map((x: any) => ({ label: x.icon, value: x.bookings, hint: `${x.category}: ${x.bookings}` })));

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get('/admin/reports', { from: this.from, to: this.to }).subscribe((r) => this.d.set(r));
  }
}

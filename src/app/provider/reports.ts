import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, isoDate } from '../core/api.service';
import { MoneyPipe, formatTime } from '../shared/pipes';
import { BarChart, BarDatum } from '../shared/ui';

@Component({
  selector: 'app-provider-reports',
  imports: [FormsModule, MoneyPipe, BarChart],
  template: `
    <div class="page-head">
      <div><h1>Reports</h1><p class="muted">Bookings and revenue for a date range.</p></div>
      <div class="inline-form">
        <div class="field"><label>From</label><input type="date" [(ngModel)]="from" /></div>
        <div class="field"><label>To</label><input type="date" [(ngModel)]="to" /></div>
        <button class="btn primary" (click)="load()">Run</button>
      </div>
    </div>
    @if (d(); as d) {
      <div class="grid g4">
        <div class="stat"><div class="label">Bookings</div><div class="value">{{ d.totalBookings }}</div></div>
        <div class="stat"><div class="label">Cancelled</div><div class="value">{{ d.cancelled }}</div></div>
        <div class="stat"><div class="label">Revenue collected</div><div class="value">{{ d.revenue | money: d.currencyCode }}</div></div>
        <div class="stat accent"><div class="label">Your earnings</div><div class="value">{{ d.earnings | money: d.currencyCode }}</div></div>
      </div>
      <div class="card mt"><h3>Bookings per day</h3><app-bars [data]="byDay()" /></div>
      <div class="grid g2 mt">
        <div class="card"><h3>Peak hours</h3><app-bars [data]="byHour()" /></div>
        <div class="card">
          <h3>By facility</h3>
          <table class="table">
            <thead><tr><th>Facility</th><th>Bookings</th><th class="right">Revenue</th></tr></thead>
            <tbody>
              @for (f of d.byFacility; track f.facility) {
                <tr><td>{{ f.facility }}</td><td>{{ f.bookings }}</td><td class="right">{{ f.revenue | money: d.currencyCode }}</td></tr>
              } @empty {
                <tr><td colspan="3" class="muted">No data.</td></tr>
              }
            </tbody>
          </table>
          <h3 class="mt">Payment method</h3>
          @for (m of d.byPaymentMethod; track m.method) { <span class="chip">{{ m.method }}: {{ m.bookings }}</span> }
        </div>
      </div>
    }
  `,
})
export class ProviderReportsPage implements OnInit {
  private api = inject(ApiService);
  d = signal<any>(null);
  from = isoDate(new Date(Date.now() - 29 * 86400000));
  to = isoDate(new Date(Date.now() + 14 * 86400000));

  byDay = computed<BarDatum[]>(() =>
    (this.d()?.byDay ?? []).map((x: any) => ({ label: x.date.substring(8, 10), value: x.bookings, hint: `${x.date}: ${x.bookings} bookings` })),
  );
  byHour = computed<BarDatum[]>(() => (this.d()?.byHour ?? []).map((x: any) => ({ label: formatTime(`${x.hour}:00`), value: x.bookings })));

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get('/provider/reports', { from: this.from, to: this.to }).subscribe((r) => this.d.set(r));
  }
}

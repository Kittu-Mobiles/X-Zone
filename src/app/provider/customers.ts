import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../core/api.service';
import { MoneyPipe } from '../shared/pipes';

@Component({
  selector: 'app-customers',
  imports: [FormsModule, DatePipe, MoneyPipe],
  template: `
    <div class="page-head">
      <div><h1>Customers</h1><p class="muted">Everyone who has booked your facilities.</p></div>
      <input [(ngModel)]="q" placeholder="Search name, email, mobile" style="max-width:280px" />
    </div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Customer</th><th>Contact</th><th>Bookings</th><th>Cancelled</th><th>Total spent</th><th>Last booking</th></tr></thead>
          <tbody>
            @for (c of filtered(); track c.userId) {
              <tr>
                <td class="strong">{{ c.fullName }}</td>
                <td class="small">{{ c.email }}<br />{{ c.mobile }}</td>
                <td>{{ c.totalBookings }}</td>
                <td>{{ c.cancelled }}</td>
                <td class="strong">{{ c.totalSpent | money: currency() }}</td>
                <td>{{ c.lastBooking | date: 'mediumDate' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted center">No customers yet.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>
  `,
})
export class CustomersPage implements OnInit {
  private api = inject(ApiService);
  rows = signal<any[]>([]);
  currency = signal('USD');
  q = '';

  filtered(): any[] {
    const t = this.q.trim().toLowerCase();
    if (!t) return this.rows();
    return this.rows().filter((c) => `${c.fullName} ${c.email} ${c.mobile}`.toLowerCase().includes(t));
  }

  ngOnInit(): void {
    this.api.get('/provider/customers').subscribe((r) => {
      this.currency.set(r.currencyCode);
      this.rows.set(r.customers);
    });
  }
}

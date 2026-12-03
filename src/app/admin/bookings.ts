import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg, saveBlob } from '../core/api.service';
import { Booking } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, Time12Pipe } from '../shared/pipes';
import { BookingStatusBadge } from '../shared/ui';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-bookings',
  imports: [FormsModule, DatePipe, MoneyPipe, Time12Pipe, BookingStatusBadge, Pager],
  template: `
    <div class="page-head"><div><h1>Bookings</h1><p class="muted">All bookings across the platform, newest first.</p></div></div>
    <div class="card mb">
      <div class="inline-form">
        <div class="field"><label for="bk-q">Search</label><input id="bk-q" [(ngModel)]="q" (keyup.enter)="search()" placeholder="Booking #, customer, venue" /></div>
        <div class="field">
          <label for="bk-status">Status</label>
          <select id="bk-status" [(ngModel)]="status" (ngModelChange)="search()">
            <option value="">All</option><option>Pending</option><option>Confirmed</option><option>Completed</option><option>Cancelled</option>
          </select>
        </div>
        <div class="field"><label for="bk-from">From</label><input id="bk-from" type="date" [(ngModel)]="from" /></div>
        <div class="field"><label for="bk-to">To</label><input id="bk-to" type="date" [(ngModel)]="to" /></div>
        <button class="btn primary" (click)="search()">Filter</button>
      </div>
    </div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>#</th><th>Customer</th><th>Venue / facility</th><th>When</th><th class="right">Amount</th><th class="right">Commission</th><th>Payment</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (b of list(); track b.id) {
              <tr>
                <td class="small">{{ b.bookingNumber }}</td>
                <td>{{ b.userName }}<div class="small muted">{{ b.userEmail }}</div></td>
                <td>{{ b.providerName }}<div class="small muted">{{ b.facilityName }}@if (b.guests) { · {{ b.guests }} guest{{ b.guests === 1 ? '' : 's' }} } · {{ b.city }}</div></td>
                <td class="nowrap">{{ b.bookingDate | date: 'd MMM y' }}<div class="small muted">{{ b.startTime | time12 }} – {{ b.endTime | time12 }}</div></td>
                <td class="right nowrap">{{ b.finalAmount | money: b.currencyCode }}</td>
                <td class="right nowrap">{{ b.commissionAmount | money: b.currencyCode }}<div class="small muted">{{ b.commissionPercent }}%</div></td>
                <td>{{ b.paymentMethod }}</td>
                <td><app-booking-status [booking]="b" /></td>
                <td><button class="btn xs outline" [attr.aria-label]="'Download receipt ' + b.bookingNumber" (click)="receipt(b)">⬇</button></td>
              </tr>
            } @empty {
              <tr><td colspan="9" class="muted center">{{ loaded() ? 'No bookings.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminBookingsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<Booking[]>([]);
  loaded = signal(false);
  q = '';
  status = '';
  from = '';
  to = '';

  // pagination (the server sends one page; filters apply across all pages)
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  ngOnInit(): void {
    this.load();
  }

  search(): void {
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
    const filters = { q: this.q, status: this.status, from: this.from, to: this.to, page: this.page(), pageSize: this.pageSize() };
    this.api.get<Paged<Booking>>('/admin/bookings', filters).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  receipt(b: Booking): void {
    this.api.download(`/bookings/${b.id}/receipt`).subscribe({
      next: (blob) => saveBlob(blob, `receipt-${b.bookingNumber}.html`),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, UtcPipe } from '../shared/pipes';
import { StatusBadge } from '../shared/ui';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-payments',
  imports: [DatePipe, MoneyPipe, UtcPipe, StatusBadge, Pager],
  template: `
    <div class="page-head"><div><h1>Payments</h1><p class="muted">Online, cash and refund transactions, newest first.</p></div></div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Date</th><th>Reference</th><th>Booking</th><th>Customer</th><th>Provider</th><th>Method</th><th class="right">Amount</th><th class="right">Commission</th><th>Status</th></tr></thead>
          <tbody>
            @for (p of list(); track p.id) {
              <tr>
                <td class="small nowrap">{{ p.createdAt | utc | date: 'd MMM y, h:mm a' }}</td>
                <td class="small muted">{{ p.transactionRef }}</td>
                <td class="small">#{{ p.bookingNumber }}</td>
                <td>{{ p.userName }}</td>
                <td>{{ p.providerName }}</td>
                <td>{{ p.method }}</td>
                <td class="right strong nowrap">{{ p.amount | money: p.currencyCode }}</td>
                <td class="right nowrap">{{ p.commissionAmount | money: p.currencyCode }}</td>
                <td><app-badge [value]="p.status" /></td>
              </tr>
            } @empty {
              <tr><td colspan="9" class="muted center">{{ loaded() ? 'No payments.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminPaymentsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  loaded = signal(false);
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  ngOnInit(): void {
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
    this.api.get<Paged<any>>('/admin/payments', { page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

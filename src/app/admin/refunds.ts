import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { ApiService, errMsg } from '../core/api.service';
import { REFUND_STATUS_CLS, REFUND_STATUS_LABEL, RefundDto, RefundStatus } from '../core/models';
import { ToastService } from '../core/toast.service';
import { Paged, Pager } from '../shared/pager';
import { MoneyPipe, Time12Pipe, UtcPipe } from '../shared/pipes';

interface RefundTotal {
  status: RefundStatus;
  count: number;
  amount: number;
}

/** Super Admin: every refund on the platform (Razorpay and older venue-paid ones), with retry for failed Razorpay refunds. */
@Component({
  selector: 'app-admin-refunds',
  imports: [DatePipe, DecimalPipe, MoneyPipe, Time12Pipe, UtcPipe, Pager],
  template: `
    <div class="page-head">
      <div>
        <h1>Refunds</h1>
        <p class="muted">Refunds for cancelled bookings, newest first. Razorpay refunds take 5–7 working days to reach the customer.</p>
      </div>
    </div>

    @if (totals().length) {
      <div class="grid g4 mb">
        @for (t of totals(); track t.status) {
          <div class="stat" [class.orange]="t.status === 'Failed' && t.count > 0">
            <div class="label">{{ t.status }}</div>
            <div class="value">{{ t.count }}</div>
            <div class="sub">{{ t.amount | number: '1.2-2' }} total</div>
          </div>
        }
      </div>
    }

    <div class="tabs" role="tablist">
      @for (s of statuses; track s.value) {
        <button role="tab" [attr.aria-selected]="status() === s.value" [class.active]="status() === s.value" (click)="setStatus(s.value)">{{ s.label }}</button>
      }
    </div>

    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Date</th><th>Booking</th><th>Customer</th><th>Venue</th><th class="right">Amount</th><th>Status</th><th>Razorpay</th><th></th></tr></thead>
          <tbody>
            @for (r of list(); track r.id) {
              <tr>
                <td class="small nowrap">{{ r.createdAt | utc | date: 'd MMM y, h:mm a' }}</td>
                <td>
                  #{{ r.bookingNumber }} · {{ r.facilityName }}
                  <div class="small muted">{{ r.bookingDate | date: 'd MMM y' }} {{ r.startTime | time12 }} · by {{ r.initiatedBy }}</div>
                  @if (r.reason) { <div class="small muted">{{ r.reason }}</div> }
                </td>
                <td>{{ r.userName }}</td>
                <td>{{ r.providerName }}</td>
                <td class="right nowrap">
                  <strong>{{ r.amount | money: r.currencyCode }}</strong>
                  <div class="small muted">{{ r.percent }}% of the online payment · booking {{ r.bookingAmount | money: r.currencyCode }}</div>
                </td>
                <td>
                  <span class="badge" [class]="'badge ' + refundCls[r.status]">{{ refundLabel[r.status] }}</span>
                  @if (r.failureReason) { <div class="small" style="color:var(--red-text)">{{ r.failureReason }}</div> }
                  @if (r.processedAt) { <div class="small muted">{{ r.processedAt | utc | date: 'd MMM y, h:mm a' }}</div> }
                </td>
                <td class="small muted">
                  @if (r.gatewayRefundId) { <div>{{ r.gatewayRefundId }}</div> }
                  @if (r.paymentRef) { <div>{{ r.paymentRef }}</div> }
                  @if (!r.gatewayRefundId && !r.paymentRef) { — }
                </td>
                <td class="right nowrap">
                  @if (r.status === 'Failed') {
                    <button class="btn xs primary" [disabled]="busy() === r.id" (click)="retry(r)">{{ busy() === r.id ? 'Retrying…' : 'Retry' }}</button>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="muted center">{{ loaded() ? 'No refunds.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminRefundsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  statuses: { value: RefundStatus | ''; label: string }[] = [
    { value: '', label: 'All' },
    { value: 'Failed', label: 'Failed' },
    { value: 'Pending', label: 'Pending' },
    { value: 'Processed', label: 'Refunded' },
    { value: 'Manual', label: 'Venue to refund' },
    { value: 'Completed', label: 'Refunded by venue' },
  ];
  refundLabel = REFUND_STATUS_LABEL;
  refundCls = REFUND_STATUS_CLS;

  status = signal<RefundStatus | ''>('');
  list = signal<RefundDto[]>([]);
  totals = signal<RefundTotal[]>([]);
  loaded = signal(false);
  busy = signal<number | null>(null);
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  ngOnInit(): void {
    this.load();
  }

  setStatus(s: RefundStatus | ''): void {
    this.status.set(s);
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
    this.api
      .get<{ totals: RefundTotal[]; page: Paged<RefundDto> }>('/admin/refunds', { status: this.status(), page: this.page(), pageSize: this.pageSize() })
      .subscribe({
        next: (r) => {
          this.totals.set(r.totals ?? []);
          this.list.set(r.page.items);
          this.total.set(r.page.total);
          this.page.set(r.page.page);
          this.loaded.set(true);
        },
        error: (e) => {
          this.loaded.set(true);
          this.toast.error(errMsg(e));
        },
      });
  }

  retry(r: RefundDto): void {
    if (!confirm(`Try the Razorpay refund of ${r.currencyCode} ${r.amount} for booking #${r.bookingNumber} again?`)) return;
    this.busy.set(r.id);
    this.api.post<RefundDto>(`/admin/refunds/${r.id}/retry`).subscribe({
      next: () => {
        this.busy.set(null);
        this.toast.success('Refund started again.');
        this.load();
      },
      error: (e) => {
        this.busy.set(null);
        this.toast.error(errMsg(e));
        this.load();
      },
    });
  }
}

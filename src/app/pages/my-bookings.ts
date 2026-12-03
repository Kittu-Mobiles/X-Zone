import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService, errMsg, isoDate, saveBlob, EXPIRED_REASON } from '../core/api.service';
import { Booking, CancelPreview, PAYMENT_METHOD_LABEL, REFUND_STATUS_CLS, REFUND_STATUS_LABEL, RefundDto } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, Time12Pipe, UtcPipe, formatMoney } from '../shared/pipes';
import { Paged, Pager } from '../shared/pager';
import { BookingStatusBadge } from '../shared/ui';

type Tab = 'upcoming' | 'past' | 'cancelled' | 'all' | 'refunds';

@Component({
  selector: 'app-my-bookings',
  imports: [FormsModule, RouterLink, DatePipe, MoneyPipe, Time12Pipe, UtcPipe, BookingStatusBadge, Pager],
  template: `
    <div class="container page">
      <div class="page-head">
        <div><h1>My bookings</h1><p class="muted">Upcoming bookings, history, receipts and reviews.</p></div>
        <a routerLink="/search" class="btn primary">+ New booking</a>
      </div>

      <div class="tabs">
        @for (t of tabs; track t.key) {
          <button [class.active]="tab() === t.key" (click)="setTab(t.key)">{{ t.label }} ({{ count(t.key) }})</button>
        }
      </div>

      @if (tab() === 'refunds') {
        <div class="card flush">
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Date</th><th>Booking</th><th class="right">Amount</th><th>Status</th><th>Razorpay refund ID</th></tr></thead>
              <tbody>
                @for (r of refunds(); track r.id) {
                  <tr>
                    <td class="small nowrap">{{ r.createdAt | utc | date: 'd MMM y, h:mm a' }}</td>
                    <td>
                      #{{ r.bookingNumber }} · {{ r.facilityName }}
                      <div class="small muted">{{ r.providerName }} · {{ r.bookingDate | date: 'd MMM y' }} {{ r.startTime | time12 }}</div>
                    </td>
                    <td class="right nowrap">
                      <strong>{{ r.amount | money: r.currencyCode }}</strong>
                      <div class="small muted">{{ r.percent }}% of the online payment · booking {{ r.bookingAmount | money: r.currencyCode }}</div>
                    </td>
                    <td>
                      <span class="badge" [class]="'badge ' + refundCls[r.status]">{{ refundLabel[r.status] }}</span>
                      @if (r.processedAt) { <div class="small muted">{{ r.processedAt | utc | date: 'd MMM y' }}</div> }
                    </td>
                    <td class="small muted">{{ r.gatewayRefundId || '—' }}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="5" class="muted center">{{ refundsLoaded() ? 'No refunds yet.' : 'Loading…' }}</td></tr>
                }
              </tbody>
            </table>
          </div>
          <app-pager [page]="rPage()" [pageSize]="rPageSize()" [total]="rTotal()" (pageChange)="rGoPage($event)" (sizeChange)="rSetSize($event)" />
        </div>
      } @else if (loading()) {
        <div class="loading">Loading…</div>
      } @else {
        <div class="grid">
          @for (b of filtered(); track b.id) {
            <div class="card booking-card">
              <div class="bicon">{{ b.categoryIcon }}</div>
              <div>
                <div class="btn-row">
                  <strong>{{ b.facilityName }}</strong> · <a [routerLink]="['/providers', b.providerId]">{{ b.providerName }}</a>
                  <app-booking-status [booking]="b" />
                </div>
                <div class="muted small">
                  📅 {{ b.bookingDate | date: 'EEE, d MMM y' }} · 🕒 {{ b.startTime | time12 }} – {{ b.endTime | time12 }}@if (b.guests) { · 👥 {{ b.guests }} guest{{ b.guests === 1 ? '' : 's' }} }@if (b.minimumAge) { · 🔞 {{ b.minimumAge }}+, carry photo ID } · 📍 {{ b.city }}
                </div>
                <div class="small">
                  #{{ b.bookingNumber }} · <strong>{{ b.finalAmount | money: b.currencyCode }}</strong> · {{ methodLabel[b.paymentMethod] }}
                  @if (b.paymentStatus === 'AdvancePaid' && b.bookingStatus !== 'Cancelled') {
                    <span> · paid <span class="text-cyan">{{ b.paidAmount | money: b.currencyCode }}</span> · <strong class="text-orange">{{ b.balanceAmount | money: b.currencyCode }} to pay at the venue</strong></span>
                  } @else if (b.paidAmount > 0 && b.balanceAmount > 0 && b.bookingStatus !== 'Cancelled') {
                    <span> · paid <span class="text-cyan">{{ b.paidAmount | money: b.currencyCode }}</span>, balance <span class="text-orange">{{ b.balanceAmount | money: b.currencyCode }}</span> at venue</span>
                  }
                  @if (b.paymentStatus === 'Verifying') { <span class="text-orange"> · venue is verifying your UPI payment</span> }
                  @if (b.paymentRejectReason && b.paymentStatus === 'Pending') { <span class="text-orange"> · payment not verified: {{ b.paymentRejectReason }}</span> }
                  @if (b.cancelReason) { <span class="muted"> · {{ b.cancelReason }}</span> }
                </div>
                @if (b.bookingStatus === 'Cancelled' && b.refundStatus) {
                  <div class="small mt-sm">
                    <span class="badge" [class]="'badge ' + refundCls[b.refundStatus]">{{ refundLabel[b.refundStatus] }}</span>
                    @if (b.refundedAmount) { <span> {{ b.refundedAmount | money: b.currencyCode }} back</span> }
                  </div>
                }
              </div>
              <div class="actions btn-row">
                @if (b.bookingStatus === 'Pending' && b.paymentMethod === 'Online' && b.paymentStatus === 'Pending') {
                  <a class="btn primary sm" [routerLink]="['/pay', b.id]">Pay now</a>
                }
                @if (b.bookingStatus === 'Pending' && b.paymentMethod === 'DirectUpi' && b.paymentStatus === 'Pending') {
                  <a class="btn primary sm" [routerLink]="['/pay', b.id]">📲 Pay venue (UPI)</a>
                }
                @if (paidLate(b)) {
                  <a class="btn accent sm" [routerLink]="['/pay', b.id]" title="Paid after the time ran out? Upload your payment receipt">📲 Already paid? Upload receipt</a>
                }
                @if (canReview(b)) {
                  <button class="btn accent sm" (click)="openReview(b)">★ Rate</button>
                }
                @if (b.bookingStatus !== 'Cancelled') {
                  <button class="btn outline sm" (click)="receipt(b)">Receipt</button>
                }
                @if (canCancel(b)) {
                  <button class="btn danger-outline sm" (click)="openCancel(b)">Cancel</button>
                }
                <button class="btn outline xs" title="Report a problem" (click)="openComplaint(b)">⚑</button>
              </div>
            </div>
          } @empty {
            <div class="card empty"><div class="big">🎾</div><p>No bookings here yet.</p><a routerLink="/search" class="btn primary sm">Find a venue</a></div>
          }
        </div>
      }
    </div>

    @if (cancelTarget(); as c) {
      <div class="modal-backdrop" (click)="cancelTarget.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>Cancel booking?</h2><button class="x-btn" (click)="cancelTarget.set(null)">×</button></div>
          <p>{{ c.facilityName }} at {{ c.providerName }} on {{ c.bookingDate | date: 'mediumDate' }}, {{ c.startTime | time12 }}.</p>
          @if (preview(); as pv) {
            <p class="small muted"><strong>Cancellation policy:</strong> {{ pv.policy }}</p>
            @if (!pv.canCancel) {
              <div class="alert error">This booking can't be cancelled any more.</div>
            } @else if (pv.paid <= 0) {
              <div class="alert info">Nothing has been paid yet, so there is nothing to refund.</div>
            } @else if (pv.refundAmount > 0) {
              <div class="alert success">
                You will get <strong>{{ pv.refundAmount | money: pv.currencyCode }}</strong> back ({{ pv.refundPercent }}%).
                {{ pv.refundedByVenue ? 'The venue refunds it to you directly.' : 'It goes back to your original payment method in 5–7 working days.' }}
              </div>
            } @else {
              <div class="alert warn">No refund: you are cancelling {{ pv.hoursBeforeStart }} hours before the start.</div>
            }
          } @else if (previewError()) {
            <div class="alert error">{{ previewError() }}</div>
          } @else {
            <div class="loading">Checking your refund…</div>
          }
          <div class="field"><label>Reason (optional)</label><input [(ngModel)]="cancelReason" /></div>
          <div class="btn-row">
            <button class="btn danger" [disabled]="cancelling() || !preview()?.canCancel" (click)="confirmCancel(c)">{{ cancelling() ? 'Cancelling…' : 'Yes, cancel' }}</button>
            <button class="btn outline" (click)="cancelTarget.set(null)">Keep booking</button>
          </div>
        </div>
      </div>
    }

    @if (reviewTarget(); as r) {
      <div class="modal-backdrop" (click)="reviewTarget.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>Rate your experience</h2><button class="x-btn" (click)="reviewTarget.set(null)">×</button></div>
          <p class="muted">{{ r.facilityName }} · {{ r.providerName }}</p>
          <div style="font-size:34px;cursor:pointer">
            @for (i of [1, 2, 3, 4, 5]; track i) {
              <span (click)="rating = i" [style.color]="i <= rating ? 'var(--orange)' : 'var(--star-off)'">★</span>
            }
          </div>
          <div class="field mt"><label>Comment</label><textarea [(ngModel)]="comment" placeholder="How were the facilities, staff, cleanliness…?"></textarea></div>
          <button class="btn primary" (click)="submitReview(r)">Submit review</button>
        </div>
      </div>
    }

    @if (complaintTarget(); as ct) {
      <div class="modal-backdrop" (click)="complaintTarget.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>Report a problem</h2><button class="x-btn" (click)="complaintTarget.set(null)">×</button></div>
          <p class="muted small">Booking #{{ ct.bookingNumber }} · {{ ct.providerName }}. Our admin team will respond.</p>
          <div class="field"><label>Subject</label><input [(ngModel)]="complaintSubject" /></div>
          <div class="field"><label>Details</label><textarea [(ngModel)]="complaintText"></textarea></div>
          <button class="btn primary" [disabled]="!complaintSubject || !complaintText" (click)="submitComplaint(ct)">Send</button>
        </div>
      </div>
    }
  `,
})
export class MyBookingsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  private router = inject(Router);

  tabs: { key: Tab; label: string }[] = [
    { key: 'upcoming', label: 'Upcoming' },
    { key: 'past', label: 'Past' },
    { key: 'cancelled', label: 'Cancelled' },
    { key: 'all', label: 'All' },
    { key: 'refunds', label: 'Refunds' },
  ];
  tab = signal<Tab>('upcoming');
  methodLabel = PAYMENT_METHOD_LABEL;
  refundLabel = REFUND_STATUS_LABEL;
  refundCls = REFUND_STATUS_CLS;

  refunds = signal<RefundDto[]>([]);
  refundsLoaded = signal(false);
  rPage = signal(1);
  rPageSize = signal(10);
  rTotal = signal(0);

  preview = signal<CancelPreview | null>(null);
  previewError = signal('');
  cancelling = signal(false);
  all = signal<Booking[]>([]);
  loading = signal(true);
  today = isoDate(new Date());

  filtered = computed(() => this.filter(this.tab()));

  cancelTarget = signal<Booking | null>(null);
  cancelReason = '';
  reviewTarget = signal<Booking | null>(null);
  rating = 5;
  comment = '';
  complaintTarget = signal<Booking | null>(null);
  complaintSubject = '';
  complaintText = '';

  ngOnInit(): void {
    this.load();
    this.loadRefunds();
  }

  setTab(t: Tab): void {
    this.tab.set(t);
    if (t === 'refunds') this.loadRefunds();
  }

  loadRefunds(): void {
    this.api.get<Paged<RefundDto>>('/bookings/refunds', { page: this.rPage(), pageSize: this.rPageSize() }).subscribe({
      next: (r) => {
        this.refunds.set(r.items);
        this.rTotal.set(r.total);
        this.rPage.set(r.page);
        this.refundsLoaded.set(true);
      },
      error: (e) => {
        this.refundsLoaded.set(true);
        if (this.tab() === 'refunds') this.toast.error(errMsg(e));
      },
    });
  }

  rGoPage(p: number): void {
    this.rPage.set(p);
    this.loadRefunds();
  }

  rSetSize(s: number): void {
    this.rPageSize.set(s);
    this.rPage.set(1);
    this.loadRefunds();
  }

  /** Opens the cancel dialog and asks the server what would be refunded now (venue policy). */
  openCancel(b: Booking): void {
    this.cancelReason = '';
    this.preview.set(null);
    this.previewError.set('');
    this.cancelTarget.set(b);
    this.api.get<CancelPreview>(`/bookings/${b.id}/cancel-preview`).subscribe({
      next: (p) => {
        if (this.cancelTarget()?.id === b.id) this.preview.set(p);
      },
      error: (e) => {
        if (this.cancelTarget()?.id === b.id) this.previewError.set(errMsg(e));
      },
    });
  }

  load(): void {
    this.api.get<Booking[]>('/bookings/my').subscribe({
      next: (r) => {
        this.all.set(r);
        this.loading.set(false);
      },
      error: (e) => {
        this.loading.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  filter(t: Tab): Booking[] {
    const list = this.all();
    switch (t) {
      case 'upcoming':
        return list
          .filter((b) => b.bookingDate >= this.today && (b.bookingStatus === 'Confirmed' || b.bookingStatus === 'Pending'))
          .sort((a, b) => (a.bookingDate + a.startTime).localeCompare(b.bookingDate + b.startTime));
      case 'past':
        return list.filter((b) => b.bookingStatus !== 'Cancelled' && (b.bookingDate < this.today || b.bookingStatus === 'Completed'));
      case 'cancelled':
        return list.filter((b) => b.bookingStatus === 'Cancelled');
      default:
        return list;
    }
  }

  count(t: Tab): number {
    return t === 'refunds' ? this.rTotal() : this.filter(t).length;
  }

  canCancel(b: Booking): boolean {
    return (b.bookingStatus === 'Confirmed' || b.bookingStatus === 'Pending') && b.bookingDate >= this.today;
  }

  canReview(b: Booking): boolean {
    return !b.hasReview && (b.bookingStatus === 'Completed' || (b.bookingStatus === 'Confirmed' && b.bookingDate <= this.today));
  }

  confirmCancel(b: Booking): void {
    const pv = this.preview();
    this.cancelling.set(true);
    this.api.post<Booking>(`/bookings/${b.id}/cancel`, { reason: this.cancelReason || null }).subscribe({
      next: (r) => {
        this.cancelling.set(false);
        const money = r.refundedAmount ? ` ${formatMoney(r.refundedAmount, r.currencyCode)}` : '';
        this.toast.success(
          r.refundStatus === 'Manual' ? `Booking cancelled. The venue will refund${money} to you directly.`
          : r.refundStatus === 'Failed' ? 'Booking cancelled. Your refund is delayed; X-Zone support is on it.'
          : money ? `Booking cancelled. Refund of${money} started (5–7 working days).`
          : pv && pv.paid > 0 ? "Booking cancelled. No refund is due under the venue's policy."
          : 'Booking cancelled.',
        );
        this.cancelTarget.set(null);
        this.cancelReason = '';
        this.load();
        this.loadRefunds();
      },
      error: (e) => {
        this.cancelling.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  openReview(b: Booking): void {
    this.rating = 5;
    this.comment = '';
    this.reviewTarget.set(b);
  }

  submitReview(b: Booking): void {
    this.api.post('/reviews', { bookingId: b.id, rating: this.rating, comment: this.comment }).subscribe({
      next: () => {
        this.toast.success('Thanks for your review!');
        this.reviewTarget.set(null);
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  openComplaint(b: Booking): void {
    this.complaintSubject = '';
    this.complaintText = '';
    this.complaintTarget.set(b);
  }

  submitComplaint(b: Booking): void {
    this.api
      .post('/complaints', { subject: this.complaintSubject, description: this.complaintText, providerId: b.providerId, bookingId: b.id })
      .subscribe({
        next: () => {
          this.toast.success('Complaint sent to the X-Zone team.');
          this.complaintTarget.set(null);
        },
        error: (e) => this.toast.error(errMsg(e)),
      });
  }

  /** UPI booking released because the payment window ran out, for a date that has not passed. */
  paidLate(b: Booking): boolean {
    return b.paymentMethod === 'DirectUpi' && b.bookingStatus === 'Cancelled' && b.paymentStatus === 'Failed' &&
      b.cancelReason === EXPIRED_REASON && b.bookingDate >= isoDate(new Date());
  }

  receipt(b: Booking): void {
    this.api.download(`/bookings/${b.id}/receipt`).subscribe({
      next: (blob) => saveBlob(blob, `receipt-${b.bookingNumber}.html`),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

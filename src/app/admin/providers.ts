import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, UtcPipe } from '../shared/pipes';
import { StatusBadge } from '../shared/ui';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-providers',
  imports: [FormsModule, DatePipe, MoneyPipe, UtcPipe, StatusBadge, Pager],
  template: `
    <div class="page-head">
      <div><h1>Providers</h1><p class="muted">Verify documents, approve or reject, block, feature and set commission.</p></div>
      <div class="inline-form">
        <div class="field"><input [(ngModel)]="q" (keyup.enter)="search()" placeholder="Search business / owner / email" /></div>
        <button class="btn outline" (click)="search()">Search</button>
      </div>
    </div>
    <div class="tabs">
      @for (s of statuses; track s) {
        <button [class.active]="status() === s" (click)="status.set(s); search()">{{ s || 'All' }}</button>
      }
    </div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Business</th><th>Type</th><th>Location</th><th>Facilities</th><th>Docs</th><th>Plan</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (p of list(); track p.id) {
              <tr>
                <td><strong>{{ p.businessName }}</strong> @if (p.isFeatured) { <span class="badge cyan">★</span> }<div class="small muted">{{ p.ownerName }} · {{ p.email }}</div></td>
                <td class="small">{{ p.category }}</td>
                <td class="small">{{ p.city }}, {{ p.country }}</td>
                <td>{{ p.facilities }}</td>
                <td>{{ p.documents }}</td>
                <td class="small">{{ p.plan || '—' }} @if (p.requestedPlan) { <div><span class="badge amber">⏳ {{ p.requestedPlan }} requested</span></div> }</td>
                <td><app-badge [value]="p.status" /></td>
                <td class="right"><button class="btn xs primary" (click)="open(p.id)">Review</button></td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="muted center">No providers.</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>

    @if (sel(); as p) {
      <div class="modal-backdrop" (click)="sel.set(null)">
        <div class="modal wide" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>{{ p.businessName }}</h2><button class="x-btn" (click)="sel.set(null)">×</button></div>
          <div class="btn-row mb"><app-badge [value]="p.status" /> @if (p.isFeatured) { <span class="badge cyan">Featured</span> } <span class="small muted">Registered {{ p.createdAt | utc | date: 'mediumDate' }}</span></div>
          <div class="grid g2">
            <dl class="kv">
              <dt>Owner</dt><dd>{{ p.ownerName }}</dd>
              <dt>Contact</dt><dd>{{ p.mobile }}<br />{{ p.email }}</dd>
              <dt>Type</dt><dd>{{ p.category }}</dd>
              <dt>Address</dt><dd>{{ p.address }}, {{ p.area ? p.area + ', ' : '' }}{{ p.city }}, {{ p.state }}, {{ p.country }}</dd>
              <dt>Geo</dt><dd><a target="_blank" [href]="'https://www.google.com/maps?q=' + p.latitude + ',' + p.longitude">{{ p.latitude }}, {{ p.longitude }}</a></dd>
              <dt>Bookings</dt><dd>{{ p.bookingCount }} · rating {{ p.rating ?? '—' }}</dd>
              <dt>Plan</dt><dd>{{ p.plan || '—' }} @if (p.subscriptionValidTo) { <span class="small muted">· until {{ p.subscriptionValidTo | utc | date: 'mediumDate' }}</span> }</dd>
            </dl>
            <div>
              <h3>Documents</h3>
              <ul class="list-plain">
                @for (d of p.documents; track d.id) {
                  <li class="btn-row" style="justify-content:space-between">
                    <a href="" (click)="$event.preventDefault(); openDoc(d.id)">📄 {{ d.documentType }}</a>
                    <button class="btn xs" [class.primary]="!d.isVerified" [class.outline]="d.isVerified" (click)="verify(d.id)">{{ d.isVerified ? '✔ Verified' : 'Mark verified' }}</button>
                  </li>
                } @empty {
                  <li class="muted small">No documents uploaded.</li>
                }
              </ul>
              <h3 class="mt">Facilities</h3>
              @for (f of p.facilities; track f.id) { <span class="chip">{{ f.name }} · {{ f.pricePerSlot | money: p.currencyCode }}</span> }
            </div>
          </div>
          @if (p.description) { <p class="mt small">{{ p.description }}</p> }
          <div class="divider"></div>

          <div class="btn-row">
            @if (p.status !== 'Approved') { <button class="btn primary" (click)="act(p.id, 'approve')">✔ Approve</button> }
            @if (p.status === 'Approved') { <button class="btn danger-outline" (click)="act(p.id, 'block')">Block</button> }
            @if (p.status === 'Blocked') { <button class="btn outline" (click)="act(p.id, 'unblock')">Unblock</button> }
            <button class="btn outline" (click)="act(p.id, 'feature')">{{ p.isFeatured ? 'Remove featured' : '★ Feature' }}</button>
          </div>
          @if (p.status === 'Pending' || p.status === 'Approved') {
            <div class="inline-form mt">
              <div class="field"><label>Rejection reason</label><input [(ngModel)]="reason" placeholder="e.g. License document unreadable" /></div>
              <button class="btn danger" (click)="reject(p.id)">Reject</button>
            </div>
          }
          <div class="divider"></div>
          <h3>Subscription plan</h3>
          @if (p.requestedPlan) {
            <div class="alert warn btn-row" style="justify-content:space-between">
              <span>⏳ Requested <strong>{{ p.requestedPlan }}</strong> on {{ p.planRequestedAt | utc | date: 'mediumDate' }}. Collect payment, then set the plan below.</span>
              <button class="btn outline sm" [disabled]="busy()" (click)="rejectPlan(p.id)">Decline request</button>
            </div>
          }
          <div class="inline-form">
            <div class="field">
              <label for="plan-select">Plan</label>
              <select id="plan-select" [(ngModel)]="planId">
                @for (pl of plans(); track pl.id) { <option [ngValue]="pl.id">{{ planLabel(pl, p.countryId) }}</option> }
              </select>
            </div>
            <span class="small muted" style="align-self:center">{{ daysText() }}</span>
            <button class="btn primary" [disabled]="busy() || !planId" (click)="setPlan(p.id)">Set plan</button>
          </div>
          <div class="inline-form mt">
            <div class="field"><label>Custom commission % (blank = plan/default)</label><input type="number" min="0" max="100" step="0.5" [(ngModel)]="commission" /></div>
            <button class="btn outline" (click)="saveCommission(p.id)">Save commission</button>
          </div>
        </div>
      </div>
    }
  `,
})
export class AdminProvidersPage implements OnInit {
  api = inject(ApiService);
  private toast = inject(ToastService);
  statuses = ['', 'Pending', 'Approved', 'Rejected', 'Blocked'];
  status = signal('');
  list = signal<any[]>([]);
  sel = signal<any>(null);
  q = '';
  reason = '';
  commission: number | null = null;
  plans = signal<any[]>([]);
  planId: number | null = null;
  months = 1;
  busy = signal(false);

  ngOnInit(): void {
    this.load();
    this.api.get<any[]>('/admin/plans', { audience: 'Provider' }).subscribe({ next: (r) => this.plans.set(r), error: () => {} });
  }

  /** How long the chosen plan runs (set per plan in Plans & Commission). */
  daysText(): string {
    const plan = this.plans().find((p) => p.id === this.planId);
    if (!plan) return '';
    return plan.activeDays ? `Active for ${plan.activeDays} days (renewing adds ${plan.activeDays} more)` : 'No end date';
  }

  selectedPlanPaid(): boolean {
    const plan = this.plans().find((p) => p.id === this.planId);
    return !!plan && !plan.isFree;
  }

  /** Plan name with its monthly price in the provider's own country / currency. */
  planLabel(pl: any, countryId: number): string {
    if (pl.isFree) return `${pl.name} · Free`;
    const price = pl.prices.find((x: any) => x.countryId === countryId);
    const money = price ? `${price.currencyCode} ${price.monthlyPrice}/month` : 'no price for this country';
    return `${pl.name} · ${money}${pl.isActive ? '' : ' (inactive)'}`;
  }

  /** Documents are private, so they open through the API with the sign-in token. */
  openDoc(docId: number): void {
    this.api.openProtected(`/admin/documents/${docId}/file`, (e) => this.toast.error(errMsg(e)));
  }

  setPlan(id: number): void {
    const plan = this.plans().find((p) => p.id === this.planId);
    if (!plan) return;
    const what = plan.activeDays ? `${plan.name} for ${plan.activeDays} days` : plan.name;
    if (!confirm(`Set this provider's plan to ${what}? Only do this after the payment is received.`)) return;
    this.busy.set(true);
    this.api.post(`/admin/providers/${id}/plan`, { planId: plan.id, months: Number(this.months) || 1 }).subscribe({
      next: () => {
        this.busy.set(false);
        this.after(id, 'Plan updated and provider notified.');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  rejectPlan(id: number): void {
    if (!confirm('Decline this plan request?')) return;
    this.busy.set(true);
    this.api.post(`/admin/providers/${id}/plan-request/reject`).subscribe({
      next: () => {
        this.busy.set(false);
        this.after(id, 'Request declined.');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  // pagination (the server sends one page)
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  /** New filter or search: back to page 1. */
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
    this.api.get<Paged<any>>('/admin/providers', { status: this.status(), q: this.q, page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  open(id: number): void {
    this.api.get(`/admin/providers/${id}`).subscribe((r) => {
      this.sel.set(r);
      this.reason = '';
      this.commission = r.commissionPercent;
      // pre-select the requested plan if there is one, else the current plan
      this.planId = r.requestedPlanId ?? r.subscriptionPlanId ?? null;
      this.months = 1;
    });
  }

  private after(id: number, msg: string): void {
    this.toast.success(msg);
    this.load();
    this.open(id);
  }

  act(id: number, action: 'approve' | 'block' | 'unblock' | 'feature'): void {
    this.api.post(`/admin/providers/${id}/${action}`).subscribe({
      next: () => this.after(id, 'Updated.'),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  reject(id: number): void {
    this.api.post(`/admin/providers/${id}/reject`, { reason: this.reason || null }).subscribe({
      next: () => this.after(id, 'Provider rejected and notified.'),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  verify(docId: number): void {
    const id = this.sel()?.id;
    this.api.post(`/admin/documents/${docId}/verify`).subscribe({
      next: () => this.after(id, 'Document updated.'),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  saveCommission(id: number): void {
    const value = this.commission === null || (this.commission as unknown) === '' ? null : Number(this.commission);
    this.api.post(`/admin/providers/${id}/commission`, { commissionPercent: value }).subscribe({
      next: () => this.after(id, 'Commission saved.'),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

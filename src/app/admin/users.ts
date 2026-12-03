import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { UtcPipe } from '../shared/pipes';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-users',
  imports: [FormsModule, DatePipe, UtcPipe, Pager],
  template: `
    <div class="page-head">
      <div><h1>Users</h1><p class="muted">All accounts. Blocked accounts cannot log in.</p></div>
      <div class="inline-form">
        <div class="field">
          <select [(ngModel)]="role" (ngModelChange)="search()">
            <option value="">All roles</option><option>User</option><option>Provider</option><option>Admin</option>
          </select>
        </div>
        <div class="field"><input [(ngModel)]="q" (keyup.enter)="search()" placeholder="Search name / email / mobile" /></div>
        <button class="btn outline" (click)="search()">Search</button>
      </div>
    </div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Name</th><th>Email</th><th>Mobile</th><th>Role</th><th>Membership</th><th>Bookings</th><th>Joined</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (u of list(); track u.id) {
              <tr>
                <td class="strong">{{ u.fullName }}@if (u.country) { <div class="small muted">{{ u.country }}</div> }</td><td>{{ u.email }}</td><td class="small">{{ u.mobile }}</td>
                <td><span class="badge">{{ u.role }}</span></td>
                <td class="small">
                  @if (u.role === 'User') {
                    {{ u.plan || '—' }}
                    @if (u.subscriptionValidTo) { <div class="muted">until {{ u.subscriptionValidTo | utc | date: 'mediumDate' }}</div> }
                    @if (u.requestedPlan) { <div><span class="badge amber">⏳ {{ u.requestedPlan }} requested</span></div> }
                  }
                </td>
                <td>{{ u.bookings }}</td>
                <td class="small">{{ u.createdAt | utc | date: 'mediumDate' }}</td>
                <td><span class="badge" [class.red]="u.isBlocked" [class.cyan]="!u.isBlocked">{{ u.isBlocked ? 'Blocked' : 'Active' }}</span></td>
                <td class="right">
                  @if (u.role === 'User') { <button class="btn xs" [class.primary]="u.requestedPlan" [class.outline]="!u.requestedPlan" (click)="openPlan(u)">Membership</button> }
                  @if (u.dateOfBirth) { <button class="btn xs outline" title="Lets the user enter their date of birth again" (click)="clearDob(u)">Reset DOB</button> }
                  @if (u.role !== 'Admin') {
                    @if (u.isBlocked) { <button class="btn xs outline" (click)="toggle(u)">Unblock</button> }
                    @else { <button class="btn xs danger-outline" (click)="toggle(u)">Block</button> }
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="9" class="muted center">{{ loaded() ? 'No users found.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>

    @if (sel(); as u) {
      <div class="modal-backdrop" (click)="sel.set(null)">
        <div class="modal" role="dialog" aria-modal="true" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>Membership · {{ u.fullName }}</h2><button class="x-btn" aria-label="Close" (click)="sel.set(null)">×</button></div>
          <p class="small muted">Country: {{ u.country || 'not set yet' }} · Current: {{ u.plan || 'none' }}
            @if (u.subscriptionValidTo) { (until {{ u.subscriptionValidTo | utc | date: 'mediumDate' }}) }</p>
          @if (u.requestedPlan) {
            <div class="alert warn btn-row" style="justify-content:space-between">
              <span>⏳ Requested <strong>{{ u.requestedPlan }}</strong> on {{ u.planRequestedAt | utc | date: 'mediumDate' }}. Collect payment, then set it below.</span>
              <button class="btn outline sm" [disabled]="busy()" (click)="rejectPlan(u)">Decline</button>
            </div>
          }
          <div class="inline-form">
            <div class="field">
              <label for="up-plan">Plan</label>
              <select id="up-plan" [(ngModel)]="planId">
                @for (pl of plans(); track pl.id) { <option [ngValue]="pl.id">{{ planLabel(pl, u.countryId) }}</option> }
              </select>
            </div>
            @if (planId) {
              <span class="small muted" style="align-self:center">{{ selectedDays() }}</span>
            }
            <button class="btn primary" [disabled]="busy() || !planId" (click)="setPlan(u)">Set membership</button>
          </div>
          @if (u.plan) { <button class="btn danger-outline sm mt" [disabled]="busy()" (click)="removePlan(u)">Remove membership</button> }
        </div>
      </div>
    }
  `,
})
export class AdminUsersPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  loaded = signal(false);
  role = '';
  q = '';

  // membership dialog
  sel = signal<any>(null);
  plans = signal<any[]>([]);
  planId: number | null = null;
  months = 1;
  busy = signal(false);

  ngOnInit(): void {
    this.load();
    this.api.get<any[]>('/admin/plans', { audience: 'User' }).subscribe({ next: (r) => this.plans.set(r), error: () => {} });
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
    this.api.get<Paged<any>>('/admin/users', { role: this.role, q: this.q, page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
        const open = this.sel();
        if (open) this.sel.set(r.items.find((u) => u.id === open.id) ?? open);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  openPlan(u: any): void {
    this.planId = u.requestedPlanId ?? u.subscriptionPlanId ?? this.plans()[0]?.id ?? null;
    this.months = 1;
    this.sel.set(u);
  }

  /** How long the chosen membership runs (set per plan in Plans & Commission). */
  selectedDays(): string {
    const p = this.plans().find((x) => x.id === this.planId);
    if (!p) return '';
    return p.activeDays ? `Active for ${p.activeDays} days` : 'No end date';
  }

  selectedPaid(): boolean {
    const p = this.plans().find((x) => x.id === this.planId);
    return !!p && !p.isFree;
  }

  /** Plan name with its monthly price in the customer's country / currency. */
  planLabel(pl: any, countryId: number | null): string {
    if (pl.isFree) return `${pl.name} · Free`;
    const price = pl.prices.find((x: any) => x.countryId === countryId);
    return `${pl.name} · ${price ? `${price.currencyCode} ${price.monthlyPrice}/month` : 'no price for their country'}`;
  }

  private run(path: string, body: unknown, done: string): void {
    this.busy.set(true);
    this.api.post(path, body).subscribe({
      next: () => {
        this.busy.set(false);
        this.toast.success(done);
        this.load();
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  setPlan(u: any): void {
    const p = this.plans().find((x) => x.id === this.planId);
    if (!p) return;
    const what = p.activeDays ? `${p.name} for ${p.activeDays} days` : p.name;
    if (!confirm(`Give ${u.fullName} the ${what} membership? Only do this after the payment is received.`)) return;
    this.run(`/admin/users/${u.id}/plan`, { planId: p.id, months: Number(this.months) || 1 }, 'Membership set and customer notified.');
  }

  rejectPlan(u: any): void {
    if (!confirm('Decline this membership request?')) return;
    this.run(`/admin/users/${u.id}/plan-request/reject`, {}, 'Request declined.');
  }

  removePlan(u: any): void {
    if (!confirm(`Remove ${u.fullName}'s ${u.plan} membership now?`)) return;
    this.run(`/admin/users/${u.id}/plan/remove`, {}, 'Membership removed.');
  }

  clearDob(u: any): void {
    if (!confirm(`Clear the saved date of birth for ${u.fullName}? They will be asked for it again on their next age-restricted booking.`)) return;
    this.api.post(`/admin/users/${u.id}/clear-date-of-birth`).subscribe({
      next: () => {
        this.toast.success('Date of birth cleared.');
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  toggle(u: any): void {
    this.api.post(`/admin/users/${u.id}/${u.isBlocked ? 'unblock' : 'block'}`).subscribe({
      next: () => {
        this.toast.success(u.isBlocked ? 'User unblocked.' : 'User blocked.');
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

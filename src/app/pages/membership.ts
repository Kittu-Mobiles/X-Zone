import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, errMsg } from '../core/api.service';
import { ConfigService } from '../core/config.service';
import { AuthService } from '../core/auth.service';
import { AuthResponse, Country, PlanOffer } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, SplitListPipe, UtcPipe } from '../shared/pipes';
import { PlanCheckout } from '../shared/plan-checkout';

interface MembershipInfo {
  countryId: number | null;
  country: string | null;
  currencyCode: string | null;
  currentPlanId: number | null;
  subscriptionValidTo: string | null;
  requestedPlanId: number | null;
  planRequestedAt: string | null;
  standardBookAheadDays: number;
  trialUsed: boolean;
  plans: PlanOffer[];
}

/** Customer memberships, priced in the currency of the customer's country. */
@Component({
  selector: 'app-membership',
  imports: [FormsModule, RouterLink, DatePipe, MoneyPipe, SplitListPipe, UtcPipe, PlanCheckout],
  template: `
    <div class="container page" style="max-width:1000px">
      <div class="page-head">
        <div><h1>Membership</h1><p class="muted">Save on every booking and book further ahead.</p></div>
      </div>

      @if (d(); as d) {
        @if (!d.countryId) {
          <div class="card">
            <h3>Where do you play?</h3>
            <p class="muted small">Choose your country to see membership prices in your currency.</p>
            <div class="inline-form">
              <div class="field">
                <label for="ms-country">Country</label>
                <select id="ms-country" [(ngModel)]="countryId">
                  <option [ngValue]="null">Select country</option>
                  @for (c of countries(); track c.id) { <option [ngValue]="c.id">{{ c.name }} ({{ c.currencySymbol }} {{ c.currencyCode }})</option> }
                </select>
              </div>
              <button class="btn primary" [disabled]="!countryId || busy()" (click)="saveCountry()">Show plans</button>
            </div>
          </div>
        } @else {
          <p class="small muted">Prices for <strong>{{ d.country }}</strong> in {{ d.currencyCode }}. Wrong country? Change it in <a routerLink="/profile">My account</a>.</p>

          @if (current(); as c) {
            <div class="alert info">⭐ You're {{ c.isFree ? "on the free" : "a" }} <strong>{{ c.name }}</strong> {{ c.isFree ? "trial" : "member" }}
              @if (d.subscriptionValidTo) { until {{ d.subscriptionValidTo | utc | date: 'mediumDate' }} }.
            </div>
          }
          @if (lastPayment(); as lp) {
            @if (lp.status === 'Submitted') {
              <div class="alert info">⏳ Your payment of <strong>{{ lp.amount | money: lp.currencyCode }}</strong> for <strong>{{ lp.planName }}</strong>
                @if (lp.reference) { (ref {{ lp.reference }}) } was sent on {{ lp.submittedAt | utc | date: 'd MMM, h:mm a' }}. The X-Zone team will activate it within 1 hour.</div>
            } @else if (lp.status === 'Rejected') {
              <div class="alert error btn-row" style="justify-content:space-between">
                <span>❌ Your payment for <strong>{{ lp.planName }}</strong> @if (lp.reference) { (ref {{ lp.reference }}) } could not be verified: {{ lp.rejectReason }}</span>
                <button class="btn outline sm" (click)="checkoutPlan.set(lp.subscriptionPlanId)">Pay again</button>
              </div>
            }
          } @else if (requested(); as r) {
            <div class="alert warn btn-row" style="justify-content:space-between">
              <span>⏳ You asked for <strong>{{ r.name }}</strong>. Pay for it below to get it activated.</span>
              <button class="btn outline sm" [disabled]="busy()" (click)="cancelRequest()">Cancel request</button>
            </div>
          }

          <div class="grid g3">
            @for (p of d.plans; track p.id) {
              <div class="card plan-card" [class.current]="p.id === d.currentPlanId">
                <h2>{{ p.name }}</h2>
                <div class="plan-price">
                  @if (p.isFree) { Free } @else if (p.monthlyPrice != null) { {{ p.monthlyPrice | money: p.currencyCode }}<span class="small muted">/month</span> }
                  @else { <span class="small muted">No longer offered in your country</span> }
                </div>
                <ul class="list-plain small">
                  @if (p.bookingDiscountPercent > 0) { <li>✔ {{ p.bookingDiscountPercent }}% off every booking</li> }
                  @if (p.bookAheadDays > d.standardBookAheadDays) { <li>✔ Book up to {{ p.bookAheadDays }} days ahead</li> }
                  @if (p.freeLateCancellation) { <li>✔ Free late cancellation</li> }
                  @if (p.activeDays) { <li class="muted">{{ p.isFree ? p.activeDays + "-day free trial (once)" : "Active for " + p.activeDays + " days" }}</li> }
                  @for (f of p.features | splitList; track f) { <li>✔ {{ f }}</li> }
                </ul>
                @if (p.isFree && p.activeDays && d.trialUsed && p.id !== d.currentPlanId) {
                  <button class="btn outline block" disabled>Free trial used</button>
                } @else if (p.id === d.currentPlanId && p.isFree) {
                  <button class="btn outline block" disabled>Current plan</button>
                } @else if (!p.isFree && waitingPayment()) {
                  <button class="btn outline block" disabled>{{ waitingPayment()!.subscriptionPlanId === p.id ? 'Payment being checked' : 'Another payment is being checked' }}</button>
                } @else if (p.isFree) {
                  <button class="btn primary block" [disabled]="busy()" (click)="choose(p)">Switch to {{ p.name }}</button>
                } @else if (p.monthlyPrice != null) {
                  <button class="btn block" [class.primary]="p.id !== d.currentPlanId" [class.outline]="p.id === d.currentPlanId"
                    (click)="checkoutPlan.set(p.id)">
                    {{ p.id === d.currentPlanId ? 'Pay to renew' : 'Pay for ' + p.name }}
                  </button>
                }
              </div>
            } @empty {
              <div class="card"><p class="muted">No memberships are offered in {{ d.country }} yet. Check back soon!</p></div>
            }
          </div>
          <p class="small muted mt">@if (config.razorpay()) { Pay online with Razorpay (UPI, cards, net banking, wallets); your membership is activated at once. } @else { Pay by UPI or bank transfer and upload the receipt; the X-Zone team activates your membership within 1 hour. } Member discounts are applied automatically when you book.</p>
          @if (checkoutPlan(); as planId) {
            <app-plan-checkout [planId]="planId" (closed)="checkoutPlan.set(null)" (submitted)="paid()" />
          }
        }
      } @else if (failed()) {
        <div class="alert warn">Could not load memberships. <a href="" (click)="$event.preventDefault(); load()">Try again</a></div>
      } @else {
        <div class="loading">Loading…</div>
      }
    </div>
  `,
})
export class MembershipPage implements OnInit {
  private api = inject(ApiService);
  config = inject(ConfigService);
  private auth = inject(AuthService);
  private toast = inject(ToastService);

  d = signal<MembershipInfo | null>(null);
  countries = signal<Country[]>([]);
  busy = signal(false);
  failed = signal(false);
  countryId: number | null = null;

  current = computed(() => {
    const d = this.d();
    return d?.currentPlanId ? d.plans.find((p) => p.id === d.currentPlanId) ?? null : null;
  });
  requested = computed(() => {
    const d = this.d();
    return d?.requestedPlanId ? d.plans.find((p) => p.id === d.requestedPlanId) ?? null : null;
  });

  /** Membership payments sent (newest first) and the pay pop-up's plan. */
  payments = signal<any[]>([]);
  checkoutPlan = signal<number | null>(null);
  lastPayment = computed(() => this.payments()[0] ?? null);
  waitingPayment = computed(() => this.payments().find((p) => p.status === 'Submitted') ?? null);

  ngOnInit(): void {
    this.config.load();
    this.load();
    this.loadPayments();
    this.api.get<Country[]>('/locations/countries').subscribe({ next: (r) => this.countries.set(r), error: () => {} });
  }

  loadPayments(): void {
    this.api.get<any[]>('/plan-payments/mine').subscribe({ next: (r) => this.payments.set(r), error: () => {} });
  }

  /** Payment sent: close the pop-up and show "being checked". */
  paid(): void {
    this.checkoutPlan.set(null);
    this.loadPayments();
    this.load();
  }

  load(): void {
    this.failed.set(false);
    this.api.get<MembershipInfo>('/membership').subscribe({
      next: (r) => this.d.set(r),
      error: (e) => {
        this.failed.set(true);
        this.toast.error(errMsg(e));
      },
    });
  }

  saveCountry(): void {
    const u = this.auth.user();
    if (!u || !this.countryId) return;
    this.busy.set(true);
    this.api.post<AuthResponse>('/auth/me', { fullName: u.fullName, mobile: u.mobile, countryId: this.countryId }).subscribe({
      next: (r) => {
        this.auth.updateFromResponse(r);
        this.busy.set(false);
        this.load();
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  choose(p: PlanOffer): void {
    const ask = p.isFree
      ? `Switch to the ${p.name} membership now?`
      : `Request the ${p.name} membership? The X-Zone team will contact you for payment.`;
    if (!confirm(ask)) return;
    this.busy.set(true);
    this.api.post<MembershipInfo>('/membership', { planId: p.id }).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.d.set(r);
        this.auth.refresh(); // membership perks (booking window) live on the account
        this.toast.success(p.isFree ? 'Membership updated.' : 'Request sent to the X-Zone team.');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  cancelRequest(): void {
    this.busy.set(true);
    this.api.post<MembershipInfo>('/membership/cancel-request').subscribe({
      next: (r) => {
        this.busy.set(false);
        this.d.set(r);
        this.toast.success('Request cancelled.');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }
}

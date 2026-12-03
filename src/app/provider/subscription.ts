import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ApiService, errMsg } from '../core/api.service';
import { ConfigService } from '../core/config.service';
import { ToastService } from '../core/toast.service';
import { AuthService } from '../core/auth.service';
import { MoneyPipe, SplitListPipe, UtcPipe } from '../shared/pipes';
import { PlanCheckout } from '../shared/plan-checkout';

@Component({
  selector: 'app-subscription',
  imports: [DatePipe, MoneyPipe, SplitListPipe, UtcPipe, PlanCheckout],
  template: `
    <div class="page-head"><div><h1>Subscription</h1><p class="muted">Choose a plan. Higher plans pay a lower commission per booking.</p></div></div>
    @if (d(); as d) {
      <div class="alert info">Current commission on your bookings: <strong>{{ d.commissionPercent }}%</strong>
        @if (d.subscriptionValidTo) { · {{ onFreePlan() ? 'free trial' : 'plan' }} active until {{ d.subscriptionValidTo | utc | date: 'mediumDate' }} }
      </div>
      @if (d.trialEnded) {
        <div class="alert warn">⏰ <strong>Your free trial has ended.</strong> Your venue is still live. Choose a plan below to continue.</div>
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
          <span>⏳ You asked for the <strong>{{ r.name }}</strong> plan. Pay for it below to get it activated.</span>
          <button class="btn outline sm" [disabled]="busy()" (click)="cancelRequest()">Cancel request</button>
        </div>
      }
      <div class="grid g3">
        @for (p of d.plans; track p.id) {
          <div class="card plan-card" [class.current]="p.id === d.currentPlanId">
            <h2>{{ p.name }}</h2>
            <div class="plan-price">@if (p.isFree) { Free } @else if (p.monthlyPrice != null) { {{ p.monthlyPrice | money: p.currencyCode }}<span class="small muted">/month</span> } @else { <span class="small muted">Not offered in your country</span> }</div>
            <p class="muted small">{{ p.commissionPercent }}% commission · {{ p.maxFacilities ? 'up to ' + p.maxFacilities + ' facilities' : 'unlimited facilities' }}
              @if (p.activeDays) { · {{ p.isFree ? p.activeDays + '-day free trial' : p.activeDays + ' days' }} }</p>
            <ul class="list-plain small">
              @for (f of p.features | splitList; track f) { <li>✔ {{ f }}</li> }
            </ul>
            @if (!p.isFree && waitingPayment()) {
              <button class="btn outline block" disabled>{{ waitingPayment()!.subscriptionPlanId === p.id ? 'Payment being checked' : 'Another payment is being checked' }}</button>
            } @else if (p.isFree && p.activeDays && d.trialUsed && !(p.id === d.currentPlanId && d.subscriptionValidTo)) {
              <button class="btn outline block" disabled>Free trial used</button>
            } @else if (p.id === d.currentPlanId && p.isFree) {
              <button class="btn outline block" disabled>Current plan</button>
            } @else if (!p.isFree && p.monthlyPrice == null) {
              <button class="btn outline block" disabled>Not offered in your country</button>
            } @else if (p.id === d.currentPlanId) {
              <button class="btn outline block" (click)="checkoutPlan.set(p.id)">Pay to renew</button>
            } @else if (!p.isFree) {
              <button class="btn primary block" (click)="checkoutPlan.set(p.id)">Pay for {{ p.name }}</button>
            } @else {
              <button class="btn primary block" [disabled]="busy()" (click)="choose(p)">Switch to {{ p.name }}</button>
            }
          </div>
        }
      </div>
      <p class="small muted mt">@if (config.razorpay()) { Pay online with Razorpay (UPI, cards, net banking, wallets); paid plans are activated at once. } @else { Pay by UPI or bank transfer and upload the receipt; the X-Zone team activates paid plans within 1 hour. } Plans run for the days shown. The free trial can be used once.</p>
      @if (checkoutPlan(); as planId) {
        <app-plan-checkout [planId]="planId" (closed)="checkoutPlan.set(null)" (submitted)="paid()" />
      }
    } @else if (failed()) {
      <div class="alert warn">Could not load your subscription. <a href="" (click)="$event.preventDefault(); load()">Try again</a></div>
    } @else {
      <div class="loading">Loading…</div>
    }
  `,
})
export class SubscriptionPage implements OnInit {
  private api = inject(ApiService);
  config = inject(ConfigService);
  private toast = inject(ToastService);
  private auth = inject(AuthService);
  d = signal<any>(null);
  busy = signal(false);
  failed = signal(false);

  requested = computed(() => {
    const d = this.d();
    return d?.requestedPlanId ? d.plans.find((p: any) => p.id === d.requestedPlanId) ?? null : null;
  });

  onFreePlan = computed(() => {
    const d = this.d();
    return !!d?.plans.find((p: any) => p.id === d.currentPlanId)?.isFree;
  });

  /** Plan payments sent by this business (newest first) and the pay pop-up's plan. */
  payments = signal<any[]>([]);
  checkoutPlan = signal<number | null>(null);
  lastPayment = computed(() => this.payments()[0] ?? null);
  waitingPayment = computed(() => this.payments().find((p) => p.status === 'Submitted') ?? null);

  ngOnInit(): void {
    this.config.load();
    this.load();
    this.loadPayments();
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
    this.api.get('/provider/subscription').subscribe({
      next: (r) => this.d.set(r),
      error: (e) => {
        this.failed.set(true);
        this.toast.error(errMsg(e));
      },
    });
  }

  choose(plan: any): void {
    const ask = !plan.isFree
      ? `Request the ${plan.name} plan? The X-Zone team will contact you for payment.`
      : `Switch to the ${plan.name} plan now? Your commission and facility limit change right away.`;
    if (!confirm(ask)) return;
    this.busy.set(true);
    this.api.post('/provider/subscription', { planId: plan.id }).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.d.set(r);
        this.toast.success(!plan.isFree ? 'Request sent to the X-Zone team.' : 'Plan updated.');
        this.auth.refresh(); // the trial banner reads the account
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  cancelRequest(): void {
    this.busy.set(true);
    this.api.post('/provider/subscription/cancel-request').subscribe({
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

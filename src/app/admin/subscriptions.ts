import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { Country } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe } from '../shared/pipes';
import { DatePipe, DecimalPipe } from '@angular/common';

type Audience = 'Provider' | 'User';

@Component({
  selector: 'app-admin-subscriptions',
  imports: [FormsModule, MoneyPipe, DatePipe, DecimalPipe],
  template: `
    <div class="page-head">
      <div>
        <h1>Plans &amp; commission</h1>
        <p class="muted">Provider plans (commission and facility limit) and customer memberships (booking perks).
          Set each price once in rupees (₹). Other countries see it converted with the exchange rate set in Countries &amp; Cities.</p>
      </div>
      <button class="btn primary" (click)="openNew()">+ New {{ audience() === 'Provider' ? 'provider plan' : 'membership' }}</button>
    </div>

    @if (settings(); as s) {
      <div class="card mb">
        <h3>Platform settings</h3>
        <p class="small muted">Commission priority: provider's custom % → provider's plan % → default %.</p>
        <div class="inline-form">
          <div class="field"><label for="set-comm">Default commission %</label><input id="set-comm" type="number" min="0" max="100" step="0.5" [(ngModel)]="s.defaultCommissionPercent" /></div>
          <div class="field"><label for="set-hold">Online payment hold (minutes)</label><input id="set-hold" type="number" min="1" [(ngModel)]="s.pendingPaymentHoldMinutes" /></div>
          <button class="btn primary" (click)="saveSettings(s)">Save settings</button>
        </div>
      </div>
    }

    @if (loaded() && !hasFree('Provider')) {
      <div class="alert warn">⚠ There is no free provider plan, so new providers start without a plan. Edit the plan that should be free (e.g. "Free"), tick <strong>Free plan</strong> and save.</div>
    }
    @if (loaded() && !hasFree('User')) {
      <div class="alert info">No free user membership: new users don't get a free trial. Create one with <strong>Free plan</strong> ticked under User memberships if you want one.</div>
    }
    <div class="tabs" role="tablist">
      <button role="tab" [attr.aria-selected]="audience() === 'Provider'" [class.active]="audience() === 'Provider'" (click)="audience.set('Provider')">🏢 Provider plans</button>
      <button role="tab" [attr.aria-selected]="audience() === 'User'" [class.active]="audience() === 'User'" (click)="audience.set('User')">👤 User memberships</button>
    </div>

    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead>
            <tr>
              <th>Plan</th><th>Monthly price by country</th>
              @if (audience() === 'Provider') { <th>Facilities</th><th>Commission</th> } @else { <th>Benefits</th> }
              <th>{{ audience() === 'Provider' ? 'Providers' : 'Members' }}</th><th>Active</th><th></th>
            </tr>
          </thead>
          <tbody>
            @for (p of shown(); track p.id) {
              <tr>
                <td><strong>{{ p.name }}</strong><div class="small muted">{{ p.features }}</div></td>
                <td>
                  @if (p.isFree) {
                    <span class="badge cyan">Free everywhere</span>
                    @if (p.activeDays) { <div class="small muted">{{ p.activeDays }}-day free trial</div> }
                  } @else {
                    @if (p.needsRupeePrice) {
                      <div class="small" style="color:var(--red)">⚠ Set the rupee price (Edit)</div>
                    } @else {
                      <div class="strong">{{ p.monthlyPrice | money: 'INR' }} <span class="small muted">India price{{ p.activeDays ? ' · ' + p.activeDays + ' days' : '' }}</span></div>
                    }
                    @for (x of p.prices; track x.countryId) {
                      @if (x.currencyCode !== 'INR') {
                        <span class="chip" [title]="x.country + (x.isCustom ? ' (custom price)' : ' (converted)')">{{ x.countryCode }} · {{ x.monthlyPrice | money: x.currencyCode }}{{ x.isCustom ? ' ✎' : '' }}</span>
                      }
                    }
                    @for (x of p.missingRates ?? []; track x.countryId) {
                      <span class="chip" style="color:var(--red)" [title]="x.country + ': no exchange rate for ' + x.currencyCode + ' yet, so this plan is not offered there. Press Edit → Refresh live rates, or set a fixed rate in Countries & Cities.'">{{ x.countryCode }} · no rate yet</span>
                    }
                  }
                </td>
                @if (audience() === 'Provider') {
                  <td>{{ p.maxFacilities || 'Unlimited' }}</td>
                  <td>{{ p.commissionPercent }}%</td>
                } @else {
                  <td class="small">
                    @if (p.bookingDiscountPercent) { <div>{{ p.bookingDiscountPercent }}% off bookings</div> }
                    @if (p.bookAheadDays) { <div>Book {{ p.bookAheadDays }} days ahead</div> }
                    @if (p.freeLateCancellation) { <div>Free late cancellation</div> }
                  </td>
                }
                <td>{{ p.subscribers }}</td>
                <td><span class="badge" [class.cyan]="p.isActive" [class.red]="!p.isActive">{{ p.isActive ? 'Yes' : 'No' }}</span></td>
                <td class="nowrap">
                  <button class="btn xs outline" (click)="edit(p)">Edit</button>
                  <button class="btn xs danger-outline" [disabled]="deleting() === p.id"
                    [title]="p.subscribers ? 'Has subscribers: move them first or untick Active' : 'Delete this plan'"
                    (click)="remove(p)">{{ deleting() === p.id ? '…' : 'Delete' }}</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="muted center">{{ loaded() ? 'No plans yet.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (form(); as f) {
      <div class="modal-backdrop" (click)="form.set(null)">
        <div class="modal wide" role="dialog" aria-modal="true" (click)="$event.stopPropagation()">
          <div class="modal-head">
            <h2>{{ f.id ? 'Edit' : 'New' }} {{ f.audience === 'Provider' ? 'provider plan' : 'user membership' }}</h2>
            <button class="x-btn" aria-label="Close" (click)="form.set(null)">×</button>
          </div>
          <div class="form-grid">
            <div class="field"><label for="pl-name">Name</label><input id="pl-name" [(ngModel)]="f.name" /></div>
            <div class="field"><label class="check"><input type="checkbox" [(ngModel)]="f.isFree" /> Free plan (offered in every country)</label></div>
            <div class="field">
              <label for="pl-days">Plan active for (days)</label>
              <input id="pl-days" type="number" min="0" max="3650" step="1" [(ngModel)]="f.activeDays" placeholder="0 = no end" />
              <span class="small muted">
                @if (f.isFree) {
                  Free trial length. It starts automatically when a {{ f.audience === 'Provider' ? 'provider registers' : 'user signs up' }} and can be used once. 0 = never ends.
                } @else {
                  Each activation or renewal adds this many days. 0 = never ends.
                }
              </span>
            </div>
          </div>
          @if (looksFreeButPaid(f)) {
            <div class="alert warn">This plan is named "{{ f.name }}" but <strong>Free plan</strong> is not ticked, so it is treated as a paid plan with no price. Tick <strong>Free plan</strong> if it should be free.</div>
          }

          @if (!f.isFree) {
            <div class="form-grid">
              <div class="field">
                <label for="pl-inr">Monthly price in rupees (₹ INR)</label>
                <input id="pl-inr" type="number" min="1" step="1" [(ngModel)]="f.monthlyPrice" placeholder="e.g. 999" />
              </div>
            </div>

            <div class="btn-row" style="justify-content:space-between">
              <h3>What each country pays</h3>
              <button type="button" class="btn outline sm" [disabled]="refreshing()" (click)="refreshRates()">{{ refreshing() ? 'Updating…' : '↻ Refresh live rates' }}</button>
            </div>
            <p class="small muted">Converted automatically from the rupee price with today's exchange rates and rounded to a whole number.
              Type a custom price only if you want a different price in one country.</p>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Country</th><th>Exchange rate</th><th>Monthly price</th><th>Custom price (optional)</th></tr></thead>
                <tbody>
                  @for (c of countries(); track c.id) {
                    <tr>
                      <td>{{ c.name }}@if (!c.isActive) { <span class="small muted"> · off</span> }</td>
                      <td class="small">
                        @if (c.currencyCode === 'INR') { — }
                        @else if (rate(c)) { 1 {{ c.currencyCode }} = ₹{{ rate(c) | number: '1.0-2' }} <span class="muted">· {{ c.inrPerUnit ? 'fixed' : 'live' }}</span> }
                        @else { <span style="color:var(--red)">no rate yet</span> }
                      </td>
                      <td class="strong">
                        @if (priceFor(f, c); as price) { {{ price | money: c.currencyCode }} @if (f.priceBy[c.id]) { <span class="small muted">(custom)</span> } }
                        @else if (!(f.monthlyPrice > 0)) { <span class="small muted">Enter the rupee price above</span> }
                        @else { <span class="small" style="color:var(--red)">No rate yet: press Refresh live rates</span> }
                      </td>
                      <td>
                        @if (c.currencyCode !== 'INR') {
                          <input type="number" min="0" step="0.01" [(ngModel)]="f.priceBy[c.id]" [attr.aria-label]="'Custom price for ' + c.name" placeholder="Auto" style="max-width:140px" />
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            <p class="small muted">Live rates refresh every 12 hours{{ ratesUpdated() ? ' (last: ' + (ratesUpdated() | date: 'd MMM, h:mm a') + ')' : '' }}.
              <a href="https://www.exchangerate-api.com" target="_blank" rel="noopener">Rates By Exchange Rate API</a>.
              To fix a rate yourself, edit the country in Countries &amp; Cities.</p>
          }

          <h3>{{ f.audience === 'Provider' ? 'Provider terms' : 'Member benefits' }}</h3>
          <div class="form-grid">
            @if (f.audience === 'Provider') {
              <div class="field"><label for="pl-comm">Commission %</label><input id="pl-comm" type="number" min="0" max="100" step="0.5" [(ngModel)]="f.commissionPercent" /></div>
              <div class="field"><label for="pl-max">Max facilities (0 = unlimited)</label><input id="pl-max" type="number" min="0" [(ngModel)]="f.maxFacilities" /></div>
            } @else {
              <div class="field"><label for="pl-disc">Discount on every booking %</label><input id="pl-disc" type="number" min="0" max="100" step="0.5" [(ngModel)]="f.bookingDiscountPercent" /></div>
              <div class="field"><label for="pl-ahead">Book this many days ahead (0 = standard 14)</label><input id="pl-ahead" type="number" min="0" max="365" [(ngModel)]="f.bookAheadDays" /></div>
              <div class="field"><label class="check"><input type="checkbox" [(ngModel)]="f.freeLateCancellation" /> Free late cancellation</label></div>
            }
            <div class="field full"><label for="pl-feat">Features shown to customers (comma separated)</label><input id="pl-feat" [(ngModel)]="f.features" /></div>
          </div>
          <label class="check mb"><input type="checkbox" [(ngModel)]="f.isActive" /> Active</label>
          <div><button class="btn primary" [disabled]="!f.name || busy()" (click)="save(f)">{{ busy() ? 'Saving…' : 'Save' }}</button></div>
        </div>
      </div>
    }
  `,
})
export class AdminSubscriptionsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  plans = signal<any[]>([]);
  countries = signal<Country[]>([]);
  settings = signal<any>(null);
  form = signal<any>(null);
  audience = signal<Audience>('Provider');
  loaded = signal(false);
  busy = signal(false);

  shown = computed(() => this.plans().filter((p) => p.audience === this.audience()));

  /** A plan called "Free…" that is not ticked as free and has no price: almost certainly a mistake. */
  looksFreeButPaid(f: any): boolean {
    return !f.isFree && !(Number(f.monthlyPrice) > 0) && /free/i.test(f.name || '');
  }

  hasFree(audience: Audience): boolean {
    return this.plans().some((p) => p.audience === audience && p.isFree);
  }

  ngOnInit(): void {
    this.load();
    this.api.get('/admin/settings').subscribe({ next: (r) => this.settings.set(r), error: () => {} });
    this.loadCountries();
  }

  load(): void {
    this.api.get<any[]>('/admin/plans').subscribe({
      next: (r) => {
        this.plans.set(r);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  /** Rupees for one unit of the country's currency: fixed by the admin, else live (null = none yet). */
  rate(c: Country): number | null {
    if (c.currencyCode === 'INR') return 1;
    if (c.inrPerUnit && c.inrPerUnit > 0) return c.inrPerUnit;
    return c.autoInrPerUnit && c.autoInrPerUnit > 0 ? c.autoInrPerUnit : null;
  }

  refreshing = signal(false);
  ratesUpdated = computed(() => {
    const times = this.countries().map((c) => c.autoRateUpdatedAt).filter((t): t is string => !!t).sort();
    return times.length ? new Date(times[times.length - 1] + (times[times.length - 1].endsWith('Z') ? '' : 'Z')) : null;
  });

  private loadCountries(): void {
    this.api.get<Country[]>('/locations/countries', { all: true }).subscribe({ next: (r) => this.countries.set(r), error: () => {} });
  }

  refreshRates(): void {
    this.refreshing.set(true);
    this.api.post<{ updated: number }>('/admin/exchange-rates/refresh').subscribe({
      next: (r) => {
        this.refreshing.set(false);
        this.toast.success(`Live rates updated for ${r.updated} countries.`);
        this.loadCountries();
        this.load();
      },
      error: (e) => {
        this.refreshing.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  deleting = signal<number | null>(null);

  /** Deletes a plan (POST). The server refuses while anyone is on it or has requested it. */
  remove(p: any): void {
    if (p.subscribers > 0) {
      this.toast.error(`${p.name} has ${p.subscribers} subscriber(s). Move them to another plan first, or untick Active to stop offering it.`);
      return;
    }
    if (!confirm(`Delete the ${p.name} plan permanently? This cannot be undone.`)) return;
    this.deleting.set(p.id);
    this.api.post(`/admin/plans/${p.id}/delete`).subscribe({
      next: () => {
        this.deleting.set(null);
        this.toast.success(`${p.name} deleted.`);
        this.load();
      },
      error: (e) => {
        this.deleting.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }

  /** Same rule as the server: custom price, else the rupee price converted and rounded to a whole number. */
  priceFor(f: any, c: Country): number | null {
    const custom = Number(f.priceBy[c.id]);
    if (c.currencyCode !== 'INR' && custom > 0) return custom;
    const inr = Number(f.monthlyPrice);
    const r = this.rate(c);
    if (!(inr > 0) || !r) return null;
    return r === 1 ? inr : Math.max(1, Math.round(inr / r));
  }

  openNew(): void {
    this.form.set({
      audience: this.audience(), name: '', isFree: false, monthlyPrice: null, activeDays: 30, priceBy: {} as Record<number, number | null>,
      maxFacilities: 0, commissionPercent: 10, bookingDiscountPercent: 10, bookAheadDays: 30, freeLateCancellation: false,
      features: '', isActive: true,
    });
  }

  edit(p: any): void {
    const priceBy: Record<number, number | null> = {};
    for (const x of p.customPrices) priceBy[x.countryId] = x.monthlyPrice;
    this.form.set({ ...p, monthlyPrice: p.isFree ? null : p.monthlyPrice, priceBy });
  }

  save(f: any): void {
    const prices = Object.entries(f.priceBy as Record<string, number | string | null>)
      .filter(([, v]) => v !== null && v !== '' && Number(v) > 0)
      .map(([countryId, v]) => ({ countryId: Number(countryId), monthlyPrice: Number(v) }));
    const body = {
      name: f.name, audience: f.audience, isFree: !!f.isFree, monthlyPrice: Number(f.monthlyPrice) || 0, prices,
      maxFacilities: Number(f.maxFacilities) || 0, commissionPercent: Number(f.commissionPercent) || 0,
      bookingDiscountPercent: Number(f.bookingDiscountPercent) || 0, bookAheadDays: Number(f.bookAheadDays) || 0,
      freeLateCancellation: !!f.freeLateCancellation, features: f.features, isActive: !!f.isActive,
      activeDays: Math.max(0, Math.floor(Number(f.activeDays) || 0)),
    };
    this.busy.set(true);
    const req = f.id ? this.api.post(`/admin/plans/${f.id}`, body) : this.api.post('/admin/plans', body);
    req.subscribe({
      next: () => {
        this.busy.set(false);
        this.toast.success('Plan saved.');
        this.form.set(null);
        this.load();
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  saveSettings(s: any): void {
    this.api.post('/admin/settings', s).subscribe({
      next: (r) => {
        this.settings.set(r);
        this.toast.success('Settings saved.');
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

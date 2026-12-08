import { DatePipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { Country, NamedItem } from '../core/models';
import { ToastService } from '../core/toast.service';

/** One saved setting (service × place) from GET /admin/service-rules/all. */
interface SavedRule {
  id: number;
  categoryId: number;
  countryId: number;
  stateId: number | null;
  cityId: number | null;
  isEnabled: boolean;
  updatedAt: string;
  categoryName: string;
  categoryIcon: string;
  categoryActive: boolean;
  country: string;
  state: string | null;
  city: string | null;
  level: 'country' | 'state' | 'city';
  venues: number;
}

interface ServiceRow {
  id: number;
  name: string;
  icon: string;
  globallyActive: boolean;
  /** this place's own switch; null = follows the parent place */
  rule: boolean | null;
  enabled: boolean;
  decidedBy: 'default' | 'country' | 'state' | 'city';
  parentEnabled: boolean;
  venues: number;
}

/**
 * Super Admin: switch each service on/off per country, state or city.
 * The most specific switch wins (city → state → country); "Follow" removes this place's own switch.
 */
@Component({
  selector: 'app-admin-service-areas',
  imports: [FormsModule, DatePipe],
  template: `
    <div class="page-head">
      <div>
        <h1>Services by location</h1>
        <p class="muted">Choose a country, and optionally a state and city, then switch each service on or off there.
          A city setting overrides its state, and a state setting overrides its country. Turning a service off hides those venues from customers
          and stops new providers offering it there; existing bookings still go ahead.</p>
      </div>
    </div>

    <div class="card">
      <div class="form-grid">
        <div class="field">
          <label for="sa-country">Country</label>
          <select id="sa-country" [ngModel]="countryId()" (ngModelChange)="pickCountry($event)">
            <option [ngValue]="null">Select country</option>
            @for (c of countries(); track c.id) { <option [ngValue]="c.id">{{ c.name }}{{ c.isActive ? '' : ' (off)' }}</option> }
          </select>
        </div>
        <div class="field">
          <label for="sa-state">State / Province</label>
          <select id="sa-state" [ngModel]="stateId()" (ngModelChange)="pickState($event)" [disabled]="!countryId()">
            <option [ngValue]="null">Whole country</option>
            @for (s of states(); track s.id) { <option [ngValue]="s.id">{{ s.name }}{{ s.isActive === false ? ' (off)' : '' }}</option> }
          </select>
        </div>
        <div class="field">
          <label for="sa-city">City</label>
          <select id="sa-city" [ngModel]="cityId()" (ngModelChange)="pickCity($event)" [disabled]="!stateId()">
            <option [ngValue]="null">Whole state</option>
            @for (c of cities(); track c.id) { <option [ngValue]="c.id">{{ c.name }}{{ c.isActive === false ? ' (off)' : '' }}</option> }
          </select>
        </div>
      </div>
      @if (placeOff()) {
        <div class="alert warn">⚠ This place itself is switched off under Countries &amp; Cities, so no venue here is visible whatever the services say.</div>
      }
    </div>

    @if (countryId()) {
      <div class="card flush mt">
        <div style="padding:14px 16px" class="strong">Services in {{ placeName() }}</div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Service</th><th>Status here</th><th>Venues here</th><th>Setting for {{ levelName() }}</th></tr></thead>
            <tbody>
              @if (loading()) {
                <tr><td colspan="4" class="muted center">Loading…</td></tr>
              } @else {
                @for (r of rows(); track r.id) {
                  <tr>
                    <td><strong>{{ r.icon }} {{ r.name }}</strong>
                      @if (!r.globallyActive) { <div class="small" style="color:var(--red)">Category is turned off everywhere (Categories page)</div> }
                    </td>
                    <td>
                      <span class="badge" [class.cyan]="r.enabled" [class.red]="!r.enabled">{{ r.enabled ? 'On' : 'Off' }}</span>
                      <div class="small muted">{{ explain(r) }}</div>
                    </td>
                    <td>{{ r.venues }}</td>
                    <td>
                      <div class="btn-row" role="group" [attr.aria-label]="'Setting for ' + r.name">
                        <button class="btn xs" [class.primary]="r.rule === null" [class.outline]="r.rule !== null" [disabled]="busy() === r.id"
                          [attr.aria-pressed]="r.rule === null" (click)="set(r, null)"
                          [title]="'Use the ' + parentName() + ' setting (' + (r.parentEnabled ? 'on' : 'off') + ')'">Follow {{ parentName() }}</button>
                        <button class="btn xs" [class.primary]="r.rule === true" [class.outline]="r.rule !== true" [disabled]="busy() === r.id"
                          [attr.aria-pressed]="r.rule === true" (click)="set(r, true)">On</button>
                        <button class="btn xs" [class.danger]="r.rule === false" [class.danger-outline]="r.rule !== false" [disabled]="busy() === r.id"
                          [attr.aria-pressed]="r.rule === false" (click)="set(r, false)">Off</button>
                      </div>
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="4" class="muted center">No services yet.</td></tr>
                }
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else {
      <p class="muted mt">Select a country to see its services.</p>
    }

    <!-- every saved setting in one list: switch it on/off here, or delete it so the place follows its state / country again -->
    <div class="card flush mt">
      <div class="rules-head">
        <div>
          <h3>Saved location settings</h3>
          <p class="small muted">{{ saved().length }} setting(s) · {{ offCount() }} stopped. Delete a setting and that place follows its state / country again (on by default).</p>
        </div>
        <input class="rules-search" type="search" placeholder="Search service or place" aria-label="Search saved settings"
          [ngModel]="query()" (ngModelChange)="query.set($event)">
      </div>
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Service</th><th>Place</th><th>Level</th><th>Venues</th><th>Status</th><th>Updated</th><th></th></tr></thead>
          <tbody>
            @if (savedLoading()) {
              <tr><td colspan="7" class="muted center">Loading…</td></tr>
            } @else {
              @for (s of filtered(); track s.id) {
                <tr [class.row-off]="!s.isEnabled">
                  <td><strong>{{ s.categoryIcon }} {{ s.categoryName }}</strong>
                    @if (!s.categoryActive) { <div class="small" style="color:var(--red)">Turned off everywhere (Categories)</div> }
                  </td>
                  <td>
                    <button type="button" class="link-btn" (click)="openPlace(s)" title="Show all services in this place">{{ placeOf(s) }}</button>
                  </td>
                  <td><span class="badge">{{ s.level }}</span></td>
                  <td>{{ s.venues }}</td>
                  <td class="nowrap">
                    <button type="button" class="switch" role="switch" [attr.aria-checked]="s.isEnabled" [disabled]="savedBusy() === s.id"
                      [attr.aria-label]="s.categoryName + ' in ' + placeOf(s)" (click)="toggle(s)">
                      <span class="switch-knob"></span>
                    </button>
                    <span class="small strong switch-label" [style.color]="s.isEnabled ? 'var(--cyan)' : 'var(--red)'">{{ s.isEnabled ? 'On' : 'Stopped' }}</span>
                  </td>
                  <td class="small muted nowrap">{{ s.updatedAt | date: 'dd MMM yyyy' }}</td>
                  <td class="right">
                    <button type="button" class="btn xs danger-outline" [disabled]="savedBusy() === s.id" (click)="remove(s)">Delete</button>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="muted center">{{ saved().length ? 'Nothing matches your search.' : 'No location settings yet: every service is on everywhere. Pick a place above to add one.' }}</td></tr>
              }
            }
          </tbody>
        </table>
      </div>
    </div>
  `,
})
export class AdminServiceAreasPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  countries = signal<Country[]>([]);
  states = signal<NamedItem[]>([]);
  cities = signal<NamedItem[]>([]);
  countryId = signal<number | null>(null);
  stateId = signal<number | null>(null);
  cityId = signal<number | null>(null);
  rows = signal<ServiceRow[]>([]);
  loading = signal(false);
  busy = signal<number | null>(null);

  saved = signal<SavedRule[]>([]);
  savedLoading = signal(false);
  savedBusy = signal<number | null>(null);
  query = signal('');
  offCount = computed(() => this.saved().filter((s) => !s.isEnabled).length);
  filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return q ? this.saved().filter((s) => (s.categoryName + ' ' + this.placeOf(s)).toLowerCase().includes(q)) : this.saved();
  });

  private country = computed(() => this.countries().find((c) => c.id === this.countryId()) ?? null);
  private state = computed(() => this.states().find((s) => s.id === this.stateId()) ?? null);
  private city = computed(() => this.cities().find((c) => c.id === this.cityId()) ?? null);

  placeName = computed(() => [this.city()?.name, this.state()?.name, this.country()?.name].filter(Boolean).join(', '));
  levelName = computed(() => this.city()?.name ?? this.state()?.name ?? this.country()?.name ?? '');
  parentName = computed(() => (this.cityId() ? 'state' : this.stateId() ? 'country' : 'default'));
  placeOff = computed(() => this.country()?.isActive === false || this.state()?.isActive === false || this.city()?.isActive === false);

  ngOnInit(): void {
    this.api.get<Country[]>('/locations/countries', { all: true }).subscribe({
      next: (r) => this.countries.set(r),
      error: (e) => this.toast.error(errMsg(e)),
    });
    this.loadSaved();
  }

  loadSaved(): void {
    this.savedLoading.set(true);
    this.api.get<SavedRule[]>('/admin/service-rules/all').subscribe({
      next: (r) => {
        this.saved.set(r);
        this.savedLoading.set(false);
      },
      error: (e) => {
        this.savedLoading.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  placeOf(s: SavedRule): string {
    return [s.city, s.state, s.country].filter(Boolean).join(', ');
  }

  private parentOf(s: SavedRule): string {
    return s.level === 'city' ? 'state' : s.level === 'state' ? 'country' : 'default (on)';
  }

  toggle(s: SavedRule): void {
    if (s.isEnabled && s.venues > 0 &&
        !confirm(`Stop ${s.categoryName} in ${this.placeOf(s)}? ${s.venues} venue(s) will be hidden from customers. Existing bookings still go ahead.`)) return;
    this.savedBusy.set(s.id);
    this.api.post<{ id: number; isEnabled: boolean }>(`/admin/service-rules/${s.id}/toggle`, {}).subscribe({
      next: (r) => {
        this.savedBusy.set(null);
        this.saved.update((list) => list.map((x) => (x.id === s.id ? { ...x, isEnabled: r.isEnabled, updatedAt: new Date().toISOString() } : x)));
        this.toast.success(`${s.categoryName} ${r.isEnabled ? 'is on again' : 'stopped'} in ${this.placeOf(s)}.`);
        if (this.countryId() === s.countryId) this.load();
      },
      error: (e) => {
        this.savedBusy.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }

  remove(s: SavedRule): void {
    if (!confirm(`Delete the ${s.categoryName} setting for ${this.placeOf(s)}? This place will then follow its ${this.parentOf(s)} setting.`)) return;
    this.savedBusy.set(s.id);
    this.api.post(`/admin/service-rules/${s.id}/delete`, {}).subscribe({
      next: () => {
        this.savedBusy.set(null);
        this.saved.update((list) => list.filter((x) => x.id !== s.id));
        this.toast.success(`Deleted: ${s.categoryName} in ${this.placeOf(s)} now follows the ${this.parentOf(s)} setting.`);
        if (this.countryId() === s.countryId) this.load();
      },
      error: (e) => {
        this.savedBusy.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }

  /** Jumps the picker above to this setting's place. */
  openPlace(s: SavedRule): void {
    this.pickCountry(s.countryId);
    if (s.stateId) {
      this.pickState(s.stateId);
      if (s.cityId) this.pickCity(s.cityId);
    }
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  pickCountry(id: number | null): void {
    this.countryId.set(id);
    this.stateId.set(null);
    this.cityId.set(null);
    this.states.set([]);
    this.cities.set([]);
    if (id) this.api.get<NamedItem[]>(`/locations/countries/${id}/states`, { all: true }).subscribe((r) => this.states.set(r));
    this.load();
  }

  pickState(id: number | null): void {
    this.stateId.set(id);
    this.cityId.set(null);
    this.cities.set([]);
    if (id) this.api.get<NamedItem[]>(`/locations/states/${id}/cities`, { all: true }).subscribe((r) => this.cities.set(r));
    this.load();
  }

  pickCity(id: number | null): void {
    this.cityId.set(id);
    this.load();
  }

  load(): void {
    const countryId = this.countryId();
    if (!countryId) {
      this.rows.set([]);
      return;
    }
    this.loading.set(true);
    // the request carries the place it was made for, so a slow answer for an older choice is ignored
    const key = `${countryId}/${this.stateId()}/${this.cityId()}`;
    this.api.get<ServiceRow[]>('/admin/service-rules', { countryId, stateId: this.stateId(), cityId: this.cityId() }).subscribe({
      next: (r) => {
        if (key !== `${this.countryId()}/${this.stateId()}/${this.cityId()}`) return;
        this.rows.set(r);
        this.loading.set(false);
      },
      error: (e) => {
        this.loading.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  explain(r: ServiceRow): string {
    if (r.decidedBy === 'default') return 'No setting anywhere (on by default)';
    const here = (this.cityId() && r.decidedBy === 'city') || (!this.cityId() && this.stateId() && r.decidedBy === 'state') || (!this.stateId() && r.decidedBy === 'country');
    return here ? 'Set for this place' : `From the ${r.decidedBy} setting`;
  }

  set(r: ServiceRow, isEnabled: boolean | null): void {
    if (r.rule === isEnabled) return;
    if (isEnabled === false && r.venues > 0 &&
        !confirm(`Turn ${r.name} off in ${this.levelName()}? ${r.venues} venue(s) will be hidden from customers. Existing bookings still go ahead.`)) return;
    this.busy.set(r.id);
    this.api.post('/admin/service-rules', {
      categoryId: r.id, countryId: this.countryId(), stateId: this.stateId(), cityId: this.cityId(), isEnabled,
    }).subscribe({
      next: () => {
        this.busy.set(null);
        this.toast.success(`${r.name}: ${isEnabled === null ? 'follows ' + this.parentName() : isEnabled ? 'on' : 'off'} in ${this.levelName()}.`);
        this.load();
        this.loadSaved();
      },
      error: (e) => {
        this.busy.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }
}

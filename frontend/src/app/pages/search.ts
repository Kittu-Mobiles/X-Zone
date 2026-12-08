import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { ApiService, errMsg } from '../core/api.service';
import { Category } from '../core/models';
import { ToastService } from '../core/toast.service';
import { LocationPicker } from '../shared/location-picker';
import { CourtCard } from '../shared/court-card';

/** ask = waiting for the user to pick, locating = asking the browser for the position. */
type Mode = 'ask' | 'locating' | 'near' | 'any';
const MODE_KEY = 'xz.searchMode';

@Component({
  selector: 'app-search',
  imports: [FormsModule, LocationPicker, CourtCard],
  template: `
    <div class="container page">
      <div class="page-head">
        <div>
          <h1>Find a place to book</h1>
          @if (mode() === 'near' || mode() === 'any') {
            <p class="muted" style="margin-bottom:6px">{{ results().length }} {{ categoryName() ? categoryName() + ' ' : '' }}option{{ results().length === 1 ? '' : 's' }} found</p>
            <div class="mode-bar">
              @if (mode() === 'near') {
                <span>📍 Near you{{ radiusKm() ? ' · within ' + radiusKm() + ' km first' : ' · nearest first' }}</span>
              } @else {
                <span>🌍 Showing everywhere</span>
              }
              <button class="btn xs outline" (click)="mode.set('ask')">Change</button>
            </div>
          }
        </div>
        <div class="btn-row">
          <select [(ngModel)]="sort" (ngModelChange)="search()" style="width:auto">
            <option value="">Sort: Recommended</option>
            <option value="rating">Top rated</option>
            <option value="price">Lowest price</option>
            <option value="distance" [disabled]="lat === null">Nearest</option>
            <option value="name">Name</option>
          </select>
        </div>
      </div>

      <div class="search-layout">
        <aside class="card filters">
          <div class="field">
            <label>Search</label>
            <input [(ngModel)]="q" (keyup.enter)="search()" placeholder="Court, venue, area…" />
          </div>
          <div class="field">
            <label>Service / category</label>
            <select [(ngModel)]="categoryId" (ngModelChange)="search()">
              <option [ngValue]="null">All categories</option>
              @for (c of categories(); track c.id) {
                <option [ngValue]="c.id">{{ c.icon }} {{ c.name }}</option>
              }
            </select>
          </div>
          <app-location-picker [stacked]="true" [(countryId)]="countryId" [(stateId)]="stateId" [(cityId)]="cityId" [(areaId)]="areaId" />

          <div class="field">
            <label>Nearby</label>
            @if (lat === null) {
              <button class="btn outline sm" type="button" (click)="chooseNear()">📍 Use my location</button>
            } @else {
              <div class="btn-row">
                <select [ngModel]="radiusKm()" (ngModelChange)="setRadius($event)" style="flex:1">
                  <option [ngValue]="5">Within 5 km first</option>
                  <option [ngValue]="10">Within 10 km first</option>
                  <option [ngValue]="25">Within 25 km first</option>
                  <option [ngValue]="100">Within 100 km first</option>
                  <option [ngValue]="null">Nearest first, any distance</option>
                </select>
                <button class="btn xs danger-outline" type="button" title="Stop using my location" (click)="chooseAnywhere()">✕</button>
              </div>
            }
          </div>

          <div class="btn-row">
            <button class="btn primary" style="flex:1" (click)="search()">Apply filters</button>
            <button class="btn outline" (click)="reset()">Reset</button>
          </div>
        </aside>

        <section>
          @if (mode() === 'locating') {
            <div class="loading">📍 Finding your location…</div>
          } @else if (mode() === 'ask') {
            <div class="loading">Choose where to search…</div>
          } @else if (loading()) {
            <div class="loading">Loading…</div>
          } @else if (!results().length) {
            <div class="card empty">
              <div class="big">🔍</div>
              <p>Nothing matches these filters. Try another city or category.</p>
            </div>
          } @else if (mode() === 'near' && radiusKm()) {
            @if (nearby().length) {
              <h2 class="group-title">📍 Near you <span class="small muted">· within {{ radiusKm() }} km · {{ nearby().length }}</span></h2>
              <div class="grid g3">
                @for (c of nearby(); track c.id) { <app-court-card [court]="c" /> }
              </div>
              @if (further().length) {
                <h2 class="group-title mt-lg">🌍 More options further away <span class="small muted">· {{ further().length }}</span></h2>
                <div class="grid g3">
                  @for (c of further(); track c.id) { <app-court-card [court]="c" /> }
                </div>
              }
            } @else {
              <div class="alert warn mb">
                No {{ categoryName() || '' }} options within {{ radiusKm() }} km of you yet — showing all options, nearest first.
              </div>
              <div class="grid g3">
                @for (c of results(); track c.id) { <app-court-card [court]="c" /> }
              </div>
            }
          } @else {
            <div class="grid g3">
              @for (c of results(); track c.id) { <app-court-card [court]="c" /> }
            </div>
          }
        </section>
      </div>
    </div>

    @if (mode() === 'ask') {
      <div class="modal-backdrop">
        <div class="modal" role="dialog" aria-modal="true" aria-labelledby="where-title">
          <h2 id="where-title">Where do you want to play?</h2>
          <p class="muted">Pick how we should show {{ categoryLabel() || 'places' }}.</p>
          <div class="choice-grid">
            <button class="choice" (click)="chooseNear()">
              <span class="ci">📍</span>
              <strong>Near my location</strong>
              <span class="small muted">Closest options first. If nothing is close by, you'll see everything.</span>
            </button>
            <button class="choice" (click)="chooseAnywhere()">
              <span class="ci">🌍</span>
              <strong>Anywhere</strong>
              <span class="small muted">Browse all options and filter by country, city or area.</span>
            </button>
          </div>
        </div>
      </div>
    }
  `,
})
export class SearchPage implements OnInit {
  api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private toast = inject(ToastService);

  categories = signal<Category[]>([]);
  results = signal<any[]>([]);
  loading = signal(false);
  mode = signal<Mode>('ask');

  q = '';
  categoryId: number | null = null;
  /** Category the current results were loaded for (e.g. "Badminton Court"). */
  private shownCategoryId = signal<number | null>(null);
  categoryName = computed(() => this.categories().find((c) => c.id === this.shownCategoryId())?.name ?? '');
  private wantedCategoryId = signal<number | null>(null);
  categoryLabel = computed(() => {
    const c = this.categories().find((x) => x.id === this.wantedCategoryId());
    return c ? `${c.icon} ${c.name} options` : '';
  });
  countryId: number | null = null;
  stateId: number | null = null;
  cityId: number | null = null;
  areaId: number | null = null;
  lat: number | null = null;
  lng: number | null = null;
  radiusKm = signal<number | null>(25);
  sort = '';

  /** Near mode: results are loaded nearest first, then split into "within radius" and "further away". */
  nearby = computed(() => {
    const r = this.radiusKm();
    return this.results().filter((c) => r === null || (c.distanceKm ?? Infinity) <= r);
  });
  further = computed(() => {
    const r = this.radiusKm();
    return r === null ? [] : this.results().filter((c) => (c.distanceKm ?? Infinity) > r);
  });

  ngOnInit(): void {
    this.api.get<Category[]>('/categories').subscribe((r) => this.categories.set(r));
    const qp = this.route.snapshot.queryParamMap;
    const n = (k: string) => (qp.get(k) ? Number(qp.get(k)) : null);
    this.q = qp.get('q') || '';
    this.categoryId = n('categoryId');
    this.wantedCategoryId.set(this.categoryId);
    this.countryId = n('countryId');
    this.stateId = n('stateId');
    this.cityId = n('cityId');
    this.areaId = n('areaId');

    // "Near me" on the home page, or the user's earlier choice in this visit; otherwise ask.
    const saved = this.readMode();
    if (qp.get('near') || saved === 'near') this.chooseNear();
    else if (saved === 'any') this.chooseAnywhere();
    else this.mode.set('ask');
  }

  chooseNear(): void {
    if (!navigator.geolocation) {
      this.toast.error('Your browser cannot share its location. Showing everywhere.');
      this.chooseAnywhere();
      return;
    }
    this.mode.set('locating');
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        this.lat = pos.coords.latitude;
        this.lng = pos.coords.longitude;
        this.sort = 'distance';
        this.saveMode('near');
        this.mode.set('near');
        this.search();
      },
      () => {
        this.toast.error('Location permission denied. Showing everywhere.');
        this.chooseAnywhere();
      },
      { timeout: 10000, maximumAge: 5 * 60 * 1000 },
    );
  }

  chooseAnywhere(): void {
    this.lat = this.lng = null;
    if (this.sort === 'distance') this.sort = '';
    this.saveMode('any');
    this.mode.set('any');
    this.search();
  }

  setRadius(km: number | null): void {
    this.radiusKm.set(km); // only regroups the loaded results, no new request needed
  }

  reset(): void {
    this.q = '';
    this.categoryId = this.countryId = this.stateId = this.cityId = this.areaId = null;
    this.search();
  }

  search(): void {
    if (this.mode() === 'ask' || this.mode() === 'locating') return;
    this.loading.set(true);
    // No radius filter on the server: near mode gets everything nearest first and groups it here,
    // so when nothing is close by the user still sees all options.
    const params = {
      q: this.q,
      categoryId: this.categoryId,
      countryId: this.countryId,
      stateId: this.stateId,
      cityId: this.cityId,
      areaId: this.areaId,
      lat: this.lat,
      lng: this.lng,
      sort: this.sort,
    };
    this.router.navigate([], {
      queryParams: { q: this.q || null, categoryId: this.categoryId, countryId: this.countryId, stateId: this.stateId, cityId: this.cityId, areaId: this.areaId },
      replaceUrl: true,
    });
    const cat = this.categoryId;
    this.wantedCategoryId.set(cat);
    // one result per bookable court / ground / table (not per venue)
    this.api.get<any[]>('/facilities', params).subscribe({
      next: (r) => {
        this.results.set(r);
        this.shownCategoryId.set(cat);
        this.loading.set(false);
      },
      error: (e) => {
        this.loading.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  private readMode(): string | null {
    try {
      return sessionStorage.getItem(MODE_KEY);
    } catch {
      return null;
    }
  }

  private saveMode(m: 'near' | 'any'): void {
    try {
      sessionStorage.setItem(MODE_KEY, m);
    } catch {
      /* private mode etc. - the question is simply asked again next time */
    }
  }
}

import { Component, OnInit, inject, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { Country, NamedItem } from '../core/models';
import { ToastService } from '../core/toast.service';

type Level = 'states' | 'cities' | 'areas';

@Component({
  selector: 'app-admin-locations',
  imports: [FormsModule, DecimalPipe],
  template: `
    <div class="page-head">
      <div>
        <h1>Countries, states, cities &amp; areas</h1>
        <p class="muted">Country → State/Province → City → Area. Currency and timezone are set per country.
          Turning a place off hides every venue there from customers and closes it to new providers; existing bookings still go ahead.</p>
      </div>
      <button class="btn primary" (click)="newCountry()">+ Add country</button>
    </div>
    <div class="grid g4" style="align-items:start">
      <div class="card flush">
        <div style="padding:14px 16px" class="strong">Countries</div>
        <ul class="list-plain">
          @for (c of countries(); track c.id) {
            <li style="padding:8px 16px;cursor:pointer" [style.background]="c.id === countryId() ? 'var(--cyan-soft)' : ''" (click)="pickCountry(c.id)">
              <div class="btn-row" style="justify-content:space-between">
                <span><strong>{{ c.name }}</strong> <span class="small muted">{{ c.currencySymbol }} {{ c.currencyCode }}</span>@if (!c.isActive) { <span class="badge red">off</span> }</span>
                <button class="btn xs outline" (click)="editCountry(c); $event.stopPropagation()">Edit</button>
              </div>
              <div class="small muted">{{ c.timezone }}</div>
              @if (c.currencyCode !== 'INR') {
                @if (c.inrPerUnit) { <div class="small muted">1 {{ c.currencyCode }} = ₹{{ c.inrPerUnit }} · fixed by you</div> }
                @else if (c.autoInrPerUnit) { <div class="small muted">1 {{ c.currencyCode }} = ₹{{ c.autoInrPerUnit | number: '1.0-2' }} · live</div> }
                @else { <div class="small" style="color:var(--red)">⚠ No exchange rate yet: paid plans hidden here</div> }
              }
            </li>
          }
        </ul>
      </div>

      @for (col of cols; track col.level) {
        <div class="card flush">
          <div style="padding:14px 16px" class="strong">{{ col.title }}</div>
          @if (parentOf(col.level)) {
            <ul class="list-plain">
              @for (it of itemsOf(col.level); track it.id) {
                <li style="padding:8px 16px;cursor:pointer" [style.background]="it.id === selectedOf(col.level) ? 'var(--cyan-soft)' : ''" (click)="pick(col.level, it.id)">
                  <div class="btn-row" style="justify-content:space-between">
                    <span [class.muted]="it.isActive === false">{{ it.name }} @if (it.isActive === false) { <span class="badge red">off</span> }</span>
                    <span class="btn-row">
                      <button class="btn xs" [class.outline]="it.isActive !== false" [class.primary]="it.isActive === false"
                        [title]="it.isActive === false ? 'Switch on: venues here show again' : 'Switch off: hide every venue here from customers'"
                        (click)="toggleActive(col.level, it); $event.stopPropagation()">{{ it.isActive === false ? 'Turn on' : 'Turn off' }}</button>
                      <button class="btn xs outline" (click)="rename(col.level, it); $event.stopPropagation()">✎</button>
                      <button class="btn xs danger-outline" (click)="remove(col.level, it); $event.stopPropagation()">✕</button>
                    </span>
                  </div>
                </li>
              } @empty {
                <li style="padding:8px 16px" class="muted small">None yet.</li>
              }
            </ul>
            <div class="inline-form" style="padding:12px 16px">
              <div class="field"><input [(ngModel)]="newName[col.level]" [placeholder]="'New ' + col.single" (keyup.enter)="add(col.level)" /></div>
              <button class="btn sm primary" (click)="add(col.level)">Add</button>
            </div>
          } @else {
            <p class="muted small" style="padding:0 16px 16px">Select a {{ col.parent }} first.</p>
          }
        </div>
      }
    </div>

    @if (countryForm(); as f) {
      <div class="modal-backdrop" (click)="countryForm.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>{{ f.id ? 'Edit country' : 'Add country' }}</h2><button class="x-btn" (click)="countryForm.set(null)">×</button></div>
          <div class="form-grid">
            <div class="field"><label>Name</label><input [(ngModel)]="f.name" /></div>
            <div class="field"><label>ISO code</label><input [(ngModel)]="f.code" placeholder="IN" maxlength="3" /></div>
            <div class="field"><label>Currency code</label><input [(ngModel)]="f.currencyCode" placeholder="INR" maxlength="3" /></div>
            <div class="field"><label>Currency symbol</label><input [(ngModel)]="f.currencySymbol" placeholder="₹" /></div>
            <div class="field full"><label>Timezone (IANA)</label><input [(ngModel)]="f.timezone" placeholder="Asia/Kolkata" /></div>
            @if ((f.currencyCode || '').toUpperCase() !== 'INR') {
              <div class="field full">
                <label for="ct-rate">Fixed exchange rate (optional): 1 {{ (f.currencyCode || 'unit').toUpperCase() }} = ₹ …</label>
                <input id="ct-rate" type="number" min="0" step="0.0001" [(ngModel)]="f.inrPerUnit"
                  [placeholder]="f.autoInrPerUnit ? 'Live rate: ' + (f.autoInrPerUnit | number: '1.0-2') : 'Live rate'" />
                <span class="small muted">Leave blank to use today's live rate (updated automatically). Plan prices are set in rupees and converted with it.</span>
              </div>
            }
          </div>
          <label class="check mb"><input type="checkbox" [(ngModel)]="f.isActive" /> Active</label>
          <div><button class="btn primary" (click)="saveCountry(f)">Save</button></div>
        </div>
      </div>
    }
  `,
})
export class AdminLocationsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  cols: { level: Level; title: string; single: string; parent: string }[] = [
    { level: 'states', title: 'States / Provinces', single: 'state', parent: 'country' },
    { level: 'cities', title: 'Cities', single: 'city', parent: 'state' },
    { level: 'areas', title: 'Areas', single: 'area', parent: 'city' },
  ];

  countries = signal<Country[]>([]);
  states = signal<NamedItem[]>([]);
  cities = signal<NamedItem[]>([]);
  areas = signal<NamedItem[]>([]);
  countryId = signal<number | null>(null);
  stateId = signal<number | null>(null);
  cityId = signal<number | null>(null);
  newName: Record<Level, string> = { states: '', cities: '', areas: '' };
  countryForm = signal<any>(null);

  ngOnInit(): void {
    this.loadCountries();
  }

  loadCountries(): void {
    this.api.get<Country[]>('/locations/countries', { all: true }).subscribe((r) => this.countries.set(r));
  }

  pickCountry(id: number): void {
    this.countryId.set(id);
    this.stateId.set(null);
    this.cityId.set(null);
    this.cities.set([]);
    this.areas.set([]);
    this.reload('states');
  }

  pick(level: Level, id: number): void {
    if (level === 'states') {
      this.stateId.set(id);
      this.cityId.set(null);
      this.areas.set([]);
      this.reload('cities');
    } else if (level === 'cities') {
      this.cityId.set(id);
      this.reload('areas');
    }
  }

  parentOf(level: Level): number | null {
    return level === 'states' ? this.countryId() : level === 'cities' ? this.stateId() : this.cityId();
  }

  selectedOf(level: Level): number | null {
    return level === 'states' ? this.stateId() : level === 'cities' ? this.cityId() : null;
  }

  itemsOf(level: Level): NamedItem[] {
    return level === 'states' ? this.states() : level === 'cities' ? this.cities() : this.areas();
  }

  reload(level: Level): void {
    const parent = this.parentOf(level);
    if (!parent) return;
    const url =
      level === 'states' ? `/locations/countries/${parent}/states` : level === 'cities' ? `/locations/states/${parent}/cities` : `/locations/cities/${parent}/areas`;
    this.api.get<NamedItem[]>(url, { all: true }).subscribe((r) => {
      if (level === 'states') this.states.set(r);
      else if (level === 'cities') this.cities.set(r);
      else this.areas.set(r);
    });
  }

  add(level: Level): void {
    const name = this.newName[level].trim();
    const parentId = this.parentOf(level);
    if (!name || !parentId) return;
    this.api.post(`/locations/${level}`, { name, parentId }).subscribe({
      next: () => {
        this.newName[level] = '';
        this.reload(level);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  rename(level: Level, it: NamedItem): void {
    const name = prompt('New name', it.name);
    if (!name) return;
    this.api.post(`/locations/${level}/${it.id}`, { name, parentId: this.parentOf(level) }).subscribe({
      next: () => this.reload(level),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  toggleActive(level: Level, it: NamedItem): void {
    const turnOn = it.isActive === false;
    if (!turnOn && !confirm(`Turn off ${it.name}? Every venue there disappears from search and new providers can't sign up there. Existing bookings still go ahead.`)) return;
    this.api.post(`/locations/${level}/${it.id}/active`, { isActive: turnOn }).subscribe({
      next: () => {
        this.toast.success(`${it.name} is ${turnOn ? 'on' : 'off'}.`);
        this.reload(level);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  remove(level: Level, it: NamedItem): void {
    if (!confirm(`Delete ${it.name}?`)) return;
    this.api.post(`/locations/${level}/${it.id}/delete`).subscribe({
      next: () => this.reload(level),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  newCountry(): void {
    this.countryForm.set({ name: '', code: '', currencyCode: '', currencySymbol: '', timezone: 'UTC', isActive: true, inrPerUnit: null });
  }

  editCountry(c: Country): void {
    this.countryForm.set({ ...c });
  }

  saveCountry(f: any): void {
    const rate = f.inrPerUnit === '' || f.inrPerUnit == null ? null : Number(f.inrPerUnit);
    const body = { ...f, inrPerUnit: rate && rate > 0 ? rate : null };
    const req = f.id
      ? this.api.post<{ rateWarning?: string | null }>(`/locations/countries/${f.id}`, body)
      : this.api.post<{ rateWarning?: string | null }>('/locations/countries', body);
    req.subscribe({
      next: (r) => {
        // the server fetches the live exchange rate right away, so plans are priced in the new currency at once
        if (r?.rateWarning) this.toast.error(`Country saved. ${r.rateWarning}`);
        else this.toast.success(f.id ? 'Country saved.' : 'Country added. Every plan and membership is now priced there in its currency.');
        this.countryForm.set(null);
        this.loadCountries();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

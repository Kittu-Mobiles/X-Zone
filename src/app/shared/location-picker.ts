import { Component, OnInit, effect, inject, input, model, signal, untracked } from '@angular/core';
import { ApiService } from '../core/api.service';
import { Country, NamedItem } from '../core/models';

/** Cascading Country → State/Province → City → Area selects (two-way bindable). */
@Component({
  selector: 'app-location-picker',
  template: `
    <div [class]="stacked() ? '' : 'form-grid'">
      <div class="field">
        <label>Country</label>
        <select (change)="onCountry($any($event.target).value)" [required]="required()">
          <option value="">{{ required() ? 'Select country' : 'Any country' }}</option>
          @for (c of countries(); track c.id) {
            <option [value]="c.id" [selected]="c.id === countryId()">{{ c.name }} ({{ c.currencyCode }})</option>
          }
        </select>
      </div>
      <div class="field">
        <label>State / Province</label>
        <select (change)="onState($any($event.target).value)" [disabled]="!countryId()">
          <option value="">{{ required() ? 'Select state' : 'Any state' }}</option>
          @for (s of states(); track s.id) {
            <option [value]="s.id" [selected]="s.id === stateId()">{{ s.name }}</option>
          }
        </select>
      </div>
      <div class="field">
        <label>City</label>
        <select (change)="onCity($any($event.target).value)" [disabled]="!stateId()">
          <option value="">{{ required() ? 'Select city' : 'Any city' }}</option>
          @for (c of cities(); track c.id) {
            <option [value]="c.id" [selected]="c.id === cityId()">{{ c.name }}</option>
          }
        </select>
      </div>
      @if (showArea()) {
        <div class="field">
          <label>Area</label>
          <select (change)="onArea($any($event.target).value)" [disabled]="!cityId()">
            <option value="">{{ required() ? 'Select area (optional)' : 'Any area' }}</option>
            @for (a of areas(); track a.id) {
              <option [value]="a.id" [selected]="a.id === areaId()">{{ a.name }}</option>
            }
          </select>
        </div>
      }
    </div>
  `,
})
export class LocationPicker implements OnInit {
  private api = inject(ApiService);

  required = input(false);
  showArea = input(true);
  stacked = input(false);

  countryId = model<number | null>(null);
  stateId = model<number | null>(null);
  cityId = model<number | null>(null);
  areaId = model<number | null>(null);

  countries = signal<Country[]>([]);
  states = signal<NamedItem[]>([]);
  cities = signal<NamedItem[]>([]);
  areas = signal<NamedItem[]>([]);

  constructor() {
    effect(() => {
      const id = this.countryId();
      untracked(() => {
        if (id) this.api.get<NamedItem[]>(`/locations/countries/${id}/states`).subscribe((r) => this.states.set(r));
        else this.states.set([]);
      });
    });
    effect(() => {
      const id = this.stateId();
      untracked(() => {
        if (id) this.api.get<NamedItem[]>(`/locations/states/${id}/cities`).subscribe((r) => this.cities.set(r));
        else this.cities.set([]);
      });
    });
    effect(() => {
      const id = this.cityId();
      untracked(() => {
        if (id) this.api.get<NamedItem[]>(`/locations/cities/${id}/areas`).subscribe((r) => this.areas.set(r));
        else this.areas.set([]);
      });
    });
  }

  ngOnInit(): void {
    this.api.get<Country[]>('/locations/countries').subscribe((r) => this.countries.set(r));
  }

  private num(v: string): number | null {
    return v ? Number(v) : null;
  }

  onCountry(v: string): void {
    this.countryId.set(this.num(v));
    this.stateId.set(null);
    this.cityId.set(null);
    this.areaId.set(null);
  }

  onState(v: string): void {
    this.stateId.set(this.num(v));
    this.cityId.set(null);
    this.areaId.set(null);
  }

  onCity(v: string): void {
    this.cityId.set(this.num(v));
    this.areaId.set(null);
  }

  onArea(v: string): void {
    this.areaId.set(this.num(v));
  }
}

import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { ApiService, errMsg } from '../../core/api.service';
import { ToastService } from '../../core/toast.service';
import { Category } from '../../core/models';
import { LocationPicker } from '../../shared/location-picker';

@Component({
  selector: 'app-register-provider',
  imports: [FormsModule, RouterLink, LocationPicker],
  template: `
    <div class="auth-simple">
      <div class="card auth-card wide">
        <a routerLink="/login"><img class="logo-top" src="logo.png" alt="X-Zone" /></a>
        <h1>Register your <span class="text-cyan">venue</span></h1>
        <p class="muted">Grounds, courts, pool &amp; snooker clubs, gaming centers, pubs &amp; bars, coworking, meeting rooms and studios. After admin verification your business goes live.</p>
        @if (error()) { <div class="alert error">{{ error() }}</div> }
        <form (ngSubmit)="submit()" #f="ngForm">
          <h3 class="mt text-cyan">Business</h3>
          <div class="form-grid">
            <div class="field"><label>Business name</label><input name="businessName" [(ngModel)]="form.businessName" required /></div>
            <div class="field">
              <label>Business type</label>
              <select name="categoryId" [(ngModel)]="form.categoryId" required>
                <option [ngValue]="null">Select type</option>
                @for (c of categories(); track c.id) {
                  <option [ngValue]="c.id">{{ c.icon }} {{ c.name }}</option>
                }
              </select>
            </div>
            <div class="field full"><label>Description</label><textarea name="description" [(ngModel)]="form.description" placeholder="What makes your venue great?"></textarea></div>
          </div>

          <h3 class="text-cyan">Owner &amp; login</h3>
          <div class="form-grid">
            <div class="field"><label>Owner name</label><input name="ownerName" [(ngModel)]="form.ownerName" required /></div>
            <div class="field"><label>Mobile</label><input name="mobile" [(ngModel)]="form.mobile" required /></div>
            <div class="field"><label>Email</label><input type="email" name="email" [(ngModel)]="form.email" required email /></div>
            <div class="field"><label>Password</label><input type="password" name="password" [(ngModel)]="form.password" required minlength="6" /></div>
          </div>

          <h3 class="text-cyan">Location</h3>
          <app-location-picker [required]="true" [(countryId)]="countryId" [(stateId)]="stateId" [(cityId)]="cityId" [(areaId)]="areaId"
            (cityIdChange)="loadCategories($event)" />
          @if (cityId && categoryDropped()) {
            <div class="alert warn">The business type you chose isn't offered in this city. Please pick another type above.</div>
          }
          <div class="form-grid">
            <div class="field full"><label>Address</label><input name="address" [(ngModel)]="form.address" required /></div>
            <div class="field"><label>Latitude</label><input type="number" step="any" name="lat" [(ngModel)]="form.latitude" /></div>
            <div class="field"><label>Longitude</label><input type="number" step="any" name="lng" [(ngModel)]="form.longitude" /></div>
          </div>
          <button type="button" class="btn outline sm mb" (click)="locate()">📍 Use my current location</button>
          <p class="small muted">Verification documents (license, ID proof) can be uploaded from your dashboard after registering.</p>

          <button class="btn primary block" [disabled]="busy() || f.invalid">{{ busy() ? 'Submitting…' : 'Register business' }}</button>
        </form>
        <p class="small mt center">Already registered? <a routerLink="/login">Login</a></p>
      </div>
    </div>
  `,
})
export class RegisterProviderPage implements OnInit {
  private auth = inject(AuthService);
  private api = inject(ApiService);
  private router = inject(Router);
  private toast = inject(ToastService);

  categories = signal<Category[]>([]);
  busy = signal(false);
  error = signal('');

  countryId: number | null = null;
  stateId: number | null = null;
  cityId: number | null = null;
  areaId: number | null = null;

  form = {
    businessName: '',
    categoryId: null as number | null,
    description: '',
    ownerName: '',
    mobile: '',
    email: '',
    password: '',
    address: '',
    latitude: 0,
    longitude: 0,
  };

  categoryDropped = signal(false);

  ngOnInit(): void {
    this.loadCategories(null);
  }

  /** Business types the Super Admin allows in the chosen city (all active types until a city is picked). */
  loadCategories(cityId: number | null): void {
    const where = cityId ? { countryId: this.countryId, stateId: this.stateId, cityId } : {};
    this.api.get<Category[]>('/categories', where).subscribe({
      next: (r) => {
        if (cityId !== (this.cityId ?? null)) return; // the city changed again meanwhile
        this.categories.set(r);
        const dropped = this.form.categoryId != null && !r.some((c) => c.id === this.form.categoryId);
        if (dropped) this.form.categoryId = null;
        this.categoryDropped.set(dropped);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  locate(): void {
    if (!navigator.geolocation) return this.toast.error('Geolocation is not supported by this browser.');
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        this.form.latitude = +pos.coords.latitude.toFixed(6);
        this.form.longitude = +pos.coords.longitude.toFixed(6);
      },
      () => this.toast.error('Could not get your location.'),
    );
  }

  submit(): void {
    if (!this.countryId || !this.stateId || !this.cityId) {
      this.error.set('Please select country, state and city.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    const body = { ...this.form, countryId: this.countryId, stateId: this.stateId, cityId: this.cityId, areaId: this.areaId };
    this.auth.registerProvider(body).subscribe({
      next: () => {
        this.toast.success('Registration submitted! Upload your documents while we verify your business.');
        this.router.navigateByUrl('/provider/profile');
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errMsg(e));
      },
    });
  }
}

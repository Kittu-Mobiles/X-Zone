import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { ApiService, errMsg } from '../../core/api.service';
import { Country } from '../../core/models';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-register',
  imports: [FormsModule, RouterLink],
  template: `
    <div class="auth-simple">
      <div class="card auth-card">
        <a routerLink="/login"><img class="logo-top" src="logo.png" alt="X-Zone" /></a>
        <h1>Create your <span class="text-cyan">account</span></h1>
        <p class="auth-sub">Book courts, tables, grounds and spaces in seconds.</p>
        @if (error()) { <div class="alert error">{{ error() }}</div> }
        <form (ngSubmit)="submit()" #f="ngForm">
          <div class="field"><label>Full name</label><input name="fullName" [(ngModel)]="form.fullName" required /></div>
          <div class="field"><label>Email</label><input type="email" name="email" [(ngModel)]="form.email" required email /></div>
          <div class="field"><label>Mobile</label><input name="mobile" [(ngModel)]="form.mobile" required /></div>
          <div class="field">
            <label for="reg-country">Country</label>
            <select id="reg-country" name="countryId" [(ngModel)]="form.countryId" required>
              <option [ngValue]="null">Select your country</option>
              @for (c of countries(); track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
            </select>
            <span class="small muted">Membership prices are shown in your country's currency.</span>
          </div>
          <div class="field">
            <label>Password</label>
            <input type="password" name="password" [(ngModel)]="form.password" required minlength="6" />
            <span class="small muted">At least 6 characters.</span>
          </div>
          <button class="btn primary block" [disabled]="busy() || f.invalid">Create account</button>
        </form>
        <p class="small mt center">Already have an account? <a routerLink="/login">Login</a></p>
        <p class="small center">Own a venue? <a routerLink="/register-provider" class="text-orange">Register as a provider</a></p>
      </div>
    </div>
  `,
})
export class RegisterPage implements OnInit {
  private auth = inject(AuthService);
  private api = inject(ApiService);
  private router = inject(Router);
  private toast = inject(ToastService);

  form = { fullName: '', email: '', mobile: '', password: '', countryId: null as number | null };
  countries = signal<Country[]>([]);
  busy = signal(false);
  error = signal('');

  ngOnInit(): void {
    this.api.get<Country[]>('/locations/countries').subscribe({ next: (r) => this.countries.set(r), error: () => {} });
  }

  submit(): void {
    this.busy.set(true);
    this.error.set('');
    this.auth.register(this.form).subscribe({
      next: () => {
        this.toast.success('Welcome to X-Zone! 🎉');
        this.router.navigateByUrl('/home');
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errMsg(e));
      },
    });
  }
}

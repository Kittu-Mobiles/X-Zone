import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService, errMsg } from '../../core/api.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-forgot-password',
  imports: [FormsModule, RouterLink],
  template: `
    <div class="auth-simple">
      <div class="card auth-card">
        <a routerLink="/login"><img class="logo-top" src="logo.png" alt="X-Zone" /></a>
        <h1>Reset your <span class="text-cyan">password</span></h1>

        @if (step() === 'email') {
          <p class="auth-sub">Enter your account email and we'll send you a 6-digit reset code.</p>
          @if (error()) { <div class="alert error">{{ error() }}</div> }
          <form (ngSubmit)="sendCode()" #f="ngForm">
            <div class="field"><label>Email</label><input type="email" name="email" [(ngModel)]="email" required email autocomplete="username" placeholder="you@example.com" /></div>
            <button class="btn primary block" [disabled]="busy() || f.invalid">{{ busy() ? 'Sending…' : 'Send reset code' }}</button>
          </form>
        } @else {
          <p class="auth-sub">Enter the code sent to <strong>{{ email }}</strong> and choose a new password.</p>
          @if (devCode()) {
            <div class="alert warn">Email sending isn't set up on this server yet, so here is your code: <strong>{{ devCode() }}</strong></div>
          }
          @if (error()) { <div class="alert error">{{ error() }}</div> }
          <form (ngSubmit)="reset()" #f="ngForm">
            <div class="field">
              <label>Reset code</label>
              <input name="code" [(ngModel)]="code" required pattern="[0-9]{6}" maxlength="6" inputmode="numeric" autocomplete="one-time-code" placeholder="6 digits" />
            </div>
            <div class="field">
              <label>New password</label>
              <input type="password" name="newPassword" [(ngModel)]="newPassword" required minlength="6" autocomplete="new-password" />
              <span class="small muted">At least 6 characters.</span>
            </div>
            <div class="field">
              <label>Confirm new password</label>
              <input type="password" name="confirm" [(ngModel)]="confirm" required autocomplete="new-password" />
              @if (confirm && confirm !== newPassword) { <span class="small text-orange">Passwords don't match.</span> }
            </div>
            <button class="btn primary block" [disabled]="busy() || f.invalid || confirm !== newPassword">{{ busy() ? 'Updating…' : 'Update password' }}</button>
          </form>
          <p class="small mt center muted">
            Didn't get it? <button type="button" class="link-btn" (click)="sendCode()" [disabled]="busy()">Send a new code</button>
            &nbsp;·&nbsp; <button type="button" class="link-btn" (click)="changeEmail()">Use a different email</button>
          </p>
        }

        <p class="small mt center"><a routerLink="/login">← Back to login</a></p>
      </div>
    </div>
  `,
})
export class ForgotPasswordPage {
  private api = inject(ApiService);
  private router = inject(Router);
  private toast = inject(ToastService);

  email = '';
  code = '';
  newPassword = '';
  confirm = '';
  step = signal<'email' | 'code'>('email');
  busy = signal(false);
  error = signal('');
  devCode = signal('');

  sendCode(): void {
    this.busy.set(true);
    this.error.set('');
    this.api.post<{ message: string; devCode?: string }>('/auth/forgot-password', { email: this.email }).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.devCode.set(r.devCode ?? '');
        if (this.step() === 'code') this.toast.success('A new code has been sent.');
        this.step.set('code');
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errMsg(e));
      },
    });
  }

  changeEmail(): void {
    this.code = this.newPassword = this.confirm = '';
    this.error.set('');
    this.devCode.set('');
    this.step.set('email');
  }

  reset(): void {
    this.busy.set(true);
    this.error.set('');
    this.api.post('/auth/reset-password', { email: this.email, code: this.code, newPassword: this.newPassword }).subscribe({
      next: () => {
        this.toast.success('Password updated. Sign in with your new password.');
        this.router.navigateByUrl('/login');
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errMsg(e));
      },
    });
  }
}

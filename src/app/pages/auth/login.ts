import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { errMsg } from '../../core/api.service';

@Component({
  selector: 'app-login',
  imports: [FormsModule, RouterLink],
  template: `
    <div class="auth-shell">
      <!-- ============ brand side -->
      <section class="auth-art">
        <img class="art-logo" src="logo.png" alt="X-Zone" />
        <div>
          <h2>Your game.<br /><em>Your zone.</em><br /><b>Book it now.</b></h2>
          <p>Cricket grounds, badminton courts, 8-ball pool tables, gaming lounges, pubs, coworking desks and studios — pick a slot and book, anywhere in the world.</p>
          <div class="sport-strip">
            <span title="Cricket">🏏</span><span title="Badminton">🏸</span><span title="Pool">🎱</span><span title="Football">⚽</span>
            <span title="Tennis">🎾</span><span title="Gaming">🎮</span><span title="Basketball">🏀</span><span title="Studio">🎸</span><span title="Pubs">🍻</span>
          </div>
        </div>
        <div class="auth-stats">
          <div><strong>14+</strong><span>Sports &amp; spaces</span></div>
          <div><strong>24/7</strong><span>Online booking</span></div>
          <div><strong>UPI</strong><span>Cards &amp; net banking</span></div>
        </div>
      </section>

      <!-- ============ form side -->
      <section class="auth-panel">
        <div class="auth-card">
          <img class="mobile-logo" src="logo.png" alt="X-Zone" />
          <h1>Welcome <span>back</span></h1>
          <p class="auth-sub">Sign in to book, manage your venue or run the platform.</p>

          @if (error()) { <div class="alert error">{{ error() }}</div> }

          <form (ngSubmit)="submit()" #f="ngForm">
            <div class="field">
              <label>Email</label>
              <div class="input-icon">
                <span>✉</span>
                <input type="email" name="email" [(ngModel)]="email" required autocomplete="username" placeholder="you@example.com" />
              </div>
            </div>
            <div class="field">
              <label>Password</label>
              <div class="pw-wrap input-icon">
                <span>🔒</span>
                <input [type]="showPw() ? 'text' : 'password'" name="password" [(ngModel)]="password" required autocomplete="current-password" placeholder="••••••••" />
                <button type="button" class="pw-toggle" (click)="showPw.set(!showPw())">{{ showPw() ? 'Hide' : 'Show' }}</button>
              </div>
              <a routerLink="/forgot-password" class="small right">Forgot password?</a>
            </div>
            <button class="btn primary block lg" [disabled]="busy() || f.invalid">{{ busy() ? 'Signing in…' : 'Login  →' }}</button>
          </form>

          <p class="small mt center muted">
            New player? <a routerLink="/register">Create an account</a>
            &nbsp;·&nbsp; Venue owner? <a routerLink="/register-provider" class="text-orange">Register your venue</a>
          </p>
        </div>
      </section>
    </div>
  `,
})
export class LoginPage {
  private auth = inject(AuthService);
  private router = inject(Router);
  private route = inject(ActivatedRoute);

  email = '';
  password = '';
  busy = signal(false);
  error = signal('');
  showPw = signal(false);

  submit(): void {
    this.busy.set(true);
    this.error.set('');
    this.auth.login(this.email, this.password).subscribe({
      next: (r) => {
        this.busy.set(false);
        const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');
        this.router.navigateByUrl(returnUrl || this.auth.homeFor(r.user.role));
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errMsg(e));
      },
    });
  }
}

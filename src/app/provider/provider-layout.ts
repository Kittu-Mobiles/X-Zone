import { Component, OnInit, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { UtcPipe } from '../shared/pipes';

@Component({
  selector: 'app-provider-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, DatePipe, UtcPipe],
  template: `
    <div class="portal">
      <aside class="sidebar">
        <div class="biz">
          <div class="strong">{{ auth.user()?.businessName }}</div>
          <span class="badge" [class.cyan]="status() === 'Approved'" [class.amber]="status() === 'Pending'" [class.red]="status() === 'Rejected' || status() === 'Blocked'">{{ status() }}</span>
        </div>
        <div class="side-title">My Business</div>
        @for (l of links; track l.path) {
          <a [routerLink]="l.path" routerLinkActive="active"><span class="ico">{{ l.icon }}</span>{{ l.label }}</a>
        }
      </aside>
      <section class="portal-main">
        @if (status() === 'Pending') {
          <div class="alert warn">⏳ <strong>Verification pending.</strong> Upload your business documents under <a routerLink="profile">Profile</a>. You can set up facilities now — customers can book once the admin approves your business.</div>
        }
        @if (status() === 'Rejected') {
          <div class="alert error">❌ <strong>Verification rejected:</strong> {{ auth.user()?.rejectionReason }}. Update your documents and raise a support request from your account page.</div>
        }
        @if (status() === 'Blocked') {
          <div class="alert error">⛔ Your business is blocked by the admin. Contact support.</div>
        }
        @if (auth.user()?.trialEnded) {
          <div class="alert warn">⏰ <strong>Your free trial has ended.</strong> Your venue is still live — <a routerLink="subscription">choose a plan</a> to continue with X-Zone.</div>
        } @else if (auth.user()?.trialEndsAt; as ends) {
          <div class="alert info">🎁 Free trial until <strong>{{ ends | utc | date: 'd MMM y' }}</strong>. <a routerLink="subscription">See plans</a></div>
        }
        <router-outlet />
      </section>
    </div>
  `,
})
export class ProviderLayout implements OnInit {
  auth = inject(AuthService);

  links = [
    { path: 'dashboard', icon: '📊', label: 'Dashboard' },
    { path: 'profile', icon: '🏢', label: 'Profile & Documents' },
    { path: 'photos', icon: '🖼️', label: 'Photos & Videos' },
    { path: 'facilities', icon: '🏟️', label: 'Facilities & Pricing' },
    { path: 'availability', icon: '📅', label: 'Availability' },
    { path: 'bookings', icon: '🧾', label: 'Bookings' },
    { path: 'customers', icon: '👥', label: 'Customers' },
    { path: 'payout', icon: '🏦', label: 'Payment settings' },
    { path: 'payments', icon: '💰', label: 'Payments' },
    { path: 'reviews', icon: '⭐', label: 'Reviews' },
    { path: 'reports', icon: '📈', label: 'Reports' },
    { path: 'subscription', icon: '💎', label: 'Subscription' },
  ];

  status(): string {
    return this.auth.user()?.providerStatus ?? '';
  }

  ngOnInit(): void {
    this.auth.refresh();
  }
}

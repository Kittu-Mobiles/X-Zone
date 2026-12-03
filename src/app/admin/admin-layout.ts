import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Subscription, filter } from 'rxjs';
import { ApiService } from '../core/api.service';

@Component({
  selector: 'app-admin-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="portal">
      <aside class="sidebar">
        <div class="side-title">Admin</div>
        @for (l of links; track l.path) {
          <a [routerLink]="l.path" routerLinkActive="active">
            <span class="ico">{{ l.icon }}</span>{{ l.label }}
            @if (l.path === 'plan-payments' && waiting() > 0) {
              <span class="badge amber" style="margin-left:auto" [attr.aria-label]="waiting() + ' payments waiting'">{{ waiting() }}</span>
            }
          </a>
        }
      </aside>
      <section class="portal-main"><router-outlet /></section>
    </div>
  `,
})
export class AdminLayout implements OnInit, OnDestroy {
  private api = inject(ApiService);
  private router = inject(Router);
  private sub?: Subscription;
  private timer?: ReturnType<typeof setInterval>;

  /** Plan payments waiting to be checked (activation is promised within 1 hour). */
  waiting = signal(0);

  links = [
    { path: 'dashboard', icon: '📊', label: 'Dashboard' },
    { path: 'users', icon: '👤', label: 'Users' },
    { path: 'providers', icon: '🏢', label: 'Providers' },
    { path: 'categories', icon: '🏷️', label: 'Categories' },
    { path: 'locations', icon: '🌍', label: 'Countries & Cities' },
    { path: 'service-areas', icon: '🗺️', label: 'Services by Location' },
    { path: 'facilities', icon: '🏟️', label: 'Facilities' },
    { path: 'bookings', icon: '🧾', label: 'Bookings & Payments' },
    { path: 'plan-payments', icon: '🏦', label: 'Plan Payments' },
    { path: 'feedback', icon: '💬', label: 'Feedback & Coupons' },
    { path: 'subscriptions', icon: '💎', label: 'Plans & Commission' },
    { path: 'integrations', icon: '🔌', label: 'Integrations' },
    { path: 'reports', icon: '📈', label: 'Reports' },
  ];

  ngOnInit(): void {
    this.loadWaiting();
    // refresh after approving / rejecting (page changes) and every minute
    this.sub = this.router.events.pipe(filter((e) => e instanceof NavigationEnd)).subscribe(() => this.loadWaiting());
    this.timer = setInterval(() => this.loadWaiting(), 60_000);
  }

  ngOnDestroy(): void {
    this.sub?.unsubscribe();
    if (this.timer) clearInterval(this.timer);
  }

  loadWaiting(): void {
    this.api.get<{ count: number }>('/admin/plan-payments/pending-count').subscribe({
      next: (r) => this.waiting.set(r.count),
      error: () => {},
    });
  }
}

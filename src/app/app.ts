import { Component, OnDestroy, OnInit, effect, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { ApiService } from './core/api.service';
import { AuthService } from './core/auth.service';
import { NotificationService } from './core/notification.service';
import { ToastHost } from './shared/ui';

/** Pages that render their own full-screen layout (no top bar / footer). */
const BARE_ROUTES = ['/login', '/register', '/register-provider', '/forgot-password'];

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ToastHost],
  template: `
    @if (!bare() && auth.isLoggedIn()) {
      <header class="topbar">
        <div class="container topbar-inner">
          <a [routerLink]="auth.homeFor(auth.role())" class="brand" title="X-Zone"><img src="logo.png" alt="X-Zone" /></a>

          <button class="menu-btn" (click)="menuOpen.set(!menuOpen())" aria-label="Menu">☰</button>

          <nav class="nav" [class.open]="menuOpen()">
            @switch (auth.role()) {
              @case ('Admin') {
                <a routerLink="/admin/dashboard" routerLinkActive="active">Admin Dashboard</a>
              }
              @case ('Provider') {
                <a routerLink="/provider/dashboard" routerLinkActive="active">My Business</a>
                <a routerLink="/provider/bookings" routerLinkActive="active">Bookings</a>
              }
              @default {
                <a routerLink="/home" routerLinkActive="active">Home</a>
                <a routerLink="/bookings" routerLinkActive="active">My Bookings</a>
                <a routerLink="/membership" routerLinkActive="active">⭐ Membership</a>
              }
            }
            <a routerLink="/notifications" class="bell" routerLinkActive="active" title="Notifications">
              🔔 @if (unread() > 0) { <span class="dot">{{ unread() }}</span> }
            </a>
            <a routerLink="/profile" class="user-chip" routerLinkActive="active">
              @if (auth.user()?.profileImageUrl; as pic) {
                <img class="avatar" [src]="api.fileUrl(pic)" alt="" />
              } @else {
                <span class="avatar">{{ initials() }}</span>
              }
              <span class="hide-sm">{{ auth.user()?.fullName }}</span>
            </a>
            <button class="btn outline sm" (click)="auth.logout()">Logout</button>
          </nav>
        </div>
      </header>
    }

    <main>
      <router-outlet />
    </main>

    @if (!bare() && !portal() && auth.isLoggedIn()) {
      <footer class="footer">
        <div class="container footer-inner">
          <span><img src="logo.png" alt="" /> Book courts, tables, grounds &amp; spaces — anywhere.</span>
          <span>© {{ year }} X-Zone</span>
        </div>
      </footer>
    }

    <app-toasts />
  `,
})
export class App implements OnInit, OnDestroy {
  auth = inject(AuthService);
  api = inject(ApiService);
  private notifications = inject(NotificationService);
  private router = inject(Router);

  menuOpen = signal(false);
  unread = this.notifications.unread;
  bare = signal(true);
  /** Super Admin / Provider dashboards: no site footer, so their fixed side menu never gets pushed up. */
  portal = signal(false);
  year = new Date().getFullYear();
  private timer?: ReturnType<typeof setInterval>;

  constructor() {
    effect(() => {
      if (this.auth.isLoggedIn()) {
        this.loadUnread();
        this.notifications.syncPush();
      } else this.notifications.clear();
    });
  }

  ngOnInit(): void {
    this.auth.refresh();
    this.router.events.pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd)).subscribe((e) => {
      const path = e.urlAfterRedirects.split('?')[0];
      this.bare.set(BARE_ROUTES.includes(path));
      this.portal.set(/^\/(admin|provider)(\/|$)/.test(path)); // not the public /providers/:id pages
      this.menuOpen.set(false);
      if (this.auth.isLoggedIn()) this.loadUnread();
    });
    this.timer = setInterval(() => this.auth.isLoggedIn() && this.loadUnread(), 60000);
  }

  ngOnDestroy(): void {
    if (this.timer) clearInterval(this.timer);
  }

  initials(): string {
    const name = this.auth.user()?.fullName || '?';
    return name
      .split(' ')
      .map((p) => p[0])
      .slice(0, 2)
      .join('')
      .toUpperCase();
  }

  loadUnread(): void {
    this.notifications.refresh();
  }
}

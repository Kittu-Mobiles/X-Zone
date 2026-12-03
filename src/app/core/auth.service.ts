import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { ApiService } from './api.service';
import { AuthResponse, AuthUser, Role } from './models';
import { NotificationService } from './notification.service';

const STORAGE_KEY = 'xzone_auth';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private api = inject(ApiService);
  private router = inject(Router);
  private notifications = inject(NotificationService);

  private state = signal<AuthResponse | null>(this.read());

  readonly user = computed<AuthUser | null>(() => this.state()?.user ?? null);
  readonly token = computed<string | null>(() => this.state()?.token ?? null);
  readonly isLoggedIn = computed(() => !!this.state());
  readonly role = computed<Role | null>(() => this.state()?.user.role ?? null);

  private read(): AuthResponse | null {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      return raw ? (JSON.parse(raw) as AuthResponse) : null;
    } catch {
      return null;
    }
  }

  private save(res: AuthResponse): void {
    this.state.set(res);
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(res));
    } catch {
      /* storage unavailable - keep in memory */
    }
  }

  login(email: string, password: string): Observable<AuthResponse> {
    return this.api.post<AuthResponse>('/auth/login', { email, password }).pipe(tap((r) => this.save(r)));
  }

  register(body: unknown): Observable<AuthResponse> {
    return this.api.post<AuthResponse>('/auth/register', body).pipe(tap((r) => this.save(r)));
  }

  registerProvider(body: unknown): Observable<AuthResponse> {
    return this.api.post<AuthResponse>('/auth/register-provider', body).pipe(tap((r) => this.save(r)));
  }

  /** Reloads the current user (e.g. provider status changes after admin approval). */
  refresh(): void {
    if (!this.state()) return;
    this.api.get<AuthResponse>('/auth/me').subscribe({ next: (r) => this.save(r), error: () => {} });
  }

  updateFromResponse(r: AuthResponse): void {
    this.save(r);
  }

  homeFor(role: Role | null): string {
    if (role === 'Admin') return '/admin/dashboard';
    if (role === 'Provider') return '/provider/dashboard';
    return '/home';
  }

  logout(redirect = true): void {
    // still signed in here, so the unsubscribe call carries this user's token
    if (this.state()) this.notifications.forgetDevice();
    this.state.set(null);
    try {
      localStorage.removeItem(STORAGE_KEY);
    } catch {
      /* ignore */
    }
    if (redirect) this.router.navigateByUrl('/login');
  }
}

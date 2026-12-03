import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { UtcPipe } from '../shared/pipes';
import { Router } from '@angular/router';
import { ApiService } from '../core/api.service';
import { NotificationService } from '../core/notification.service';
import { ToastService } from '../core/toast.service';
import { AppNotification } from '../core/models';

@Component({
  selector: 'app-notifications',
  imports: [DatePipe, UtcPipe],
  template: `
    <div class="container page" style="max-width:760px">
      <div class="page-head">
        <h1>Notifications</h1>
        <button class="btn outline sm" (click)="readAll()">Mark all as read</button>
      </div>
      @switch (notifications.pushState()) {
        @case ('off') {
          <div class="alert info" style="display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap">
            <span>🔔 Get booking and payment alerts on this device, even when X-Zone is closed.</span>
            <button class="btn sm" [disabled]="busy()" (click)="enablePush()">Turn on alerts</button>
          </div>
        }
        @case ('on') {
          <div class="alert success" style="display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap">
            <span>✔ Push alerts are on for this device.</span>
            <span class="btn-row">
              <button class="btn outline sm" [disabled]="busy()" (click)="sendTest()">Send test</button>
              <button class="btn outline sm" [disabled]="busy()" (click)="disablePush()">Turn off</button>
            </span>
          </div>
        }
        @case ('denied') {
          <div class="alert warn">Notifications are blocked for X-Zone in this browser. Allow them in the site settings (🔒 next to the address) to get alerts.</div>
        }
        @case ('unsupported') {
          @if (isIphone) {
            <div class="alert info">
              📲 <strong>Get alerts on your iPhone:</strong> in Safari tap <strong>Share</strong> <span aria-hidden="true">(□↑)</span> →
              <strong>Add to Home Screen</strong>, then open X-Zone from your home screen and turn on alerts here. Needs iOS 16.4 or newer.
            </div>
          } @else {
            <div class="alert info">This browser can't show push alerts. Open X-Zone in Chrome, Edge, Firefox or Safari to get them.</div>
          }
        }
      }
      <div class="card flush">
        @for (n of items(); track n.id) {
          <div class="notif" [class.unread]="!n.isRead" [class.read]="n.isRead" (click)="open(n)">
            <span class="ndot"></span>
            <div>
              <strong>{{ n.title }}</strong>
              <p class="small" style="margin:2px 0">{{ n.message }}</p>
              <span class="small muted">{{ n.createdAt | utc | date: 'medium' }}</span>
            </div>
          </div>
        } @empty {
          <div class="empty"><div class="big">🔔</div><p>You're all caught up.</p></div>
        }
      </div>
    </div>
  `,
})
export class NotificationsPage implements OnInit {
  private api = inject(ApiService);
  private router = inject(Router);
  private toast = inject(ToastService);
  notifications = inject(NotificationService);
  items = signal<AppNotification[]>([]);
  busy = signal(false);
  /** iPhone / iPad Safari: alerts only work after "Add to Home Screen" (iPadOS reports itself as a Mac with touch). */
  readonly isIphone =
    typeof navigator !== 'undefined' &&
    (/iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1));

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get<AppNotification[]>('/notifications').subscribe((r) => this.items.set(r));
    this.notifications.refresh();
  }

  open(n: AppNotification): void {
    if (!n.isRead) {
      this.api.post(`/notifications/${n.id}/read`).subscribe(() => this.load());
    }
    if (n.link) this.router.navigateByUrl(n.link);
  }

  readAll(): void {
    this.api.post('/notifications/read-all').subscribe(() => this.load());
  }

  async enablePush(): Promise<void> {
    this.busy.set(true);
    try {
      const state = await this.notifications.enablePush();
      if (state === 'on') this.toast.success('Push alerts turned on for this device.');
    } catch {
      this.toast.error('Could not turn on push alerts. Please try again.');
    } finally {
      this.busy.set(false);
    }
  }

  /** Sends this user a test alert through Web Push and Firebase, to check this device receives it. */
  sendTest(): void {
    this.busy.set(true);
    this.api.post<{ webPushDevices: number; firebaseDevices: number; firebaseEnabled: boolean }>('/push/test').subscribe({
      next: (r) => {
        this.busy.set(false);
        const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;
        // Browsers and phone apps separately, so it is clear whether the X-Zone mobile app was reached
        const sentTo = `${plural(r.webPushDevices, 'browser')} and ${plural(r.firebaseDevices, 'phone app')}`;
        if (r.firebaseDevices > 0 && !r.firebaseEnabled) {
          this.toast.error(`Test sent to ${plural(r.webPushDevices, 'browser')}. Phone apps get nothing: Firebase is not set up on the server.`);
        } else if (r.firebaseDevices === 0) {
          this.toast.success(`Test sent to ${sentTo}. No X-Zone mobile app is registered for this account: ` +
            'sign in to the app with this same account and allow notifications.');
        } else {
          this.toast.success(`Test sent to ${sentTo}. It should pop up in a few seconds.`);
        }
        this.load();
      },
      error: () => {
        this.busy.set(false);
        this.toast.error('Could not send the test notification.');
      },
    });
  }

  async disablePush(): Promise<void> {
    this.busy.set(true);
    try {
      await this.notifications.disablePush();
      this.toast.show('Push alerts turned off for this device.');
    } finally {
      this.busy.set(false);
    }
  }
}

import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';

/** 'unsupported' covers browsers without Web Push (e.g. iPhone Safari unless X-Zone is added to the home screen). */
export type PushState = 'unsupported' | 'off' | 'on' | 'denied';

/** Public Firebase web settings from GET /push/config (null when the server has no Firebase set up). */
interface FirebaseWebConfig {
  apiKey: string;
  authDomain: string;
  projectId: string;
  messagingSenderId: string;
  appId: string;
  vapidKey: string;
}
interface PushConfig {
  webPushKey: string | null;
  firebase: FirebaseWebConfig | null;
}

const SW_URL = 'push-sw.js';
/** Which service this browser's push subscription was made for: 'fcm' (Firebase) or 'webpush' (plain VAPID). */
const MODE_KEY = 'xzone-push-mode';

/**
 * Holds the unread-notification count shown on the top-bar bell, and this device's push registration.
 * When the server has Firebase set up, the browser registers through Firebase Cloud Messaging;
 * otherwise it uses plain Web Push. Either way the same service worker (push-sw.js) shows the alert.
 */
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private api = inject(ApiService);
  private router = inject(Router);

  readonly unread = signal(0);
  readonly pushState = signal<PushState>(this.supported() ? 'off' : 'unsupported');

  /** Registered with the API for the signed-in user, so logout can drop it synchronously. */
  private endpoint: string | null = null;
  private fcmToken: string | null = null;
  private config?: Promise<PushConfig>;

  constructor() {
    if (!this.supported()) return;
    navigator.serviceWorker.addEventListener('message', (e) => {
      if (e.data?.type === 'xzone-push') this.refresh();
      if (e.data?.type === 'xzone-open' && e.data.url) this.router.navigateByUrl(e.data.url);
    });
  }

  refresh(): void {
    this.api.get<{ count: number }>('/notifications/unread-count').subscribe({
      next: (r) => this.unread.set(r.count),
      error: () => {},
    });
  }

  clear(): void {
    this.unread.set(0);
  }

  /** Asks for permission and registers this device. Resolves to the resulting state. */
  async enablePush(): Promise<PushState> {
    if (!this.supported()) return 'unsupported';
    const permission = await Notification.requestPermission();
    if (permission !== 'granted') {
      this.pushState.set(permission === 'denied' ? 'denied' : 'off');
      return this.pushState();
    }
    await this.subscribe();
    return this.pushState();
  }

  async disablePush(): Promise<void> {
    if (!this.supported()) return;
    if (this.fcmToken) await firstValueFrom(this.api.post('/push/fcm/unregister', { token: this.fcmToken })).catch(() => {});
    const reg = await navigator.serviceWorker.getRegistration();
    const sub = await reg?.pushManager.getSubscription();
    if (sub) {
      await firstValueFrom(this.api.post('/push/unsubscribe', { endpoint: sub.endpoint })).catch(() => {});
      await sub.unsubscribe(); // also ends the Firebase token, which used this subscription
    }
    this.endpoint = null;
    this.fcmToken = null;
    this.pushState.set('off');
  }

  /** After sign-in: re-links this device to the current user if push was allowed before. */
  async syncPush(): Promise<void> {
    if (!this.supported()) return;
    if (Notification.permission === 'denied') return this.pushState.set('denied');
    if (Notification.permission !== 'granted') return this.pushState.set('off');
    await this.subscribe().catch(() => this.pushState.set('off'));
  }

  /** On logout: stop sending this user's alerts to this device (the browser registration is kept for the next sign-in). */
  forgetDevice(): void {
    if (this.endpoint) this.api.post('/push/unsubscribe', { endpoint: this.endpoint }).subscribe({ error: () => {} });
    if (this.fcmToken) this.api.post('/push/fcm/unregister', { token: this.fcmToken }).subscribe({ error: () => {} });
    this.endpoint = null;
    this.fcmToken = null;
  }

  private supported(): boolean {
    return typeof window !== 'undefined' && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  }

  private loadConfig(): Promise<PushConfig> {
    this.config ??= firstValueFrom(this.api.get<PushConfig>('/push/config'))
      // an API from before Firebase support only has /push/public-key: keep plain Web Push working
      .catch(() => firstValueFrom(this.api.get<{ publicKey: string }>('/push/public-key')).then((r) => ({ webPushKey: r.publicKey, firebase: null })))
      .catch((e) => {
        this.config = undefined; // try again next time
        throw e;
      });
    return this.config;
  }

  private async subscribe(): Promise<void> {
    const reg = await navigator.serviceWorker.register(SW_URL);
    await navigator.serviceWorker.ready;
    const cfg = await this.loadConfig();

    if (cfg.firebase) {
      try {
        if (await this.subscribeFirebase(reg, cfg.firebase)) return;
      } catch (e) {
        console.warn('Firebase notifications unavailable, using Web Push instead.', e);
      }
    }
    if (!cfg.webPushKey) throw new Error('Push notifications are not configured.');

    // A browser has a single push subscription per site; one made for Firebase uses Firebase's key, so start over
    let sub = await reg.pushManager.getSubscription();
    if (sub && readMode() === 'fcm') {
      await sub.unsubscribe();
      sub = null;
    }
    if (!sub) sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: base64UrlToBytes(cfg.webPushKey) });
    await firstValueFrom(this.api.post('/push/subscribe', sub.toJSON()));
    writeMode('webpush');
    this.endpoint = sub.endpoint;
    this.fcmToken = null;
    this.pushState.set('on');
  }

  /** Registers this browser with Firebase Cloud Messaging. False when this browser can't use Firebase. */
  private async subscribeFirebase(reg: ServiceWorkerRegistration, fb: FirebaseWebConfig): Promise<boolean> {
    // loaded only when needed, so the Firebase code is not part of the first page load
    const [{ initializeApp, getApps }, messaging] = await Promise.all([import('firebase/app'), import('firebase/messaging')]);
    if (!(await messaging.isSupported())) return false;

    // A subscription made earlier for plain Web Push can't be reused by Firebase (different key)
    if (readMode() !== 'fcm') {
      const old = await reg.pushManager.getSubscription();
      if (old) {
        await firstValueFrom(this.api.post('/push/unsubscribe', { endpoint: old.endpoint })).catch(() => {});
        await old.unsubscribe();
      }
    }
    writeMode('fcm');

    const app =
      getApps()[0] ??
      initializeApp({
        apiKey: fb.apiKey,
        authDomain: fb.authDomain,
        projectId: fb.projectId,
        messagingSenderId: fb.messagingSenderId,
        appId: fb.appId,
      });
    const token = await messaging.getToken(messaging.getMessaging(app), { vapidKey: fb.vapidKey, serviceWorkerRegistration: reg });
    if (!token) return false;

    await firstValueFrom(this.api.post('/push/fcm/register', { token, platform: 'web' }));
    this.fcmToken = token;
    this.endpoint = null;
    this.pushState.set('on');
    return true;
  }
}

function readMode(): string | null {
  try {
    return localStorage.getItem(MODE_KEY);
  } catch {
    return null;
  }
}

function writeMode(mode: 'fcm' | 'webpush'): void {
  try {
    localStorage.setItem(MODE_KEY, mode);
  } catch {
    /* private mode: the next visit simply re-checks */
  }
}

function base64UrlToBytes(value: string): Uint8Array<ArrayBuffer> {
  const base64 = (value + '='.repeat((4 - (value.length % 4)) % 4)).replace(/-/g, '+').replace(/_/g, '/');
  const raw = atob(base64);
  const bytes = new Uint8Array(new ArrayBuffer(raw.length));
  for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
  return bytes;
}

import { Injectable, inject, signal } from '@angular/core';
import { ApiService } from './api.service';

interface AppConfig {
  /** Old demo card gateway; the API now always sends false. */
  cardPayments: boolean;
  /** Online payment with Razorpay is set up (bookings and plans). */
  razorpay?: boolean;
}

/** Public switches from GET /api/config, loaded once per app start. */
@Injectable({ providedIn: 'root' })
export class ConfigService {
  private api = inject(ApiService);
  private loaded = false;

  /** false until the server confirms, so the demo card option never flashes up on the live site. */
  readonly cardPayments = signal(false);
  /** Bookings and plans are paid online with Razorpay. */
  readonly razorpay = signal(false);
  /** true once GET /config has answered (so "not available" messages don't flash while loading). */
  readonly ready = signal(false);

  load(): void {
    if (this.loaded) return;
    this.loaded = true;
    this.api.get<AppConfig>('/config').subscribe({
      next: (c) => {
        this.cardPayments.set(!!c.cardPayments);
        this.razorpay.set(!!c.razorpay);
        this.ready.set(true);
      },
      error: () => (this.loaded = false), // try again next time
    });
  }
}

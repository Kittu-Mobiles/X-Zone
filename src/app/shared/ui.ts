import { Component, Directive, ElementRef, OnDestroy, computed, inject, input, linkedSignal, output } from '@angular/core';
import { ApiService } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { environment } from '../../environments/environment';

@Component({
  selector: 'app-toasts',
  template: `
    <div class="toasts">
      @for (t of toast.toasts(); track t.id) {
        <div class="toast" [class]="'toast ' + t.kind" (click)="toast.dismiss(t.id)">{{ t.text }}</div>
      }
    </div>
  `,
})
export class ToastHost {
  toast = inject(ToastService);
}

@Component({
  selector: 'app-stars',
  template: `<span class="stars" [title]="(rating() ?? 0) + ' / 5'">
    @for (i of five; track i) {
      <span [class.on]="i <= rounded()">★</span>
    }
  </span>`,
})
export class Stars {
  rating = input<number | null | undefined>(0);
  five = [1, 2, 3, 4, 5];
  rounded = computed(() => Math.round(this.rating() ?? 0));
}

@Component({
  selector: 'app-badge',
  template: `<span class="badge" [class]="'badge ' + cls()">{{ label() }}</span>`,
})
export class StatusBadge {
  value = input<string | null | undefined>('');
  label = computed(() => (this.value() || '').replace(/([a-z])([A-Z])/g, '$1 $2'));
  cls = computed(() => {
    const v = (this.value() || '').toLowerCase();
    if (['confirmed', 'paid', 'approved', 'active', 'resolved', 'completed'].includes(v)) return 'cyan';
    if (['pending', 'open', 'inprogress', 'maintenance', 'verifying'].includes(v)) return 'amber';
    if (['cancelled', 'rejected', 'blocked', 'failed', 'inactive', 'closed'].includes(v)) return 'red';
    if (['refunded', 'advancepaid'].includes(v)) return 'blue';
    return 'grey';
  });
}

/**
 * The single status shown for a booking. Combines the booking status, the payment status and the
 * payment method, e.g. "Confirmed · Paid" instead of two separate "Confirmed" + "Paid" badges.
 */
export function bookingStatus(b: { bookingStatus: string; paymentStatus: string; paymentMethod: string }): { label: string; cls: string } {
  const bs = b.bookingStatus;
  const ps = b.paymentStatus;
  if (bs === 'Cancelled') {
    if (ps === 'Refunded') return { label: 'Cancelled · Refunded', cls: 'red' };
    if (ps === 'Failed') return { label: 'Expired · Not paid', cls: 'red' };
    return { label: 'Cancelled', cls: 'red' };
  }
  if (ps === 'Verifying') return { label: 'Verifying payment', cls: 'amber' };
  if (bs === 'Completed') return { label: 'Completed', cls: 'cyan' };
  if (bs === 'Confirmed') {
    if (ps === 'Paid') return { label: 'Confirmed · Paid', cls: 'cyan' };
    if (ps === 'AdvancePaid') return { label: 'Confirmed · Advance paid', cls: 'cyan' };
    return { label: 'Confirmed · Pay at venue', cls: 'cyan' };
  }
  // booking still pending
  if (ps === 'Paid') return { label: 'Paid · Awaiting confirmation', cls: 'amber' };
  if (b.paymentMethod === 'Cash') return { label: 'Awaiting confirmation', cls: 'amber' };
  return { label: 'Awaiting payment', cls: 'amber' };
}

/** <app-booking-status [booking]="b" />: one badge per booking (see bookingStatus). */
@Component({
  selector: 'app-booking-status',
  template: `<span class="badge" [class]="'badge ' + s().cls">{{ s().label }}</span>`,
})
export class BookingStatusBadge {
  booking = input.required<{ bookingStatus: string; paymentStatus: string; paymentMethod: string }>();
  s = computed(() => bookingStatus(this.booking()));
}

export interface BarDatum {
  label: string;
  value: number;
  hint?: string;
}

/** Lightweight bar chart (no chart library needed). */
@Component({
  selector: 'app-bars',
  template: `
    <div class="bars">
      @for (d of data(); track $index) {
        <div class="bar-col" [title]="d.hint || d.label + ': ' + d.value">
          <div class="bar-val">{{ d.value }}</div>
          <div class="bar-track"><div class="bar-fill" [style.height.%]="pct(d.value)"></div></div>
          <div class="bar-label">{{ d.label }}</div>
        </div>
      } @empty {
        <p class="muted">No data yet.</p>
      }
    </div>
  `,
})
export class BarChart {
  data = input<BarDatum[]>([]);
  max = computed(() => Math.max(1, ...this.data().map((d) => d.value)));
  pct(v: number): number {
    return Math.max(2, (v / this.max()) * 100);
  }
}

/** Cover image or a category emoji placeholder (also used when the image file is missing). */
@Component({
  selector: 'app-cover',
  template: `
    @if (src() && !failed()) {
      <img class="cover" [src]="src()" [alt]="alt()" loading="lazy" (error)="onError($event)" />
    } @else {
      <div class="cover placeholder"><span>{{ icon() || '🏟️' }}</span></div>
    }
  `,
})
export class Cover {
  src = input<string | null | undefined>('');
  icon = input<string | null | undefined>('');
  alt = input<string>('');
  /** Reset whenever a new src arrives. */
  failed = linkedSignal({ source: this.src, computation: () => false });

  /** Missing file: try the live server copy (local dev), otherwise show the category icon. */
  onError(ev: Event): void {
    const img = ev.target as HTMLImageElement;
    const live = liveFileUrl(img.src);
    if (live) img.src = live;
    else this.failed.set(true);
  }
}

/** Shown instead of a photo whose file cannot be loaded. */
export const NO_PHOTO =
  'data:image/svg+xml,' +
  encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" width="400" height="300" viewBox="0 0 400 300">` +
      // dark, like the rest of the site
      `<style>.b{fill:#141414}.i{stroke:#4a4a4a}.t{fill:#6b6b6b}` +
      `</style>` +
      `<rect class="b" width="400" height="300"/>` +
      `<g class="i" fill="none" stroke-width="8" stroke-linejoin="round"><rect x="140" y="110" width="120" height="84" rx="12"/><circle cx="200" cy="152" r="22"/><path d="M172 110l10-16h36l10 16"/></g>` +
      `<text class="t" x="200" y="232" text-anchor="middle" font-family="sans-serif" font-size="18">Photo unavailable</text></svg>`,
  );

/**
 * Local development only: the same photo on the live server, for a file that is missing from the
 * local uploads folder (it was uploaded on the live site). Null when there is nothing to try.
 */
export function liveFileUrl(src: string): string | null {
  const live = environment.fileFallbackUrl;
  const base = environment.fileBaseUrl;
  if (!live || !src || !src.startsWith(base + '/uploads/')) return null;
  return live + src.slice(base.length);
}

/**
 * <img xFallback> / <video xFallback>: if the file is missing, try the live server (local dev),
 * then show a neutral "Photo unavailable" placeholder.
 */
@Directive({ selector: 'img[xFallback], video[xFallback]', host: { '(error)': 'onError()' } })
export class ImgFallback {
  private el = inject<ElementRef<HTMLImageElement | HTMLVideoElement>>(ElementRef);
  onError(): void {
    const el = this.el.nativeElement;
    const live = liveFileUrl(el.src);
    if (live) {
      el.src = live;
      return;
    }
    if (el instanceof HTMLImageElement && el.src !== NO_PHOTO) {
      el.src = NO_PHOTO;
      el.alt = '';
    }
  }
}

export interface MediaItem {
  id?: number;
  url: string;
  caption?: string | null;
  mediaType?: string;
}

/** Full-screen photo / video viewer with next / previous, thumbnails and keyboard support. */
@Component({
  selector: 'app-lightbox',
  imports: [ImgFallback],
  host: { '(document:keydown)': 'onKey($event)' },
  template: `
    <div class="lb" role="dialog" aria-modal="true" (click)="bgClick($event)">
      <div class="lb-top">
        <div class="lb-title">
          <strong>{{ title() }}</strong>
          <span class="muted small">{{ i() + 1 }} / {{ items().length }}</span>
        </div>
        <div class="btn-row">
          @if (actionLabel()) { <button class="btn primary sm" (click)="action.emit()">{{ actionLabel() }}</button> }
          <button class="x-btn" (click)="close.emit()" aria-label="Close">✕</button>
        </div>
      </div>

      <div class="lb-stage">
        @if (current(); as m) {
          @if (m.mediaType === 'Video') {
            <video xFallback [src]="api.fileUrl(m.url)" controls autoplay></video>
          } @else {
            <img xFallback [src]="api.fileUrl(m.url)" [alt]="m.caption || title()" />
          }
        }
        @if (items().length > 1) {
          <button class="lb-nav prev" (click)="prev()" aria-label="Previous photo">‹</button>
          <button class="lb-nav next" (click)="next()" aria-label="Next photo">›</button>
        }
      </div>

      <div class="lb-cap">{{ current()?.caption }}</div>

      @if (items().length > 1) {
        <div class="lb-thumbs">
          @for (m of items(); track $index) {
            <button [class.active]="$index === i()" (click)="i.set($index)" [attr.aria-label]="'Photo ' + ($index + 1)">
              @if (m.mediaType === 'Video') { <span class="vid">▶</span> } @else { <img xFallback [src]="api.fileUrl(m.url)" alt="" loading="lazy" /> }
            </button>
          }
        </div>
      }
    </div>
  `,
})
export class Lightbox implements OnDestroy {
  api = inject(ApiService);

  items = input.required<MediaItem[]>();
  start = input(0);
  title = input('');
  /** Optional button in the header, e.g. "Book this court". */
  actionLabel = input('');
  close = output<void>();
  action = output<void>();

  i = linkedSignal(() => Math.min(Math.max(0, this.start()), Math.max(0, this.items().length - 1)));
  current = computed<MediaItem | undefined>(() => this.items()[this.i()]);

  private prevOverflow = document.body.style.overflow;

  constructor() {
    document.body.style.overflow = 'hidden'; // stop the page scrolling behind the viewer
  }

  ngOnDestroy(): void {
    document.body.style.overflow = this.prevOverflow;
  }

  next(): void {
    const n = this.items().length;
    if (n) this.i.set((this.i() + 1) % n);
  }

  prev(): void {
    const n = this.items().length;
    if (n) this.i.set((this.i() - 1 + n) % n);
  }

  onKey(e: KeyboardEvent): void {
    if (e.key === 'Escape') this.close.emit();
    else if (e.key === 'ArrowRight') this.next();
    else if (e.key === 'ArrowLeft') this.prev();
  }

  /** Clicking the dark background (not the photo or a button) closes the viewer. */
  bgClick(e: MouseEvent): void {
    const el = e.target as HTMLElement;
    if (el.classList.contains('lb') || el.classList.contains('lb-stage')) this.close.emit();
  }
}

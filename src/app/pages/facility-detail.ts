import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { DAYS } from '../core/models';
import { BookingPanel } from '../shared/booking-panel';
import { CourtCard } from '../shared/court-card';
import { MoneyPipe, SplitListPipe, Time12Pipe } from '../shared/pipes';
import { Cover, ImgFallback, Lightbox, MediaItem, Stars } from '../shared/ui';

/** One court / ground / table: its photos, timings and slot booking, then other courts of the same type. */
@Component({
  selector: 'app-facility-detail',
  imports: [RouterLink, DecimalPipe, MoneyPipe, SplitListPipe, Time12Pipe, Cover, ImgFallback, Lightbox, Stars, BookingPanel, CourtCard],
  template: `
    <div class="container page">
      @if (!f()) {
        <div class="loading">{{ notFound() ? 'This court is not available.' : 'Loading…' }}</div>
      } @else {
        @let fac = f();
        @let v = fac.venue;
        <a [routerLink]="['/search']" [queryParams]="{ categoryId: fac.categoryId }" class="small">← All {{ fac.category }} options</a>
        <div class="page-head mt-sm">
          <div>
            <h1>{{ fac.name }}</h1>
            <p class="muted" style="margin-bottom:4px">
              {{ fac.categoryIcon }} {{ fac.category }} at
              <a [routerLink]="['/providers', v.id]" class="strong">{{ v.businessName }}</a>
            </p>
            <p class="muted small" style="margin:0 0 4px">📍 {{ v.area ? v.area + ', ' : '' }}{{ v.city }}, {{ v.state }}, {{ v.country }}</p>
            <div><app-stars [rating]="rating()" /> <span class="small muted">{{ rating() ? (rating() | number: '1.1-1') : 'New' }} · {{ v.reviewCount }} reviews</span></div>
          </div>
          <a class="btn outline sm" target="_blank" [href]="'https://www.google.com/maps?q=' + v.latitude + ',' + v.longitude">🗺️ Directions</a>
        </div>

        <div class="gallery mb">
          @for (m of photos().slice(0, 5); track $index; let i = $index) {
            <button class="g-item" (click)="openPhotos(i)" [attr.aria-label]="'Open photo ' + (i + 1)">
              @if (m.mediaType === 'Video') {
                <video xFallback [src]="api.fileUrl(m.url)" muted preload="metadata"></video>
                <span class="play">▶</span>
              } @else {
                <img xFallback [src]="api.fileUrl(m.url)" [alt]="m.caption || fac.name" />
              }
            </button>
          } @empty {
            <app-cover [icon]="fac.categoryIcon" />
          }
          @if (photos().length > 1) {
            <button class="btn sm gallery-all" (click)="openPhotos(0)">🖼️ View all {{ photos().length }} photos</button>
          }
        </div>

        <div class="split">
          <div>
            <div class="card mb">
              <h2>About this {{ fac.category }}</h2>
              <p>{{ fac.description || v.description || 'No description yet.' }}</p>
              <div class="mb">
                @for (feat of fac.features | splitList; track feat) { <span class="chip">{{ feat }}</span> }
              </div>
              <dl class="kv">
                <dt>Price</dt><dd class="strong" style="color:var(--cyan)">{{ fac.pricePerSlot | money: v.currencyCode }} per {{ fac.slotDurationMinutes === 60 ? 'hour' : fac.slotDurationMinutes + ' min' }}</dd>
                <dt>Capacity</dt><dd>Up to {{ fac.capacity }} {{ fac.capacity === 1 ? 'person' : 'people' }}</dd>
                <dt>Slot length</dt><dd>{{ fac.slotDurationMinutes }} minutes</dd>
                <dt>Venue</dt><dd><a [routerLink]="['/providers', v.id]">{{ v.businessName }}</a></dd>
                <dt>Address</dt><dd>{{ v.address }}</dd>
                <dt>Contact</dt><dd>{{ v.mobile }}</dd>
              </dl>
            </div>

            <div class="card mb">
              <h2>Slot timings</h2>
              <table class="table">
                @for (a of fac.availability; track a.dayOfWeek) {
                  <tr [class.today-row]="isToday(a.dayOfWeek)">
                    <td>{{ dayName(a.dayOfWeek) }}{{ isToday(a.dayOfWeek) ? ' (today)' : '' }}</td>
                    <td class="right">{{ a.isClosed ? 'Closed' : (a.openTime | time12) + ' – ' + (a.closeTime | time12) }}</td>
                  </tr>
                } @empty {
                  <tr><td class="muted">Timings not set yet.</td></tr>
                }
              </table>
              <p class="small muted mt-sm">{{ fac.slotDurationMinutes }}-minute slots. Pick a date on the right to see which are free.</p>
            </div>
          </div>

          <aside class="card sticky booking-panel">
            <app-booking-panel [facility]="fac" [venue]="v" [closures]="closures()" />
          </aside>
        </div>

        <section class="mt-lg">
          <div class="page-head">
            <div>
              <h2 style="margin:0">More {{ fac.category }} options</h2>
              <p class="muted small" style="margin:4px 0 0">Other {{ fac.category }} options at different venues and locations — nearest first.</p>
            </div>
            <a class="btn outline sm" [routerLink]="['/search']" [queryParams]="{ categoryId: fac.categoryId }">View all</a>
          </div>
          <div class="grid g3">
            @for (c of similar(); track c.id) {
              <app-court-card [court]="c" [showDistance]="false" />
            } @empty {
              <div class="card empty" style="grid-column:1/-1"><p class="muted">No other {{ fac.category }} options listed yet.</p></div>
            }
          </div>
        </section>
      }
    </div>

    @if (viewer() !== null) {
      <app-lightbox [items]="photos()" [start]="viewer()!" [title]="f().name + ' · ' + f().venue.businessName"
        [actionLabel]="'Book ' + f().name" (close)="viewer.set(null)" (action)="bookNow()" />
    }
  `,
})
export class FacilityDetailPage {
  api = inject(ApiService);

  id = input.required<string>();

  data = signal<any>(null);
  notFound = signal(false);
  viewer = signal<number | null>(null);

  f = computed(() => this.data()?.facility);
  rating = computed<number | null>(() => this.data()?.rating ?? null);
  closures = computed<any[]>(() => this.data()?.closures ?? []);
  similar = computed<any[]>(() => this.data()?.similar ?? []);
  /** The court's own photos first, then venue-wide photos. */
  photos = computed<MediaItem[]>(() => {
    const f = this.f();
    if (!f) return [];
    const venue: MediaItem[] = (f.venue.media ?? []).map((m: MediaItem) => ({ ...m, caption: m.caption || f.venue.businessName }));
    return [...(f.media ?? []), ...venue];
  });

  constructor() {
    // reload when another court is opened from "More ... options" (same component, new id)
    effect(() => this.load(this.id()));
  }

  private load(id: string): void {
    this.data.set(null);
    this.notFound.set(false);
    this.viewer.set(null);
    this.api.get(`/facilities/${id}`).subscribe({
      next: (r) => this.data.set(r),
      error: () => this.notFound.set(true),
    });
  }

  dayName(d: number | string): string {
    return typeof d === 'number' ? DAYS[d] : d;
  }

  isToday(d: number | string): boolean {
    const today = new Date().getDay();
    return typeof d === 'number' ? d === today : d === DAYS[today];
  }

  openPhotos(start: number): void {
    this.viewer.set(start);
  }

  bookNow(): void {
    this.viewer.set(null);
    setTimeout(() => document.querySelector('.booking-panel')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }
}

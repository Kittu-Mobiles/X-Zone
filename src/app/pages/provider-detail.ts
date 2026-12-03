import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { DAYS } from '../core/models';
import { BookingPanel } from '../shared/booking-panel';
import { MoneyPipe, SplitListPipe, Time12Pipe } from '../shared/pipes';
import { Cover, ImgFallback, Lightbox, MediaItem, Stars } from '../shared/ui';

@Component({
  selector: 'app-provider-detail',
  imports: [RouterLink, DatePipe, DecimalPipe, MoneyPipe, Time12Pipe, SplitListPipe, Cover, ImgFallback, Lightbox, Stars, BookingPanel],
  template: `
    <div class="container page">
      @if (!p()) {
        <div class="loading">{{ notFound() ? 'Venue not found.' : 'Loading…' }}</div>
      } @else {
        <a routerLink="/search" class="small">← Back to search</a>
        <div class="page-head mt-sm">
          <div>
            <h1>{{ p().businessName }}</h1>
            <p class="muted">
              {{ p().categoryIcon }} {{ p().category }} · {{ p().area ? p().area + ', ' : '' }}{{ p().city }}, {{ p().state }}, {{ p().country }}
            </p>
            <div><app-stars [rating]="p().rating" /> <span class="small muted">{{ p().rating ? (p().rating | number: '1.1-1') : 'New' }} · {{ p().reviewCount }} reviews</span></div>
          </div>
          <a class="btn outline sm" target="_blank" [href]="'https://www.google.com/maps?q=' + p().latitude + ',' + p().longitude">🗺️ Directions</a>
        </div>

        <div class="gallery mb">
          @for (m of gallery(); track $index; let i = $index) {
            <button class="g-item" (click)="openVenueGallery(i)" [attr.aria-label]="'Open photo ' + (i + 1)">
              @if (m.mediaType === 'Video') {
                <video xFallback [src]="api.fileUrl(m.url)" muted preload="metadata"></video>
                <span class="play">▶</span>
              } @else {
                <img xFallback [src]="api.fileUrl(m.url)" [alt]="m.caption || p().businessName" />
              }
            </button>
          } @empty {
            <app-cover [icon]="p().categoryIcon" />
          }
          @if (allMedia().length > 1) {
            <button class="btn sm gallery-all" (click)="openVenueGallery(0)">🖼️ View all {{ allMedia().length }} photos</button>
          }
        </div>

        <div class="split">
          <div>
            <div class="card mb">
              <h2>About</h2>
              <p>{{ p().description || 'No description yet.' }}</p>
              <dl class="kv mt">
                <dt>Address</dt><dd>{{ p().address }}</dd>
                <dt>Owner</dt><dd>{{ p().ownerName }}</dd>
                <dt>Contact</dt><dd>{{ p().mobile }} · {{ p().email }}</dd>
                <dt>Currency</dt><dd>{{ p().currencyCode }}</dd>
              </dl>
            </div>

            <div class="card mb">
              <h2>Choose a facility</h2>
              <p class="muted small">Select the table, court, ground or room you want to book.</p>
              <div class="grid">
                @for (f of p().facilities; track f.id) {
                  <div class="facility-item" [class.selected]="facility()?.id === f.id" (click)="selectFacility(f)">
                    @if (f.photo) {
                      <button class="fthumb" (click)="$event.stopPropagation(); openFacilityGallery(f, 0)" [attr.aria-label]="'See photos of ' + f.name">
                        <img xFallback [src]="api.fileUrl(f.photo)" [alt]="f.name" loading="lazy" />
                        <span class="fcount">📷 {{ facilityMedia(f).length }}</span>
                      </button>
                    } @else {
                      <div class="ficon">{{ f.categoryIcon }}</div>
                    }
                    <div>
                      <div class="strong">{{ f.name }} <a class="flink" [routerLink]="['/courts', f.id]" (click)="$event.stopPropagation()">View details →</a></div>
                      <div class="small muted">{{ f.category }} · up to {{ f.capacity }} people · {{ f.slotDurationMinutes }} min slots</div>
                      <div>
                        @for (feat of f.features | splitList; track feat) { <span class="chip">{{ feat }}</span> }
                      </div>
                    </div>
                    <div class="fprice">{{ f.pricePerSlot | money: p().currencyCode }}<div class="small muted">per {{ f.slotDurationMinutes === 60 ? 'hour' : f.slotDurationMinutes + ' min' }}</div></div>
                  </div>
                } @empty {
                  <p class="muted">This venue has not added any bookable facilities yet.</p>
                }
              </div>
              @if (facility(); as f) {
                @if (facilityMedia(f).length) {
                  <h3 class="mt">Photos · {{ f.name }} <span class="small muted">({{ facilityMedia(f).length }})</span></h3>
                  <div class="fac-photos">
                    @for (m of facilityMedia(f); track $index; let i = $index) {
                      <button class="fac-photo" (click)="openFacilityGallery(f, i)" [attr.aria-label]="'Open photo ' + (i + 1) + ' of ' + f.name">
                        @if (m.mediaType === 'Video') {
                          <video xFallback [src]="api.fileUrl(m.url)" muted preload="metadata"></video>
                          <span class="play">▶</span>
                        } @else {
                          <img xFallback [src]="api.fileUrl(m.url)" [alt]="m.caption || f.name" loading="lazy" />
                        }
                      </button>
                    }
                  </div>
                } @else {
                  <p class="small muted mt">{{ f.name }} has no photos yet.</p>
                }
                <h3 class="mt">Opening hours · {{ f.name }}</h3>
                <table class="table">
                  @for (a of f.availability; track a.dayOfWeek) {
                    <tr>
                      <td>{{ dayName(a.dayOfWeek) }}</td>
                      <td class="right">{{ a.isClosed ? 'Closed' : (a.openTime | time12) + ' – ' + (a.closeTime | time12) }}</td>
                    </tr>
                  }
                </table>
              }
            </div>

            <div class="card">
              <h2>Reviews</h2>
              <ul class="list-plain">
                @for (r of reviews(); track r.id) {
                  <li>
                    <div class="btn-row"><strong>{{ r.userName }}</strong> <app-stars [rating]="r.rating" /> <span class="small muted">{{ r.createdAt | date: 'mediumDate' }}</span></div>
                    <p>{{ r.comment }}</p>
                    @if (r.providerReply) { <p class="small reply">💬 <strong>Owner:</strong> {{ r.providerReply }}</p> }
                  </li>
                } @empty {
                  <li class="muted">No reviews yet.</li>
                }
              </ul>
            </div>
          </div>

          <!-- ============================ booking panel -->
          <aside class="card sticky booking-panel">
            <app-booking-panel [facility]="facility()" [venue]="p()" [closures]="closures()" />
          </aside>
        </div>
      }
    </div>

    @if (viewer(); as v) {
      <app-lightbox [items]="v.items" [start]="v.start" [title]="v.title"
        [actionLabel]="v.facility ? 'Book ' + v.facility.name : ''"
        (close)="viewer.set(null)" (action)="bookFromViewer()" />
    }
  `,
})
export class ProviderDetailPage implements OnInit {
  api = inject(ApiService);

  id = input.required<string>();

  data = signal<any>(null);
  notFound = signal(false);
  p = computed(() => this.data()?.provider);
  reviews = computed<any[]>(() => this.data()?.reviews ?? []);
  closures = computed<any[]>(() => this.data()?.closures ?? []);
  /** Venue photos first, then the photos of every ground / court / table (labelled with its name). */
  allMedia = computed<MediaItem[]>(() => {
    const p = this.p();
    if (!p) return [];
    const venue: MediaItem[] = p.media ?? [];
    const facilities: MediaItem[] = (p.facilities ?? []).flatMap((f: any) =>
      this.facilityMedia(f).map((m) => ({ ...m, caption: m.caption ? `${f.name} · ${m.caption}` : f.name })),
    );
    return [...venue, ...facilities];
  });
  gallery = computed(() => this.allMedia().slice(0, 5));
  viewer = signal<{ items: MediaItem[]; start: number; title: string; facility?: any } | null>(null);

  /** Facility shown in the booking panel. */
  facility = signal<any>(null);

  ngOnInit(): void {
    this.api.get(`/providers/${this.id()}`).subscribe({
      next: (r) => {
        this.data.set(r);
        const first = r.provider.facilities?.[0];
        if (first) this.selectFacility(first);
      },
      error: () => this.notFound.set(true),
    });
  }

  dayName(d: number | string): string {
    return typeof d === 'number' ? DAYS[d] : d;
  }

  /** Photos/videos of one facility (falls back to its cover photo for an older API). */
  facilityMedia(f: any): MediaItem[] {
    if (f?.media?.length) return f.media;
    return f?.photo ? [{ url: f.photo, mediaType: 'Image' }] : [];
  }

  openVenueGallery(start: number): void {
    this.viewer.set({ items: this.allMedia(), start, title: this.p().businessName });
  }

  openFacilityGallery(f: any, start: number): void {
    this.selectFacility(f);
    this.viewer.set({ items: this.facilityMedia(f), start, title: `${f.name} · ${this.p().businessName}`, facility: f });
  }

  /** "Book this court" from the photo viewer: select it and jump to the booking panel. */
  bookFromViewer(): void {
    const f = this.viewer()?.facility;
    this.viewer.set(null);
    if (!f) return;
    this.selectFacility(f);
    setTimeout(() => document.querySelector('.booking-panel')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  selectFacility(f: any): void {
    if (this.facility()?.id !== f.id) this.facility.set(f);
  }
}

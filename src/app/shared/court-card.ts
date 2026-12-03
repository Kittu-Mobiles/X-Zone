import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { MoneyPipe, SplitListPipe } from './pipes';
import { Cover, Stars } from './ui';

/** One bookable court / ground / table, as returned by GET /api/facilities. Opens its own page. */
@Component({
  selector: 'app-court-card',
  imports: [RouterLink, MoneyPipe, SplitListPipe, Cover, Stars],
  host: { class: 'court-card' },
  template: `
    @let c = court();
    <a class="pcard" [routerLink]="['/courts', c.id]">
      <div class="cover-wrap">
        <app-cover [src]="api.fileUrl(c.photo)" [icon]="c.categoryIcon" [alt]="c.name" />
        @if (c.isFeatured) { <span class="featured">★ Featured</span> }
        @if (c.acceptsUpi) { <span class="upi-tag">UPI advance</span> }
        @if (c.photoCount > 1) { <span class="photo-count">📷 {{ c.photoCount }}</span> }
      </div>
      <div class="body">
        <div class="title">{{ c.name }}</div>
        <div class="small venue-name">{{ c.categoryIcon }} {{ c.businessName }}</div>
        <div class="muted small">📍 {{ c.area ? c.area + ', ' : '' }}{{ c.city }}, {{ c.country }}</div>
        <div>
          <app-stars [rating]="c.rating" />
          <span class="small muted"> {{ c.rating ?? 'New' }} ({{ c.reviewCount }})</span>
          @if (c.distanceKm !== null && c.distanceKm !== undefined && showDistance()) { <span class="small muted"> · {{ c.distanceKm }} km</span> }
        </div>
        <div>
          @for (feat of c.features | splitList; track feat; let i = $index) {
            @if (i < 3) { <span class="chip">{{ feat }}</span> }
          }
        </div>
        <div class="meta">
          <span class="small muted">Up to {{ c.capacity }} · {{ c.slotDurationMinutes }} min</span>
          <span class="price">{{ c.pricePerSlot | money: c.currencyCode }}<span class="small muted"> / {{ c.slotDurationMinutes === 60 ? 'hr' : c.slotDurationMinutes + ' min' }}</span></span>
        </div>
      </div>
    </a>
  `,
})
export class CourtCard {
  api = inject(ApiService);
  court = input.required<any>();
  showDistance = input(true);
}

import { Component, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Category } from '../core/models';

@Component({
  selector: 'app-home',
  imports: [FormsModule, RouterLink],
  template: `
    @if (auth.user() && !auth.user()!.countryId) {
      <div class="container mt"><div class="alert info">🌍 Set your country to see membership prices in your currency. <a routerLink="/membership">Choose country</a></div></div>
    }
    <section class="hero">
      <div class="container">
        <p class="small text-orange strong" style="letter-spacing:2px">HI {{ firstName() }} 👋 · WELCOME TO THE ZONE</p>
        <h1>Book <em>courts, tables</em> &amp; <b>pubs</b> near you.</h1>
        <p class="lead">Cricket, badminton, 8-ball pool, gaming lounges, pub tables, coworking desks and studios — pick a slot and book. Anywhere in the world.</p>
        <form class="hero-search" (ngSubmit)="go()">
          <select [(ngModel)]="categoryId" name="cat">
            <option [ngValue]="null">All categories</option>
            @for (c of categories(); track c.id) {
              <option [ngValue]="c.id">{{ c.icon }} {{ c.name }}</option>
            }
          </select>
          <input [(ngModel)]="q" name="q" placeholder="Venue, area or keyword (e.g. Kukatpally)" />
          <button class="btn primary" type="submit">Search</button>
          <button class="btn accent" type="button" (click)="nearMe()">📍 Near me</button>
        </form>
      </div>
    </section>

    <section class="section">
      <div class="container">
        <div class="page-head">
          <div>
            <h2>What do you want to book?</h2>
            <p class="muted">Every venue type works the same way — choose, pick a slot, book.</p>
          </div>
        </div>
        <div class="cat-grid">
          @for (c of categories(); track c.id) {
            <div class="cat" (click)="openCategory(c.id)">
              <div class="icon">{{ c.icon }}</div>
              <div class="name">{{ c.name }}</div>
            </div>
          }
        </div>
      </div>
    </section>

    <section class="section alt">
      <div class="container">
        <h2 class="center">How it works</h2>
        <div class="grid g4 steps mt">
          <div class="card step-card"><h3>Choose location</h3><p class="muted small">Country → State → City → Area, or just tap “Near me”.</p></div>
          <div class="card step-card"><h3>Pick a venue</h3><p class="muted small">Compare photos, prices, ratings and facilities.</p></div>
          <div class="card step-card"><h3>Select a slot</h3><p class="muted small">Choose the table, court or room and a free time slot.</p></div>
          <div class="card step-card"><h3>Pay &amp; play</h3><p class="muted small">Pay online to confirm, the rest at the venue. Get your receipt instantly.</p></div>
        </div>
      </div>
    </section>

  `,
})
export class HomePage implements OnInit {
  api = inject(ApiService);
  private router = inject(Router);
  auth = inject(AuthService);

  categories = signal<Category[]>([]);
  firstName = () => (this.auth.user()?.fullName || 'player').split(' ')[0].toUpperCase();
  categoryId: number | null = null;
  q = '';

  ngOnInit(): void {
    this.api.get<Category[]>('/categories').subscribe((r) => this.categories.set(r));
  }

  go(): void {
    this.router.navigate(['/search'], { queryParams: { categoryId: this.categoryId, q: this.q || null } });
  }

  openCategory(id: number): void {
    this.router.navigate(['/search'], { queryParams: { categoryId: id } });
  }

  nearMe(): void {
    this.router.navigate(['/search'], { queryParams: { near: 1, categoryId: this.categoryId } });
  }
}

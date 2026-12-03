import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { MoneyPipe } from '../shared/pipes';
import { StatusBadge } from '../shared/ui';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-facilities',
  imports: [FormsModule, MoneyPipe, StatusBadge, Pager],
  template: `
    <div class="page-head">
      <div><h1>Facilities</h1><p class="muted">Every bookable resource across all providers.</p></div>
      <div class="inline-form">
        <div class="field"><input [(ngModel)]="q" (keyup.enter)="search()" placeholder="Search name, provider, city, category" aria-label="Search facilities" /></div>
        <button class="btn outline" (click)="search()">Search</button>
      </div>
    </div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Facility</th><th>Category</th><th>Provider</th><th>City</th><th>Price</th><th>Slot</th><th>Status</th></tr></thead>
          <tbody>
            @for (f of list(); track f.id) {
              <tr>
                <td class="strong">{{ f.name }}</td>
                <td class="nowrap">{{ f.categoryIcon }} {{ f.category }}</td>
                <td>{{ f.providerName }}</td>
                <td>{{ f.city }}</td>
                <td class="nowrap">{{ f.pricePerSlot | money: f.currencyCode }}</td>
                <td>{{ f.slotDurationMinutes }} min</td>
                <td><app-badge [value]="f.status" /></td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="muted center">{{ loaded() ? 'No facilities found.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminFacilitiesPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  loaded = signal(false);
  q = '';

  // pagination (the server sends one page; search runs on the server across all pages)
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  ngOnInit(): void {
    this.load();
  }

  search(): void {
    this.page.set(1);
    this.load();
  }

  goPage(p: number): void {
    this.page.set(p);
    this.load();
  }

  setSize(s: number): void {
    this.pageSize.set(s);
    this.page.set(1);
    this.load();
  }

  load(): void {
    this.api.get<Paged<any>>('/admin/facilities', { q: this.q, page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

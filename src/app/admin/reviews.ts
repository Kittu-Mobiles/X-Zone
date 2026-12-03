import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { UtcPipe } from '../shared/pipes';
import { Stars } from '../shared/ui';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-reviews',
  imports: [DatePipe, UtcPipe, Stars, Pager],
  template: `
    <div class="page-head"><div><h1>Reviews</h1><p class="muted">Moderate ratings and reviews.</p></div></div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Rating</th><th>Review</th><th>User</th><th>Provider</th><th>Date</th><th></th></tr></thead>
          <tbody>
            @for (r of list(); track r.id) {
              <tr>
                <td class="nowrap"><app-stars [rating]="r.rating" /></td>
                <td>{{ r.comment }}@if (r.providerReply) {<div class="small muted">↳ {{ r.providerReply }}</div>}</td>
                <td>{{ r.userName }}</td>
                <td>{{ r.providerName }}</td>
                <td class="small nowrap">{{ r.createdAt | utc | date: 'mediumDate' }}</td>
                <td><button class="btn xs danger-outline" [disabled]="deleting() === r.id" (click)="remove(r.id)">Delete</button></td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted center">{{ loaded() ? 'No reviews.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminReviewsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  loaded = signal(false);
  deleting = signal<number | null>(null);
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  ngOnInit(): void {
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

  /** Reloads the current page (the server moves back a page if this one became empty). */
  load(): void {
    this.api.get<Paged<any>>('/admin/reviews', { page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  remove(id: number): void {
    if (!confirm('Delete this review?')) return;
    this.deleting.set(id);
    this.api.post(`/admin/reviews/${id}/delete`).subscribe({
      next: () => {
        this.deleting.set(null);
        this.load();
      },
      error: (e) => {
        this.deleting.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }
}

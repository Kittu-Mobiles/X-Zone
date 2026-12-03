import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { UtcPipe } from '../shared/pipes';
import { StatusBadge } from '../shared/ui';
import { Paged, Pager } from '../shared/pager';

@Component({
  selector: 'app-admin-complaints',
  imports: [FormsModule, DatePipe, UtcPipe, StatusBadge, Pager],
  template: `
    <div class="page-head"><div><h1>Complaints</h1><p class="muted">Respond to issues raised by users and providers.</p></div></div>
    <div class="grid">
      @for (c of list(); track c.id) {
        <div class="card">
          <div class="card-head">
            <div>
              <h3>{{ c.subject }}</h3>
              <div class="small muted">
                {{ c.userName }} ({{ c.userRole }}, {{ c.userEmail }}) · {{ c.createdAt | utc | date: 'medium' }}
                @if (c.providerName) { · re: {{ c.providerName }} }
                @if (c.bookingNumber) { · #{{ c.bookingNumber }} }
              </div>
            </div>
            <app-badge [value]="c.status" />
          </div>
          <p>{{ c.description }}</p>
          <div class="inline-form">
            <div class="field" style="max-width:180px">
              <label [for]="'cs-' + c.id">Status</label>
              <select [id]="'cs-' + c.id" [(ngModel)]="c.status">
                <option>Open</option><option>InProgress</option><option>Resolved</option><option>Closed</option>
              </select>
            </div>
            <div class="field"><label [for]="'cr-' + c.id">Response to user</label><input [id]="'cr-' + c.id" [(ngModel)]="c.adminResponse" placeholder="Write a response…" /></div>
            <button class="btn primary" [disabled]="saving() === c.id" (click)="save(c)">{{ saving() === c.id ? 'Saving…' : 'Update' }}</button>
          </div>
        </div>
      } @empty {
        @if (loaded()) {
          <div class="card empty"><div class="big">✅</div><p>No complaints.</p></div>
        } @else {
          <div class="loading">Loading…</div>
        }
      }
    </div>
    <div class="card flush mt">
      <app-pager [page]="page()" [pageSize]="pageSize()" [total]="total()" (pageChange)="goPage($event)" (sizeChange)="setSize($event)" />
    </div>
  `,
})
export class AdminComplaintsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  loaded = signal(false);
  saving = signal<number | null>(null);
  page = signal(1);
  pageSize = signal(20);
  total = signal(0);

  ngOnInit(): void {
    this.load();
  }

  goPage(p: number): void {
    this.page.set(p);
    this.load();
    window.scrollTo({ top: 0 });
  }

  setSize(s: number): void {
    this.pageSize.set(s);
    this.page.set(1);
    this.load();
  }

  load(): void {
    this.api.get<Paged<any>>('/admin/complaints', { page: this.page(), pageSize: this.pageSize() }).subscribe({
      next: (r) => {
        this.list.set(r.items);
        this.total.set(r.total);
        this.page.set(r.page);
        this.loaded.set(true);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  save(c: any): void {
    this.saving.set(c.id);
    this.api.post(`/admin/complaints/${c.id}`, { status: c.status, adminResponse: c.adminResponse }).subscribe({
      next: () => {
        this.saving.set(null);
        this.toast.success('Complaint updated and user notified.');
        this.load();
      },
      error: (e) => {
        this.saving.set(null);
        this.toast.error(errMsg(e));
      },
    });
  }
}

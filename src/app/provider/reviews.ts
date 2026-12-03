import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { UtcPipe } from '../shared/pipes';
import { Stars } from '../shared/ui';

@Component({
  selector: 'app-provider-reviews',
  imports: [FormsModule, DatePipe, UtcPipe, Stars],
  template: `
    <div class="page-head"><div><h1>Reviews</h1><p class="muted">Reply to customer feedback — replies are public.</p></div></div>
    <div class="grid">
      @for (r of list(); track r.id) {
        <div class="card">
          <div class="btn-row"><strong>{{ r.userName }}</strong> <app-stars [rating]="r.rating" /> <span class="small muted">{{ r.facilityName }} · {{ r.createdAt | utc | date: 'mediumDate' }}</span></div>
          <p class="mt-sm">{{ r.comment || '(no comment)' }}</p>
          @if (r.providerReply) {
            <p class="small reply">💬 <strong>Your reply:</strong> {{ r.providerReply }}</p>
          } @else {
            <div class="inline-form">
              <div class="field"><input [(ngModel)]="replies[r.id]" placeholder="Write a reply…" /></div>
              <button class="btn outline sm" [disabled]="!replies[r.id]" (click)="reply(r.id)">Reply</button>
            </div>
          }
        </div>
      } @empty {
        <div class="card empty"><div class="big">⭐</div><p>No reviews yet.</p></div>
      }
    </div>
  `,
})
export class ProviderReviewsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  replies: Record<number, string> = {};

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get<any[]>('/provider/reviews').subscribe((r) => this.list.set(r));
  }

  reply(id: number): void {
    this.api.post(`/provider/reviews/${id}/reply`, { reply: this.replies[id] }).subscribe({
      next: () => {
        this.toast.success('Reply posted.');
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

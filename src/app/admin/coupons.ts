import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg, isoDate } from '../core/api.service';
import { ToastService } from '../core/toast.service';

@Component({
  selector: 'app-admin-coupons',
  imports: [FormsModule, DatePipe],
  template: `
    <div class="page-head">
      <div><h1>Coupons</h1><p class="muted">Percentage discounts with an optional cap (in the booking's currency).</p></div>
      <button class="btn primary" (click)="openNew()">+ New coupon</button>
    </div>
    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Code</th><th>Discount</th><th>Max</th><th>Valid</th><th>Used</th><th>Active</th><th></th></tr></thead>
          <tbody>
            @for (c of list(); track c.id) {
              <tr>
                <td><strong>{{ c.code }}</strong><div class="small muted">{{ c.description }}</div></td>
                <td>{{ c.discountPercent }}%</td>
                <td>{{ c.maxDiscount || '—' }}</td>
                <td class="small nowrap">{{ c.validFrom | date: 'd MMM y' }} → {{ c.validTo | date: 'd MMM y' }}@if (isExpired(c)) { <span class="badge red">expired</span> }</td>
                <td>{{ c.usedCount }}{{ c.usageLimit ? ' / ' + c.usageLimit : '' }}</td>
                <td><span class="badge" [class.cyan]="c.isActive" [class.red]="!c.isActive">{{ c.isActive ? 'Yes' : 'No' }}</span></td>
                <td class="right nowrap">
                  <button class="btn xs outline" (click)="edit(c)">Edit</button>
                  <button class="btn xs danger-outline" (click)="remove(c)">Delete</button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (form(); as f) {
      <div class="modal-backdrop" (click)="form.set(null)">
        <div class="modal" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>{{ f.id ? 'Edit coupon' : 'New coupon' }}</h2><button class="x-btn" (click)="form.set(null)">×</button></div>
          <div class="form-grid">
            <div class="field"><label>Code</label><input [(ngModel)]="f.code" style="text-transform:uppercase" /></div>
            <div class="field"><label>Discount %</label><input type="number" min="0" max="100" [(ngModel)]="f.discountPercent" /></div>
            <div class="field full"><label>Description</label><input [(ngModel)]="f.description" /></div>
            <div class="field"><label>Max discount (0 = no cap)</label><input type="number" min="0" [(ngModel)]="f.maxDiscount" /></div>
            <div class="field"><label>Usage limit (0 = unlimited)</label><input type="number" min="0" [(ngModel)]="f.usageLimit" /></div>
            <div class="field"><label>Valid from</label><input type="date" [(ngModel)]="f.validFrom" /></div>
            <div class="field"><label>Valid to</label><input type="date" [(ngModel)]="f.validTo" /></div>
          </div>
          <label class="check mb"><input type="checkbox" [(ngModel)]="f.isActive" /> Active</label>
          <div><button class="btn primary" [disabled]="!f.code" (click)="save(f)">Save</button></div>
        </div>
      </div>
    }
  `,
})
export class AdminCouponsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<any[]>([]);
  form = signal<any>(null);
  today = isoDate(new Date());

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get<any[]>('/admin/coupons').subscribe((r) => this.list.set(r));
  }

  isExpired(c: any): boolean {
    return c.validTo < this.today;
  }

  openNew(): void {
    const to = new Date();
    to.setMonth(to.getMonth() + 3);
    this.form.set({ code: '', description: '', discountPercent: 10, maxDiscount: 0, usageLimit: 0, validFrom: this.today, validTo: isoDate(to), isActive: true });
  }

  edit(c: any): void {
    this.form.set({ ...c });
  }

  save(f: any): void {
    const req = f.id ? this.api.post(`/admin/coupons/${f.id}`, f) : this.api.post('/admin/coupons', f);
    req.subscribe({
      next: () => {
        this.toast.success('Coupon saved.');
        this.form.set(null);
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  remove(c: any): void {
    if (!confirm(`Delete coupon ${c.code}?`)) return;
    this.api.post(`/admin/coupons/${c.id}/delete`).subscribe({ next: () => this.load(), error: (e) => this.toast.error(errMsg(e)) });
  }
}

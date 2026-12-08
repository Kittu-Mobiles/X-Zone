import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { Category } from '../core/models';
import { ToastService } from '../core/toast.service';

@Component({
  selector: 'app-admin-categories',
  imports: [FormsModule],
  template: `
    <div class="page-head"><div><h1>Categories</h1><p class="muted">Service types users can search for and providers can offer.</p></div></div>
    <div class="split">
      <div class="card flush">
        <table class="table">
          <thead><tr><th></th><th>Name</th><th>Description</th><th>Active</th><th></th></tr></thead>
          <tbody>
            @for (c of list(); track c.id) {
              <tr>
                <td style="font-size:24px">{{ c.icon }}</td>
                <td class="strong">{{ c.name }}@if (c.minimumAge) { <span class="badge amber">{{ c.minimumAge }}+</span> }</td>
                <td class="small muted">{{ c.description }}</td>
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
      <div class="card sticky">
        <h3>{{ form.id ? 'Edit category' : 'Add category' }}</h3>
        <div class="field"><label>Icon (emoji)</label><input [(ngModel)]="form.icon" maxlength="4" /></div>
        <div class="field"><label>Name</label><input [(ngModel)]="form.name" /></div>
        <div class="field"><label>Description</label><input [(ngModel)]="form.description" /></div>
        <label class="check mb"><input type="checkbox" [(ngModel)]="form.isActive" /> Active</label>
        <label class="check mb"><input type="checkbox" [(ngModel)]="form.asksGuestCount" /> Ask number of guests when booking (pubs, party spaces)</label>
        <div class="field">
          <label>Minimum age to book</label>
          <input type="number" [(ngModel)]="form.minimumAge" min="1" max="99" placeholder="No age limit" />
          <span class="small muted">Leave empty for no limit. Customers give their date of birth and confirm all guests are of age.</span>
        </div>
        <div class="btn-row">
          <button class="btn primary" [disabled]="!form.name" (click)="save()">Save</button>
          @if (form.id) { <button class="btn outline" (click)="reset()">Cancel</button> }
        </div>
      </div>
    </div>
  `,
})
export class AdminCategoriesPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  list = signal<Category[]>([]);
  form: { id?: number; name: string; icon: string; description: string; isActive: boolean; asksGuestCount: boolean; minimumAge: number | null } = this.blank();

  blank() {
    return { name: '', icon: '🏟️', description: '', isActive: true, asksGuestCount: false, minimumAge: null as number | null };
  }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.get<Category[]>('/categories', { all: true }).subscribe((r) => this.list.set(r));
  }

  edit(c: Category): void {
    this.form = { id: c.id, name: c.name, icon: c.icon, description: c.description, isActive: c.isActive, asksGuestCount: c.asksGuestCount, minimumAge: c.minimumAge };
  }

  reset(): void {
    this.form = this.blank();
  }

  save(): void {
    const body = { ...this.form, minimumAge: this.form.minimumAge || null };
    const req = this.form.id ? this.api.post(`/categories/${this.form.id}`, body) : this.api.post('/categories', body);
    req.subscribe({
      next: () => {
        this.toast.success('Category saved.');
        this.reset();
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  remove(c: Category): void {
    if (!confirm(`Delete ${c.name}?`)) return;
    this.api.post(`/categories/${c.id}/delete`).subscribe({ next: () => this.load(), error: (e) => this.toast.error(errMsg(e)) });
  }
}

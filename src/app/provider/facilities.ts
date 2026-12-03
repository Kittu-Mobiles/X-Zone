import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService, errMsg } from '../core/api.service';
import { Category } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, SplitListPipe } from '../shared/pipes';
import { ImgFallback, StatusBadge } from '../shared/ui';

interface FacilityForm {
  id?: number;
  name: string;
  categoryId: number | null;
  description: string;
  capacity: number;
  pricePerSlot: number;
  slotDurationMinutes: number;
  features: string;
  status: 'Active' | 'Inactive' | 'Maintenance';
}

/** A photo picked in the form, uploaded when the facility is saved. */
interface PendingFile {
  file: File;
  preview: string;
  isVideo: boolean;
}

const IMAGE_EXT = ['.jpg', '.jpeg', '.png', '.webp', '.gif'];
const VIDEO_EXT = ['.mp4', '.webm', '.mov'];
const MAX_IMAGE_BYTES = 5_000_000;

@Component({
  selector: 'app-facilities',
  imports: [FormsModule, RouterLink, MoneyPipe, SplitListPipe, StatusBadge, ImgFallback],
  template: `
    <div class="page-head">
      <div><h1>Facilities &amp; pricing</h1><p class="muted">Each table, court, ground, desk or room is a separately bookable facility with its own price, schedule and photos.</p></div>
      <button class="btn primary" (click)="openNew()">+ Add facility</button>
    </div>

    <div class="card flush">
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Facility</th><th>Category</th><th>Capacity</th><th>Price</th><th>Slot</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (f of list(); track f.id) {
              <tr>
                <td>
                  <div class="fac-cell">
                    <button class="fac-thumb" type="button" (click)="edit(f)" [title]="photoCount(f) ? 'Manage photos' : 'Add photos'">
                      @if (f.photo) {
                        <img xFallback [src]="api.fileUrl(f.photo)" [alt]="f.name" loading="lazy" />
                        <span class="fcount">📷 {{ photoCount(f) }}</span>
                      } @else {
                        <span class="add">📷<br />Add</span>
                      }
                    </button>
                    <div>
                      <strong>{{ f.name }}</strong>
                      <div>@for (x of f.features | splitList; track x) { <span class="chip">{{ x }}</span> }</div>
                      @if (!photoCount(f)) { <div class="small text-orange">No photos yet — customers see only an icon.</div> }
                    </div>
                  </div>
                </td>
                <td class="nowrap">{{ f.categoryIcon }} {{ f.category }}</td>
                <td>{{ f.capacity }}</td>
                <td class="strong nowrap">{{ f.pricePerSlot | money: currency() }}</td>
                <td>{{ f.slotDurationMinutes }} min</td>
                <td><app-badge [value]="f.status" /></td>
                <td class="right nowrap">
                  <a class="btn xs outline" routerLink="/provider/availability" [queryParams]="{ facilityId: f.id }">Hours</a>
                  <button class="btn xs outline" (click)="edit(f)">Edit</button>
                  <button class="btn xs danger-outline" (click)="remove(f)">Delete</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="7"><div class="empty"><div class="big">🏟️</div><p>Add your first facility, e.g. “Pool Table 1” or “Badminton Court 2”.</p></div></td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (form(); as f) {
      <div class="modal-backdrop" (click)="close()">
        <div class="modal wide" (click)="$event.stopPropagation()">
          <div class="modal-head"><h2>{{ f.id ? 'Edit facility' : 'New facility' }}</h2><button class="x-btn" (click)="close()">×</button></div>
          <form (ngSubmit)="save(f)" #nf="ngForm">
            <div class="form-grid">
              <div class="field full"><label>Name</label><input name="name" [(ngModel)]="f.name" required placeholder="e.g. Pool Table 2" /></div>
              <div class="field">
                <label>Category</label>
                <select name="cat" [(ngModel)]="f.categoryId" required>
                  <option [ngValue]="null">Select</option>
                  @for (c of categories(); track c.id) { <option [ngValue]="c.id">{{ c.icon }} {{ c.name }}</option> }
                </select>
              </div>
              <div class="field">
                <label>Status</label>
                <select name="status" [(ngModel)]="f.status">
                  <option value="Active">Active</option>
                  <option value="Maintenance">Maintenance</option>
                  <option value="Inactive">Inactive</option>
                </select>
              </div>
              <div class="field"><label>Price per slot ({{ currency() }})</label><input name="price" type="number" min="0" step="0.01" [(ngModel)]="f.pricePerSlot" required /></div>
              <div class="field">
                <label>Slot duration</label>
                <select name="dur" [(ngModel)]="f.slotDurationMinutes">
                  <option [ngValue]="30">30 minutes</option>
                  <option [ngValue]="60">1 hour</option>
                  <option [ngValue]="90">1.5 hours</option>
                  <option [ngValue]="120">2 hours</option>
                  <option [ngValue]="240">4 hours</option>
                </select>
              </div>
              <div class="field"><label>Capacity (people)</label><input name="cap" type="number" min="1" [(ngModel)]="f.capacity" required /></div>
              <div class="field"><label>Features (comma separated)</label><input name="feat" [(ngModel)]="f.features" placeholder="AC, Floodlights, Cues provided" /></div>
              <div class="field full"><label>Description</label><textarea name="desc" [(ngModel)]="f.description"></textarea></div>

              <!-- ============================ photos of this facility -->
              <div class="field full">
                <label>Photos of {{ f.name || 'this facility' }}</label>
                <p class="small muted" style="margin:0 0 8px">Customers see these when they open this court / ground / table. The first photo is its cover. Images up to 5 MB, or short videos.</p>
                <div class="photo-pick">
                  @for (m of existing(); track m.id; let i = $index) {
                    <div class="pp-item">
                      @if (m.mediaType === 'Video') { <video xFallback [src]="api.fileUrl(m.url)" muted preload="metadata"></video><span class="pp-badge">🎬</span> }
                      @else { <img xFallback [src]="api.fileUrl(m.url)" [alt]="m.caption || f.name" /> }
                      @if (i === 0) { <span class="pp-cover">Cover</span> }
                      <button type="button" class="btn xs danger pp-del" title="Delete photo" (click)="deleteExisting(m)">✕</button>
                    </div>
                  }
                  @for (p of pending(); track p.preview; let i = $index) {
                    <div class="pp-item pending">
                      @if (p.isVideo) { <div class="pp-video">🎬<span>{{ p.file.name }}</span></div> }
                      @else { <img [src]="p.preview" [alt]="p.file.name" /> }
                      @if (!existing().length && i === 0) { <span class="pp-cover">Cover</span> }
                      <span class="pp-new">New</span>
                      <button type="button" class="btn xs danger pp-del" title="Remove" (click)="removePending(i)">✕</button>
                    </div>
                  }
                  <label class="pp-add">
                    <input type="file" multiple accept="image/*,video/mp4,video/webm,video/quicktime" (change)="pick($event)" hidden />
                    <span class="big">📷</span>
                    <span class="small strong">Add photos</span>
                  </label>
                </div>
                @if (!existing().length && !pending().length) {
                  <p class="small text-orange" style="margin:6px 0 0">Add at least one photo — facilities with photos get far more bookings.</p>
                }
              </div>
            </div>
            <div class="btn-row">
              <button class="btn primary" [disabled]="nf.invalid || busy()">
                {{ busy() ? progress() : pending().length ? 'Save & upload ' + pending().length + ' photo' + (pending().length === 1 ? '' : 's') : 'Save' }}
              </button>
              <button type="button" class="btn outline" [disabled]="busy()" (click)="close()">Cancel</button>
            </div>
          </form>
        </div>
      </div>
    }
  `,
})
export class FacilitiesPage implements OnInit, OnDestroy {
  api = inject(ApiService);
  private toast = inject(ToastService);

  list = signal<any[]>([]);
  categories = signal<Category[]>([]);
  currency = signal('USD');
  form = signal<FacilityForm | null>(null);
  /** Photos already saved for the facility being edited. */
  existing = signal<any[]>([]);
  /** Photos picked in the form, uploaded on Save. */
  pending = signal<PendingFile[]>([]);
  busy = signal(false);
  progress = signal('');

  ngOnInit(): void {
    this.load();
    // only the services the Super Admin allows in this venue's city
    this.api.get<Category[]>('/provider/categories').subscribe({ next: (r) => this.categories.set(r), error: () => {} });
    this.api.get('/provider/profile').subscribe((p) => this.currency.set(p.currencyCode));
  }

  ngOnDestroy(): void {
    this.clearPending();
  }

  load(): void {
    this.api.get<any[]>('/provider/facilities').subscribe((r) => {
      this.list.set(r);
      // keep the open form's photo list in sync after a delete / upload
      const id = this.form()?.id;
      if (id) this.existing.set(r.find((x) => x.id === id)?.media ?? []);
    });
  }

  photoCount(f: any): number {
    return f.media?.length ?? (f.photo ? 1 : 0);
  }

  openNew(): void {
    this.clearPending();
    this.existing.set([]);
    this.form.set({ name: '', categoryId: null, description: '', capacity: 4, pricePerSlot: 0, slotDurationMinutes: 60, features: '', status: 'Active' });
  }

  edit(f: any): void {
    this.clearPending();
    this.existing.set(f.media ?? []);
    // a court whose service was later switched off here keeps its category while other details are edited
    if (f.categoryId && !this.categories().some((c) => c.id === f.categoryId)) {
      this.categories.update((list) => [...list, { id: f.categoryId, name: `${f.category} (not offered here now)`, icon: f.categoryIcon } as Category]);
    }
    this.form.set({
      id: f.id, name: f.name, categoryId: f.categoryId, description: f.description, capacity: f.capacity,
      pricePerSlot: f.pricePerSlot, slotDurationMinutes: f.slotDurationMinutes, features: f.features, status: f.status,
    });
  }

  close(): void {
    if (this.busy()) return;
    if (this.pending().length && !confirm('Discard the photos you added but have not saved?')) return;
    this.clearPending();
    this.form.set(null);
  }

  pick(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const added: PendingFile[] = [];
    const rejected: string[] = [];
    for (const file of Array.from(input.files ?? [])) {
      const ext = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
      const isVideo = VIDEO_EXT.includes(ext);
      if (!isVideo && !IMAGE_EXT.includes(ext)) rejected.push(`${file.name} (use jpg, png, webp, gif, mp4, webm or mov)`);
      else if (!isVideo && file.size > MAX_IMAGE_BYTES) rejected.push(`${file.name} (over 5 MB)`);
      else added.push({ file, isVideo, preview: URL.createObjectURL(file) });
    }
    input.value = ''; // allow picking the same file again
    if (added.length) this.pending.update((p) => [...p, ...added]);
    if (rejected.length) this.toast.error('Skipped: ' + rejected.join(', '));
  }

  removePending(i: number): void {
    const p = this.pending()[i];
    if (p) URL.revokeObjectURL(p.preview);
    this.pending.update((list) => list.filter((_, idx) => idx !== i));
  }

  private clearPending(): void {
    this.pending().forEach((p) => URL.revokeObjectURL(p.preview));
    this.pending.set([]);
  }

  deleteExisting(m: any): void {
    if (!confirm('Delete this photo? Customers will no longer see it.')) return;
    this.api.post(`/provider/media/${m.id}/delete`).subscribe({
      next: () => {
        this.existing.update((list) => list.filter((x) => x.id !== m.id));
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  async save(f: FacilityForm): Promise<void> {
    this.busy.set(true);
    this.progress.set('Saving…');
    let id = f.id;
    try {
      const r: any = await firstValueFrom(id ? this.api.post(`/provider/facilities/${id}`, f) : this.api.post('/provider/facilities', f));
      id = id ?? r?.id;
    } catch (e) {
      this.busy.set(false);
      this.toast.error(errMsg(e));
      return;
    }

    // upload the photos picked in the form to this facility
    const files = this.pending();
    const failed: string[] = [];
    for (const [i, p] of files.entries()) {
      this.progress.set(`Uploading photo ${i + 1} of ${files.length}…`);
      const fd = new FormData();
      fd.append('file', p.file);
      fd.append('facilityId', String(id));
      fd.append('caption', '');
      try {
        await firstValueFrom(this.api.upload('/provider/media', fd));
      } catch (e) {
        failed.push(`${p.file.name}: ${errMsg(e)}`);
      }
    }

    this.busy.set(false);
    this.clearPending();
    this.form.set(null);
    this.load();
    const uploaded = files.length - failed.length;
    const photos = uploaded ? ` ${uploaded} photo${uploaded === 1 ? '' : 's'} uploaded.` : '';
    this.toast.success(f.id ? `Facility updated.${photos}` : `Facility added.${photos} Default hours are 9 AM – 10 PM; adjust them under Availability.`);
    if (failed.length) this.toast.error('Some photos failed: ' + failed.join(' · '));
  }

  remove(f: any): void {
    if (!confirm(`Delete ${f.name}?`)) return;
    this.api.post(`/provider/facilities/${f.id}/delete`).subscribe({
      next: (r: any) => {
        this.toast.success(r?.message || 'Facility deleted.');
        this.load();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

import { Component, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { ImgFallback } from '../shared/ui';

interface MediaGroup {
  facilityId: number | null;
  name: string;
  hint: string;
  items: any[];
}

@Component({
  selector: 'app-photos',
  imports: [FormsModule, ImgFallback],
  template: `
    <div class="page-head">
      <div>
        <h1>Photos &amp; videos</h1>
        <p class="muted">Upload photos for each ground, court, table or room. Customers see them when they open that facility, then book it.</p>
      </div>
    </div>
    <div class="card mb">
      <div class="inline-form">
        <div class="field">
          <label>Show on</label>
          <select [(ngModel)]="facilityId">
            @for (f of facilities(); track f.id) { <option [ngValue]="f.id">{{ f.name }}</option> }
            <option [ngValue]="null">Whole venue (business gallery)</option>
          </select>
        </div>
        <div class="field">
          <label>Files (images ≤ 5 MB each, or videos) — you can pick several</label>
          <input #fileInput type="file" multiple accept="image/*,video/mp4,video/webm,video/quicktime" (change)="pick($event)" />
        </div>
        <div class="field"><label>Caption (optional)</label><input [(ngModel)]="caption" placeholder="e.g. Floodlit ground at night" /></div>
        <button class="btn primary" [disabled]="!files.length || busy()" (click)="upload()">
          {{ busy() ? 'Uploading ' + progress() + '…' : files.length > 1 ? 'Upload ' + files.length + ' files' : 'Upload' }}
        </button>
      </div>
    </div>

    @for (g of groups(); track g.facilityId) {
      <div class="card mb">
        <div class="page-head" style="margin-bottom:10px">
          <div>
            <h2 style="margin:0">{{ g.name }} <span class="small muted">({{ g.items.length }})</span></h2>
            <p class="small muted" style="margin:2px 0 0">{{ g.hint }}</p>
          </div>
          <button class="btn outline sm" (click)="chooseFor(g.facilityId)">+ Add photos</button>
        </div>
        <div class="media-grid">
          @for (m of g.items; track m.id; let i = $index) {
            <div class="media-item">
              @if (m.mediaType === 'Video') {
                <video xFallback [src]="api.fileUrl(m.url)" controls></video>
              } @else {
                <img xFallback [src]="api.fileUrl(m.url)" [alt]="m.caption" />
              }
              <div class="cap">
                @if (i === 0) { <strong class="text-orange">Cover</strong> }
                {{ m.caption }}
              </div>
              <button class="btn xs danger del" (click)="remove(m.id)">✕</button>
            </div>
          } @empty {
            <p class="muted small" style="grid-column:1/-1">No photos yet — customers will only see an icon for this.</p>
          }
        </div>
      </div>
    } @empty {
      <div class="card empty"><div class="big">🖼️</div><p>Add a facility first, then upload its photos here.</p></div>
    }
  `,
})
export class PhotosPage implements OnInit {
  api = inject(ApiService);
  private toast = inject(ToastService);
  private fileInput = viewChild<ElementRef<HTMLInputElement>>('fileInput');

  media = signal<any[]>([]);
  facilities = signal<any[]>([]);
  busy = signal(false);
  progress = signal('');
  files: File[] = [];
  facilityId: number | null = null;
  caption = '';

  /** One section per facility (ground / court / table ...) plus the venue-wide gallery. */
  groups = computed<MediaGroup[]>(() => {
    const media = this.media();
    const groups: MediaGroup[] = this.facilities().map((f) => ({
      facilityId: f.id,
      name: f.name,
      hint: 'Shown when a customer opens this facility.',
      items: media.filter((m) => m.facilityId === f.id),
    }));
    groups.push({
      facilityId: null,
      name: 'Whole venue',
      hint: 'Entrance, parking, lounge … photos of the venue as a whole.',
      items: media.filter((m) => !m.facilityId),
    });
    return groups;
  });

  ngOnInit(): void {
    this.load();
    this.api.get<any[]>('/provider/facilities').subscribe((r) => {
      this.facilities.set(r);
      if (r.length && this.facilityId === null) this.facilityId = r[0].id;
    });
  }

  load(): void {
    this.api.get<any[]>('/provider/media').subscribe((r) => this.media.set(r));
  }

  pick(ev: Event): void {
    this.files = Array.from((ev.target as HTMLInputElement).files ?? []);
  }

  /** "+ Add photos" on a section: preselect it and open the file picker. */
  chooseFor(facilityId: number | null): void {
    this.facilityId = facilityId;
    this.fileInput()?.nativeElement.click();
  }

  async upload(): Promise<void> {
    if (!this.files.length) return;
    this.busy.set(true);
    let ok = 0;
    const failed: string[] = [];
    for (const [i, file] of this.files.entries()) {
      this.progress.set(`${i + 1}/${this.files.length}`);
      const fd = new FormData();
      fd.append('file', file);
      if (this.facilityId) fd.append('facilityId', String(this.facilityId));
      fd.append('caption', this.caption);
      try {
        await firstValueFrom(this.api.upload('/provider/media', fd));
        ok++;
      } catch (e) {
        failed.push(`${file.name}: ${errMsg(e)}`);
      }
    }
    this.busy.set(false);
    this.files = [];
    this.caption = '';
    const input = this.fileInput()?.nativeElement;
    if (input) input.value = '';
    if (ok) this.toast.success(ok === 1 ? 'Uploaded.' : `${ok} files uploaded.`);
    if (failed.length) this.toast.error(failed.join(' · '));
    this.load();
  }

  remove(id: number): void {
    if (!confirm('Delete this photo/video?')) return;
    this.api.post(`/provider/media/${id}/delete`).subscribe({ next: () => this.load(), error: (e) => this.toast.error(errMsg(e)) });
  }
}

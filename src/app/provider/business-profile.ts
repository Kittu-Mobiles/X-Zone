import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Category } from '../core/models';
import { ToastService } from '../core/toast.service';
import { LocationPicker } from '../shared/location-picker';
import { UtcPipe } from '../shared/pipes';

@Component({
  selector: 'app-business-profile',
  imports: [FormsModule, DatePipe, LocationPicker, UtcPipe],
  template: `
    <div class="page-head"><div><h1>Business profile</h1><p class="muted">Details customers see, plus verification documents.</p></div></div>
    @if (form) {
      <div class="split">
        <div class="card">
          <form (ngSubmit)="save()">
            <div class="form-grid">
              <div class="field"><label>Business name</label><input name="bn" [(ngModel)]="form.businessName" required /></div>
              <div class="field">
                <label>Business type</label>
                <select name="cat" [(ngModel)]="form.categoryId">
                  @for (c of categories(); track c.id) { <option [ngValue]="c.id">{{ c.icon }} {{ c.name }}</option> }
                </select>
              </div>
              <div class="field"><label>Owner name</label><input name="on" [(ngModel)]="form.ownerName" required /></div>
              <div class="field"><label>Mobile</label><input name="mob" [(ngModel)]="form.mobile" required /></div>
              <div class="field full"><label>Public email</label><input name="em" type="email" [(ngModel)]="form.email" required /></div>
              <div class="field full"><label>Description</label><textarea name="desc" [(ngModel)]="form.description"></textarea></div>
            </div>
            <h3>Location</h3>
            <app-location-picker [required]="true" [(countryId)]="form.countryId" [(stateId)]="form.stateId" [(cityId)]="form.cityId" [(areaId)]="form.areaId" />
            <div class="form-grid">
              <div class="field full"><label>Address</label><input name="addr" [(ngModel)]="form.address" required /></div>
              <div class="field"><label>Latitude</label><input name="lat" type="number" step="any" [(ngModel)]="form.latitude" /></div>
              <div class="field"><label>Longitude</label><input name="lng" type="number" step="any" [(ngModel)]="form.longitude" /></div>
            </div>
            <div class="btn-row">
              <button class="btn primary" [disabled]="busy()">Save profile</button>
              <button type="button" class="btn outline" (click)="locate()">📍 Use current location</button>
            </div>
            <p class="small muted mt-sm">Prices are shown in {{ form.currencyCode }} (based on your country).</p>
          </form>
        </div>

        <div>
          <div class="card mb">
            <h3>Verification</h3>
            <dl class="kv">
              <dt>Status</dt><dd><span class="badge" [class.cyan]="form.status === 'Approved'" [class.amber]="form.status === 'Pending'" [class.red]="form.status === 'Rejected' || form.status === 'Blocked'">{{ form.status }}</span></dd>
              <dt>Plan</dt><dd>{{ form.planName || 'Free' }}</dd>
              <dt>Registered</dt><dd>{{ form.createdAt | utc | date: 'mediumDate' }}</dd>
              @if (form.approvedAt) { <dt>Approved</dt><dd>{{ form.approvedAt | utc | date: 'mediumDate' }}</dd> }
            </dl>
            @if (form.rejectionReason) { <div class="alert error mt">{{ form.rejectionReason }}</div> }
          </div>

          <div class="card">
            <h3>Documents</h3>
            <p class="small muted">Business license, GST/Tax certificate, owner ID proof… (PDF, JPG or PNG, max 10 MB)</p>
            <ul class="list-plain">
              @for (d of docs(); track d.id) {
                <li class="btn-row" style="justify-content:space-between">
                  <span><a href="" (click)="$event.preventDefault(); openDoc(d.id)">📄 {{ d.documentType }}</a><br /><span class="small muted">{{ d.fileName }}</span></span>
                  <span class="btn-row">
                    <span class="badge" [class.cyan]="d.isVerified" [class.amber]="!d.isVerified">{{ d.isVerified ? 'Verified' : 'Under review' }}</span>
                    <button class="btn xs danger-outline" title="Delete document" aria-label="Delete document" (click)="deleteDoc(d)">✕</button>
                  </span>
                </li>
              } @empty {
                <li class="muted small">No documents uploaded yet.</li>
              }
            </ul>
            <div class="divider"></div>
            <div class="field">
              <label>Document type</label>
              <select [(ngModel)]="docType">
                <option>Business License</option>
                <option>Tax / GST Certificate</option>
                <option>Owner ID Proof</option>
                <option>Property / Lease Agreement</option>
                <option>Other</option>
              </select>
            </div>
            <div class="field"><input type="file" accept=".pdf,.jpg,.jpeg,.png" (change)="pick($event)" /></div>
            <button class="btn outline sm" [disabled]="!file || uploading()" (click)="upload()">{{ uploading() ? 'Uploading…' : 'Upload document' }}</button>
          </div>
        </div>
      </div>
    } @else {
      <div class="loading">Loading…</div>
    }
  `,
})
export class BusinessProfilePage implements OnInit {
  api = inject(ApiService);
  private auth = inject(AuthService);
  private toast = inject(ToastService);

  /** Documents are private, so they open through the API with the sign-in token. */
  openDoc(id: number): void {
    this.api.openProtected(`/provider/documents/${id}/file`, (e) => this.toast.error(errMsg(e)));
  }

  form: any = null;
  categories = signal<Category[]>([]);
  docs = signal<any[]>([]);
  busy = signal(false);
  uploading = signal(false);
  docType = 'Business License';
  file: File | null = null;

  ngOnInit(): void {
    this.api.get<Category[]>('/categories').subscribe((r) => this.categories.set(r));
    this.api.get('/provider/profile').subscribe((r) => (this.form = r));
    this.loadDocs();
  }

  loadDocs(): void {
    this.api.get<any[]>('/provider/documents').subscribe((r) => this.docs.set(r));
  }

  locate(): void {
    navigator.geolocation?.getCurrentPosition((pos) => {
      this.form.latitude = +pos.coords.latitude.toFixed(6);
      this.form.longitude = +pos.coords.longitude.toFixed(6);
    });
  }

  save(): void {
    this.busy.set(true);
    this.api.post('/provider/profile', this.form).subscribe({
      next: (r) => {
        this.form = r;
        this.busy.set(false);
        this.auth.refresh();
        this.toast.success('Profile saved.');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  pick(ev: Event): void {
    this.file = (ev.target as HTMLInputElement).files?.[0] ?? null;
  }

  upload(): void {
    if (!this.file) return;
    const fd = new FormData();
    fd.append('file', this.file);
    fd.append('documentType', this.docType);
    this.uploading.set(true);
    this.api.upload('/provider/documents', fd).subscribe({
      next: () => {
        this.uploading.set(false);
        this.file = null;
        this.toast.success('Document uploaded. The admin will verify it.');
        this.loadDocs();
      },
      error: (e) => {
        this.uploading.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  deleteDoc(d: any): void {
    const ask = d.isVerified
      ? `Delete the verified "${d.documentType}" (${d.fileName})? You'll need to upload a new one and wait for the admin to verify it again.`
      : `Delete "${d.documentType}" (${d.fileName})?`;
    if (!confirm(ask)) return;
    this.api.post(`/provider/documents/${d.id}/delete`).subscribe({
      next: () => {
        this.toast.success('Document deleted.');
        this.loadDocs();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

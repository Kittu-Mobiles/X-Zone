import { Component, OnInit, inject, signal } from '@angular/core';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { AuthResponse, Country } from '../core/models';
import { ToastService } from '../core/toast.service';
import { StatusBadge } from '../shared/ui';
import { UtcPipe } from '../shared/pipes';

@Component({
  selector: 'app-profile',
  imports: [FormsModule, DatePipe, NgTemplateOutlet, StatusBadge, UtcPipe],
  template: `
    <div class="container page" style="max-width:900px">
      <h1>My account</h1>
      <p class="muted">{{ auth.user()?.email }} · <span class="badge">{{ auth.role() }}</span></p>

      @if (auth.user()?.mustChangePassword) {
        <div class="alert warn mt">
          🔒 <strong>Please set a new password.</strong> Your account still uses a demo password that is publicly known.
          The rest of X-Zone unlocks as soon as you change it below.
        </div>
      }

      <div class="card mt">
        <h3>Profile picture</h3>
        <div class="profile-photo">
          @if (auth.user()?.profileImageUrl; as pic) {
            <img class="avatar" [src]="api.fileUrl(pic)" alt="Profile picture" />
          } @else {
            <span class="avatar">{{ initials() }}</span>
          }
          <div>
            <input #photoInput type="file" accept="image/png,image/jpeg,image/webp,image/gif" hidden (change)="uploadPhoto(photoInput)" />
            <div class="actions">
              <button type="button" class="btn primary sm" [disabled]="photoBusy()" (click)="photoInput.click()">
                {{ photoBusy() ? 'Please wait…' : auth.user()?.profileImageUrl ? 'Change photo' : 'Upload photo' }}
              </button>
              @if (auth.user()?.profileImageUrl) {
                <button type="button" class="btn outline sm" [disabled]="photoBusy()" (click)="deletePhoto()">Remove photo</button>
              }
            </div>
            <p class="small muted">JPG, PNG, WEBP or GIF, up to 5 MB.</p>
          </div>
        </div>
      </div>

      <div class="grid g2 mt">
        <div class="card">
          <h3>Profile</h3>
          <form (ngSubmit)="save()">
            <div class="field"><label>Full name</label><input name="fullName" [(ngModel)]="fullName" required /></div>
            <div class="field"><label>Mobile</label><input name="mobile" [(ngModel)]="mobile" required /></div>
            @if (auth.role() === 'User') {
              <div class="field">
                <label for="pr-country">Country</label>
                <select id="pr-country" name="countryId" [(ngModel)]="countryId">
                  <option [ngValue]="null" disabled>Select your country</option>
                  @for (c of countries(); track c.id) { <option [ngValue]="c.id">{{ c.name }} ({{ c.currencyCode }})</option> }
                </select>
                <span class="small muted">Membership plans and prices follow your country.</span>
              </div>
            }
            @if (auth.user()?.dateOfBirth; as dob) {
              <div class="field">
                <label>Date of birth</label>
                <input [value]="dob | date: 'd MMM y'" disabled />
                <span class="small muted">Used for age-restricted venues. Contact support if it is wrong.</span>
              </div>
            }
            <button class="btn primary">Save changes</button>
          </form>
        </div>
        <div class="card">
          <h3>Change password</h3>
          <form (ngSubmit)="changePassword()" #pf="ngForm">
            <div class="field">
              <label for="pw-cur">Current password</label>
              <div class="pw-wrap">
                <input id="pw-cur" [type]="showCur() ? 'text' : 'password'" name="cur" [(ngModel)]="currentPassword" required autocomplete="current-password" />
                <ng-container *ngTemplateOutlet="eyeBtn; context: { $implicit: showCur }" />
              </div>
            </div>
            <div class="field">
              <label for="pw-new">New password</label>
              <div class="pw-wrap">
                <input id="pw-new" [type]="showNew() ? 'text' : 'password'" name="new" [(ngModel)]="newPassword" required minlength="6" autocomplete="new-password" />
                <ng-container *ngTemplateOutlet="eyeBtn; context: { $implicit: showNew }" />
              </div>
            </div>
            <div class="field">
              <label for="pw-confirm">Confirm new password</label>
              <div class="pw-wrap">
                <input id="pw-confirm" [type]="showConfirm() ? 'text' : 'password'" name="confirm" [(ngModel)]="confirmPassword" required autocomplete="new-password" />
                <ng-container *ngTemplateOutlet="eyeBtn; context: { $implicit: showConfirm }" />
              </div>
              @if (confirmPassword && confirmPassword !== newPassword) { <span class="small" style="color:var(--red)">Passwords don't match.</span> }
            </div>
            <button class="btn" [class.primary]="auth.user()?.mustChangePassword" [class.outline]="!auth.user()?.mustChangePassword"
              [disabled]="pwBusy() || pf.invalid || newPassword !== confirmPassword">{{ pwBusy() ? 'Updating…' : 'Update password' }}</button>
            <p class="small muted mt">Changing your password signs you out on your other devices.</p>
            <ng-template #eyeBtn let-shown>
              <button type="button" class="pw-eye" (click)="shown.set(!shown())"
                [attr.aria-label]="shown() ? 'Hide password' : 'Show password'" [attr.title]="shown() ? 'Hide password' : 'Show password'">
                @if (shown()) {
                  <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94"/><path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19"/><path d="M14.12 14.12a3 3 0 1 1-4.24-4.24"/><line x1="1" y1="1" x2="23" y2="23"/></svg>
                } @else {
                  <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/></svg>
                }
              </button>
            </ng-template>
          </form>
        </div>
      </div>

      <div class="card mt">
        <div class="card-head">
          <h3>Support requests</h3>
          <button class="btn outline sm" (click)="showForm.set(!showForm())">{{ showForm() ? 'Close' : '+ New request' }}</button>
        </div>
        @if (showForm()) {
          <div class="field"><label>Subject</label><input [(ngModel)]="subject" /></div>
          <div class="field"><label>Describe the issue</label><textarea [(ngModel)]="description"></textarea></div>
          <button class="btn primary sm mb" [disabled]="!subject || !description" (click)="sendComplaint()">Send to admin</button>
        }
        <table class="table">
          <thead><tr><th>Subject</th><th>Status</th><th>Response</th><th>Date</th></tr></thead>
          <tbody>
            @for (c of complaints(); track c.id) {
              <tr>
                <td><strong>{{ c.subject }}</strong><div class="small muted">{{ c.providerName }} {{ c.bookingNumber ? '#' + c.bookingNumber : '' }}</div></td>
                <td><app-badge [value]="c.status" /></td>
                <td class="small">{{ c.adminResponse || '—' }}</td>
                <td class="small nowrap">{{ c.createdAt | utc | date: 'mediumDate' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="4" class="muted">No support requests.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>
  `,
})
export class ProfilePage implements OnInit {
  auth = inject(AuthService);
  api = inject(ApiService);
  private toast = inject(ToastService);

  photoBusy = signal(false);
  pwBusy = signal(false);
  showCur = signal(false);
  showNew = signal(false);
  showConfirm = signal(false);

  fullName = '';
  mobile = '';
  countryId: number | null = null;
  countries = signal<Country[]>([]);
  currentPassword = '';
  newPassword = '';
  confirmPassword = '';
  subject = '';
  description = '';
  showForm = signal(false);
  complaints = signal<any[]>([]);

  ngOnInit(): void {
    const u = this.auth.user();
    this.fullName = u?.fullName ?? '';
    this.mobile = u?.mobile ?? '';
    this.countryId = u?.countryId ?? null;
    if (u?.role === 'User') this.api.get<Country[]>('/locations/countries').subscribe({ next: (r) => this.countries.set(r), error: () => {} });
    if (!u?.mustChangePassword) this.loadComplaints();
  }

  loadComplaints(): void {
    this.api.get<any[]>('/complaints/my').subscribe({ next: (r) => this.complaints.set(r), error: () => {} });
  }

  save(): void {
    this.api.post<AuthResponse>('/auth/me', { fullName: this.fullName, mobile: this.mobile, countryId: this.countryId }).subscribe({
      next: (r) => {
        this.auth.updateFromResponse(r);
        this.toast.success('Profile updated.');
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  initials(): string {
    const name = this.auth.user()?.fullName || '?';
    return name
      .split(' ')
      .filter((p) => p)
      .map((p) => p[0])
      .slice(0, 2)
      .join('')
      .toUpperCase();
  }

  uploadPhoto(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = ''; // so picking the same file again still fires (change)
    if (!file) return;
    if (!/\.(jpe?g|png|webp|gif)$/i.test(file.name)) {
      this.toast.error('Please choose a JPG, PNG, WEBP or GIF image.');
      return;
    }
    if (file.size > 5_000_000) {
      this.toast.error('Profile picture must be under 5 MB.');
      return;
    }
    const form = new FormData();
    form.append('file', file);
    this.photoBusy.set(true);
    this.api.upload<AuthResponse>('/auth/me/photo', form).subscribe({
      next: (r) => {
        this.auth.updateFromResponse(r);
        this.photoBusy.set(false);
        this.toast.success('Profile picture updated.');
      },
      error: (e) => {
        this.photoBusy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  deletePhoto(): void {
    if (!confirm('Remove your profile picture?')) return;
    this.photoBusy.set(true);
    this.api.post<AuthResponse>('/auth/me/photo/delete').subscribe({
      next: (r) => {
        this.auth.updateFromResponse(r);
        this.photoBusy.set(false);
        this.toast.success('Profile picture removed.');
      },
      error: (e) => {
        this.photoBusy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  changePassword(): void {
    if (this.newPassword !== this.confirmPassword) {
      this.toast.error("The new passwords don't match.");
      return;
    }
    const wasForced = !!this.auth.user()?.mustChangePassword;
    this.pwBusy.set(true);
    this.api.post<AuthResponse>('/auth/change-password', { currentPassword: this.currentPassword, newPassword: this.newPassword }).subscribe({
      next: (r) => {
        // the old token stopped working; keep this device signed in with the new one
        this.auth.updateFromResponse(r);
        this.pwBusy.set(false);
        this.currentPassword = this.newPassword = this.confirmPassword = '';
        this.toast.success('Password changed.');
        if (wasForced) this.loadComplaints();
      },
      error: (e) => {
        this.pwBusy.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  sendComplaint(): void {
    this.api.post('/complaints', { subject: this.subject, description: this.description }).subscribe({
      next: () => {
        this.subject = this.description = '';
        this.showForm.set(false);
        this.toast.success('Request sent.');
        this.loadComplaints();
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

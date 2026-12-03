import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { ApiService, errMsg, isoDate } from '../core/api.service';
import {
  ClosureGroup,
  ClosureItem,
  addDaysIso,
  groupClosures,
  inclusiveDaysBetween,
  upcomingDateForDay,
} from '../core/availability.util';
import { ToastService } from '../core/toast.service';

interface DayRow {
  dayOfWeek: string;
  openTime: string;
  closeTime: string;
  isClosed: boolean;
}

@Component({
  selector: 'app-availability',
  imports: [FormsModule, DatePipe],
  template: `
    <div class="page-head">
      <div>
        <h1>Availability</h1>
        <p class="muted">Set weekly hours, stop a day for this week only (auto-opens next week), or stop continuous days.</p>
      </div>
    </div>

    <div class="grid g2" style="align-items:start">
      <div class="card">
        <div class="card-head">
          <h3>Weekly hours</h3>
          <select [ngModel]="facilityId()" (ngModelChange)="selectFacility($event)" style="width:auto">
            @for (f of facilities(); track f.id) { <option [ngValue]="f.id">{{ f.name }}</option> }
          </select>
        </div>
        @if (days().length) {
          <div style="overflow-x:auto">
            <table class="table">
              <thead>
                <tr>
                  <th>Day</th>
                  <th>Open</th>
                  <th>Close</th>
                  <th title="Closed every week permanently">Every week</th>
                  <th title="Disable only the upcoming date; next week stays open automatically">This week only</th>
                </tr>
              </thead>
              <tbody>
                @for (d of days(); track d.dayOfWeek) {
                  @let upDate = upcomingDate(d.dayOfWeek);
                  @let facClosure = facilityClosureFor(upDate);
                  @let bizClosure = businessClosureFor(upDate);
                  <tr>
                    <td>
                      <div class="strong">{{ d.dayOfWeek }}</div>
                      <div class="small muted">{{ upDate | date: 'd MMM' }}{{ upDate === today ? ' (today)' : '' }}</div>
                    </td>
                    <td><input type="time" [(ngModel)]="d.openTime" [disabled]="d.isClosed" /></td>
                    <td><input type="time" [(ngModel)]="d.closeTime" [disabled]="d.isClosed" /></td>
                    <td><input type="checkbox" [(ngModel)]="d.isClosed" [attr.aria-label]="d.dayOfWeek + ' closed every week'" /></td>
                    <td class="nowrap">
                      @if (d.isClosed) {
                        <span class="badge red">Off every week</span>
                      } @else if (bizClosure) {
                        <span class="badge amber" title="Whole business stopped on this date">Business off</span>
                      } @else if (facClosure) {
                        <button
                          type="button"
                          class="btn xs accent"
                          [disabled]="togglingDate() === upDate"
                          (click)="toggleThisWeekDay(d.dayOfWeek, upDate, facClosure)"
                          title="Stopped for this date only. Next week opens automatically. Click to re-open."
                        >
                          Stopped · Re-open
                        </button>
                      } @else {
                        <button
                          type="button"
                          class="btn xs outline"
                          [disabled]="togglingDate() === upDate"
                          (click)="toggleThisWeekDay(d.dayOfWeek, upDate, null)"
                          title="Stop only this upcoming date; next week stays open automatically"
                        >
                          Stop {{ upDate | date: 'd MMM' }}
                        </button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <p class="small muted mt-sm">
            Tip: Use <strong>Stop [date]</strong> to disable just this week’s day — next week remains open automatically. Use <strong>Every week</strong> only for permanent weekly off days.
          </p>
          <div class="btn-row mt">
            <button class="btn primary" (click)="save()">Save hours</button>
            <button class="btn outline sm" (click)="copyFirst()">Copy {{ days()[1].dayOfWeek }} to all days</button>
          </div>
        } @else {
          <p class="muted">Add a facility first.</p>
        }
      </div>

      <div class="card">
        <h3>Stop service &amp; holidays</h3>
        <p class="small muted">Stop service for a single date or continuous days (e.g. 2–4 days). Customers will not see stopped days; existing bookings are notified.</p>

        <div class="inline-form mb">
          <div class="field">
            <label>From date</label>
            <input type="date" [min]="today" [ngModel]="cDate()" (ngModelChange)="onFromDateChange($event)" />
          </div>
          <div class="field">
            <label>To date (optional)</label>
            <input type="date" [min]="cDate() || today" [ngModel]="cEndDate()" (ngModelChange)="cEndDate.set($event)" />
          </div>
        </div>

        <div class="btn-row mb">
          <span class="small muted">Quick range:</span>
          @for (n of [1, 2, 3, 4, 7]; track n) {
            <button
              type="button"
              class="btn xs"
              [class.primary]="rangeCount() === n && !!cDate()"
              [class.outline]="rangeCount() !== n || !cDate()"
              (click)="applyDuration(n)"
            >
              {{ n === 7 ? '1 week' : n === 1 ? '1 day' : n + ' days' }}
            </button>
          }
        </div>

        @if (cDate() && rangeCount() > 1) {
          <div class="alert info mb" style="padding:8px 12px;margin-bottom:12px">
            Stopping <strong>{{ rangeCount() }} continuous days</strong> ({{ cDate() | date: 'EEE, d MMM' }} – {{ effectiveEndDate() | date: 'EEE, d MMM y' }})
          </div>
        }

        <div class="inline-form mb">
          <div class="field">
            <label>Applies to</label>
            <select [(ngModel)]="cFacility">
              <option [ngValue]="null">Whole business</option>
              @for (f of facilities(); track f.id) { <option [ngValue]="f.id">{{ f.name }}</option> }
            </select>
          </div>
          <div class="field">
            <label>Reason</label>
            <input [(ngModel)]="cReason" placeholder="e.g. Maintenance, Diwali holiday" />
          </div>
        </div>

        <button class="btn primary" [disabled]="!cDate() || addingClosure()" (click)="addClosure()">
          {{ addingClosure() ? 'Saving…' : rangeCount() > 1 ? 'Stop ' + rangeCount() + ' days' : 'Stop selected date' }}
        </button>

        <ul class="list-plain mt">
          @for (g of closureGroups(); track g.key) {
            <li>
              <div class="btn-row" style="justify-content:space-between;align-items:flex-start">
                <div>
                  @if (g.items.length > 1) {
                    <strong>{{ g.startDate | date: 'EEE, d MMM' }} – {{ g.endDate | date: 'EEE, d MMM y' }}</strong>
                    <span class="badge amber" style="margin-left:6px">{{ g.items.length }} days</span>
                  } @else {
                    <strong>{{ g.startDate | date: 'EEE, d MMM y' }}</strong>
                  }
                  · {{ g.facilityName }}
                  <br />
                  <span class="small muted">{{ g.reason }}</span>
                </div>
                <div class="btn-row">
                  @if (g.items.length > 1) {
                    <button type="button" class="btn xs outline" (click)="toggleExpand(g.key)">
                      {{ expandedKey() === g.key ? 'Hide days' : 'Edit days' }}
                    </button>
                  }
                  <button type="button" class="btn xs danger-outline" (click)="removeGroup(g)">
                    {{ g.items.length > 1 ? 'Remove all' : 'Remove' }}
                  </button>
                </div>
              </div>
              @if (g.items.length > 1 && expandedKey() === g.key) {
                <div class="btn-row mt-sm">
                  @for (item of g.items; track item.id) {
                    <button type="button" class="chip" style="cursor:pointer" (click)="removeClosure(item.id!)" title="Re-open only this day">
                      {{ item.date | date: 'EEE, d MMM' }} ✕
                    </button>
                  }
                </div>
              }
            </li>
          } @empty {
            <li class="muted small">No stopped days or closures scheduled.</li>
          }
        </ul>
      </div>
    </div>
  `,
})
export class AvailabilityPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  private route = inject(ActivatedRoute);

  facilities = signal<any[]>([]);
  facilityId = signal<number | null>(null);
  days = signal<DayRow[]>([]);
  closures = signal<ClosureItem[]>([]);
  today = isoDate(new Date());
  cDate = signal('');
  cEndDate = signal('');
  cFacility: number | null = null;
  cReason = '';
  addingClosure = signal(false);
  togglingDate = signal<string | null>(null);
  expandedKey = signal<string | null>(null);

  effectiveEndDate = computed(() => {
    const start = this.cDate();
    const end = this.cEndDate();
    if (!start) return '';
    return end && end >= start ? end : start;
  });

  rangeCount = computed(() => {
    const start = this.cDate();
    const end = this.effectiveEndDate();
    if (!start || !end) return 0;
    return Math.max(1, inclusiveDaysBetween(start, end));
  });

  closureGroups = computed<ClosureGroup[]>(() =>
    groupClosures(this.closures().filter((c) => (c.date || '').slice(0, 10) >= this.today)),
  );

  ngOnInit(): void {
    const wanted = Number(this.route.snapshot.queryParamMap.get('facilityId')) || null;
    this.api.get<any[]>('/provider/facilities').subscribe((r) => {
      this.facilities.set(r);
      const pick = r.find((f) => f.id === wanted) ?? r[0];
      if (pick) this.selectFacility(pick.id);
    });
    this.loadClosures();
  }

  selectFacility(id: number): void {
    this.facilityId.set(id);
    this.api.get<DayRow[]>(`/provider/facilities/${id}/availability`).subscribe((r) => this.days.set(r));
  }

  upcomingDate(dayOfWeek: string): string {
    return upcomingDateForDay(dayOfWeek);
  }

  facilityClosureFor(dateIso: string): ClosureItem | null {
    const fid = this.facilityId();
    if (!fid) return null;
    return this.closures().find((c) => (c.date || '').slice(0, 10) === dateIso && c.facilityId === fid) ?? null;
  }

  businessClosureFor(dateIso: string): ClosureItem | null {
    return this.closures().find((c) => (c.date || '').slice(0, 10) === dateIso && c.facilityId == null) ?? null;
  }

  toggleThisWeekDay(dayOfWeek: string, dateIso: string, existing: ClosureItem | null): void {
    const fid = this.facilityId();
    if (!fid) return;
    this.togglingDate.set(dateIso);
    if (existing?.id) {
      this.api.post(`/provider/closures/${existing.id}/delete`).subscribe({
        next: () => {
          this.togglingDate.set(null);
          this.toast.success(`Re-enabled ${dayOfWeek} (${dateIso}).`);
          this.loadClosures();
        },
        error: (e) => {
          this.togglingDate.set(null);
          this.toast.error(errMsg(e));
        },
      });
      return;
    }

    this.api
      .post('/provider/closures', {
        date: dateIso,
        facilityId: fid,
        reason: `Closed on ${dayOfWeek} (this week only)`,
      })
      .subscribe({
        next: (r: any) => {
          this.togglingDate.set(null);
          this.toast.success(
            r.affectedBookings
              ? `Stopped ${dateIso} (next week stays open). ${r.affectedBookings} customer(s) notified.`
              : `Stopped ${dateIso} for this week only. Next week remains open automatically.`,
          );
          this.loadClosures();
        },
        error: (e) => {
          this.togglingDate.set(null);
          this.toast.error(errMsg(e));
        },
      });
  }

  copyFirst(): void {
    const src = this.days()[1]; // Monday
    this.days.set(this.days().map((d) => ({ ...d, openTime: src.openTime, closeTime: src.closeTime, isClosed: src.isClosed })));
  }

  save(): void {
    const id = this.facilityId();
    if (!id) return;
    this.api.post<DayRow[]>(`/provider/facilities/${id}/availability`, this.days()).subscribe({
      next: (r) => {
        this.days.set(r);
        this.toast.success('Opening hours saved.');
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  onFromDateChange(val: string): void {
    this.cDate.set(val);
    if (this.cEndDate() && val && this.cEndDate() < val) {
      this.cEndDate.set(val);
    }
  }

  applyDuration(days: number): void {
    const start = this.cDate() || this.today;
    this.cDate.set(start);
    this.cEndDate.set(addDaysIso(start, days - 1));
  }

  loadClosures(): void {
    this.api.get<ClosureItem[]>('/provider/closures').subscribe((r) => this.closures.set(r));
  }

  addClosure(): void {
    const start = this.cDate();
    if (!start) return;
    const end = this.effectiveEndDate();
    this.addingClosure.set(true);
    this.api
      .post('/provider/closures', {
        date: start,
        endDate: end && end > start ? end : null,
        facilityId: this.cFacility,
        reason: this.cReason.trim() || 'Closed',
      })
      .subscribe({
        next: (r: any) => {
          this.addingClosure.set(false);
          const count = r.count ?? 1;
          const base = count > 1 ? `Stopped ${count} continuous days.` : 'Closure added.';
          this.toast.success(r.affectedBookings ? `${base} ${r.affectedBookings} customer(s) notified.` : base);
          this.cDate.set('');
          this.cEndDate.set('');
          this.cReason = '';
          this.loadClosures();
        },
        error: (e) => {
          this.addingClosure.set(false);
          this.toast.error(errMsg(e));
        },
      });
  }

  toggleExpand(key: string): void {
    this.expandedKey.set(this.expandedKey() === key ? null : key);
  }

  removeClosure(id: number): void {
    this.api.post(`/provider/closures/${id}/delete`).subscribe({
      next: () => this.loadClosures(),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  removeGroup(g: ClosureGroup): void {
    const ids = g.items.map((x) => x.id).filter((id): id is number => typeof id === 'number');
    if (ids.length <= 1) {
      if (ids[0]) this.removeClosure(ids[0]);
      return;
    }
    this.api.post('/provider/closures/delete-bulk', { ids }).subscribe({
      next: () => this.loadClosures(),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }
}

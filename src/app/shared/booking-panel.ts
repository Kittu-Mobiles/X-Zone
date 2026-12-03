import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService, errMsg, isoDate } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { ClosureItem, isDateStopped } from '../core/availability.util';
import { ConfigService } from '../core/config.service';
import { Booking, Quote, SlotsResult, refundPolicyText } from '../core/models';
import { ToastService } from '../core/toast.service';
import { MoneyPipe, Time12Pipe } from './pipes';

/**
 * Date / slot picker, coupon, online payment summary (Razorpay advance + balance at the venue),
 * cancellation policy and "Book" button for one facility.
 * facility: { id, name, categoryIcon, pricePerSlot, slotDurationMinutes, capacity, asksGuestCount, minimumAge }
 * venue:    { businessName, currencyCode, advancePercent, fullRefundHours, partialRefundHours, partialRefundPercent }
 */
@Component({
  selector: 'app-booking-panel',
  imports: [FormsModule, DatePipe, MoneyPipe, Time12Pipe],
  template: `
    <h2>Book a slot</h2>
    @if (!facility()) {
      <p class="muted">← Select a facility to see available times.</p>
    } @else {
      <p class="strong">{{ facility().categoryIcon }} {{ facility().name }}</p>

      <label class="small strong">Date</label>
      @if (dates().length) {
        <div class="date-strip mt-sm">
          @for (d of dates(); track d.iso) {
            <button class="date-pill" [class.active]="d.iso === date()" (click)="selectDate(d.iso)">
              <div class="dow">{{ d.dow }}</div>
              <div class="dnum">{{ d.day }}</div>
              <div class="dow">{{ d.mon }}</div>
            </button>
          }
        </div>
        <input type="date" class="mt-sm" [min]="windowMin()" [max]="windowMax()" [value]="date()" (change)="onDateInput($any($event.target))" />

        <div class="mt">
          @if (slotsLoading()) {
            <div class="loading">Checking availability…</div>
          } @else if (slots(); as s) {
            @if (s.isClosed) {
              <div class="alert warn">Closed: {{ s.closedReason }}</div>
            } @else {
              <div class="legend mb">
                <span><i class="l-free"></i>Available</span>
                <span><i class="l-sel"></i>Selected</span>
                <span><i class="l-booked"></i>Booked</span>
                <span><i class="l-past"></i>Past</span>
              </div>
              <div class="slot-grid">
                @for (sl of s.slots; track sl.start; let i = $index) {
                  <button class="slot" [class.booked]="sl.status === 'Booked'" [class.past]="sl.status === 'Past'"
                    [class.selected]="isSelected(i)" [disabled]="!sl.available" (click)="pickSlot(i)">
                    {{ sl.start | time12 }}
                  </button>
                } @empty {
                  <p class="muted">No slots on this day.</p>
                }
              </div>
              <p class="small muted mt-sm">Tip: click consecutive slots to book a longer session.</p>
            }
          }
        </div>
      } @else {
        <div class="alert warn mt-sm">No open dates available in the booking window right now.</div>
      }

      @if (selection(); as sel) {
        <div class="divider"></div>
        <div class="summary-row"><span>Time</span><strong>{{ sel.start | time12 }} – {{ sel.end | time12 }}</strong></div>
        <div class="summary-row"><span>{{ sel.count }} × {{ facility().pricePerSlot | money: venue().currencyCode }}</span><span>{{ sel.amount | money: venue().currencyCode }}</span></div>
        @if (quote(); as q) {
          @if (q.discountAmount - (q.memberDiscount ?? 0) > 0) {
            <div class="summary-row" style="color:var(--primary-dark)"><span>Coupon {{ q.couponCode }}</span><span>− {{ q.discountAmount - (q.memberDiscount ?? 0) | money: venue().currencyCode }}</span></div>
          }
          @if (q.memberDiscount) {
            <div class="summary-row" style="color:var(--primary-dark)"><span>⭐ {{ q.memberPlan }} member discount</span><span>− {{ q.memberDiscount | money: venue().currencyCode }}</span></div>
          }
        }
        <div class="summary-row total"><span>Total</span><span>{{ (quote()?.finalAmount ?? sel.amount) | money: venue().currencyCode }}</span></div>

        <div class="inline-form mt">
          <div class="field"><input [(ngModel)]="coupon" placeholder="Coupon code (try WELCOME10)" /></div>
          <button class="btn outline sm" (click)="applyCoupon()">Apply</button>
        </div>
        @if (couponMsg()) { <p class="small" [style.color]="quote()?.couponCode ? 'var(--cyan)' : 'var(--red)'">{{ couponMsg() }}</p> }

        <label class="small strong mt">Payment</label>
        @let p = pay();
        <div class="card soft mt-sm">
          @if (p.free) {
            <strong>No payment needed</strong>
            <div class="small muted">Your coupon covers the full price.</div>
          } @else if (p.full) {
            <div><strong class="text-cyan">Pay {{ p.now | money: venue().currencyCode }} online</strong> <span class="small muted">(Razorpay: UPI, cards, net banking)</span></div>
          } @else {
            <div><strong class="text-cyan">Pay {{ p.now | money: venue().currencyCode }} now online</strong> <span class="small muted">(Razorpay: UPI, cards, net banking)</span></div>
            <div class="mt-sm"><strong class="text-orange">{{ p.later | money: venue().currencyCode }}</strong> at the venue <span class="small muted">· {{ p.pct }}% advance now</span></div>
          }
        </div>
        <p class="small muted mt-sm"><strong>Cancellation:</strong> {{ policy() }}</p>
        @if (config.ready() && !config.razorpay() && !p.free) {
          <div class="alert warn mt-sm">Online payment isn't available right now, so booking is paused. Please try again a little later.</div>
        }
        @if (facility().asksGuestCount) {
          <div class="field mt">
            <label>Number of guests</label>
            <input type="number" name="guests" [(ngModel)]="guests" min="1" [max]="facility().capacity" step="1" inputmode="numeric" />
            @if (guestsValid()) {
              <span class="small muted">{{ facility().name }} seats up to {{ facility().capacity }}.</span>
            } @else {
              <span class="small text-orange">Enter 1 to {{ facility().capacity }} guests for {{ facility().name }}.</span>
            }
          </div>
        }
        @if (facility().minimumAge; as minAge) {
          <div class="alert warn mt">
            <strong>🔞 {{ minAge }}+ venue.</strong> The venue checks photo ID at the door and can refuse entry.
          </div>
          @if (auth.user()?.dateOfBirth; as dob) {
            <p class="small muted">Date of birth on your account: <strong>{{ dob | date: 'd MMM y' }}</strong></p>
          } @else {
            <div class="field">
              <label>Your date of birth</label>
              <input type="date" name="dateOfBirth" [(ngModel)]="dateOfBirth" [max]="dates()[0].iso" />
              <span class="small muted">Saved to your account. You can't change it afterwards, so check it before booking.</span>
            </div>
          }
          <label class="check"><input type="checkbox" name="ageConfirmed" [(ngModel)]="ageConfirmed" /> I confirm every guest in my party is {{ minAge }} or older.</label>
        }
        <div class="field mt"><textarea [(ngModel)]="notes" placeholder="Notes for the venue (optional)" style="min-height:60px"></textarea></div>
        <button class="btn primary block" [disabled]="booking() || !guestsValid() || !ageReady() || !payReady()" (click)="book()">
          {{ booking() ? 'Booking…' : p.free ? 'Confirm booking' : 'Book & pay ' + (p.now | money: venue().currencyCode) }}
        </button>
        @if (!auth.isLoggedIn()) { <p class="small muted center mt-sm">You'll be asked to log in first.</p> }
      }
    }
  `,
})
export class BookingPanel {
  api = inject(ApiService);
  auth = inject(AuthService);
  private router = inject(Router);
  private toast = inject(ToastService);
  config = inject(ConfigService);

  facility = input<any>(null);
  venue = input.required<any>();
  closures = input<ClosureItem[]>([]);

  date = signal(isoDate(new Date()));
  slots = signal<SlotsResult | null>(null);
  slotsLoading = signal(false);
  selStart = signal<number | null>(null);
  selEnd = signal<number | null>(null);
  quote = signal<Quote | null>(null);
  couponMsg = signal('');
  booking = signal(false);
  coupon = '';
  notes = '';
  guests: number | null = 2;
  dateOfBirth = '';
  ageConfirmed = false;

  /** Bookable open days in the booking window (stopped/closed days are hidden from customers). */
  private windowAllDates = computed(() => {
    const count = Math.max(1, this.auth.user()?.bookAheadDays ?? 14);
    const todayIso = isoDate(new Date());
    return Array.from({ length: count }, (_, i) => {
      const d = new Date();
      d.setDate(d.getDate() + i);
      const iso = isoDate(d);
      return {
        iso,
        dow: iso === todayIso ? 'Today' : d.toLocaleDateString(undefined, { weekday: 'short' }),
        day: d.getDate(),
        mon: d.toLocaleDateString(undefined, { month: 'short' }),
      };
    });
  });

  windowMin = computed(() => this.windowAllDates()[0]?.iso ?? isoDate(new Date()));
  windowMax = computed(() => this.windowAllDates()[this.windowAllDates().length - 1]?.iso ?? isoDate(new Date()));

  dates = computed(() => {
    const f = this.facility();
    const cl = this.closures();
    return this.windowAllDates().filter((d) => !isDateStopped(d.iso, f, cl));
  });
  private quoteSeq = 0;

  constructor() {
    // a new facility (or updated closures) resets/adjusts the selected date to an open day and loads slots
    effect(() => {
      const f = this.facility();
      const openDates = this.dates();
      untracked(() => {
        this.slots.set(null);
        this.clearSelection();
        if (!f) return;
        this.guests = Math.min(2, f.capacity);
        this.ageConfirmed = false;
        if (!openDates.length) return;
        if (!openDates.some((d) => d.iso === this.date())) {
          this.date.set(openDates[0].iso);
        }
        this.loadSlots();
      });
    });
    this.config.load();
  }

  /**
   * What is paid online now (Razorpay) and what at the venue. Uses the server quote when there is one,
   * otherwise an estimate from the venue's advance % (e.g. before logging in).
   */
  pay = computed(() => {
    const q = this.quote();
    const total = q?.finalAmount ?? this.selection()?.amount ?? 0;
    const pct = Math.min(100, Math.max(1, Number(q?.advancePercent ?? this.venue()?.advancePercent ?? 100)));
    const now = q?.advanceAmount ?? Math.round(total * pct) / 100;
    const later = q?.balanceAtVenue ?? Math.max(0, Math.round((total - now) * 100) / 100);
    return { total, pct, now, later, full: pct >= 100 || later <= 0, free: !!q && q.finalAmount <= 0 };
  });

  /** The venue's cancellation policy in plain words. */
  policy = computed(() => refundPolicyText(this.venue()));

  /** Booking needs Razorpay (unless a coupon makes it free). */
  payReady(): boolean {
    return this.config.razorpay() || this.pay().free;
  }

  selection = computed(() => {
    const s = this.slots();
    const a = this.selStart();
    const b = this.selEnd();
    const f = this.facility();
    if (!s || a === null || b === null || !f) return null;
    const count = b - a + 1;
    return { start: s.slots[a].start, end: s.slots[b].end, count, amount: count * f.pricePerSlot };
  });

  /** Age-restricted venues need the confirmation ticked and a date of birth (on file or typed). The server does the actual age check. */
  ageReady(): boolean {
    if (!this.facility()?.minimumAge) return true;
    return this.ageConfirmed && !!(this.auth.user()?.dateOfBirth || this.dateOfBirth);
  }

  /** Party size is only asked (and checked) for venue types that need it, e.g. pubs. */
  guestsValid(): boolean {
    const f = this.facility();
    if (!f?.asksGuestCount) return true;
    const g = this.guests;
    return g !== null && Number.isInteger(g) && g >= 1 && g <= f.capacity;
  }

  selectDate(iso: string): void {
    if (!iso) return;
    if (isDateStopped(iso, this.facility(), this.closures())) {
      this.toast.error('This day is not available for booking.');
      return;
    }
    this.date.set(iso);
    this.loadSlots();
  }

  onDateInput(el: HTMLInputElement): void {
    const iso = el.value;
    if (!iso) return;
    if (isDateStopped(iso, this.facility(), this.closures())) {
      this.toast.error('This day is not available for booking.');
      el.value = this.date();
      return;
    }
    this.selectDate(iso);
  }

  private clearSelection(): void {
    this.selStart.set(null);
    this.selEnd.set(null);
    this.quote.set(null);
    this.couponMsg.set('');
  }

  loadSlots(): void {
    const f = this.facility();
    if (!f) return;
    this.clearSelection();
    this.slotsLoading.set(true);
    this.api.get<SlotsResult>(`/facilities/${f.id}/slots`, { date: this.date() }).subscribe({
      next: (r) => {
        if (this.facility()?.id !== f.id) return; // user switched court meanwhile
        this.slots.set(r);
        this.slotsLoading.set(false);
      },
      error: (e) => {
        this.slotsLoading.set(false);
        this.toast.error(errMsg(e));
      },
    });
  }

  isSelected(i: number): boolean {
    const a = this.selStart();
    const b = this.selEnd();
    return a !== null && b !== null && i >= a && i <= b;
  }

  pickSlot(i: number): void {
    const s = this.slots();
    if (!s || !s.slots[i].available) return;
    const a = this.selStart();
    const b = this.selEnd();
    this.quote.set(null);
    this.couponMsg.set('');
    if (a !== null && b !== null && i === b + 1) this.selEnd.set(i);
    else if (a !== null && b !== null && i === a - 1) this.selStart.set(i);
    else if (a !== null && b !== null && a !== b && (i === a || i === b)) {
      // shrink from the clicked edge
      if (i === a) this.selStart.set(a + 1);
      else this.selEnd.set(b - 1);
    } else {
      this.selStart.set(i);
      this.selEnd.set(i);
    }
    // logged-in players see the exact price, member discount and advance straight away
    if (this.auth.role() === 'User' && this.selection()) this.quietQuote();
  }

  /** Quiet price check (member discount, advance now / balance at venue); an older answer is ignored if the selection changed meanwhile. */
  private quietQuote(): void {
    const seq = ++this.quoteSeq;
    this.api.post<Quote>('/bookings/quote', this.body()).subscribe({
      next: (q) => {
        if (seq === this.quoteSeq) this.quote.set(q);
      },
      error: () => {},
    });
  }

  private requireUser(): boolean {
    if (!this.auth.isLoggedIn()) {
      this.router.navigate(['/login'], { queryParams: { returnUrl: this.router.url } });
      return false;
    }
    if (this.auth.role() !== 'User') {
      this.toast.error('Please log in with a player (User) account to book.');
      return false;
    }
    return true;
  }

  private body() {
    const sel = this.selection()!;
    return { facilityId: this.facility().id, date: this.date(), startTime: sel.start, endTime: sel.end, couponCode: this.coupon.trim() || null };
  }

  applyCoupon(): void {
    if (!this.selection() || !this.requireUser()) return;
    const seq = ++this.quoteSeq;
    this.api.post<Quote>('/bookings/quote', this.body()).subscribe({
      next: (q) => {
        if (seq !== this.quoteSeq) return;
        this.quote.set(q);
        this.couponMsg.set(q.couponMessage || '');
      },
      error: (e) => {
        this.quote.set(null);
        this.couponMsg.set(errMsg(e));
      },
    });
  }

  book(): void {
    if (!this.selection() || !this.guestsValid() || !this.ageReady() || !this.requireUser()) return;
    this.booking.set(true);
    const guests = this.facility().asksGuestCount ? this.guests : null;
    const restricted = !!this.facility().minimumAge;
    const age = restricted ? { ageConfirmed: this.ageConfirmed, dateOfBirth: this.auth.user()?.dateOfBirth ? null : this.dateOfBirth || null } : {};
    this.api.post<Booking>('/bookings', { ...this.body(), paymentMethod: 'Online', notes: this.notes || null, guests, ...age }).subscribe({
      next: (b) => {
        this.booking.set(false);
        if (restricted) this.auth.refresh(); // picks up the date of birth saved with this booking
        if (b.bookingStatus === 'Confirmed' || b.paymentStatus === 'Paid') {
          // free with a coupon: nothing to pay
          this.toast.success(`Booking ${b.bookingNumber} confirmed!`);
          this.router.navigate(['/bookings']);
        } else {
          this.router.navigate(['/pay', b.id]);
        }
      },
      error: (e) => {
        this.booking.set(false);
        this.toast.error(errMsg(e));
        if (restricted) this.auth.refresh();
        this.loadSlots(); // refresh - the slot may have just been taken
      },
    });
  }
}

import { isoDate } from './api.service';
import { DAYS } from './models';

export interface ClosureItem {
  id?: number;
  date: string;
  facilityId?: number | null;
  facilityName?: string;
  reason?: string;
}

export interface ClosureGroup {
  key: string;
  startDate: string;
  endDate: string;
  facilityId: number | null;
  facilityName: string;
  reason: string;
  items: ClosureItem[];
}

/** Parses a yyyy-MM-dd string into a local Date (noon to avoid DST edge cases). */
export function parseIsoLocal(iso: string): Date | null {
  const clean = (iso || '').slice(0, 10);
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(clean);
  if (!m) return null;
  return new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3]), 12, 0, 0, 0);
}

/** Adds `days` calendar days to a yyyy-MM-dd string and returns yyyy-MM-dd. */
export function addDaysIso(iso: string, days: number): string {
  const d = parseIsoLocal(iso);
  if (!d) return iso;
  d.setDate(d.getDate() + days);
  return isoDate(d);
}

/** Number of inclusive calendar days between two yyyy-MM-dd strings (1 when equal). */
export function inclusiveDaysBetween(startIso: string, endIso: string): number {
  const a = parseIsoLocal(startIso);
  const b = parseIsoLocal(endIso);
  if (!a || !b) return 0;
  return Math.round((b.getTime() - a.getTime()) / 86_400_000) + 1;
}

/** Resolves a DayOfWeek value (number 0..6 or string "Sunday".."Saturday") to 0..6. */
export function dayIndex(d: number | string): number {
  if (typeof d === 'number') return d;
  const idx = DAYS.indexOf(d);
  return idx >= 0 ? idx : Number(d);
}

/** Returns the upcoming yyyy-MM-dd occurrence (today or within the next 6 days) for a weekday. */
export function upcomingDateForDay(dayOfWeek: number | string, now: Date = new Date()): string {
  const target = dayIndex(dayOfWeek);
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 12, 0, 0, 0);
  const diff = (target - today.getDay() + 7) % 7;
  today.setDate(today.getDate() + diff);
  return isoDate(today);
}

/**
 * True when a date (yyyy-MM-dd) is stopped/closed for a facility, either by its recurring
 * weekly schedule (`isClosed` / invalid hours) or by a date-specific closure (facility or whole business).
 */
export function isDateStopped(
  iso: string,
  facility: { id?: number; availability?: { dayOfWeek: number | string; openTime: string; closeTime: string; isClosed: boolean }[] } | null | undefined,
  closures: ClosureItem[] = [],
): boolean {
  if (!facility) return false;
  const dateObj = parseIsoLocal(iso);
  if (!dateObj) return false;

  const dow = dateObj.getDay();
  const avail = (facility.availability ?? []).find((a) => dayIndex(a.dayOfWeek) === dow);
  if (avail && (avail.isClosed || avail.closeTime <= avail.openTime)) {
    return true;
  }

  const target = iso.slice(0, 10);
  return closures.some((c) => {
    const cDate = (c.date || '').slice(0, 10);
    if (cDate !== target) return false;
    return c.facilityId == null || c.facilityId === facility.id;
  });
}

/** Groups consecutive closure dates sharing the same facilityId and reason for cleaner display. */
export function groupClosures(closures: ClosureItem[]): ClosureGroup[] {
  const sorted = [...closures].sort((a, b) => a.date.localeCompare(b.date));
  const groups: ClosureGroup[] = [];

  for (const c of sorted) {
    const cDate = (c.date || '').slice(0, 10);
    const facId = c.facilityId ?? null;
    const facName = c.facilityName || 'All facilities';
    const reason = c.reason || 'Closed';

    const match = groups.find(
      (g) =>
        g.facilityId === facId &&
        g.reason === reason &&
        addDaysIso(g.endDate, 1) === cDate,
    );

    if (match) {
      match.endDate = cDate;
      match.items.push(c);
    } else {
      groups.push({
        key: `${c.id ?? cDate}-${facId ?? 'all'}`,
        startDate: cDate,
        endDate: cDate,
        facilityId: facId,
        facilityName: facName,
        reason,
        items: [c],
      });
    }
  }

  return groups;
}

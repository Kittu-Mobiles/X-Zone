import { Pipe, PipeTransform } from '@angular/core';

/** Formats a stored decimal + ISO currency code: 350 INR -> ₹350.00, 25 USD -> $25.00 */
export function formatMoney(value: number | null | undefined, currency: string | null | undefined): string {
  const amount = Number(value ?? 0);
  const code = (currency || 'USD').toUpperCase();
  try {
    return new Intl.NumberFormat(undefined, { style: 'currency', currency: code, maximumFractionDigits: 2 }).format(amount);
  } catch {
    return `${code} ${amount.toFixed(2)}`;
  }
}

@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(value: number | null | undefined, currency: string | null | undefined): string {
    return formatMoney(value, currency);
  }
}

/** "19:00" or "19:00:00" -> "7:00 PM" */
export function formatTime(value: string | null | undefined): string {
  if (!value) return '';
  const [h, m] = value.split(':').map((x) => parseInt(x, 10));
  if (isNaN(h)) return value;
  const suffix = h >= 12 ? 'PM' : 'AM';
  const hour = h % 12 === 0 ? 12 : h % 12;
  return `${hour}:${String(m || 0).padStart(2, '0')} ${suffix}`;
}

@Pipe({ name: 'time12' })
export class Time12Pipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    return formatTime(value);
  }
}

/** "19:00:00" -> "19:00" */
@Pipe({ name: 'hhmm' })
export class HhmmPipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    return value ? value.substring(0, 5) : '';
  }
}

/** "AC,Floodlights" -> ["AC","Floodlights"] */
@Pipe({ name: 'splitList' })
export class SplitListPipe implements PipeTransform {
  transform(value: string | null | undefined): string[] {
    return (value || '')
      .split(',')
      .map((s) => s.trim())
      .filter((s) => s.length > 0);
  }
}

/** API DateTimes are UTC but may come without a "Z" — normalise so DatePipe shows local time. */
@Pipe({ name: 'utc' })
export class UtcPipe implements PipeTransform {
  transform(value: string | null | undefined): string | null {
    if (!value) return null;
    return /Z$|[+-]\d\d:\d\d$/.test(value) ? value : value + 'Z';
  }
}

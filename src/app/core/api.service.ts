import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

type Params = Record<string, string | number | boolean | null | undefined>;

@Injectable({ providedIn: 'root' })
export class ApiService {
  private http = inject(HttpClient);
  readonly base = environment.apiUrl;

  private toParams(params?: Params): HttpParams {
    let p = new HttpParams();
    if (params) {
      for (const [k, v] of Object.entries(params)) {
        if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
      }
    }
    return p;
  }

  get<T = any>(path: string, params?: Params): Observable<T> {
    return this.http.get<T>(this.base + path, { params: this.toParams(params) });
  }

  post<T = any>(path: string, body: unknown = {}): Observable<T> {
    return this.http.post<T>(this.base + path, body);
  }

  upload<T = any>(path: string, form: FormData): Observable<T> {
    return this.http.post<T>(this.base + path, form);
  }

  download(path: string): Observable<Blob> {
    return this.http.get(this.base + path, { responseType: 'blob' });
  }

  /**
   * Opens a file that needs sign-in (e.g. verification documents) in a new tab.
   * The tab is opened right away so the browser doesn't block it as a popup, then filled when the file arrives.
   */
  openProtected(path: string, onError?: (err: unknown) => void): void {
    const tab = window.open('', '_blank');
    this.download(path).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        if (tab) tab.location.href = url;
        else window.location.href = url;
        setTimeout(() => URL.revokeObjectURL(url), 60_000);
      },
      error: (e) => {
        tab?.close();
        onError?.(e);
      },
    });
  }

  /** Turns a relative /uploads/... path into an absolute URL served by the API. */
  fileUrl(url: string | null | undefined): string {
    if (!url) return '';
    return url.startsWith('http') ? url : environment.fileBaseUrl + url;
  }
}

/** Extracts a readable message from an API error. */
export function errMsg(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error;
    const proxyDown = typeof body === 'string' && /ECONNREFUSED|proxy/i.test(body);
    if (err.status === 0 || err.status === 504 || proxyDown)
      return 'Cannot reach the X-Zone API. Please check your connection and try again.';
    if (body?.message) return body.message;
    if (body?.errors) {
      // A blank / invalid number box arrives as a JSON conversion error keyed "$.fieldName"
      const badField = Object.keys(body.errors).find((k) => k.startsWith('$.'));
      if (badField) {
        const label = badField.slice(2).replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
        return `Please enter a valid value for "${label}".`;
      }
      const first = Object.values(body.errors as Record<string, string[]>)[0];
      if (first?.length) return first[0];
    }
    if (body?.title) return body.title;
    if (err.status === 403) return 'You do not have permission to do that.';
    return `Request failed (${err.status})`;
  }
  return 'Something went wrong.';
}

/** Saves a Blob as a file download. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** yyyy-MM-dd for a local Date */
export function isoDate(d: Date): string {
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${d.getFullYear()}-${m}-${day}`;
}

/** Cancel reason the API uses when an unpaid online / UPI booking's payment window runs out. */
export const EXPIRED_REASON = 'Payment not completed in time';

/** Error message from a failed blob download (the API's JSON error arrives as a Blob). */
export async function blobErrMsg(err: unknown): Promise<string> {
  if (err instanceof HttpErrorResponse && err.error instanceof Blob) {
    try {
      const body = JSON.parse(await err.error.text());
      if (body?.message) return body.message;
    } catch {
      /* not JSON */
    }
  }
  return errMsg(err);
}

import { Component, computed, input, output } from '@angular/core';

/** One page of a server list (matches the API's PagedResult). */
export interface Paged<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/**
 * "Showing 21–40 of 345" + First / Prev / page numbers / Next / Last + rows per page.
 * The parent loads the page; this only reports which page or size was picked.
 */
@Component({
  selector: 'app-pager',
  template: `
    @if (total() > 0) {
      <nav class="pager" aria-label="Pages">
        <span class="small muted">Showing {{ from() }}–{{ to() }} of {{ total() }}</span>
        <span class="pager-buttons">
          <button type="button" class="btn xs outline" [disabled]="page() <= 1" (click)="go(1)" aria-label="First page">«</button>
          <button type="button" class="btn xs outline" [disabled]="page() <= 1" (click)="go(page() - 1)" aria-label="Previous page">‹</button>
          @for (p of numbers(); track $index) {
            @if (p === 0) {
              <span class="muted small">…</span>
            } @else {
              <button type="button" class="btn xs" [class.primary]="p === page()" [class.outline]="p !== page()"
                [attr.aria-current]="p === page() ? 'page' : null" (click)="go(p)">{{ p }}</button>
            }
          }
          <button type="button" class="btn xs outline" [disabled]="page() >= pages()" (click)="go(page() + 1)" aria-label="Next page">›</button>
          <button type="button" class="btn xs outline" [disabled]="page() >= pages()" (click)="go(pages())" aria-label="Last page">»</button>
        </span>
        <label class="small muted pager-size">
          Rows
          <select [value]="pageSize()" (change)="sizeChange.emit(+$any($event.target).value)" aria-label="Rows per page">
            @for (s of sizes; track s) { <option [value]="s" [selected]="s === pageSize()">{{ s }}</option> }
          </select>
        </label>
      </nav>
    }
  `,
})
export class Pager {
  page = input.required<number>();
  pageSize = input.required<number>();
  total = input.required<number>();
  pageChange = output<number>();
  sizeChange = output<number>();

  readonly sizes = [10, 20, 50, 100];

  pages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  from = computed(() => (this.total() === 0 ? 0 : (this.page() - 1) * this.pageSize() + 1));
  to = computed(() => Math.min(this.total(), this.page() * this.pageSize()));

  /** Page numbers around the current one, with 0 standing for "…": 1 … 4 5 [6] 7 8 … 20 */
  numbers = computed(() => {
    const last = this.pages();
    const cur = this.page();
    const out: number[] = [];
    for (let p = 1; p <= last; p++) {
      if (p === 1 || p === last || Math.abs(p - cur) <= 2) out.push(p);
      else if (out[out.length - 1] !== 0) out.push(0);
    }
    return out;
  });

  go(p: number): void {
    const target = Math.min(Math.max(1, p), this.pages());
    if (target !== this.page()) this.pageChange.emit(target);
  }
}

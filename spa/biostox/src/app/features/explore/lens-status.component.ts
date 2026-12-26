import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { formatNumber } from '@jagveerllc/platform/i18n';
import { ExploreState } from '@/core/intelligence/explore.state';
import { type ExploreSince, LENSES } from '@/core/intelligence/explore.types';
import { type Quarter, quarterLabel, readQuarter } from '@/core/intelligence/quarter';
import { ExploreView } from './explore-view';

/** A narrower time window, as a sentence names it. */
const WINDOW_SPANS: Record<Exclude<ExploreSince, 'all' | Quarter>, string> = {
  '30d': 'the last 30 days',
  '90d': 'the last 90 days',
  '1y': 'the last year',
};

/** The strips above the lens: why it is empty, and which record is open. */
@Component({
  selector: 'app-lens-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (empty(); as empty) {
      <div class="lens-empty" role="status" data-testid="lens-empty">
        <p>{{ empty.text }}</p>
        @if (data.closestNames().length) {
          <div class="closest" role="group" aria-label="Did you mean">
            <small>Did you mean</small>
            @for (name of data.closestNames(); track name.id) {
              <button type="button" (click)="view.searchFor(name.label)">{{ name.label }}</button>
            }
          </div>
        }
        @if (empty.action === 'widen') {
          <button type="button" (click)="data.setSince('all')">All time</button>
        } @else if (empty.action === 'clear') {
          <button type="button" (click)="view.clear()">Clear the filters</button>
        }
      </div>
    }
    @if (view.itemTitle(); as title) {
      <div class="item-continuity">
        <span>SELECTED</span><strong>{{ title }}</strong>
        <button type="button" aria-label="Close selected record" (click)="data.closeItem()">
          ×
        </button>
        @if (!view.places(data.lens())) {
          <small>This record isn’t shown in this view.</small>
        }
        @if (otherLenses().length) {
          <div class="next" role="group" aria-label="Other lenses for this record">
            <small>See this record in</small>
            @for (lens of otherLenses(); track lens.id) {
              <button type="button" (click)="view.openLens(lens.id)">{{ lens.label }} →</button>
            }
          </div>
        }
      </div>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    div {
      padding: 12px 22px;
      border-bottom: 1px solid var(--color-line);
      background: var(--color-surface);
      display: flex;
      gap: 12px;
      align-items: center;
      font-size: 12px;
      flex-wrap: wrap;
    }
    .lens-empty {
      justify-content: space-between;
      background: var(--color-surface);
    }
    .closest {
      padding: 0;
      border: 0;
      gap: 6px;
    }
    button {
      padding: 4px 12px;
      border: 1px solid var(--color-line);
      border-radius: 13px;
      color: var(--color-fg);
    }
    span {
      font: 9px var(--font-mono);
      color: var(--accent-fg);
      letter-spacing: 0.08em;
    }
    .next {
      width: 100%;
      padding: 0;
      gap: 6px;
      border: 0;
    }
    button:hover {
      border-color: var(--accent);
      color: var(--color-fg);
    }
    strong {
      flex: 1;
      overflow-wrap: anywhere;
      font-weight: 500;
    }
    small {
      color: var(--color-fg-3);
    }
    @media (max-width: 850px) {
      .item-continuity {
        display: grid;
        grid-template-columns: minmax(0, 1fr) auto;
        gap: 5px 10px;
        padding: 9px 12px;
      }
      .item-continuity > span {
        display: none;
      }
      strong {
        display: -webkit-box;
        -webkit-line-clamp: 2;
        -webkit-box-orient: vertical;
        overflow: hidden;
        font-size: 13px;
        line-height: 18px;
      }
      .item-continuity > button {
        width: 36px;
        height: 36px;
        border-radius: 50%;
        font-size: 16px;
      }
      .item-continuity > small,
      .next {
        grid-column: 1 / -1;
      }
      small {
        font-size: 11px;
      }
      /* A record can occur in every lens. Keep the extra links on a single scrollable row. */
      .next {
        min-width: 0;
        flex-wrap: nowrap;
        overflow-x: auto;
        overscroll-behavior-inline: contain;
        white-space: nowrap;
      }
      .next:has(button:nth-of-type(3)) small {
        display: none;
      }
      .next button {
        flex: none;
        min-height: 34px;
      }
      .lens-empty {
        padding: 9px 12px;
        gap: 6px;
      }
    }
  `,
})
export class LensStatusComponent {
  protected readonly data = inject(ExploreState);
  protected readonly view = inject(ExploreView);
  /** Where else the open record is. */
  protected readonly otherLenses = computed(() =>
    this.data.selectedItem()
      ? LENSES.filter(({ id }) => id !== this.data.lens() && this.view.places(id))
      : []
  );
  /** Why the lens shows nothing for these results, and the way out. */
  protected readonly empty = computed((): { text: string; action?: 'widen' | 'clear' } | null => {
    if (this.data.status() !== 'ready' || this.view.placed()) return null;
    const label = this.view.lensLabel();
    const matches = this.data.matches();
    if (matches)
      return {
        text:
          matches === 1
            ? `The one result doesn’t appear in ${label}.`
            : `None of the ${formatNumber(matches)} results appear in ${label}.`,
      };
    const since = this.data.currentFilters().since;
    const quarter = readQuarter(since);
    if (since !== 'all')
      return {
        text: `No ${label} developments in ${quarter ? quarterLabel(quarter) : WINDOW_SPANS[since as keyof typeof WINDOW_SPANS]}.`,
        action: 'widen',
      };
    return this.data.filtered()
      ? { text: `No ${label} developments match these filters.`, action: 'clear' }
      : { text: `No ${label} developments in the collection yet.` };
  });
}

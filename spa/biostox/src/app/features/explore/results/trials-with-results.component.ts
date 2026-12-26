import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { NO_FILTERS, type StudyFilter } from '@/core/intelligence/explore.types';
import { keyedRequest, pagedLoad } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { MAX_COMPARED } from '../compare/compare-url';
import { formatDay } from '../development/development-text';

const PAGE = 8;
const RESULTS_POSTED: StudyFilter[] = ['ResultsPosted'];

/** The trials of a drug, a condition or an organization whose sponsors posted results, to choose which to compare. */
@Component({
  selector: 'app-trials-with-results',
  imports: [RegionNumberPipe, RouterLink],
  template: `
    @if (trials.first().value; as first) {
      <p class="note">
        Choose up to {{ max }} to see their results side by side.
        <a
          [routerLink]="['/w', slug(), 'explore']"
          [queryParams]="{ lens: 'network', subject: subject(), study: 'ResultsPosted' }"
          >All {{ first.total | regionNumber }} in Explore →</a
        >
      </p>
      <ul>
        @for (trial of trials.items(); track trial.id) {
          <li>
            <input
              type="checkbox"
              class="checkbox"
              [id]="'compare-' + trial.id"
              [checked]="chosen().includes(trial.id)"
              [disabled]="full() && !chosen().includes(trial.id)"
              (change)="toggle(trial.id)"
            />
            <label [for]="'compare-' + trial.id">{{ trial.title }}</label>
            <a
              [routerLink]="['/w', slug(), 'd', trial.id]"
              [attr.aria-label]="'Results of ' + trial.title"
              >{{ day(trial.date) }} →</a
            >
          </li>
        }
      </ul>
      <p class="actions">
        @if (chosen().length > 1) {
          <a
            class="btn btn-primary btn-sm"
            [routerLink]="['/w', slug(), 'compare']"
            [queryParams]="{ records: chosen().join(',') }"
            >Compare {{ chosen().length }} trials</a
          >
        }
        @if (trials.nextCursor()) {
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            [disabled]="trials.moreStatus() === 'loading'"
            (click)="trials.loadMore()"
          >
            {{ trials.moreStatus() === 'error' ? 'Try again' : 'Show more' }}
          </button>
        }
      </p>
    }
  `,
  styles: `
    :host {
      display: block;
      font-size: 13px;
      line-height: 1.5;
    }
    .note {
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
    .note a {
      text-decoration: underline;
    }
    a:not(.btn) {
      color: var(--accent-fg);
    }
    li {
      display: flex;
      align-items: baseline;
      gap: 10px;
      padding: 9px 0;
      border-bottom: 1px solid var(--color-line);
    }
    input {
      flex: none;
      translate: 0 2px;
    }
    label {
      flex: 1;
      min-width: 0;
      overflow-wrap: anywhere;
    }
    li a {
      flex: none;
      font-size: 11px;
    }
    .actions {
      display: flex;
      gap: 10px;
      margin-top: 12px;
    }
  `,
})
export class TrialsWithResultsComponent {
  private readonly api = inject(ExploreApi);
  private readonly scope = inject(WorkspaceService).access;
  readonly slug = input.required<string>();
  readonly subject = input.required<string>();
  readonly max = MAX_COMPARED;
  readonly trials = pagedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      return scope
        ? {
            slug: this.slug(),
            subject: this.subject(),
            key: JSON.stringify([scope, this.subject()]),
          }
        : null;
    }),
    (r, cursor) =>
      this.api.query(
        r.slug,
        { ...NO_FILTERS, subject: r.subject, study: RESULTS_POSTED },
        {},
        cursor,
        PAGE
      ),
    (page) => page.items
  );
  readonly chosen = linkedSignal<string, string[]>({
    source: this.subject,
    computation: () => [],
  });
  readonly full = computed(() => this.chosen().length >= MAX_COMPARED);

  toggle(id: string): void {
    this.chosen.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  day(value: string): string {
    return formatDay(value) ?? value;
  }
}

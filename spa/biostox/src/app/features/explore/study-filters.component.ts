import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import {
  STUDY_FILTERS,
  type StudyFilter,
  type StudyFilterGroup,
} from '@/core/intelligence/explore.types';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

const GROUPS: readonly { id: StudyFilterGroup; label: string }[] = [
  { id: 'Phase', label: 'Phase' },
  { id: 'Status', label: 'Status' },
  { id: 'Results', label: 'Results' },
  { id: 'Sponsor', label: 'Sponsor' },
  { id: 'Treatment', label: 'Treatment' },
  { id: 'Area', label: 'Disease area' },
];

/** The clinical study filters as chips, a row for each group. Any value of a row matches, and every row used must. */
@Component({
  selector: 'app-study-filters',
  imports: [RegionNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @for (group of groups(); track group.id) {
      <div class="row" role="group" [attr.aria-labelledby]="'study-' + group.id">
        <span class="name" [id]="'study-' + group.id">{{ group.label }}</span>
        <div class="bx-chips">
          @for (filter of group.filters; track filter.id) {
            <button
              type="button"
              [attr.aria-pressed]="selected().includes(filter.id)"
              (click)="toggled.emit(filter.id)"
            >
              {{ filter.label }}
              @if (counts(); as counts) {
                <span>{{ counts[filter.id] ?? 0 | regionNumber }}</span>
              }
            </button>
          }
        </div>
      </div>
    }
  `,
  styles: `
    :host {
      display: grid;
      gap: 10px;
    }
    .row {
      display: grid;
      grid-template-columns: 92px minmax(0, 1fr);
      gap: 8px;
      align-items: baseline;
    }
    .name {
      font-size: 12px;
      color: var(--color-fg-3);
    }
    @media (max-width: 850px) {
      .row {
        grid-template-columns: minmax(0, 1fr);
      }
      button {
        min-height: 40px;
      }
    }
  `,
})
export class StudyFiltersComponent {
  readonly selected = input.required<readonly StudyFilter[]>();
  /** How many studies each value would list, when the page knows. */
  readonly counts = input<Partial<Record<StudyFilter, number>>>();
  /** Values this page never lists. */
  readonly without = input<readonly StudyFilter[]>([]);
  readonly toggled = output<StudyFilter>();
  readonly groups = computed(() =>
    GROUPS.map((group) => ({
      ...group,
      filters: STUDY_FILTERS.filter((f) => f.group === group.id && !this.without().includes(f.id)),
    })).filter((group) => group.filters.length > 0)
  );
}

/** A study filter on its own, away from its row: the sponsors are only clear with it. */
export function studyLabel(id: string): string {
  const filter = STUDY_FILTERS.find((f) => f.id === id);
  if (!filter) return id;
  return filter.group === 'Sponsor' ? `Sponsor: ${filter.label.toLowerCase()}` : filter.label;
}

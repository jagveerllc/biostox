import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { type ParamMap, type Params, Router, RouterLink } from '@angular/router';
import { canonicalStudy, type StudyFilter, toggled } from '@/core/intelligence/explore.types';
import { COMPANY_DRUG_TRIALS } from './markets/markets.api';
import { StudyFiltersComponent, studyLabel } from './study-filters.component';

/** `study=any` in the URL: every study. Without `study` a page lists its usual ones. */
const ANY_STUDY = 'any';

const SCOPES = [
  { label: 'Company drug trials', study: COMPANY_DRUG_TRIALS },
  { label: 'Every study', study: [] },
] as const;

/** The studies a page's URL asks for. */
export function readStudy(params: ParamMap, usual: readonly StudyFilter[]): StudyFilter[] {
  const study = params.get('study');
  return canonicalStudy(study === null ? usual : study.split(','));
}

/** `study` for the URL: left out for what the page lists anyway, `any` for every study. */
export function studyParams(study: readonly StudyFilter[], usual: readonly StudyFilter[]): Params {
  const value = canonicalStudy(study).join(',');
  return { study: value === usual.join(',') ? null : value || ANY_STUDY };
}

/** The study filters chosen beyond the two usual choices, or null. */
export function studyLine(study: readonly StudyFilter[]): string | null {
  return SCOPES.some((scope) => scope.study.join() === study.join())
    ? null
    : study.map(studyLabel).join(', ');
}

/** Which clinical studies a page counts or lists, kept in its URL: the two usual choices, and every study filter. */
@Component({
  selector: 'app-study-scope',
  imports: [RouterLink, StudyFiltersComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="segmented" role="group" aria-label="Kind of study">
      @for (scope of scopes(); track scope.label) {
        <a
          [routerLink]="[]"
          [queryParams]="scope.params"
          queryParamsHandling="merge"
          scroll="manual"
          class="segment"
          [class.segment-active]="scope.on"
          [attr.aria-current]="scope.on ? 'true' : null"
          >{{ scope.label }}</a
        >
      }
    </div>
    <button
      type="button"
      class="btn btn-secondary btn-sm"
      [attr.aria-expanded]="open()"
      (click)="open.set(!open())"
    >
      More filters
    </button>
    @if (open()) {
      <app-study-filters [selected]="study()" [without]="without()" (toggled)="toggle($event)" />
    }
  `,
  styles: `
    :host {
      display: contents;
    }
    app-study-filters {
      flex-basis: 100%;
    }
  `,
})
export class StudyScopeComponent {
  private readonly router = inject(Router);

  readonly study = input.required<readonly StudyFilter[]>();
  /** What the page lists unless its URL says otherwise. */
  readonly usual = input.required<readonly StudyFilter[]>();
  /** Values this page never lists. */
  readonly without = input<readonly StudyFilter[]>([]);
  readonly open = signal(false);
  /** Neither is on once the filters say something else. */
  readonly scopes = computed(() =>
    SCOPES.map(({ label, study }) => ({
      label,
      on: study.join() === this.study().join(),
      params: studyParams(study, this.usual()),
    }))
  );

  toggle(id: StudyFilter): void {
    void this.router.navigate([], {
      queryParams: studyParams(toggled(this.study(), id), this.usual()),
      queryParamsHandling: 'merge',
      scroll: 'manual',
    });
  }
}

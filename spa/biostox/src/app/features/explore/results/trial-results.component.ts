import { Component, computed, input, linkedSignal } from '@angular/core';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { type PostedResults, pValueLabel, valuesLabel } from './trial-results';

/** The rows of an outcome shown before "Show all". Most have one. */
const ROWS_SHOWN = 3;

/** A study's primary outcomes as its sponsor posted them: each arm's value, then how the sponsor compared the arms. */
@Component({
  selector: 'app-trial-results',
  imports: [RegionNumberPipe],
  templateUrl: './trial-results.component.html',
  styleUrl: './trial-results.component.css',
})
export class TrialResultsComponent {
  readonly results = input.required<PostedResults>();
  readonly all = linkedSignal({ source: this.results, computation: () => false });
  readonly outcomes = computed(() =>
    this.results().outcomes.map((outcome) => ({
      ...outcome,
      label: valuesLabel(outcome),
      shown: this.all() ? outcome.rows : outcome.rows.slice(0, ROWS_SHOWN),
      comparisons: (outcome.comparisons ?? []).map((comparison) => ({
        arms: comparison.arms.join(' vs. '),
        text: [
          comparison.estimate,
          comparison.pValue && pValueLabel(comparison.pValue),
          comparison.method,
        ]
          .filter(Boolean)
          .join(' · '),
      })),
    }))
  );
  readonly hidden = computed(() =>
    this.outcomes().reduce((sum, outcome) => sum + outcome.rows.length - outcome.shown.length, 0)
  );
  /** Rows and primary outcomes that only the registry has. */
  readonly elsewhere = computed(() => {
    const outcomes = this.results().primary - this.results().outcomes.length;
    const rows = this.results().outcomes.reduce((sum, { moreRows }) => sum + (moreRows ?? 0), 0);
    return [
      outcomes > 0 ? `${outcomes} more primary ${outcomes === 1 ? 'outcome' : 'outcomes'}` : '',
      rows ? `${rows} more ${rows === 1 ? 'row' : 'rows'}` : '',
    ]
      .filter(Boolean)
      .join(' and ');
  });
  readonly missing = computed(() =>
    this.results().outcomes.some(({ rows }) =>
      rows.some(({ values }) => values.some((value) => value?.startsWith('NA')))
    )
  );
}

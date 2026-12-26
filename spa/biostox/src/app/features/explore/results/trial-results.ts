import type { ExploreDevelopment } from '@/core/intelligence/explore.types';

/** One primary outcome as its sponsor posted it: a value (or null) for each arm in every row, in the order of `arms`. */
export interface TrialOutcome {
  measure: string;
  timeFrame?: string;
  /** What the values are: "Mean (Standard Deviation)", "Participants (share)". */
  shows?: string;
  unit?: string;
  arms: { title: string; participants?: number }[];
  rows: { title?: string; values: (string | null)[] }[];
  /** Rows that the registry has and Biostox left out. */
  moreRows?: number;
  comparisons?: { arms: string[]; estimate?: string; pValue?: string; method?: string }[];
}

/** A study's posted results: the first of its `primary` primary outcomes. */
export interface PostedResults {
  primary: number;
  outcomes: TrialOutcome[];
}

/** The results that a study's record carries (its `results` fact), or null. */
export function postedResults(item: ExploreDevelopment): PostedResults | null {
  const results = item.facts?.['results'] as PostedResults | undefined;
  return results?.outcomes?.length ? results : null;
}

/** A study's results at ClinicalTrials.gov, where the secondary outcomes and side effects are too. */
export function registryResultsUrl(item: ExploreDevelopment): string | null {
  const id = item.facts?.['nctId'];
  return typeof id === 'string' && /^NCT\d{8}$/.test(id)
    ? `https://clinicaltrials.gov/study/${id}?tab=results`
    : null;
}

/** What an outcome's values are: "Mean (Standard Deviation), percent change". */
export function valuesLabel({ shows, unit }: TrialOutcome): string {
  return shows && unit && !shows.toLowerCase().startsWith(unit.toLowerCase())
    ? `${shows}, ${unit}`
    : (shows ?? unit ?? '');
}

/** "p < 0.001", "p = 0.02". */
export function pValueLabel(value: string): string {
  return /^[<>=≤≥]/.test(value) ? `p ${value}` : `p = ${value}`;
}

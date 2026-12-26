import type { FdaDate, PipelineStudy, StudyStatusGroup } from './markets.api';

/** `PHASE3` → "Phase 3", `EARLY_PHASE1` → "Early phase 1", `NA` (or anything else) → "No phase". */
export function stageLabel(stage: string): string {
  if (stage === 'EARLY_PHASE1') return 'Early phase 1';
  const phase = /^PHASE(\d)$/.exec(stage);
  return phase ? `Phase ${phase[1]}` : 'No phase';
}

/** A study's phases together: "Phase 2/3", "Phase 1", "Early phase 1", or "No phase". */
export function phasesLabel(phases: readonly string[]): string {
  if (!phases.length) return 'No phase';
  const numbers = phases.map((p) => /^PHASE(\d)$/.exec(p)?.[1]);
  return numbers.every((n) => n !== undefined)
    ? `Phase ${numbers.join('/')}`
    : phases.map(stageLabel).join(', ');
}

export const STATUS_GROUPS: readonly { id: StudyStatusGroup; label: string }[] = [
  { id: 'active', label: 'Active' },
  { id: 'completed', label: 'Completed' },
  { id: 'stopped', label: 'Stopped' },
  { id: 'other', label: 'Other or unknown' },
];

export interface StageGroup {
  stage: string;
  label: string;
  studies: PipelineStudy[];
  /** How many of its studies are in each status group, in {@link STATUS_GROUPS} order. */
  counts: { id: StudyStatusGroup; label: string; count: number }[];
}

/** The studies grouped by stage, in the order they come (the API lists the furthest stage first). */
export function stageGroups(studies: readonly PipelineStudy[]): StageGroup[] {
  const groups = new Map<string, PipelineStudy[]>();
  for (const study of studies) groups.set(study.stage, [...(groups.get(study.stage) ?? []), study]);
  return [...groups].map(([stage, list]) => ({
    stage,
    label: stageLabel(stage),
    studies: list,
    counts: STATUS_GROUPS.map((g) => ({
      ...g,
      count: list.filter((s) => s.statusGroup === g.id).length,
    })),
  }));
}

/**
 * The date of a record of Calendar's, and what happens on it: a study's primary completion, else its completion (with
 * what the registry says about the date), or what the FDA is to do. Null when a study gives neither date.
 */
export function milestone(record: PipelineStudy | FdaDate): { date: string; label: string } | null {
  if ('due' in record)
    return {
      date: record.due,
      label: record.event === 'DECISION' ? 'FDA decision, target date' : 'FDA committee meeting',
    };
  if (record.primaryCompletionDate) {
    const type = record.primaryCompletionDateType;
    return {
      date: record.primaryCompletionDate,
      label:
        'Primary completion' +
        (type === 'ESTIMATED' ? ', estimated' : type === 'ACTUAL' ? ', actual' : ''),
    };
  }
  return record.completionDate ? { date: record.completionDate, label: 'Completion' } : null;
}

/** Records with a date, soonest first. A date that is only a month comes after that month's days. */
export function soonestFirst<T extends PipelineStudy | FdaDate>(records: readonly T[]): T[] {
  const day = (record: T) => (milestone(record)?.date ?? '9999').padEnd(10, '-99');
  return [...records].sort((a, b) => day(a).localeCompare(day(b)));
}

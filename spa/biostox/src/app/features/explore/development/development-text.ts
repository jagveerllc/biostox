import type { DevelopmentKind } from '@/core/intelligence/explore.types';
import { formatDate, formatNumber, region } from '@jagveerllc/platform/i18n';

const KIND_LABELS: Readonly<Record<string, string>> = {
  ClinicalStudy: 'Clinical study',
  ResearchAward: 'Research award',
  Approval: 'Approval',
  FdaDate: 'FDA date',
  Preprint: 'Preprint',
  Filing: 'SEC filing',
  News: 'News',
  Announcement: 'Announcement',
};

export function kindLabel(kind: DevelopmentKind | string): string {
  return KIND_LABELS[kind] ?? 'Development';
}

const BASIS_LABELS: Readonly<Record<string, string>> = {
  rule: 'Topic match',
  ai: 'AI-suggested',
  curated: 'Curated',
};

/** How an association was made: a rule's topic match, an AI suggestion or a reviewer. */
export function basisLabel(basis: string): string {
  return BASIS_LABELS[basis] ?? basis;
}

/** The fact names the item page knows, in the order it shows them. Others follow, named from their keys. */
const FACT_LABELS: readonly [key: string, label: string][] = [
  ['nctId', 'NCT number'],
  ['fdaEvent', 'What is due'],
  ['dueDate', 'FDA date'],
  ['drug', 'Drug'],
  ['phases', 'Phase'],
  ['status', 'Status'],
  ['whyStopped', 'Why it stopped'],
  ['studyType', 'Study type'],
  ['enrollment', 'Enrollment'],
  ['conditions', 'Conditions'],
  ['interventions', 'Interventions'],
  ['otherNames', 'Also called'],
  ['arms', 'Arms'],
  ['primaryOutcomes', 'What it measures'],
  ['sex', 'Who can join'],
  ['minimumAge', 'Youngest age'],
  ['maximumAge', 'Oldest age'],
  ['purpose', 'Purpose'],
  ['allocation', 'Allocation'],
  ['masking', 'Masking'],
  ['sponsor', 'Sponsor'],
  ['sponsorClass', 'Sponsor class'],
  ['startDate', 'Start'],
  ['primaryCompletionDate', 'Primary completion'],
  ['completionDate', 'Completion'],
  ['hasResults', 'Results posted'],
  ['resultsPublished', 'Results published'],
  ['publicationNotice', 'Publication notice'],
  ['resultsFirstPostedDate', 'Results first posted'],
  ['firstPostedDate', 'First posted'],
  ['lastUpdatedDate', 'Last updated'],
  ['projectNumber', 'Project number'],
  ['awardId', 'Award'],
  ['activityCode', 'Activity code'],
  ['institute', 'Institute'],
  ['program', 'Program'],
  ['organization', 'Organization'],
  ['amount', 'Amount'],
  ['fiscalYear', 'Fiscal year'],
  ['awardDate', 'Award date'],
  ['endDate', 'End date'],
  ['publishedAt', 'Published'],
  ['applicationNumber', 'Application'],
  ['pmaNumber', 'PMA number'],
  ['submission', 'Submission'],
  ['approvalDate', 'Approved'],
  ['products', 'Products'],
  ['activeIngredients', 'Active ingredients'],
  ['device', 'Device'],
  ['applicant', 'Applicant'],
  ['dosageForms', 'Dosage forms'],
  ['routes', 'Routes'],
  ['submissionClass', 'Submission class'],
  ['reviewPriority', 'Review priority'],
  ['designations', 'Designations'],
  ['pharmClasses', 'Pharmacologic classes'],
  ['advisoryCommittee', 'Review panel'],
  ['committee', 'Advisory committee'],
  ['topic', 'Topic'],
  ['docket', 'Docket'],
  ['productCode', 'Product code'],
  ['doi', 'DOI'],
  ['version', 'Version'],
  ['postedDate', 'Posted'],
  ['category', 'Category'],
  ['preprintType', 'Preprint type'],
  ['preprintLicense', 'Licence'],
  ['publishedDoi', 'Journal DOI'],
  ['institution', 'Corresponding institution'],
  ['form', 'Form'],
  ['items', 'Items'],
  ['filingDate', 'Filed'],
  ['reportDate', 'Period of report'],
  ['accessionNumber', 'Accession number'],
  ['filer', 'Filer'],
  ['cik', 'CIK'],
  ['industry', 'Industry'],
  ['sic', 'SIC code'],
];
/** Facts about where the record came from rather than what it says: shown under Source details instead. */
const SOURCE_FACTS: ReadonlySet<string> = new Set(['feed']);
/**
 * Facts without a row of their own: whether the primary completion date is estimated or actual and a filing's item
 * codes are part of another row, the MeSH ids above a study's conditions only serve matching, and what a drug's label
 * says and a study's posted results have their own sections.
 */
const FOLDED: ReadonlySet<string> = new Set([
  'primaryCompletionDateType',
  'itemCodes',
  'conditionAncestors',
  'results',
  'indications',
  'labelUrl',
  'labelDate',
]);
const MAX_LIST = 12;
/** Facts whose values are registry codes (`NOT_YET_RECRUITING`), shown as words; others stay as given ("COPD"). */
const CODED = new Set([
  'fdaEvent',
  'phases',
  'status',
  'studyType',
  'sponsorClass',
  'interventionTypes',
  'reviewPriority',
  'designations',
  'sex',
  'purpose',
  'allocation',
  'masking',
]);
/** Facts whose values are dates (`startDate`, `publishedAt`), shown as "Nov 2, 2026". */
const DATED = /(?:Date|At)$/;

export interface FactRow {
  key: string;
  label: string;
  value: string;
}

/**
 * A record's own facts as label and text rows. Values are text (never markup); lists are joined, registry codes
 * such as `NOT_YET_RECRUITING` or `PHASE2` read as words, dates as "Nov 2, 2026" and amounts as U.S. dollars.
 * A study's arms, outcomes and other names read as "one (detail)" each; other nested objects and the source facts
 * ({@link SOURCE_FACTS}) are skipped.
 */
export function factRows(facts: Readonly<Record<string, unknown>> | null | undefined): FactRow[] {
  if (!isFacts(facts)) return [];
  const known = new Map(FACT_LABELS);
  return rows(facts, [
    ...FACT_LABELS.map(([key]) => key).filter((key) => key in facts),
    ...Object.keys(facts).filter(
      (key) => !known.has(key) && !SOURCE_FACTS.has(key) && !FOLDED.has(key)
    ),
  ]);
}

/** A fact's name as the record page shows it. */
export function factLabel(key: string): string {
  return new Map(FACT_LABELS).get(key) ?? keyLabel(key);
}

/** History fields whose first appearance is the news (a preprint's journal DOI, a study's article): no "before". */
const APPEARING: ReadonlySet<string> = new Set([
  'publishedDoi',
  'resultsPublished',
  'publicationNotice',
]);

/** A change as a history line shows it: the fact's label, its old value (null when the fact newly appeared) and its new one. */
export function changeParts(
  field: string,
  before: string | null,
  after: string | null
): { label: string; before: string | null; after: string } {
  return {
    label: factLabel(field),
    before: before === null && APPEARING.has(field) ? null : changeValue(field, before),
    after: changeValue(field, after),
  };
}

/** An article's PubMed page. */
export function pubMedUrl(pmid: string): string {
  return `https://pubmed.ncbi.nlm.nih.gov/${encodeURIComponent(pmid)}/`;
}

/**
 * A changed fact's value (the API gives it as text: lists joined with ", ", numbers and booleans as JSON writes
 * them) as the record page shows the fact; "none" when it was absent.
 */
export function changeValue(key: string, value: string | null): string {
  if (value === null || !value.trim()) return 'none';
  if (key === 'hasResults' && (value === 'true' || value === 'false'))
    return value === 'true' ? 'Yes' : 'No';
  if (/^-?\d+(?:\.\d+)?$/.test(value) && !DATED.test(key))
    return scalar(key, Number(value)) ?? value;
  if (CODED.has(key))
    return value
      .split(', ')
      .map((v) => scalar(key, v) ?? v)
      .join(', ');
  return scalar(key, value) ?? value;
}

/** The facts about where the record came from (a feed's id), for Source details. */
export function sourceFactRows(
  facts: Readonly<Record<string, unknown>> | null | undefined
): FactRow[] {
  return isFacts(facts)
    ? rows(
        facts,
        [...SOURCE_FACTS].filter((key) => key in facts)
      )
    : [];
}

function isFacts(facts: unknown): facts is Readonly<Record<string, unknown>> {
  return !!facts && typeof facts === 'object' && !Array.isArray(facts);
}

function rows(facts: Readonly<Record<string, unknown>>, keys: string[]): FactRow[] {
  const known = new Map(FACT_LABELS);
  const result: FactRow[] = [];
  for (const key of keys) {
    let value = factValue(key, facts[key]);
    // "Sep 1, 2031 (estimated)": CT.gov says whether a primary completion date is planned or reached.
    const type = key === 'primaryCompletionDate' ? facts['primaryCompletionDateType'] : null;
    if (value && typeof type === 'string' && /^(ESTIMATED|ACTUAL)$/.test(type))
      value += ` (${type.toLowerCase()})`;
    if (value) result.push({ key, label: known.get(key) ?? keyLabel(key), value });
  }
  return result;
}

function factValue(key: string, value: unknown): string | null {
  if (key === 'sex' && value === 'ALL') return 'All sexes';
  if (key === 'otherNames') return isFacts(value) ? otherNames(value) : null;
  if (Array.isArray(value)) {
    const [name, detail] = DETAILED[key] ?? [];
    const parts = value
      .map((v) => (name && isFacts(v) ? detailed(v[name], v[detail!]) : scalar(key, v)))
      .filter((v): v is string => !!v);
    return listed(parts, name ? '; ' : ', ');
  }
  return scalar(key, value);
}

/** Facts whose items carry a detail: the item's own field, then the one shown in brackets. */
const DETAILED: Readonly<Record<string, readonly [name: string, detail: string]>> = {
  arms: ['label', 'type'],
  primaryOutcomes: ['measure', 'timeFrame'],
};

function detailed(name: unknown, detail: unknown): string | null {
  const text = scalar('', name);
  const more = scalar('', detail);
  if (!text || !more) return text;
  const words = code(more);
  return `${text} (${words === more ? words : words.toLowerCase()})`;
}

/** "semaglutide: Ozempic, Wegovy; metformin: Glucophage". */
function otherNames(names: Readonly<Record<string, unknown>>): string | null {
  const parts = Object.entries(names).flatMap(([name, others]) => {
    const list = Array.isArray(others) ? listed(others.filter((o) => typeof o === 'string')) : null;
    return list ? [`${name}: ${list}`] : [];
  });
  return listed(parts, '; ');
}

function listed(parts: readonly string[], separator = ', '): string | null {
  if (!parts.length) return null;
  const shown = parts.slice(0, MAX_LIST).join(separator);
  return parts.length > MAX_LIST ? `${shown} and ${parts.length - MAX_LIST} more` : shown;
}

function scalar(key: string, value: unknown): string | null {
  if (typeof value === 'number' && Number.isFinite(value))
    return key === 'amount'
      ? formatNumber(value, {
          style: 'currency',
          currency: 'USD',
          maximumFractionDigits: 0,
        })
      : key === 'fiscalYear'
        ? String(value)
        : formatNumber(value);
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (typeof value !== 'string') return null;
  const text = value.trim();
  if (!text) return null;
  if (CODED.has(key)) return code(text);
  if (key === 'preprintLicense') return licence(text);
  return DATED.test(key) ? (formatDay(text) ?? text) : text;
}

/** `PHASE2` → "Phase 2", `NOT_YET_RECRUITING` → "Not yet recruiting", `NA` → "Not applicable". */
function code(text: string): string {
  if (!/^[A-Z][A-Z0-9_]*$/.test(text) || text.length < 2) return text;
  if (text === 'NA') return 'Not applicable';
  const words = text
    .replace(/PHASE(\d)/g, 'PHASE $1')
    .split('_')
    .join(' ')
    .toLowerCase();
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/** bioRxiv's licence codes: `cc_by_nc_nd` → "CC BY-NC-ND", `cc0` → "CC0", `cc_no` → "No reuse without permission". */
function licence(text: string): string {
  const code = text.toLowerCase();
  if (code === 'cc_no') return 'No reuse without permission';
  if (code === 'cc0' || code === 'cc0_ng') return 'CC0';
  const parts = /^cc_(by(?:_(?:nc|nd|sa))*)$/.exec(code);
  return parts ? 'CC ' + parts[1].toUpperCase().replaceAll('_', '-') : text;
}

function keyLabel(key: string): string {
  const words = key
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_-]+/g, ' ')
    .toLowerCase()
    .trim();
  return words.charAt(0).toUpperCase() + words.slice(1);
}

const DAY = 86_400_000;
const CALENDAR = /^(\d{4})-(\d{2})(?:-(\d{2}))?$/;
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/;

interface ParsedDate {
  /** A calendar day or month (UTC midnight of its first day), or an instant. */
  precision: 'day' | 'month' | 'instant';
  time: number;
}

/**
 * Reads `YYYY-MM-DD` and `YYYY-MM` as calendar dates (never shifted by the viewer's time zone) and an ISO date-time
 * as an instant (fractions of a second beyond milliseconds are dropped first). Anything else is null.
 */
function parseDate(value: string): ParsedDate | null {
  const calendar = CALENDAR.exec(value);
  if (calendar) {
    const [year, month, day] = [Number(calendar[1]), Number(calendar[2]), Number(calendar[3] ?? 1)];
    const time = Date.UTC(year, month - 1, day);
    const date = new Date(time);
    return date.getUTCMonth() === month - 1 && date.getUTCDate() === day
      ? { precision: calendar[3] ? 'day' : 'month', time }
      : null;
  }
  if (!INSTANT.test(value)) return null;
  const time = Date.parse(value.replace(/(\.\d{3})\d+/, '$1'));
  return Number.isNaN(time) ? null : { precision: 'instant', time };
}

/** A date for reading: "Nov 2, 2026", a month as "Nov 2026", an instant as its day where the viewer is. */
export function formatDay(value: string): string | null {
  const date = parseDate(value);
  if (!date) return null;
  return formatDate(date.time, {
    month: 'short',
    year: 'numeric',
    ...(date.precision === 'month' ? {} : { day: 'numeric' }),
    ...(date.precision === 'instant' ? {} : { timeZone: 'UTC' }),
  });
}

/** The whole date for a tooltip: "November 2, 2026", or with the time for an instant. */
export function fullDate(value: string): string {
  const date = parseDate(value);
  if (!date) return value;
  return formatDate(date.time, {
    month: 'long',
    year: 'numeric',
    ...(date.precision === 'month' ? {} : { day: 'numeric' }),
    ...(date.precision === 'instant'
      ? { hour: 'numeric', minute: '2-digit', timeZoneName: 'short' }
      : { timeZone: 'UTC' }),
  });
}

/**
 * How long ago a day was, counted in calendar days where the viewer is: "today", "yesterday", "5 days ago",
 * "2 weeks ago", "3 months ago", "1 year ago", or "in 3 days". A month (`YYYY-MM`) or an unreadable value is null.
 */
export function relativeDay(value: string, now = Date.now()): string | null {
  const date = parseDate(value);
  if (!date || date.precision === 'month') return null;
  const today = new Date(now);
  const todayStart = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  let day = date.time;
  if (date.precision === 'instant') {
    const local = new Date(date.time);
    day = Date.UTC(local.getFullYear(), local.getMonth(), local.getDate());
  }
  const days = Math.round((day - todayStart) / DAY);
  const span = Math.abs(days);
  // As in the shared formatRelativeDate, which doesn't say what is ahead.
  const text = (value: number, unit: Intl.RelativeTimeFormatUnit) =>
    new Intl.RelativeTimeFormat(region().locale ?? 'en-US', {
      numeric: unit === 'day' ? 'auto' : 'always',
    }).format(value, unit);
  if (span < 7) return text(days, 'day');
  if (span < 30) return text(Math.trunc(days / 7), 'week');
  if (span < 365) return text(Math.trunc(days / 30.4375) || Math.sign(days), 'month');
  return text(Math.trunc(days / 365.25) || Math.sign(days), 'year');
}

/** The collection's per-kind and per-association caveats, which the item page states once instead. */
const BOILERPLATE = [
  'Registration is not evidence of efficacy, approval, or current availability.',
  'The award title identifies the research topic below; this funding record does not establish completed results.',
  'This is funded research, not evidence that the project has achieved its aims.',
  'This connection is a research-topic index, not proof of a biological mechanism or measured location.',
];

/** The text without the collection's repeated caveats. */
export function withoutCaveats(text: string): string {
  let result = text;
  for (const sentence of BOILERPLATE) result = result.replace(sentence, '');
  return result.replace(/\s{2,}/g, ' ').trim();
}

/** An https link without credentials, or null: source URLs are data, not trusted links. */
export function safeUrl(value: string | null | undefined): string | null {
  if (!value) return null;
  try {
    const url = new URL(value);
    return url.protocol === 'https:' && !url.username && !url.password ? url.href : null;
  } catch {
    return null;
  }
}

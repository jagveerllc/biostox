import { type Quarter, quarterLabel, readQuarter } from './quarter';

/** The Explore API's shapes. Every text is as the source gave it: render it as text. */

/** Lenses with structures from the taxonomy. Globe, Network and Markets place items by their sources. */
export type DiscoveryStructureLens =
  'body' | 'cell' | 'ecosystem' | 'bioprocess' | 'industry' | 'consumer' | 'laboratory';
export type DiscoveryLensId = DiscoveryStructureLens | 'globe' | 'network' | 'markets';
/** The lenses in the order Explore shows them. Production is `bioprocess` inside the app. */
export const LENSES: readonly { id: DiscoveryLensId; label: string }[] = [
  { id: 'markets', label: 'Markets' },
  { id: 'globe', label: 'Globe' },
  { id: 'network', label: 'Network' },
  { id: 'body', label: 'Body' },
  { id: 'cell', label: 'Cell' },
  { id: 'ecosystem', label: 'Ecosystem' },
  { id: 'bioprocess', label: 'Production' },
  { id: 'industry', label: 'Industry' },
  { id: 'consumer', label: 'Consumer' },
  { id: 'laboratory', label: 'Laboratory' },
];
/** Explore opens on Body and leaves it out of the URL. */
export const DEFAULT_LENS: DiscoveryLensId = 'body';

export interface DiscoveryStructure {
  id: string;
  lens: DiscoveryStructureLens;
  label: string;
  parentId: string | null;
  referenceFeatureId: string;
  context: string;
  presetIds: string[];
}

/** The time window over event dates. Explore opens on all time and leaves it out of the URL. */
export type ExploreSince = '30d' | '90d' | '1y' | 'all' | Quarter;
/** The time windows to choose from, narrowest first. A quarter comes from a link. */
export const WINDOWS: readonly { id: ExploreSince; label: string }[] = [
  { id: '30d', label: '30 days' },
  { id: '90d', label: '90 days' },
  { id: '1y', label: '1 year' },
  { id: 'all', label: 'All time' },
];
export const EXPLORE_SINCE: readonly ExploreSince[] = WINDOWS.map((window) => window.id);
export const DEFAULT_SINCE: ExploreSince = 'all';
/** `90 days`, `Q3 2026`. */
export function windowLabel(since: ExploreSince): string {
  const quarter = readQuarter(since);
  return quarter
    ? quarterLabel(quarter)
    : (WINDOWS.find((window) => window.id === since)?.label ?? since);
}

export type DevelopmentKind =
  | 'ClinicalStudy'
  | 'ResearchAward'
  | 'Approval'
  | 'FdaDate'
  | 'Preprint'
  | 'Filing'
  | 'News'
  | 'Announcement';
/** The record kinds, in the order Explore lists them (`kinds` filters by any of them). */
export const DEVELOPMENT_KINDS: readonly { id: DevelopmentKind; label: string }[] = [
  { id: 'ClinicalStudy', label: 'Clinical studies' },
  { id: 'ResearchAward', label: 'Research awards' },
  { id: 'Approval', label: 'Approvals' },
  { id: 'FdaDate', label: 'FDA dates' },
  { id: 'Preprint', label: 'Preprints' },
  { id: 'Filing', label: 'SEC filings' },
  { id: 'News', label: 'News' },
  { id: 'Announcement', label: 'Announcements' },
];
export type SubjectKind =
  'Organization' | 'Intervention' | 'Condition' | 'Product' | 'Technology' | 'Other';

/** What a subject is, as pages say it. */
export const SUBJECT_KINDS: Readonly<Record<SubjectKind, string>> = {
  Organization: 'Organization',
  Intervention: 'Treatment',
  Condition: 'Condition',
  Product: 'Product',
  Technology: 'Technology',
  Other: 'Subject',
};

/** Known kinds only, in {@link DEVELOPMENT_KINDS} order and without repeats. */
export function canonicalKinds(kinds: readonly string[]): DevelopmentKind[] {
  return DEVELOPMENT_KINDS.map((kind) => kind.id).filter((kind) => kinds.includes(kind));
}

export type StudyFilterGroup = 'Phase' | 'Status' | 'Results' | 'Sponsor' | 'Treatment' | 'Area';
/** What clinical studies are narrowed by, in the order it is listed (`study`; the ids are unique across the groups). */
export const STUDY_FILTERS = [
  { id: 'Phase1', group: 'Phase', label: 'Phase 1' },
  { id: 'Phase2', group: 'Phase', label: 'Phase 2' },
  { id: 'Phase3', group: 'Phase', label: 'Phase 3' },
  { id: 'Phase4', group: 'Phase', label: 'Phase 4' },
  { id: 'Recruiting', group: 'Status', label: 'Recruiting' },
  { id: 'NotYetRecruiting', group: 'Status', label: 'Not yet recruiting' },
  { id: 'Ongoing', group: 'Status', label: 'Active, not recruiting' },
  { id: 'Completed', group: 'Status', label: 'Completed' },
  { id: 'Stopped', group: 'Status', label: 'Stopped early' },
  { id: 'ResultsPosted', group: 'Results', label: 'Results posted' },
  { id: 'Company', group: 'Sponsor', label: 'Company' },
  { id: 'Government', group: 'Sponsor', label: 'Government' },
  { id: 'Institution', group: 'Sponsor', label: 'University, hospital or other' },
  { id: 'Drug', group: 'Treatment', label: 'Drug' },
  { id: 'Biologic', group: 'Treatment', label: 'Biologic' },
  { id: 'GeneTherapy', group: 'Treatment', label: 'Gene therapy' },
  { id: 'Device', group: 'Treatment', label: 'Device' },
  { id: 'Diagnostic', group: 'Treatment', label: 'Diagnostic test' },
  { id: 'Procedure', group: 'Treatment', label: 'Procedure or radiation' },
  { id: 'OtherTreatment', group: 'Treatment', label: 'Behavioral, dietary or other' },
  { id: 'Oncology', group: 'Area', label: 'Cancer' },
  { id: 'Immunology', group: 'Area', label: 'Immune system' },
  { id: 'Infection', group: 'Area', label: 'Infections' },
  { id: 'Neurology', group: 'Area', label: 'Nervous system' },
  { id: 'MentalHealth', group: 'Area', label: 'Mental health' },
  { id: 'Cardiovascular', group: 'Area', label: 'Heart and vessels' },
  { id: 'Metabolic', group: 'Area', label: 'Metabolism and hormones' },
  { id: 'Digestive', group: 'Area', label: 'Digestive system' },
  { id: 'Respiratory', group: 'Area', label: 'Respiratory system' },
  { id: 'Blood', group: 'Area', label: 'Blood' },
  { id: 'Urogenital', group: 'Area', label: 'Kidney, urinary and reproductive' },
  { id: 'Musculoskeletal', group: 'Area', label: 'Muscles, bones and joints' },
  { id: 'Skin', group: 'Area', label: 'Skin' },
  { id: 'Eye', group: 'Area', label: 'Eyes' },
] as const satisfies readonly { id: string; group: StudyFilterGroup; label: string }[];
export type StudyFilter = (typeof STUDY_FILTERS)[number]['id'];

/** Known study filters only, in {@link STUDY_FILTERS} order and without repeats. */
export function canonicalStudy(study: readonly string[]): StudyFilter[] {
  return STUDY_FILTERS.map((filter) => filter.id).filter((id) => study.includes(id));
}

/** `values` without `value`, or with it added. */
export function toggled<T>(values: readonly T[], value: T): T[] {
  return values.includes(value) ? values.filter((v) => v !== value) : [...values, value];
}

/** The filters `query`, `subjects` and `places` share. Empty values are left out of requests. */
export interface ExploreFilters {
  structure: string | null;
  q: string;
  domains: string[];
  /** Record kinds; a development of any of them matches. Empty means every kind. */
  kinds: DevelopmentKind[];
  /** Clinical studies by phase, status, sponsor, treatment and area: any value of a group, and every group named. */
  study: StudyFilter[];
  company: string | null;
  subject: string | null;
  /** A second subject: only developments that name both match. */
  with: string | null;
  place: string | null;
  since: ExploreSince;
}
/** How a search is ordered. Without a search the newest come first. */
export type ExploreSort = 'best' | 'newest';
/** Which of the matches are listed, and in what order: one lens's own records, or all of them. */
export interface ExploreList {
  lens?: DiscoveryLensId;
  sort?: ExploreSort;
}
/** Every development of the default window. */
export const NO_FILTERS: ExploreFilters = {
  structure: null,
  q: '',
  domains: [],
  kinds: [],
  study: [],
  company: null,
  subject: null,
  with: null,
  place: null,
  since: DEFAULT_SINCE,
};

export interface ExploreCard {
  id: string;
  kind: DevelopmentKind;
  title: string;
  date: string;
  publisher: string;
  summary: string;
  domains: string[];
  structureIds: string[];
  placeCount: number;
  companies: string[];
  enriched: boolean;
}

export interface ExploreCompanyCount {
  symbol: string;
  exchange: string;
  name: string;
  count: number;
}

/** Counted over everything the filters match, whichever lens the results are listed for. */
export interface ExploreFacets {
  lenses: Partial<Record<DiscoveryLensId, number>>;
  structures: Record<string, number>;
  domains: Record<string, number>;
  companies: ExploreCompanyCount[];
  /** Counted without the kinds filter, so every kind shows what choosing it would add. */
  kinds: Partial<Record<DevelopmentKind, number>>;
  /** Counted without the filters of its own group, like {@link kinds}. */
  study: Partial<Record<StudyFilter, number>>;
}

export interface ExploreFreshness {
  updatedAt: string | null;
  sources: number;
  failing: number;
}

export interface ExploreQueryResult {
  total: number;
  items: ExploreCard[];
  nextCursor: string | null;
  /** Only on the first page. */
  facets: ExploreFacets | null;
  freshness: ExploreFreshness;
  /** The drugs and conditions the search text names; records that use another name of one match too. */
  searchedNames: string[];
  /** When nothing matches a text that is no name: the names it is closest to. */
  closestNames: { id: string; label: string }[];
  /** The names of the filters' subjects. */
  subjectLabel: string | null;
  withLabel: string | null;
}

/** A subject's own page: `GET …/explore/subjects/{id}`. */
export interface SubjectPageData {
  /** Another id than the one asked for when that was the id of another name. */
  id: string;
  label: string;
  kind: SubjectKind;
  count: number;
  alsoCalled: string[];
  kinds: Partial<Record<DevelopmentKind, number>>;
  /** The listed company that the organization is. */
  symbol: string | null;
  /** The reviewed program of the drug. */
  programId: string | null;
  /** An approved drug's labels, the drug alone before combinations and the newest approvals first. */
  labels: DrugLabel[];
  expiries: DrugExpiries | null;
}

/** What a drug's current label says it is for, line by line, and the approvals it is the label of. */
export interface DrugLabel {
  url: string;
  date: string | null;
  products: string[];
  indications: string[];
  approvals: { id: string; number: string; approved: string }[];
}

/** The patents and exclusivities still to expire, soonest first, and the FDA's lists that they are in. */
export interface DrugExpiries {
  /** The date is a day, or a month such as `2026-10`. */
  lists: { name: string; date: string; url: string }[];
  items: RegulatoryEvent[];
}

/** One application's dated approval, patent or exclusivity in the FDA's lists. */
export interface RegulatoryEvent {
  date: string;
  application: string;
  products: string[];
  name: string;
  applicant: string;
  kind: string;
  detail: string;
}

/** What a landscape counts studies by. */
export type LandscapeRows = Extract<SubjectKind, 'Organization' | 'Intervention' | 'Condition'>;
export type StudyPhase = Extract<StudyFilter, `Phase${number}`>;

/** Who studies what, and how far along: the filters' studies by subject and phase. */
export interface Landscape {
  /** Each study once. */
  studies: number;
  /** All the rows there are; `rows` has the most studied. */
  total: number;
  rows: {
    id: string;
    label: string;
    kind: LandscapeRows;
    studies: number;
    /** A study in two phases counts in both. */
    phases: Record<StudyPhase, number>;
    noPhase: number;
  }[];
}

export type FundingSort = 'Awards' | 'Nih' | 'Nsf';

/** One agency's awards; `usd` is null when none of them has an amount, and `reported` of them have one. */
export interface FundingAmount {
  awards: number;
  reported: number;
  usd: number | null;
}

/** Who is funded for the filters' topic: its research awards by organization. NIH's dollars are for a year, NSF's in all. */
export interface Funding {
  /** Each award once. */
  awards: number;
  /** All the organizations there are; `rows` has the first. */
  total: number;
  nih: FundingAmount;
  nsf: FundingAmount;
  from: string | null;
  through: string | null;
  rows: {
    id: string;
    label: string;
    place: string | null;
    awards: number;
    nih: FundingAmount;
    nsf: FundingAmount;
    latest: string;
  }[];
}

/** What a quarter's lists hold, in the page's order. */
export type QuarterListKind = 'Approvals' | 'Results' | 'Completed' | 'Stopped' | 'Phase3';

/** What changed in a quarter for the filters' topic, by the dates its sources give, against the quarter before. */
export interface QuarterReview {
  quarter: Quarter;
  label: string;
  from: string;
  through: string;
  beforeFrom: string;
  beforeThrough: string;
  /** The quarter isn't over: of the one before, as many days count. */
  running: boolean;
  /** The first day Biostox saw a record change: what stopped before it isn't known. */
  watchedSince: string | null;
  /** `id` is a record kind, a phase, `Completed`, `Results` or `Stopped`; `before` is null when it isn't known. */
  counts: { id: string; label: string; now: number; before: number | null }[];
  dollars: { nih: FundingAmount; nsf: FundingAmount };
  dollarsBefore: { nih: FundingAmount; nsf: FundingAmount };
  lists: {
    kind: QuarterListKind;
    total: number;
    items: {
      id: string;
      title: string;
      /** `2026-08` or `2026-08-31`. */
      date: string;
      organization: string | null;
      phases: StudyPhase[];
      whyStopped: string | null;
    }[];
  }[];
  /** Whose first study here was posted in the quarter. */
  newcomers: {
    kind: 'Organization' | 'Intervention';
    total: number;
    items: { id: string; label: string; studies: number }[];
  }[];
  /** The names of the filters' subjects. */
  subjects: string[];
}

/** A city or point where studies run: `key` is the value of the `place` filter. */
export interface StudyPlace {
  key: string;
  label: string;
}

/** The studies of the filters' topic that recruit within `within` kilometers of `place`, the nearest first. */
export interface NearbyTrials {
  place: StudyPlace;
  within: number;
  /** All there are; `items` has the first. */
  total: number;
  items: {
    id: string;
    title: string;
    sponsor: string | null;
    phases: StudyPhase[];
    sex: string | null;
    /** As the registry writes it: `18 Years`. */
    minimumAge: string | null;
    maximumAge: string | null;
    healthyVolunteers: boolean | null;
    /** The day of the registry entry's last update. */
    updated: string | null;
    url: string;
    /** The nearest location that recruits. */
    nearest: string;
    kilometers: number;
    /** How many places within the distance have one. */
    places: number;
  }[];
  /** The names of the filters' subjects. */
  subjects: string[];
}

export interface ExploreSubject {
  identity?: OrganizationIdentity | null;
  id: string;
  label: string;
  kind: SubjectKind;
  count: number;
  /** Other names that a drug or condition goes by. */
  alsoCalled: string[];
}

export interface ExploreSubjectsResult {
  total: number;
  items: ExploreSubject[];
  kindCounts: Partial<Record<SubjectKind, number>>;
  nextCursor: string | null;
  /** The subject the filter means: another id than the filter's when a link has the id of another name. */
  subjectId: string | null;
}

export interface ExplorePlaceCell {
  key: string;
  latitude: number;
  longitude: number;
  count: number;
  label: string;
}

export interface ExplorePlacesResult {
  located: number;
  cells: ExplorePlaceCell[];
}

export interface ExplorePlace {
  key: string;
  label: string;
  count: number;
}

export interface DevelopmentAssociation {
  structureId: string;
  lens: string;
  basis: string;
  role: string;
  context: string;
  explanation: string;
  locator: string;
  matchedText: string | null;
}

export interface OrganizationIdentity {
  id: string;
  name: string;
  symbol: string | null;
  relationship: 'spelling' | 'subsidiary' | 'issuer';
  sourceUrl: string;
  locator: string;
}

export interface DevelopmentSubject {
  identity?: OrganizationIdentity | null;
  id: string;
  /** The name as the source writes it. */
  label: string;
  kind: SubjectKind;
  relation: string;
  /** What Biostox lists it under, when that is another name. */
  means?: string | null;
}

export interface DevelopmentPlace {
  key: string;
  label: string;
  latitude: number;
  longitude: number;
  role: string;
  context: string;
  precision: string;
}

export interface DevelopmentCompany {
  symbol: string;
  exchange: string;
  name: string;
  role: string;
  sourceUrl: string;
  basis: string;
}

/** The item page: `GET …/explore/developments/{id}`. */
export interface ExploreDevelopment {
  programs?: { id: string; name: string; role: string; application: string }[];
  id: string;
  kind: DevelopmentKind;
  title: string;
  date: string;
  summary: string;
  url: string;
  publisher: string;
  license: string;
  firstSeenAt: string;
  changedAt: string;
  domains: string[];
  facts: Record<string, unknown>;
  evidence: { text: string; kind: string; locator: string };
  associations: DevelopmentAssociation[];
  subjects: DevelopmentSubject[];
  places: DevelopmentPlace[];
  companies: DevelopmentCompany[];
  enrichment: {
    provider: string;
    model: string;
    promptVersion: string;
    processedAt: string;
  } | null;
  qualifier: string;
  related: ExploreCard[];
  /** Changes Biostox saw to the record's tracked facts, newest first (at most 50). */
  changes?: DevelopmentChange[] | null;
  /** A study's "Results published": journal articles PubMed indexes under its NCT number, newest first (at most 50). */
  publications?: StudyPublication[] | null;
}

/** An article PubMed indexes under a study's NCT number. `publishedOn` is YYYY-MM-DD, YYYY-MM or YYYY. */
export interface StudyPublication {
  pmid: string;
  title: string;
  journal: string | null;
  publishedOn: string | null;
  doi: string | null;
  firstSeenAt: string;
}

/** A tracked fact's change: which fact, its values as text (null when absent), and when Biostox saw it. */
export interface DevelopmentChange {
  field: string;
  before: string | null;
  after: string | null;
  detectedAt: string;
}

export interface ExploreTaxonomy {
  revision: number;
  lenses: { id: DiscoveryLensId; label: string }[];
  structures: DiscoveryStructure[];
  domains: { id: string; label: string }[];
}

export interface TrialCoverage {
  liveFrom: string | null;
  liveCaughtUp: boolean;
  activeFrom: string | null;
  target: string | null;
  activeChecked: string | null;
  refreshCompletedAt: string | null;
  refreshChecked: number;
  missing: number | null;
  historyError: string | null;
  refreshError: string | null;
  /** What the older-study sweep loads now; null once it only checks for changes. */
  loading?: 'Company' | 'Ended' | 'Active' | 'Results' | null;
  /** How far back the companies' studies are in while they load. */
  loadedFrom?: string | null;
}

export interface ExploreSource {
  trialCoverage?: TrialCoverage | null;
  key: string;
  label: string;
  publisher: string;
  enabled: boolean;
  lastSuccessAt: string | null;
  lastAttemptAt: string | null;
  /** What went wrong at the last check, in words; null unless the source is failing. */
  lastError: string | null;
  /** The error's short code (`http-503`). */
  code?: string | null;
  itemCount: number;
  newLast24h: number;
  nextRunAt: string | null;
  terms: string;
}

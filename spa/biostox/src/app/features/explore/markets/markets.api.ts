import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import { inlineErrors } from '@jagveerllc/platform/http';
import type { DevelopmentKind, StudyFilter } from '@/core/intelligence/explore.types';

/** A quote the worker cached. `asOf` is when the provider says the price was current. */
export interface MarketQuote {
  price: number;
  change: number;
  changePercent: number;
  /** ISO 4217, or null when the listing's currency isn't known. */
  currency: string | null;
  asOf: string;
  provider: string;
}

export interface MarketCompany {
  symbol: string;
  exchange: string;
  name: string;
  /** Developments that name the company, over everything stored (not the filtered set). */
  developmentCount: number;
  quote: MarketQuote | null;
}

/** One trading day's close. */
export interface MarketBar {
  /** YYYY-MM-DD. */
  date: string;
  close: number;
}

export type MarketRange = '1M' | '3M' | '6M';

export interface MarketDetail {
  issuer: {
    symbol: string;
    exchange: string;
    name: string;
    identitySourceUrl: string;
    developmentCount: number;
    /** The listing's currency, for its closes; null when unknown. */
    currency: string | null;
  };
  quote: MarketQuote | null;
  /** Null without market data; empty until the worker has stored closes. */
  bars: MarketBar[] | null;
  barsProvider: string | null;
}

/** How a study's registry status reads at a glance. */
export type StudyStatusGroup = 'active' | 'completed' | 'stopped' | 'other';

/**
 * A clinical study on a company's page. `stage` is its furthest phase as the registry codes it (`PHASE3`,
 * `EARLY_PHASE1`, `NA` for none); dates are as the registry gives them (`2027-03` or `2027-03-31`).
 */
export interface PipelineStudy {
  id: string;
  title: string;
  eventDate: string;
  stage: string;
  phases: string[];
  status: string | null;
  statusGroup: StudyStatusGroup;
  interventions: string[];
  conditions: string[];
  enrollment: number | null;
  primaryCompletionDate: string | null;
  /** `ESTIMATED` or `ACTUAL`. */
  primaryCompletionDateType: string | null;
  completionDate: string | null;
  hasResults: boolean | null;
  /** Why it stopped, in the sponsor's words. */
  whyStopped: string | null;
  sponsor?: string;
}

/**
 * A day on which the FDA is to act: decide on an application, as the company states it in a filing, or meet in an
 * advisory committee, as the FDA's notice says.
 */
export interface FdaDate {
  id: string;
  title: string;
  /** When the company or the FDA said so. */
  eventDate: string;
  event: 'DECISION' | 'ADVISORY_COMMITTEE';
  /** YYYY-MM-DD. */
  due: string;
  /** The FDA moved the meeting: its notice has the new day, `due` is the old one. */
  dateChanged: boolean;
  drug: string | null;
  committee: string | null;
  topic: string | null;
}

/** A tracked change to one of a company's records. */
export interface CompanyChange {
  developmentId: string;
  title: string;
  field: string;
  before: string | null;
  after: string | null;
  detectedAt: string;
}

/**
 * A company's records at a glance: counts by kind, its studies furthest stage first (the newest 300), the active
 * ones whose primary completion falls within a year and the FDA's dates in it, each soonest first, and the latest
 * changes to its records.
 */
export interface CompanyPipeline {
  symbol: string;
  kinds: { kind: DevelopmentKind; count: number }[];
  /** All of its studies, listed or not. */
  studyCount: number;
  studies: PipelineStudy[];
  upcoming: PipelineStudy[];
  fdaDates: FdaDate[];
  changes: CompanyChange[];
}

/** Calendar's filters: Explore's, without its time window and kinds. Empty values are left out. */
export interface ReadoutFilters {
  structure?: string | null;
  q?: string | null;
  domains?: readonly string[];
  study?: readonly StudyFilter[];
  company?: string | null;
  subject?: string | null;
  place?: string | null;
}

/** Companies' trials of a medicine. */
export const COMPANY_DRUG_TRIALS: readonly StudyFilter[] = [
  'Company',
  'Drug',
  'Biologic',
  'GeneTherapy',
];

/** What Calendar and Today list unless asked for something else: every study among what the person follows. */
export function usualStudies(following: boolean): readonly StudyFilter[] {
  return following ? [] : COMPANY_DRUG_TRIALS;
}

/**
 * Where a study is on its way to a readout: its date is ahead, has passed though it is still under way, was reached
 * without posted results, or it stopped. `FdaDates` lists the FDA's dates ahead instead.
 */
export type ReadoutList = 'Upcoming' | 'FdaDates' | 'Overdue' | 'AwaitingResults' | 'Stopped';

/** A study or a date of the FDA's, the companies it names and (when following) the follows it matches, by label. */
export type Readout = {
  companies: string[];
  following: string[];
  /** In `Stopped` only: when Biostox saw that the study had stopped. */
  stoppedAt: string | null;
} & ({ study: PipelineStudy; fdaDate: null } | { study: null; fdaDate: FdaDate });

/** The study or the date of the FDA's that `item` lists. */
export function recordOf(item: Readout): PipelineStudy | FdaDate {
  return item.study ?? item.fdaDate;
}

/**
 * The records of one list from `from` to `until`: soonest first for what is ahead, newest first for the others.
 * `followCount` is 0 when `following` was asked for and the person follows nothing here.
 */
export interface ReadoutsResult {
  from: string;
  until: string;
  following: boolean;
  followCount: number | null;
  /** How many there are; `items` is a page of them. */
  total: number;
  items: Readout[];
  nextCursor: string | null;
}

/**
 * `/api/workspaces/{slug}/markets`: the cache the market-data worker keeps. The lens shows its own
 * "price unavailable" state, so errors don't toast.
 */
@Injectable({ providedIn: 'root' })
export class MarketsApi {
  private readonly http = inject(HttpClient);
  private readonly options = inlineErrors();

  companies(slug: string): Observable<MarketCompany[]> {
    return this.http.get<MarketCompany[]>(this.url(slug), this.options);
  }

  detail(slug: string, symbol: string, range: MarketRange = '6M'): Observable<MarketDetail> {
    return this.http.get<MarketDetail>(`${this.url(slug)}/${encodeURIComponent(symbol)}`, {
      ...this.options,
      params: { range },
    });
  }

  /** The company's records from the store; it answers with or without market data. */
  pipeline(slug: string, symbol: string): Observable<CompanyPipeline> {
    return this.http.get<CompanyPipeline>(
      `${this.url(slug)}/${encodeURIComponent(symbol)}/pipeline`,
      this.options
    );
  }

  /** Readouts across companies (`POST …/explore/readouts`); the page shows its own error state. */
  readouts(
    slug: string,
    filters: ReadoutFilters,
    options: {
      list?: ReadoutList;
      following?: boolean;
      days?: number;
      limit?: number;
      cursor?: string | null;
    } = {}
  ): Observable<ReadoutsResult> {
    const body: Record<string, unknown> = {};
    for (const key of ['structure', 'q', 'company', 'subject', 'place'] as const)
      if (filters[key]) body[key] = filters[key];
    for (const key of ['domains', 'study'] as const)
      if (filters[key]?.length) body[key] = filters[key];
    if (options.list && options.list !== 'Upcoming') body['list'] = options.list;
    if (options.following) body['following'] = true;
    if (options.days) body['days'] = options.days;
    if (options.limit) body['limit'] = options.limit;
    if (options.cursor) body['cursor'] = options.cursor;
    return this.http.post<ReadoutsResult>(
      `/api/workspaces/${encodeURIComponent(slug)}/explore/readouts`,
      body,
      this.options
    );
  }

  private url(slug: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/markets`;
  }
}

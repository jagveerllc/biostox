import { HttpClient, HttpErrorResponse, HttpParams, type HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import { inlineErrors } from '@jagveerllc/platform/http';
import type { MetricSeries } from './explore-metrics.types';
import type {
  DiscoveryLensId,
  ExploreDevelopment,
  ExploreFilters,
  ExploreList,
  ExplorePlace,
  ExplorePlacesResult,
  ExploreQueryResult,
  ExploreSource,
  ExploreSubjectsResult,
  ExploreTaxonomy,
  Funding,
  FundingSort,
  NearbyTrials,
  QuarterReview,
  StudyPlace,
  Landscape,
  LandscapeRows,
  SubjectKind,
  SubjectPageData,
} from './explore.types';

/**
 * The filters as a request body: empty values are left out. The time window is always sent, so the page never
 * depends on the API's own default.
 */
export function filterBody(filters: ExploreFilters): Partial<ExploreFilters> {
  return {
    ...(filters.structure ? { structure: filters.structure } : {}),
    ...(filters.q ? { q: filters.q } : {}),
    ...(filters.domains.length ? { domains: filters.domains } : {}),
    ...(filters.kinds.length ? { kinds: filters.kinds } : {}),
    ...(filters.study.length ? { study: filters.study } : {}),
    ...(filters.company ? { company: filters.company } : {}),
    ...(filters.subject ? { subject: filters.subject } : {}),
    ...(filters.with ? { with: filters.with } : {}),
    ...(filters.place ? { place: filters.place } : {}),
    since: filters.since,
  };
}

/**
 * The filter a 400 `explore-filter` names (`structure`, `subject`, `place`, `cursor`, …), or null for any other
 * error. A pasted link can name a subject or place the store doesn't know.
 */
export function rejectedFilter(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse) || error.status !== 400) return null;
  const problem = error.error as { type?: string; filter?: unknown } | null;
  return problem?.type === 'explore-filter' && typeof problem.filter === 'string'
    ? problem.filter
    : null;
}

/**
 * `/api/workspaces/{slug}/explore/*`. Every call shows its own error state, so none of them
 * toasts or retries in the interceptor.
 */
@Injectable({ providedIn: 'root' })
export class ExploreApi {
  private readonly http = inject(HttpClient);
  private readonly options = inlineErrors();

  /** A page of the results; `list` picks a lens's own records and the order. */
  query(
    slug: string,
    filters: ExploreFilters,
    list: ExploreList,
    cursor: string | null = null,
    limit = 50
  ): Observable<ExploreQueryResult> {
    return this.http.post<ExploreQueryResult>(
      this.url(slug, 'query'),
      { ...filterBody(filters), ...list, ...(cursor ? { cursor } : {}), limit },
      this.options
    );
  }

  /**
   * The listed results as CSV, newest first, at most 5,000 rows (`X-Biostox-Export-Total` says how many matched).
   * Errors go to the interceptor, which shows them.
   */
  exportCsv(
    slug: string,
    filters: ExploreFilters,
    lens?: DiscoveryLensId
  ): Observable<HttpResponse<Blob>> {
    return this.http.post(
      this.url(slug, 'export'),
      { ...filterBody(filters), ...(lens ? { lens } : {}) },
      { observe: 'response', responseType: 'blob' }
    );
  }

  subjects(
    slug: string,
    filters: ExploreFilters,
    options: { search?: string; kind?: SubjectKind | null; cursor?: string | null; limit?: number }
  ): Observable<ExploreSubjectsResult> {
    return this.http.post<ExploreSubjectsResult>(
      this.url(slug, 'subjects'),
      {
        ...filterBody(filters),
        ...(options.search ? { search: options.search } : {}),
        ...(options.kind ? { kind: options.kind } : {}),
        ...(options.cursor ? { cursor: options.cursor } : {}),
        limit: options.limit ?? 50,
      },
      this.options
    );
  }

  /** A drug, condition, organization or other subject with its records by kind. */
  subject(slug: string, id: string): Observable<SubjectPageData> {
    return this.http.get<SubjectPageData>(
      this.url(slug, `subjects/${encodeURIComponent(id)}`),
      this.options
    );
  }

  landscape(
    slug: string,
    filters: ExploreFilters,
    rows: LandscapeRows,
    limit: number
  ): Observable<Landscape> {
    return this.http.post<Landscape>(
      this.url(slug, 'landscape'),
      { ...filterBody(filters), rows, limit },
      this.options
    );
  }

  /** Every row of a landscape as CSV. Errors go to the interceptor, which shows them. */
  exportLandscape(
    slug: string,
    filters: ExploreFilters,
    rows: LandscapeRows
  ): Observable<HttpResponse<Blob>> {
    return this.http.post(
      this.url(slug, 'landscape/export'),
      { ...filterBody(filters), rows },
      { observe: 'response', responseType: 'blob' }
    );
  }

  funding(
    slug: string,
    filters: ExploreFilters,
    sort: FundingSort,
    limit: number
  ): Observable<Funding> {
    return this.http.post<Funding>(
      this.url(slug, 'funding'),
      { ...filterBody(filters), sort, limit },
      this.options
    );
  }

  /** Every organization of a topic's funding as CSV. Errors go to the interceptor, which shows them. */
  exportFunding(
    slug: string,
    filters: ExploreFilters,
    sort: FundingSort
  ): Observable<HttpResponse<Blob>> {
    return this.http.post(
      this.url(slug, 'funding/export'),
      { ...filterBody(filters), sort },
      { observe: 'response', responseType: 'blob' }
    );
  }

  /** The studies that recruit within `within` kilometers of the filters' place. */
  nearby(
    slug: string,
    filters: ExploreFilters,
    within: number,
    limit: number
  ): Observable<NearbyTrials> {
    return this.http.post<NearbyTrials>(
      this.url(slug, 'nearby'),
      { ...filterBody(filters), within, limit },
      this.options
    );
  }

  /** The places where studies run whose name begins with `text`. */
  studyPlaces(slug: string, text: string): Observable<StudyPlace[]> {
    return this.http.get<StudyPlace[]>(this.url(slug, 'nearby/places'), {
      ...this.options,
      params: { q: text },
    });
  }

  /** What changed in the quarter that the filters' `since` names, or else in the running one. */
  quarter(slug: string, filters: ExploreFilters): Observable<QuarterReview> {
    return this.http.post<QuarterReview>(
      this.url(slug, 'quarter'),
      filterBody(filters),
      this.options
    );
  }

  /** A quarter's lists as CSV. Errors go to the interceptor, which shows them. */
  exportQuarter(slug: string, filters: ExploreFilters): Observable<HttpResponse<Blob>> {
    return this.http.post(this.url(slug, 'quarter/export'), filterBody(filters), {
      observe: 'response',
      responseType: 'blob',
    });
  }

  metrics(
    slug: string,
    lens: DiscoveryLensId | 'domains',
    filters: ExploreFilters
  ): Observable<MetricSeries> {
    return this.http.post<MetricSeries>(
      this.url(slug, 'metrics'),
      { ...filterBody(filters), lens },
      this.options
    );
  }

  places(slug: string, filters: ExploreFilters): Observable<ExplorePlacesResult> {
    return this.http.post<ExplorePlacesResult>(
      this.url(slug, 'places'),
      filterBody(filters),
      this.options
    );
  }

  /** The places inside one globe cell, counted over the filtered set. */
  cell(slug: string, cellKey: string, filters: ExploreFilters): Observable<ExplorePlace[]> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filterBody(filters)))
      params = params.set(key, Array.isArray(value) ? value.join(',') : String(value));
    return this.http.get<ExplorePlace[]>(this.url(slug, `places/${encodeURIComponent(cellKey)}`), {
      ...this.options,
      params,
    });
  }

  development(slug: string, id: string): Observable<ExploreDevelopment> {
    return this.http.get<ExploreDevelopment>(
      this.url(slug, `developments/${encodeURIComponent(id)}`),
      this.options
    );
  }

  taxonomy(slug: string): Observable<ExploreTaxonomy> {
    return this.http.get<ExploreTaxonomy>(this.url(slug, 'taxonomy'), this.options);
  }

  sources(slug: string): Observable<ExploreSource[]> {
    return this.http.get<ExploreSource[]>(this.url(slug, 'sources'), this.options);
  }

  private url(slug: string, path: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/explore/${path}`;
  }
}

import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, computed, inject, linkedSignal, signal } from '@angular/core';
import { type Observable, catchError, firstValueFrom, map, throwError } from 'rxjs';
import { inlineErrors } from '@jagveerllc/platform/http';
import { type Loaded, pagedLoad } from '../intelligence/keyed-load';
import type {
  CatalogItem,
  CatalogPage,
  CatalogQuery,
  CatalogSuggestion,
  CatalogSummary,
  CatalogTagCount,
  NewCatalogSuggestion,
} from './catalog.types';

interface CatalogRequest {
  key: string;
  slug: string;
  query: CatalogQuery;
}
/** A first page; `unknown` when the requested catalog doesn't exist and the page is the whole directory's. */
type FirstPage = CatalogPage & { unknown: boolean };

/**
 * Catalogs' entries for one workspace and one filter (`GET /api/workspaces/{slug}/catalogs`): the first page with
 * the catalogs, tags and counts, then more pages appended ({@link pagedLoad}: a response for an older request is
 * dropped). What was shown stays while the next filter loads.
 */
@Injectable({ providedIn: 'root' })
export class CatalogService {
  private readonly http = inject(HttpClient);
  private readonly request = signal<CatalogRequest | null>(null);
  private loads = 0;
  private readonly list = pagedLoad(
    this.request,
    (r, cursor): Observable<CatalogPage | FirstPage> =>
      cursor ? this.get(r, r.query, cursor) : this.first(r),
    (page) => ('unknown' in page && page.unknown ? [] : [...page.items])
  );
  /**
   * What the page shows: the current first page and entries, or the last ones while the next filter loads, and
   * every tag label the API has sent.
   */
  private readonly shown = linkedSignal<
    { load: Loaded<CatalogPage | FirstPage>; items: CatalogItem[] },
    { page: FirstPage | null; items: readonly CatalogItem[]; labels: ReadonlyMap<string, string> }
  >({
    source: () => ({ load: this.list.first(), items: this.list.items() }),
    computation: ({ load, items }, previous) => {
      const labels = previous?.value.labels ?? new Map<string, string>();
      if (load.status === 'loading' && previous) return previous.value;
      const page = load.value as FirstPage | null;
      const tags = page?.tags ?? [];
      return {
        page,
        items,
        labels: tags.every((t) => labels.get(t.tag) === t.label)
          ? labels
          : new Map([...labels, ...tags.map((t) => [t.tag, t.label] as const)]),
      };
    },
  });
  private readonly page = computed(() => this.shown().page);

  readonly status = computed(() => this.list.first().status);
  readonly error = computed(() => {
    const load = this.list.first();
    if (load.status !== 'error') return null;
    return load.error instanceof HttpErrorResponse && load.error.status === 403
      ? 'Catalogs are not available for this workspace.'
      : 'We couldn’t load the catalogs. Please try again.';
  });
  /** Every catalog with its count of visible entries. */
  readonly catalogs = computed<readonly CatalogSummary[]>(() => this.page()?.catalogs ?? []);
  /** The selected catalog's tags among the entries matching the search. */
  readonly tags = computed<readonly CatalogTagCount[]>(() =>
    this.page()?.unknown ? [] : (this.page()?.tags ?? [])
  );
  /** Every tag label the API has sent, by slug, so a selected tag no entry matching the search has keeps its label. */
  readonly tagLabels = computed(() => this.shown().labels);
  /** Visible entries, each counted once. */
  readonly entries = computed(() => this.page()?.entries ?? 0);
  readonly updatedAt = computed(() => this.page()?.updatedAt ?? null);
  /** The current filter's entries (the last ones while the next filter loads). */
  readonly items = computed(() => this.shown().items);
  /** Entries matching the filter. */
  readonly total = computed(() => (this.page()?.unknown ? 0 : (this.page()?.total ?? 0)));
  /** The requested catalog doesn't exist; the counts are the directory's and there are no items. */
  readonly unknownCatalog = computed(() => this.page()?.unknown ?? false);
  readonly loadingMore = computed(() => this.list.moreStatus() === 'loading');
  readonly hasMore = computed(() => this.list.nextCursor() !== null);

  /** Loads the filter's first page (again, when it is the current one). */
  load(slug: string, query: CatalogQuery): void {
    this.request.set({ key: `${++this.loads}`, slug, query });
  }

  /** The next page of the current filter, appended. A failure keeps what is shown (the error toast says why). */
  loadMore(): void {
    this.list.loadMore();
  }

  /** The first page of entries that match a text, in every catalog. */
  find(slug: string, q: string): Observable<CatalogPage> {
    return this.get({ slug }, { catalog: null, q, tags: [] }, null);
  }

  /** One visible entry: 404 when it is unknown or hidden. */
  item(slug: string, id: string): Observable<CatalogItem> {
    return this.http.get<CatalogItem>(
      `${this.url(slug)}/items/${encodeURIComponent(id)}`,
      inlineErrors()
    );
  }

  suggest(slug: string, suggestion: NewCatalogSuggestion): Promise<CatalogSuggestion> {
    return firstValueFrom(
      this.http.post<CatalogSuggestion>(`${this.url(slug)}/suggestions`, suggestion)
    );
  }

  /** Reloads the current filter (after a curator hides an entry). */
  reload(): void {
    const current = this.request();
    if (current) this.load(current.slug, current.query);
  }

  /** The first page; an unknown catalog answers with the whole directory's counts and no entries. */
  private first(r: CatalogRequest): Observable<FirstPage> {
    return this.get(r, r.query, null).pipe(
      map((page) => ({ ...page, unknown: false })),
      catchError((error: unknown) =>
        isFilterProblem(error, 'catalog')
          ? this.get(r, { ...r.query, catalog: null, tags: [] }, null).pipe(
              map((page) => ({ ...page, nextCursor: null, unknown: true }))
            )
          : throwError(() => error)
      )
    );
  }

  /** A first page shows its own error; a later page's goes to the error toast. */
  private get(
    r: Pick<CatalogRequest, 'slug'>,
    query: CatalogQuery,
    cursor: string | null
  ): Observable<CatalogPage> {
    return this.http.get<CatalogPage>(this.url(r.slug), {
      params: params(query, cursor),
      ...(cursor ? {} : inlineErrors()),
    });
  }

  private url(slug: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/catalogs`;
  }
}

function params(query: CatalogQuery, cursor: string | null): HttpParams {
  let result = new HttpParams();
  if (query.catalog) result = result.set('catalog', query.catalog);
  if (query.q) result = result.set('q', query.q);
  if (query.catalog) for (const tag of query.tags) result = result.append('tags', tag);
  if (cursor) result = result.set('cursor', cursor);
  return result;
}

function isFilterProblem(error: unknown, filter: string): boolean {
  return (
    error instanceof HttpErrorResponse &&
    error.status === 400 &&
    error.error?.type === 'catalog-filter' &&
    error.error?.filter === filter
  );
}

import {
  Injectable,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { WorkspaceService } from '../workspaces/workspace.service';
import { ExploreApi } from './explore.api';
import {
  DEFAULT_LENS,
  DEFAULT_SINCE,
  NO_FILTERS,
  canonicalKinds,
  canonicalStudy,
  toggled,
  type DevelopmentKind,
  type DiscoveryLensId,
  type ExploreFacets,
  type ExploreFilters,
  type ExploreSort,
  type ExploreSubject,
  type StudyFilter,
  type SubjectKind,
} from './explore.types';
import { keyedLoad, keyedRequest, pagedLoad } from './keyed-load';
import { placeCell } from './place-cell';

/** How many developments a page of results holds. */
export const RESULTS_PAGE = 50;
/** How many subjects a page of the Network directory holds. */
export const SUBJECTS_PAGE = 24;

/**
 * Explore's data: the taxonomy, the filtered result set with its server facets and pages, the open
 * item, and what the Network and Globe lenses need. Everything is scoped to the current workspace; switching
 * workspaces starts over. Edits from the page count in {@link edits}, so the page can write them to the URL;
 * restores from the URL (`restore*`) don't count.
 */
@Injectable()
export class ExploreState {
  private readonly workspaces = inject(WorkspaceService);
  private readonly api = inject(ExploreApi);
  private readonly revision = signal(0);
  private readonly taxonomyRevision = signal(0);
  private readonly editCount = signal(0);
  readonly edits = this.editCount.asReadonly();
  readonly accessKey = inject(WorkspaceService).access;
  private readonly scope = computed(() => {
    const key = this.accessKey();
    const slug = this.workspaces.current()?.slug;
    return key && slug ? { slug, key } : null;
  });
  readonly slug = computed(() => this.scope()?.slug ?? null);

  private readonly filtersState = signal({ scope: '', ...NO_FILTERS });
  /**
   * The filters. A structure from a link is kept as given until the taxonomy loads (the results wait for it), then
   * dropped if the taxonomy doesn't know it.
   */
  readonly currentFilters = computed<ExploreFilters>(() => {
    const { scope, ...filters } = this.filtersState();
    if (scope !== this.scope()?.key) return NO_FILTERS;
    return filters.structure &&
      this.registryReady() &&
      !this.structures().some((s) => s.id === filters.structure)
      ? { ...filters, structure: null }
      : filters;
  });
  private readonly selection = signal({
    scope: '',
    itemId: null as string | null,
    focusId: null as string | null,
  });
  /** The active lens. Network and Globe load their own lists only while open. */
  readonly lens = signal<DiscoveryLensId>(DEFAULT_LENS);
  /** List every match rather than the lens's own records. */
  readonly all = signal(false);
  /** The lens whose records are listed, or null for every match. */
  readonly listLens = computed(() => (this.all() ? null : this.lens()));
  /** How a search's results are ordered. */
  readonly sort = signal<ExploreSort>('best');

  private readonly taxonomyLoad = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      return scope
        ? { slug: scope.slug, key: JSON.stringify([scope.key, this.taxonomyRevision()]) }
        : null;
    }),
    (r) => this.api.taxonomy(r.slug)
  );
  /** The structures and their lenses have loaded; the results wait for them. */
  readonly registryReady = computed(() => this.taxonomyLoad().status === 'ready');
  readonly structures = computed(() => this.taxonomyLoad().value?.structures ?? []);

  private readonly queryRequest = keyedRequest(() => {
    const scope = this.scope();
    if (!scope || !this.registryReady()) return null;
    const filters = this.currentFilters();
    const lens = this.listLens();
    const list = { ...(lens ? { lens } : {}), ...(filters.q ? { sort: this.sort() } : {}) };
    return {
      slug: scope.slug,
      filters,
      list,
      key: JSON.stringify([scope.key, filters, list, this.revision()]),
    };
  });
  private readonly results = pagedLoad(
    this.queryRequest,
    (r, cursor) => this.api.query(r.slug, r.filters, r.list, cursor, RESULTS_PAGE),
    (page) => page.items
  );
  /** The first page of the current query: total, facets and freshness. */
  readonly result = computed(() => this.results.first().value);
  readonly status = computed(() =>
    !this.scope()
      ? 'idle'
      : this.taxonomyLoad().status === 'error'
        ? 'error'
        : this.registryReady()
          ? this.results.first().status
          : 'loading'
  );
  /** The error of the current query, for a filter the store doesn't know (400 `explore-filter`). */
  readonly error = computed(() => this.results.first().error);
  readonly items = this.results.items;
  readonly total = computed(() => this.result()?.total ?? 0);
  readonly hasMore = computed(() => this.results.nextCursor() !== null);
  readonly moreStatus = this.results.moreStatus;
  /**
   * The counts over every match, which each first page brings, and the filters they were counted for. The last ones
   * stay while the next load, so a count doesn't blink and another lens or order doesn't lose them.
   */
  private readonly counted = linkedSignal<Counted, Counted>({
    source: () => ({
      scope: this.scope()?.key ?? null,
      filters: JSON.stringify(this.currentFilters()),
      facets: this.result()?.facets ?? null,
    }),
    computation: (source, previous) =>
      source.facets || previous?.value.scope !== source.scope ? source : previous.value,
  });
  readonly facets = computed(() => this.counted().facets);
  private readonly currentFacets = computed(() =>
    this.counted().filters === JSON.stringify(this.currentFilters()) ? this.counted().facets : null
  );
  /** Everything the filters match (Network places every record). */
  readonly matches = computed(() => this.facets()?.lenses.network ?? 0);
  readonly freshness = computed(() => this.result()?.freshness ?? null);
  /** The names of the filters' subjects, once the results are in. */
  readonly subjectLabel = computed(() => this.result()?.subjectLabel ?? null);
  readonly withLabel = computed(() => this.result()?.withLabel ?? null);
  /** The drugs and conditions the search text names, which are found by all their names. */
  readonly searchedNames = computed(() => this.result()?.searchedNames ?? []);
  /** Names that a search text without results may mean. */
  readonly closestNames = computed(() => this.result()?.closestNames ?? []);
  /**
   * The Markets list. Facets count the filtered set, so with a company selected they'd list only it: keep the
   * list from the last query without a company filter (same other filters) until another one arrives.
   */
  private readonly companyRegistry = signal<{ key: string; companies: CompanyList }>({
    key: '',
    companies: [],
  });
  readonly companies = computed<CompanyList>(() => {
    const facets = this.currentFacets()?.companies ?? [];
    const filters = this.currentFilters();
    if (!filters.company) return facets;
    const registry = this.companyRegistry();
    return registry.key === this.companyKey(filters) ? registry.companies : facets;
  });
  readonly selectedCompany = computed(
    () => this.companies().find((c) => c.symbol === this.currentFilters().company) ?? null
  );
  readonly queryStructure = computed(
    () => this.structures().find((s) => s.id === this.currentFilters().structure) ?? null
  );
  /** A filter other than the time window narrows the results. */
  readonly filtered = computed(() => {
    const f = this.currentFilters();
    return !!(
      f.structure ||
      f.q ||
      f.domains.length ||
      f.kinds.length ||
      f.study.length ||
      f.company ||
      f.subject ||
      f.with ||
      f.place
    );
  });
  readonly focusedStructure = computed(() =>
    this.selection().scope === this.scope()?.key
      ? (this.structures().find((s) => s.id === this.selection().focusId) ?? null)
      : null
  );

  /** The open item's id; it stays open while a filter hides it from the results. */
  readonly selectedItemId = computed(() =>
    this.selection().scope === this.scope()?.key ? this.selection().itemId : null
  );
  private readonly itemLoad = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const id = this.selectedItemId();
      return scope && id
        ? { slug: scope.slug, id, key: JSON.stringify([scope.key, id, this.revision()]) }
        : null;
    }),
    (r) => this.api.development(r.slug, r.id)
  );
  readonly itemStatus = computed(() => this.itemLoad().status);
  readonly itemError = computed(() => this.itemLoad().error);
  /** The open item's page (`developments/{id}`), once loaded. */
  readonly selectedItem = computed(() => this.itemLoad().value);
  /** The open item's card when it is in the loaded results: enough to place it before its page loads. */
  readonly selectedCard = computed(
    () => this.items().find((i) => i.id === this.selectedItemId()) ?? null
  );

  /** Network: the subject directory (without the subject filter), searched and narrowed by kind. */
  readonly subjectSearch = linkedSignal({ source: this.accessKey, computation: () => '' });
  readonly subjectKind = linkedSignal({
    source: this.accessKey,
    computation: (): SubjectKind | null => null,
  });
  private readonly directory = pagedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      if (!scope || !this.registryReady() || this.lens() !== 'network') return null;
      const filters = { ...this.currentFilters(), subject: null, with: null };
      const search = this.subjectSearch().trim().slice(0, 100);
      const kind = this.subjectKind();
      return {
        slug: scope.slug,
        filters,
        search,
        kind,
        key: JSON.stringify([scope.key, filters, search, kind, this.revision()]),
      };
    }),
    (r, cursor) =>
      this.api.subjects(r.slug, r.filters, {
        search: r.search,
        kind: r.kind,
        cursor,
        limit: SUBJECTS_PAGE,
      }),
    (page) => page.items
  );
  readonly subjectDirectory = computed(() => ({
    status: this.directory.first().status,
    items: this.directory.items(),
    total: this.directory.first().value?.total ?? 0,
    kindCounts: this.directory.first().value?.kindCounts ?? {},
    hasMore: this.directory.nextCursor() !== null,
    moreStatus: this.directory.moreStatus(),
  }));
  /** Network with a subject: the subjects its developments also name (the subject itself counts them all). */
  private readonly connectionsLoad = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const filters = this.currentFilters();
      if (!scope || !this.registryReady() || this.lens() !== 'network' || !filters.subject)
        return null;
      return {
        slug: scope.slug,
        filters,
        key: JSON.stringify([scope.key, filters, this.revision()]),
      };
    }),
    (r) => this.api.subjects(r.slug, r.filters, { limit: 50 })
  );
  readonly connectionsStatus = computed(() => this.connectionsLoad().status);
  /** The filter's subject, by the id the server lists it under. */
  private readonly subjectId = computed(
    () => this.connectionsLoad().value?.subjectId ?? this.currentFilters().subject
  );
  readonly subjectNode = computed<ExploreSubject | null>(() => {
    const id = this.subjectId();
    if (!id) return null;
    return (
      this.connectionsLoad().value?.items.find((s) => s.id === id) ??
      this.subjectDirectory().items.find((s) => s.id === id) ??
      this.itemSubject(id) ??
      null
    );
  });
  readonly connections = computed(() => {
    const id = this.subjectId();
    return this.connectionsLoad().value?.items.filter((s) => s.id !== id) ?? [];
  });

  /** Globe: clusters of the filtered set without the place filter, so every cell stays selectable. */
  private readonly placesLoad = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      if (!scope || !this.registryReady() || this.lens() !== 'globe') return null;
      const filters = { ...this.currentFilters(), place: null };
      return {
        slug: scope.slug,
        filters,
        key: JSON.stringify([scope.key, filters, this.revision()]),
      };
    }),
    (r) => this.api.places(r.slug, r.filters)
  );
  readonly placesStatus = computed(() => this.placesLoad().status);
  readonly places = computed(() => this.placesLoad().value);
  /** The globe cell whose places are being chosen from. */
  readonly openCellKey = linkedSignal({
    source: this.accessKey,
    computation: (): string | null => null,
  });
  /** Opening a cell takes precedence over the place filter and the open record's first place. */
  readonly selectedSite = computed(
    () =>
      this.openCellKey() ??
      placeCell(
        this.places()?.cells ?? [],
        this.currentFilters().place ?? this.selectedItem()?.places[0]?.key ?? null
      )
  );
  private readonly cellLoad = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      if (!scope || !this.registryReady() || this.lens() !== 'globe') return null;
      // Keep the exact label after choosing a place and resolve it for deep links as well.
      const cell = this.openCellKey() ?? (this.currentFilters().place ? this.selectedSite() : null);
      if (!cell) return null;
      const filters = { ...this.currentFilters(), place: null };
      return {
        slug: scope.slug,
        cell,
        filters,
        key: JSON.stringify([scope.key, cell, filters, this.revision()]),
      };
    }),
    (r) => this.api.cell(r.slug, r.cell, r.filters)
  );
  readonly cellStatus = computed(() => this.cellLoad().status);
  readonly cellPlaces = computed(() => this.cellLoad().value ?? []);

  constructor() {
    effect(() => {
      const filters = this.currentFilters();
      const companies = this.currentFacets()?.companies;
      if (!filters.company && companies)
        untracked(() => this.companyRegistry.set({ key: this.companyKey(filters), companies }));
    });
  }

  loadMore(): void {
    this.results.loadMore();
  }
  loadMoreSubjects(): void {
    this.directory.loadMore();
  }
  /** Loads again what failed: the taxonomy if it did, and the current lists and item. */
  retry(): void {
    if (this.taxonomyLoad().status === 'error') this.taxonomyRevision.update((v) => v + 1);
    this.revision.update((v) => v + 1);
  }

  /** Narrows to a structure (or clears it) and focuses it in its lens; closes the open item. */
  discover(id: string | null): void {
    if (!this.scope() || (id && !this.structures().some((s) => s.id === id))) return;
    this.setFilters({ structure: id });
    this.selection.set({ scope: this.scope()!.key, itemId: null, focusId: id });
    this.edited();
  }
  discoverCompany(symbol: string | null): void {
    if (!this.scope()) return;
    this.setFilters({ company: symbol });
    this.closeSelection();
    this.edited();
  }
  /** Follows a company named by the open item, keeping the item open. */
  followCompany(symbol: string): void {
    if (!this.scope() || !this.selectedItem()?.companies.some((c) => c.symbol === symbol)) return;
    this.setFilters({ company: symbol });
    this.edited();
  }
  toggleDomain(id: string): void {
    if (!this.scope()) return;
    this.setFilters({ domains: toggled(this.currentFilters().domains, id) });
    this.edited();
  }
  toggleKind(id: DevelopmentKind): void {
    if (!this.scope()) return;
    this.setFilters({ kinds: canonicalKinds(toggled(this.currentFilters().kinds, id)) });
    this.edited();
  }
  toggleStudy(id: StudyFilter): void {
    if (!this.scope()) return;
    this.setFilters({ study: canonicalStudy(toggled(this.currentFilters().study, id)) });
    this.edited();
  }
  /** Lists every match, or the lens's own records. */
  listAll(all: boolean): void {
    this.all.set(all);
    this.edited();
  }
  sortBy(sort: ExploreSort): void {
    this.sort.set(sort);
    this.edited();
  }
  setSince(since: ExploreFilters['since']): void {
    if (!this.scope() || since === this.currentFilters().since) return;
    this.setFilters({ since });
    this.edited();
  }
  /** A lens changes the presentation of the current query, including its subject and place. */
  openLens(id: DiscoveryLensId, focusId: string | null): void {
    if (!this.scope()) return;
    this.lens.set(id);
    this.openCellKey.set(null);
    this.focus(focusId);
    this.edited();
  }
  /** Narrows to developments naming a subject (Network); closes the open item unless asked to keep it. */
  selectSubject(id: string | null, keepItem = false): void {
    if (!this.scope()) return;
    this.lens.set('network');
    this.setFilters({ subject: id, with: null });
    if (!keepItem) this.closeSelection();
    this.selection.update((s) => ({ ...s, focusId: null }));
    this.edited();
  }
  /** Narrows to developments at a place (Globe); closes the open item unless asked to keep it. */
  selectPlace(key: string | null, keepItem = false): void {
    if (!this.scope()) return;
    this.lens.set('globe');
    this.setFilters({ place: key });
    this.openCellKey.set(null);
    if (!keepItem) this.closeSelection();
    this.edited();
  }
  /** Clears the filters and closes the item. The time window stays unless `widen` is set: then it is all time. */
  clear(widen = false): void {
    if (!this.scope()) return;
    this.filtersState.set({
      scope: this.scope()!.key,
      ...NO_FILTERS,
      since: widen ? DEFAULT_SINCE : this.currentFilters().since,
    });
    this.selection.set({ scope: this.scope()!.key, itemId: null, focusId: null });
    this.openCellKey.set(null);
    this.edited();
  }
  select(id: string): void {
    if (!this.scope()) return;
    this.selection.set({ ...this.selection(), scope: this.scope()!.key, itemId: id });
    this.edited();
  }
  focus(id: string | null): void {
    if (this.scope())
      this.selection.set({ ...this.selection(), scope: this.scope()!.key, focusId: id });
  }
  closeItem(): void {
    if (!this.selectedItemId()) return;
    this.closeSelection();
    this.edited();
  }
  /**
   * Sets the filters without counting an edit: from a link (Back, Forward, a pasted URL), search typing or a value
   * the store rejected. The open item and focus stay.
   */
  restore(filters: ExploreFilters): void {
    if (!this.scope()) return;
    const next = { ...filters, q: normalizeQuery(filters.q) };
    if (JSON.stringify(next) !== JSON.stringify(this.currentFilters()))
      this.filtersState.set({ ...next, scope: this.scope()!.key });
  }
  /** Opens (or closes) an item from a link without counting an edit. */
  restoreItem(id: string | null): void {
    if (!this.scope()) return;
    this.selection.set({ ...this.selection(), scope: this.scope()!.key, itemId: id });
  }

  private setFilters(change: Partial<ExploreFilters>): void {
    this.filtersState.set({ ...this.currentFilters(), ...change, scope: this.scope()!.key });
  }
  private closeSelection(): void {
    this.selection.update((s) => ({ ...s, scope: this.scope()?.key ?? '', itemId: null }));
  }
  private companyKey(filters: ExploreFilters): string {
    return JSON.stringify([this.scope()?.key, { ...filters, company: null }]);
  }
  private itemSubject(id: string): ExploreSubject | null {
    const subject = this.selectedItem()?.subjects.find((s) => s.id === id);
    return subject
      ? { id, label: subject.means ?? subject.label, kind: subject.kind, count: 0, alsoCalled: [] }
      : null;
  }
  private edited(): void {
    this.editCount.update((n) => n + 1);
  }
}

interface Counted {
  scope: string | null;
  filters: string;
  facets: ExploreFacets | null;
}
type CompanyList = { symbol: string; exchange: string; name: string; count: number }[];

function normalizeQuery(query: string): string {
  return query.trim().slice(0, 200);
}

import {
  computed,
  DestroyRef,
  effect,
  inject,
  Injectable,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  ActivatedRoute,
  NavigationEnd,
  type ParamMap,
  type Params,
  Router,
  Scroll,
} from '@angular/router';
import { ToastService } from '@jagveerllc/platform/ui';
import { skip } from 'rxjs';
import { isNotFound } from '@jagveerllc/platform/http';
import { rejectedFilter } from '@/core/intelligence/explore.api';
import { ExploreState } from '@/core/intelligence/explore.state';
import {
  type DevelopmentAssociation,
  type DiscoveryLensId,
  type ExploreCard,
  type ExploreFilters,
  LENSES,
  NO_FILTERS,
} from '@/core/intelligence/explore.types';
import type { Journey } from './journeys/journey';
import { readJourney } from './journeys/journey-link';
import { ExploreLayout } from './explore-layout';
import {
  exploreQueryParams,
  exploreUrlKey,
  type ExploreUrlState,
  readExploreUrl,
} from './explore-url';

/** How long search typing waits before it updates the results and the URL. */
export const SEARCH_DEBOUNCE_MS = 300;

/**
 * What people do in Explore, and its address: edits push a history entry, search typing replaces its own entry, and
 * Back, Forward or a pasted link restore the view. ExplorePage provides it.
 */
@Injectable()
export class ExploreView {
  private readonly data = inject(ExploreState);
  private readonly layout = inject(ExploreLayout);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);

  readonly searchDraft = linkedSignal(() => {
    this.data.accessKey();
    return '';
  });
  readonly journeysOpen = signal(false);
  /** The journey of the link that opened the page (`#journey=…`), and whether a person is making one. */
  readonly linkedJourney = signal<Journey | null>(null);
  readonly makingJourney = signal(false);
  /** Back is on its way to the list: the router still has to scroll the page. */
  readonly returning = signal<number | null>(null);

  readonly lensLabel = computed(() => LENSES.find((l) => l.id === this.data.lens())!.label);
  /** The chosen place. A cell's most frequent label can belong to a different place, so the exact one. */
  readonly placeLabel = this.retained(
    () => this.data.currentFilters().place,
    (place) =>
      this.data.cellPlaces().find((p) => p.key === place)?.label ??
      this.data.selectedItem()?.places.find((p) => p.key === place)?.label
  );
  readonly subjectLabel = this.retained(
    () => this.data.currentFilters().subject,
    () => this.data.subjectNode()?.label ?? this.data.subjectLabel() ?? undefined
  );
  readonly withLabel = this.retained(
    () => this.data.currentFilters().with,
    () => this.data.withLabel() ?? undefined
  );
  readonly itemTitle = computed(
    () => this.data.selectedItem()?.title ?? this.data.selectedCard()?.title ?? null
  );
  /** What the results are about. */
  readonly heading = computed(
    () =>
      this.placeLabel() ??
      ([this.subjectLabel(), this.withLabel()].filter(Boolean).join(' and ') || null) ??
      this.data.selectedCompany()?.name ??
      this.data.currentFilters().company ??
      this.data.queryStructure()?.label ??
      'All developments'
  );
  /** How many of the results the open lens can place. */
  readonly placed = computed(() => this.data.facets()?.lenses[this.data.lens()] ?? 0);
  /** What a way out of too few results would clear, or null when nothing narrows them. */
  readonly widenLabel = computed(() => {
    const filtered = this.data.filtered();
    const windowed = this.data.currentFilters().since !== 'all';
    return filtered && windowed
      ? 'Clear the filters and show all time'
      : filtered
        ? 'Clear the filters'
        : windowed
          ? 'Show all time'
          : null;
  });
  /** The view as its address records it. */
  readonly url = computed<ExploreUrlState>(() => ({
    ...this.data.currentFilters(),
    lens: this.data.lens(),
    item: this.data.selectedItemId(),
    sort: this.data.sort(),
    all: this.data.all(),
  }));

  /** Focus the open item's structure in this lens once its page loads (a restored item has no card yet). */
  private focusOnLoad = false;
  private committedEdits = 0;
  /** Search typing since the last submit has a history entry of its own, which it replaces. */
  private typing = false;
  private typingTimer: ReturnType<typeof setTimeout> | undefined;
  private journeyStart: ExploreUrlState | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopTyping());
    effect(() => {
      this.data.accessKey();
      untracked(() => {
        this.stopTyping();
        this.finishJourney(false);
        this.openLinkedJourney();
        this.layout.restore();
        this.layout.read(!!this.data.selectedItemId());
      });
    });
    this.route.fragment
      .pipe(skip(1), takeUntilDestroyed())
      .subscribe(() => this.openLinkedJourney());
    // Angular reuses the page across workspace links and only emits changed query parameters.
    // Reapply an identical query once the new workspace has been selected by its guard.
    let restoredScope = this.data.accessKey();
    this.router.events.pipe(takeUntilDestroyed()).subscribe((event) => {
      if (event instanceof Scroll && this.returning() === event.routerEvent.id)
        this.returning.set(null);
      if (event instanceof NavigationEnd && restoredScope !== this.data.accessKey()) {
        restoredScope = this.data.accessKey();
        this.apply(readExploreUrl(this.route.snapshot.queryParamMap));
      }
    });
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      restoredScope = this.data.accessKey();
      const url = readExploreUrl(params);
      if (exploreUrlKey(url) !== exploreUrlKey(this.url())) {
        if (!this.makingJourney()) this.finishJourney(false);
        this.apply(url);
      }
    });
    // Once the taxonomy is in, a structure from a link is known or dropped: focus it, and tidy the URL.
    effect(() => {
      if (this.data.registryReady())
        untracked(() => {
          this.restoreFocus();
          this.commit('replace');
        });
    });
    effect(() => {
      const edits = this.data.edits();
      if (edits === this.committedEdits) return;
      this.committedEdits = edits;
      untracked(() => {
        this.typing = false;
        this.commit('push');
      });
    });
    // A pasted link can name a subject or place the store doesn't know (400 explore-filter): drop it.
    effect(() => {
      const filter = rejectedFilter(this.data.error());
      if (filter !== 'subject' && filter !== 'with' && filter !== 'place') return;
      untracked(() => {
        this.data.restore({ ...this.data.currentFilters(), ...this.without(filter) });
        this.commit('replace');
      });
    });
    // …or an item that doesn't exist.
    effect(() => {
      if (!isNotFound(this.data.itemError())) return;
      untracked(() => {
        this.data.restoreItem(null);
        this.commit('replace');
      });
    });
    effect(() => {
      const item = this.data.selectedItem();
      if (!item || !this.focusOnLoad) return;
      this.focusOnLoad = false;
      untracked(() => this.focus(item.associations.map((a) => a.structureId)));
    });
    // A cell with one place selects it; with several, the page lists them.
    effect(() => {
      const places = this.data.cellPlaces();
      if (this.data.openCellKey() && this.data.cellStatus() === 'ready' && places.length === 1)
        untracked(() => this.data.selectPlace(places[0].key));
    });
  }

  openLens(id: DiscoveryLensId): void {
    const structureIds =
      this.data.selectedItem()?.associations.map((a) => a.structureId) ??
      this.data.selectedCard()?.structureIds;
    const focus = structureIds
      ? this.structureIn(id, structureIds)
      : [this.data.focusedStructure(), this.data.queryStructure()].find((s) => s?.lens === id)?.id;
    this.data.openLens(id, focus ?? null);
    this.layout.showLens();
  }

  /** Opens a record of the list. */
  select(card: ExploreCard): void {
    this.focusOnLoad = false;
    this.data.select(card.id);
    this.focus(card.structureIds);
    if (this.layout.compact()) this.layout.showResults();
  }

  /** Opens a record that isn't in the list, without leaving the lens. */
  openRelated(id: string): void {
    this.focusOnLoad = true;
    this.data.select(id);
    if (this.layout.compact()) this.layout.showResults();
  }

  /** Shows the structure an open record names in its lens. */
  follow(association: DevelopmentAssociation): void {
    const structure = this.data.structures().find((s) => s.id === association.structureId);
    if (!structure) return;
    this.data.openLens(structure.lens, structure.id);
    this.layout.showLens();
  }

  followCompany(symbol: string): void {
    this.data.openLens('markets', null);
    this.data.followCompany(symbol);
    this.layout.showLens();
  }

  followSubject(id: string): void {
    this.data.selectSubject(id, true);
    this.layout.showLens();
  }

  followPlace(key: string): void {
    this.data.selectPlace(key, true);
    this.layout.showLens();
  }

  /** Typing searches after a pause; the first pause adds a history entry, later ones replace it. */
  type(value: string): void {
    this.searchDraft.set(value);
    clearTimeout(this.typingTimer);
    this.typingTimer = setTimeout(() => this.applySearch(false), SEARCH_DEBOUNCE_MS);
  }

  /** Searches for another text than the one in the box. */
  searchFor(text: string): void {
    this.stopTyping();
    this.searchDraft.set(text);
    this.applySearch(true);
  }

  search(): void {
    this.applySearch(true);
    if (this.layout.compact()) this.layout.showResults();
  }

  clearFilter(key: 'place' | 'subject' | 'with' | 'company' | 'structure' | 'q'): void {
    if (key === 'q') {
      this.stopTyping();
      this.searchDraft.set('');
    }
    if (key === 'place') this.data.openCellKey.set(null);
    this.data.restore({ ...this.data.currentFilters(), ...this.without(key) });
    if (key === 'structure') this.restoreFocus();
    this.commit('push');
  }

  /** A filter cleared. The second subject takes the place of the first. */
  private without(key: keyof ExploreFilters): Partial<ExploreFilters> {
    return key === 'subject'
      ? { subject: this.data.currentFilters().with, with: null }
      : { [key]: NO_FILTERS[key] };
  }

  /** Clears the filters; `widen` also sets the time window to all time. */
  clear(widen = false): void {
    this.stopTyping();
    this.searchDraft.set('');
    this.data.clear(widen);
  }

  /** Follows a journey to a stop. The view before it comes back at its end. */
  startStep(view: ExploreUrlState): void {
    this.journeyStart ??= this.url();
    this.show(view);
  }

  show(view: ExploreUrlState): void {
    this.apply(view, 'push');
  }

  finishJourney(restore: boolean): void {
    const start = this.journeyStart;
    this.journeyStart = null;
    this.journeysOpen.set(false);
    this.linkedJourney.set(null);
    this.makingJourney.set(false);
    if (restore && start) this.apply(start, 'push');
  }

  private openLinkedJourney(): void {
    const journey = readJourney(this.route.snapshot.fragment);
    if (journey === 'broken')
      this.toast.warning(
        'This link to a journey is incomplete. Copy the whole link and try again.'
      );
    else if (journey) {
      this.linkedJourney.set(journey);
      this.makingJourney.set(false);
      this.journeysOpen.set(true);
    }
  }

  openFirst(): void {
    const first = this.data.items()[0];
    if (!first) return;
    this.select(first);
    if (!this.layout.compact()) this.layout.showResults();
  }

  /** Whether the open record has something to show in a lens. */
  places(lens: DiscoveryLensId): boolean {
    const item = this.data.selectedItem();
    if (!item) return true;
    switch (lens) {
      case 'network':
        return item.subjects.length > 0;
      case 'markets':
        return item.companies.length > 0;
      case 'globe':
        return item.places.length > 0;
      default:
        return item.associations.some((a) => a.lens === lens);
    }
  }

  /**
   * A filter's name. Outside its lens the request that knows the name is inactive, so the last name stays while the
   * workspace and the filter do.
   */
  private retained(key: () => string | null, name: (key: string) => string | undefined) {
    type Entry = { workspace: string | null; id: string | null; name?: string };
    const entry = linkedSignal<Entry, Entry>({
      source: () => {
        const id = key();
        return { workspace: this.data.accessKey(), id, name: id ? name(id) : undefined };
      },
      computation: (now, previous) =>
        !now.name && now.id === previous?.value.id && now.workspace === previous.value.workspace
          ? previous.value
          : now,
    });
    return computed(() => entry().name ?? entry().id);
  }

  private applySearch(submitted: boolean): void {
    clearTimeout(this.typingTimer);
    // Commit the list and query as one history entry. Rotation and ordinary filters retain selection.
    if (submitted && this.layout.compact()) this.data.restoreItem(null);
    this.data.restore({ ...this.data.currentFilters(), q: this.searchDraft() });
    const wrote = this.commit(this.typing ? 'replace' : 'push');
    this.typing = !submitted && (this.typing || wrote);
  }

  private stopTyping(): void {
    clearTimeout(this.typingTimer);
    this.typing = false;
  }

  /** Writes the view to the URL unless it is already there exactly (unknown values are removed). */
  private commit(mode: 'push' | 'replace'): boolean {
    const params = exploreQueryParams(this.url());
    const current = this.route.snapshot.queryParamMap;
    if (Object.entries(params).every(([key, value]) => current.get(key) === value)) return false;
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: params,
      queryParamsHandling: 'merge',
      replaceUrl: mode === 'replace',
      scroll: 'manual',
    });
    return true;
  }

  /** Back, Forward or a pasted link: restore the view (a structure is checked once the taxonomy is in). */
  private apply(view: ExploreUrlState, mode: 'push' | 'replace' = 'replace'): void {
    this.stopTyping();
    const { lens, item, sort, all, ...filters } = view;
    const toList = !item && !!this.data.selectedItemId() && this.data.lens() === lens;
    const navigation = this.router.currentNavigation();
    this.returning.set(toList && navigation?.trigger === 'popstate' ? navigation.id : null);
    this.focusOnLoad = !!item && item !== this.data.selectedItemId();
    this.data.lens.set(lens);
    this.layout.read(!!item || (toList && this.layout.reading()));
    this.data.openCellKey.set(null);
    this.data.sort.set(sort);
    this.data.all.set(all);
    this.data.restore(filters);
    this.searchDraft.set(filters.q);
    this.data.restoreItem(item);
    if (this.data.registryReady()) {
      this.restoreFocus();
      this.commit(mode);
    }
  }

  private restoreFocus(): void {
    const item = this.data.selectedItem();
    const query = this.data.queryStructure();
    if (item) this.focus(item.associations.map((a) => a.structureId));
    else if (!this.data.selectedItemId())
      this.data.focus(query?.lens === this.data.lens() ? query.id : null);
  }

  private focus(structureIds: readonly string[]): void {
    this.data.focus(this.structureIn(this.data.lens(), structureIds));
  }

  /** The structure placing a record in a lens, preferring the queried one. */
  private structureIn(lens: DiscoveryLensId, structureIds: readonly string[]): string | null {
    const query = this.data.queryStructure();
    if (query?.lens === lens && structureIds.includes(query.id)) return query.id;
    return (
      structureIds.find((id) => this.data.structures().find((s) => s.id === id)?.lens === lens) ??
      null
    );
  }
}

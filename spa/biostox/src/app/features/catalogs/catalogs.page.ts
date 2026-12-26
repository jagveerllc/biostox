import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CatalogService } from '@/core/catalogs/catalog.service';
import { CurationService } from '@/core/catalogs/curation.service';
import { slugLabel, type CatalogItem, type CatalogQuery } from '@/core/catalogs/catalog.types';
import { ToastService, LoadErrorComponent } from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { CatalogFiltersComponent } from './catalog-filters.component';
import { CatalogGridComponent } from './catalog-grid.component';
import { CatalogItemCardComponent } from './catalog-item-card.component';
import { CatalogItemDetailComponent } from './catalog-item-detail.component';
import { SuggestToolDialogComponent } from './suggest-tool-dialog';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { isNotFound } from '@jagveerllc/platform/http';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';

const TAG = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;
const sameTags = (a: readonly string[], b: readonly string[]) =>
  a.length === b.length && a.every((tag, i) => tag === b[i]);
const MAX_QUERY = 200;
const MAX_TAGS = 12;

/**
 * Catalogs: the directory of tools, models, instruments, companies and datasets. Search, tags and paging run on the
 * server (`CatalogService`); the catalog, search, tags and open entry live in the URL (`catalog`, `q`, repeated
 * `tag`, `item`).
 */
@Component({
  selector: 'app-catalogs-page',
  imports: [
    LoadErrorComponent,
    RegionNumberPipe,
    FormsModule,
    CatalogFiltersComponent,
    CatalogGridComponent,
    CatalogItemCardComponent,
    CatalogItemDetailComponent,
    SuggestToolDialogComponent,
  ],
  templateUrl: './catalogs.page.html',
  styleUrl: './catalogs.page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatalogsPageComponent {
  readonly data = inject(CatalogService);
  readonly curation = inject(CurationService);
  private readonly workspaces = inject(WorkspaceService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private returnFocus: HTMLElement | null = null;
  readonly requestedCatalog = signal<string | null>(null);
  readonly query = signal('');
  readonly searchDraft = signal('');
  readonly requestedTags = signal<readonly string[]>([], { equal: sameTags });
  readonly itemId = signal<string | null>(null);
  /** The open entry when it isn't among the loaded pages (a pasted link), fetched on its own. */
  private readonly reads = signal(0);
  readonly fetchedItem = keyedLoad(
    keyedRequest(() => {
      const id = this.itemId();
      const slug = this.workspaces.current()?.slug;
      return id && slug && this.data.status() === 'ready' && !this.items().some((i) => i.id === id)
        ? { slug, id, key: JSON.stringify([slug, id, this.reads()]) }
        : null;
    }),
    (r) => this.data.item(r.slug, r.id)
  );
  /** The entry in the link doesn't exist or is hidden, or it could not be loaded. */
  readonly itemError = computed(() => {
    const { status, error } = this.fetchedItem();
    return status === 'error' ? (isNotFound(error) ? 'unavailable' : 'failed') : null;
  });
  readonly suggesting = signal(false);
  readonly catalogs = this.data.catalogs;
  readonly items = this.data.items;
  readonly activeCatalog = computed(() =>
    this.data.unknownCatalog()
      ? null
      : (this.catalogs().find((catalog) => catalog.id === this.requestedCatalog()) ?? null)
  );
  readonly selectedTags = computed(() => (this.requestedCatalog() ? this.requestedTags() : []), {
    equal: sameTags,
  });
  readonly selectedItem = computed(() => {
    const id = this.itemId();
    if (!id) return null;
    return this.items().find((item) => item.id === id) ?? this.fetchedItem().value;
  });
  /**
   * The selected catalog's tags among the search's matches, by label; selected tags stay listed (and removable) at 0.
   * The id (the slug) is what filters and goes in the URL.
   */
  readonly facets = computed(() => {
    if (!this.activeCatalog()) return [];
    const facets = new Map(
      this.data.tags().map((t) => [t.tag, { id: t.tag, label: t.label, count: t.count }])
    );
    for (const tag of this.selectedTags())
      if (!facets.has(tag)) facets.set(tag, { id: tag, label: this.tagLabel(tag), count: 0 });
    return [...facets.values()].sort((a, b) => a.label.localeCompare(b.label));
  });
  readonly hasFilters = computed(() => !!this.query() || !!this.selectedTags().length);

  constructor() {
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      this.requestedCatalog.set(params.get('catalog'));
      this.query.set((params.get('q')?.trim() ?? '').slice(0, MAX_QUERY));
      this.searchDraft.set(this.query());
      this.requestedTags.set(
        [...new Set(params.getAll('tag'))].filter((tag) => TAG.test(tag)).slice(0, MAX_TAGS)
      );
      this.itemId.set(params.get('item'));
    });
    effect(() => {
      const slug = this.workspaces.current()?.slug;
      const query: CatalogQuery = {
        catalog: this.requestedCatalog(),
        q: this.query(),
        tags: this.selectedTags(),
      };
      if (slug) untracked(() => this.data.load(slug, query));
    });
    void this.curation.ensureLoaded();
  }

  retryItem(): void {
    this.reads.update((n) => n + 1);
  }

  catalogName(id: string): string {
    return this.catalogs().find((catalog) => catalog.id === id)?.name ?? slugLabel(id);
  }

  /** A tag's label from the API (the slug as words until the API has sent it). */
  tagLabel(tag: string): string {
    return this.data.tagLabels().get(tag) ?? slugLabel(tag);
  }

  /** The labels of the card's first three tags in the active catalog, else in the entry's primary one. */
  cardTagLabels(item: CatalogItem): readonly string[] {
    const membership =
      item.memberships.find((m) => m.catalogId === this.activeCatalog()?.id) ?? item.memberships[0];
    return membership?.tagLabels.slice(0, 3) ?? [];
  }

  chooseCatalog(id: string | null, retainItem = false): void {
    void this.navigate({ catalog: id, tag: null, ...(retainItem ? {} : { item: null }) });
  }

  toggleTag(tag: string): void {
    const current = this.selectedTags();
    const tags = current.includes(tag)
      ? current.filter((value) => value !== tag)
      : [...current, tag];
    void this.navigate({ tag: tags.length ? tags : null, item: null });
  }

  search(): void {
    void this.navigate({ q: this.searchDraft().trim().slice(0, MAX_QUERY) || null, item: null });
  }

  clearFilters(): void {
    void this.navigate({ q: null, tag: null, item: null });
  }

  openItem(id: string, event?: Event): void {
    this.returnFocus = event?.currentTarget instanceof HTMLElement ? event.currentTarget : null;
    void this.navigate({ item: id });
  }

  closeItem(): void {
    void this.navigate({ item: null }).then(() => this.returnFocus?.focus());
  }

  retry(): void {
    this.data.reload();
  }

  /** Curators: hides the open entry from every workspace (Curation lists it to show again). */
  async hideItem(item: CatalogItem): Promise<void> {
    try {
      await this.curation.setHidden(item.id, true);
    } catch {
      return;
    }
    this.toast.success(`${item.name} is hidden from Catalogs. Show it again from Curation.`);
    await this.navigate({ item: null });
    this.data.reload();
  }

  private navigate(params: Record<string, string | readonly string[] | null>): Promise<boolean> {
    return this.router.navigate([], {
      relativeTo: this.route,
      queryParams: params,
      queryParamsHandling: 'merge',
    });
  }
}

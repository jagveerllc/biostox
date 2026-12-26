import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CatalogService } from '@/core/catalogs/catalog.service';
import { CurationService } from '@/core/catalogs/curation.service';
import type {
  CatalogItem,
  CatalogQuery,
  CatalogSummary,
  CatalogTagCount,
} from '@/core/catalogs/catalog.types';
import { ToastService } from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { CatalogsPageComponent } from './catalogs.page';
import { of, throwError, Subject } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';

const item = (
  id: string,
  memberships: CatalogItem['memberships'],
  origin: CatalogItem['origin'] = 'curated'
): CatalogItem => ({
  id,
  name: { 'folding-model': 'Folding Model', 'design-model': 'Design Model' }[id] ?? 'Lab Notebook',
  description: 'A sourced research tool.',
  website: 'https://example.org/' + id,
  organization: 'Research Institute',
  license: 'Apache-2.0',
  origin,
  memberships,
  sources: [
    { title: 'Official reference', url: 'https://example.org/' + id, accessedOn: '2026-11-04' },
  ],
});
const catalogs: CatalogSummary[] = [
  { id: 'ml-models', name: 'ML models', description: 'Models for biological research.', count: 2 },
  {
    id: 'open-source-software',
    name: 'Open source software',
    description: 'Open code for research.',
    count: 1,
  },
  {
    id: 'commercial-software',
    name: 'Commercial software',
    description: 'Software for the laboratory.',
    count: 1,
  },
];
const folding = item('folding-model', [
  {
    catalogId: 'ml-models',
    tags: ['structure-prediction', 'proteins'],
    tagLabels: ['Structure prediction', 'Proteins'],
  },
  {
    catalogId: 'open-source-software',
    tags: ['sequence-analysis', 'rna-biology', 'proteins'],
    tagLabels: ['Sequence analysis', 'RNA biology', 'Proteins'],
  },
]);
const design = item('design-model', [
  { catalogId: 'ml-models', tags: ['protein-design'], tagLabels: ['Protein design'] },
]);
const notebook = item(
  'notebook',
  [{ catalogId: 'commercial-software', tags: ['lab-management'], tagLabels: ['Lab management'] }],
  'suggestion'
);

interface Setup {
  status?: 'ready' | 'error' | 'loading';
  items?: CatalogItem[];
  tags?: CatalogTagCount[];
  /** Labels the API sent with earlier responses (the service keeps every label it has seen). */
  labels?: Record<string, string>;
  unknown?: boolean;
  hasMore?: boolean;
  curator?: boolean;
  itemStatus?: number;
  fetched?: CatalogItem | null;
}

async function setup(url = '/w/test/catalogs', options: Setup = {}) {
  const { status = 'ready', items = [folding, design, notebook], curator = false } = options;
  const data = {
    status: signal<'ready' | 'error' | 'loading'>(status),
    error: signal(status === 'error' ? 'Network unavailable.' : null),
    catalogs: signal(status === 'ready' ? catalogs : []),
    tags: signal<CatalogTagCount[]>(options.tags ?? []),
    tagLabels: signal<ReadonlyMap<string, string>>(
      new Map([
        ...Object.entries(options.labels ?? {}),
        ...(options.tags ?? []).map((t) => [t.tag, t.label] as const),
      ])
    ),
    entries: signal(3),
    updatedAt: signal<string | null>('2026-12-07T00:00:00+00:00'),
    items: signal(status === 'ready' ? items : []),
    total: signal(status === 'ready' ? items.length + (options.hasMore ? 60 : 0) : 0),
    unknownCatalog: signal(options.unknown ?? false),
    loadingMore: signal(false),
    hasMore: signal(options.hasMore ?? false),
    load: vi.fn<(slug: string, query: CatalogQuery) => void>(),
    loadMore: vi.fn(),
    reload: vi.fn(),
    item: vi.fn(() =>
      options.fetched
        ? of(options.fetched)
        : throwError(() => new HttpErrorResponse({ status: options.itemStatus ?? 404 }))
    ),
    suggest: vi.fn().mockResolvedValue({}),
  };
  const curation = {
    isCurator: signal(curator),
    ensureLoaded: vi.fn().mockResolvedValue(curator),
    setHidden: vi.fn().mockResolvedValue({ ...folding, hidden: true }),
  };
  const toast = { success: vi.fn(), error: vi.fn(), warning: vi.fn() };
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'w/:slug/catalogs', component: CatalogsPageComponent }]),
      { provide: CatalogService, useValue: data },
      { provide: CurationService, useValue: curation },
      { provide: ToastService, useValue: toast },
      { provide: WorkspaceService, useValue: { current: signal({ slug: 'test' }) } },
    ],
  });
  const harness = await RouterTestingHarness.create();
  const page = await harness.navigateByUrl(url, CatalogsPageComponent);
  await harness.fixture.whenStable();
  harness.detectChanges();
  return {
    harness,
    page,
    data,
    curation,
    toast,
    router: TestBed.inject(Router),
    element: harness.routeNativeElement!,
  };
}

describe('Catalogs browsing', () => {
  it('shows the server’s counts and loads the filter in the URL', async () => {
    const { data, element } = await setup('/w/test/catalogs?catalog=ml-models&q=fold&tag=proteins');
    expect(data.load).toHaveBeenCalledWith('test', {
      catalog: 'ml-models',
      q: 'fold',
      tags: ['proteins'],
    });
    expect(element.querySelector('[data-catalog="ml-models"] .catalog-count')?.textContent).toBe(
      '2'
    );
    expect(element.querySelector('.all-catalogs')?.textContent).toContain('3');
    expect(element.querySelector('.directory-meta')?.textContent).toContain('Updated 2026-12-07');
    expect(element.querySelectorAll('[data-item]')).toHaveLength(3);
    expect(element.querySelector('[data-item="folding-model"]')?.textContent).toContain(
      '2 catalogs'
    );
  });

  it('sends tags only within a catalog, drops malformed ones and caps the search', async () => {
    const { data, harness } = await setup('/w/test/catalogs?tag=proteins');
    expect(data.load).toHaveBeenLastCalledWith('test', { catalog: null, q: '', tags: [] });
    await harness.navigateByUrl(
      `/w/test/catalogs?catalog=ml-models&tag=Not%20A%20Tag&tag=proteins&tag=proteins&q=${'a'.repeat(250)}`
    );
    expect(data.load).toHaveBeenLastCalledWith('test', {
      catalog: 'ml-models',
      q: 'a'.repeat(200),
      tags: ['proteins'],
    });
  });

  it('lists the server’s tags for the catalog and keeps selected tags at zero', async () => {
    const { page, element } = await setup(
      '/w/test/catalogs?catalog=ml-models&tag=structure-prediction&tag=rna-biology',
      {
        tags: [{ tag: 'proteins', count: 2, label: 'Proteins' }],
        labels: { 'rna-biology': 'RNA biology' },
      }
    );
    expect(page.facets()).toEqual([
      { id: 'proteins', label: 'Proteins', count: 2 },
      { id: 'rna-biology', label: 'RNA biology', count: 0 },
      { id: 'structure-prediction', label: 'Structure prediction', count: 0 },
    ]);
    expect(element.textContent).toContain('Matches every selected tag');
    expect(
      element.querySelector<HTMLInputElement>('input[data-tag="structure-prediction"]')?.checked
    ).toBe(true);
  });

  it('shows the API’s tag labels in the filters, selected tags, cards and details, and filters by slug', async () => {
    const { element, router, harness } = await setup(
      '/w/test/catalogs?catalog=open-source-software&tag=rna-biology&item=folding-model',
      {
        tags: [
          { tag: 'proteins', count: 1, label: 'Proteins' },
          { tag: 'rna-biology', count: 1, label: 'RNA biology' },
        ],
      }
    );
    const option = element.querySelector('input[data-tag="rna-biology"]')!.closest('label')!;
    expect(option.textContent).toContain('RNA biology');
    const chip = element.querySelector<HTMLButtonElement>('.active-tags button')!;
    expect(chip.textContent).toContain('RNA biology');
    expect(chip.getAttribute('aria-label')).toBe('Remove RNA biology filter');
    const card = element.querySelector('[data-item="folding-model"] .card-tags')!;
    expect([...card.querySelectorAll('span')].map((tag) => tag.textContent)).toEqual([
      'Sequence analysis',
      'RNA biology',
      'Proteins',
    ]);
    expect(element.querySelector('.item-detail')!.textContent).toContain('RNA biology');
    expect(element.textContent).not.toContain('Rna biology');

    chip.click();
    await harness.fixture.whenStable();
    expect(router.url).not.toContain('tag=');
  });

  it('writes filters to the URL and clears them', async () => {
    const { page, harness, router, data } = await setup('/w/test/catalogs?catalog=ml-models');
    page.toggleTag('proteins');
    await harness.fixture.whenStable();
    expect(router.url).toContain('tag=proteins');
    page.searchDraft.set('  folding ');
    page.search();
    await harness.fixture.whenStable();
    expect(router.url).toContain('q=folding');
    expect(data.load).toHaveBeenLastCalledWith('test', {
      catalog: 'ml-models',
      q: 'folding',
      tags: ['proteins'],
    });
    page.clearFilters();
    await harness.fixture.whenStable();
    expect(router.url).toBe('/w/test/catalogs?catalog=ml-models');
  });

  it('opens and closes an entry without reloading the list', async () => {
    const { page, harness, router, element, data } = await setup(
      '/w/test/catalogs?item=folding-model'
    );
    const detail = element.querySelector('.item-detail')!;
    expect(detail.textContent).toContain('Apache-2.0');
    expect(detail.querySelectorAll('.membership')).toHaveLength(2);
    expect(detail.querySelector<HTMLAnchorElement>('.website-link')?.rel).toBe(
      'noopener noreferrer'
    );
    page.chooseCatalog('open-source-software', true);
    await harness.fixture.whenStable();
    expect(router.url).toContain('item=folding-model');
    const loads = data.load.mock.calls.length;
    page.closeItem();
    await harness.fixture.whenStable();
    expect(page.selectedItem()).toBeNull();
    expect(router.url).not.toContain('item=');
    expect(data.load.mock.calls.length).toBe(loads);
    expect(data.item).not.toHaveBeenCalled();
  });

  it('marks links of user-suggested entries nofollow ugc', async () => {
    const { element } = await setup('/w/test/catalogs?item=notebook');
    const detail = element.querySelector('.item-detail')!;
    for (const link of detail.querySelectorAll<HTMLAnchorElement>('a[target="_blank"]'))
      expect(link.rel).toBe('noopener noreferrer nofollow ugc');
    expect(detail.textContent).toContain('Suggested by a user');
  });

  it('drops the busy state and ignores results when the link changes', async () => {
    const { data, page, harness } = await setup('/w/test/catalogs');
    const answer = new Subject<CatalogItem>();
    data.item.mockReturnValueOnce(answer);
    page.itemId.set('extra-tool');
    harness.detectChanges();
    expect(page.fetchedItem().status).toBe('loading');
    page.itemId.set(null);
    harness.detectChanges();
    expect(page.fetchedItem().status).toBe('idle');
    answer.next(design);
    await harness.fixture.whenStable();
    expect(page.selectedItem()).toBeNull();
  });

  it('fetches a linked entry that isn’t on the loaded pages, and says when it is unavailable', async () => {
    const extra = item('extra-tool', [
      { catalogId: 'ml-models', tags: ['proteins'], tagLabels: ['Proteins'] },
    ]);
    const found = await setup('/w/test/catalogs?item=extra-tool', { fetched: extra });
    await found.harness.fixture.whenStable();
    found.harness.detectChanges();
    expect(found.data.item).toHaveBeenCalledWith('test', 'extra-tool');
    expect(found.element.querySelector('.item-detail')?.textContent).toContain('Lab Notebook');
    TestBed.resetTestingModule();

    const missing = await setup('/w/test/catalogs?item=missing');
    await missing.harness.fixture.whenStable();
    missing.harness.detectChanges();
    expect(missing.element.textContent).toContain('This entry is unavailable');
  });

  it('offers another try when a linked entry could not be loaded', async () => {
    const { element, data, harness } = await setup('/w/test/catalogs?item=extra-tool', {
      itemStatus: 503,
    });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(element.textContent).not.toContain('This entry is unavailable');
    expect(element.textContent).toContain('This entry could not be loaded.');
    element.querySelector<HTMLButtonElement>('app-load-error button')!.click();
    harness.detectChanges();
    expect(data.item).toHaveBeenCalledTimes(2);
  });

  it('says when a catalog doesn’t exist', async () => {
    const { element, page } = await setup('/w/test/catalogs?catalog=unknown', {
      unknown: true,
      items: [],
    });
    expect(page.activeCatalog()).toBeNull();
    expect(element.textContent).toContain('This catalog is unavailable');
    expect(element.textContent).toContain('No matching entries');
  });

  it('loads more entries on request', async () => {
    const { element, data } = await setup('/w/test/catalogs', { hasMore: true });
    expect(element.querySelector('.load-more small')?.textContent).toContain('Showing 3 of 63');
    element.querySelector<HTMLButtonElement>('.load-more button')!.click();
    expect(data.loadMore).toHaveBeenCalled();
  });

  it('moves keyboard focus into details and returns it to the originating card on close', async () => {
    const { page, harness, element } = await setup();
    const trigger = element.querySelector<HTMLButtonElement>(
      '[data-item="folding-model"] h3 button'
    )!;
    trigger.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    await harness.fixture.whenStable();
    expect(document.activeElement).toBe(element.querySelector('.item-detail'));
    page.closeItem();
    await harness.fixture.whenStable();
    expect(document.activeElement).toBe(trigger);
  });

  it('shows retry on load failure', async () => {
    const { element, data } = await setup('/w/test/catalogs', { status: 'error' });
    expect(element.textContent).toContain('Network unavailable.');
    element.querySelector<HTMLButtonElement>('app-load-error button')!.click();
    expect(data.reload).toHaveBeenCalled();
  });

  it('exposes a loading status before entries arrive', async () => {
    const { element } = await setup('/w/test/catalogs', { status: 'loading' });
    expect(element.querySelector('[role="status"]')?.textContent).toContain('Loading catalogs');
    expect(element.querySelectorAll('[data-item]')).toHaveLength(0);
  });

  it('opens the Suggest a tool dialog with the current catalog chosen', async () => {
    const { element, harness } = await setup('/w/test/catalogs?catalog=ml-models');
    element.querySelector<HTMLButtonElement>('.suggest-button')!.click();
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(element.querySelector('[role="dialog"]')?.textContent).toContain('Suggest a tool');
    expect(element.querySelector<HTMLSelectElement>('#suggest-catalog')?.value).toBe('ml-models');
  });

  it('lets curators, and only them, hide an entry', async () => {
    const member = await setup('/w/test/catalogs?item=folding-model');
    expect(member.element.querySelector('.curator-actions')).toBeNull();
    TestBed.resetTestingModule();

    const { element, curation, data, router, harness } = await setup(
      '/w/test/catalogs?item=folding-model',
      { curator: true }
    );
    element.querySelector<HTMLButtonElement>('.curator-actions button')!.click();
    await harness.fixture.whenStable();
    expect(curation.setHidden).toHaveBeenCalledWith('folding-model', true);
    expect(data.reload).toHaveBeenCalled();
    expect(router.url).not.toContain('item=');
  });
});

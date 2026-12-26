import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { CatalogService } from './catalog.service';
import type { CatalogItem, CatalogPage, CatalogQuery } from './catalog.types';
import { firstValueFrom } from 'rxjs';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

const entry = (id: string): CatalogItem => ({
  id,
  name: id,
  description: 'x',
  website: 'https://example.org/' + id,
  organization: null,
  license: null,
  origin: 'curated',
  memberships: [{ catalogId: 'datasets', tags: ['genomics'], tagLabels: ['Genomics'] }],
  sources: [],
});
const page = (overrides: Partial<CatalogPage> = {}): CatalogPage => ({
  catalogs: [{ id: 'datasets', name: 'Datasets', description: 'Data.', count: 2 }],
  tags: [{ tag: 'genomics', count: 2, label: 'Genomics' }],
  entries: 144,
  updatedAt: '2026-12-07T00:00:00+00:00',
  items: [entry('a')],
  total: 2,
  nextCursor: 'next',
  ...overrides,
});

describe('CatalogService', () => {
  let http: HttpTestingController;
  let service: CatalogService;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideBiostox()],
    });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(CatalogService);
  });
  afterEach(() => http.verify());

  /** Loads run when the request signal is read, at the next change detection. */
  function load(slug: string, query: CatalogQuery): void {
    service.load(slug, query);
    TestBed.tick();
  }

  it('sends the filter, keeps the counts and appends later pages', () => {
    load('team', { catalog: 'datasets', q: 'gen', tags: ['genomics', 'rna'] });
    const request = http.expectOne(
      (r) => r.url === '/api/workspaces/team/catalogs' && r.params.get('catalog') === 'datasets'
    );
    expect(request.request.params.get('q')).toBe('gen');
    expect(request.request.params.getAll('tags')).toEqual(['genomics', 'rna']);
    expect(request.request.params.has('cursor')).toBe(false);
    request.flush(page());
    expect(service.status()).toBe('ready');
    expect(service.entries()).toBe(144);
    expect(service.total()).toBe(2);
    expect(service.hasMore()).toBe(true);

    service.loadMore();
    expect(service.loadingMore()).toBe(true);
    const next = http.expectOne((r) => r.params.get('cursor') === 'next');
    expect(next.request.params.get('catalog')).toBe('datasets');
    next.flush(
      page({ catalogs: null, tags: null, entries: null, items: [entry('b')], nextCursor: null })
    );
    expect(service.items().map((i) => i.id)).toEqual(['a', 'b']);
    expect(service.hasMore()).toBe(false);
    expect(service.entries()).toBe(144);
  });

  it('keeps every tag label the API has sent, and what was shown while the next filter loads', () => {
    load('team', { catalog: 'datasets', q: '', tags: ['rna-biology'] });
    http
      .expectOne((r) => r.url === '/api/workspaces/team/catalogs')
      .flush(page({ tags: [{ tag: 'rna-biology', count: 1, label: 'RNA biology' }] }));
    expect(service.tagLabels().get('rna-biology')).toBe('RNA biology');

    load('team', { catalog: 'datasets', q: 'nothing', tags: ['rna-biology'] });
    expect(service.status()).toBe('loading');
    expect(service.items().map((i) => i.id)).toEqual(['a']);
    expect(service.entries()).toBe(144);
    http
      .expectOne((r) => r.params.get('q') === 'nothing')
      .flush(page({ tags: [], items: [], total: 0 }));
    expect(service.items()).toEqual([]);
    expect(service.tags()).toEqual([]);
    expect(service.tagLabels().get('rna-biology')).toBe('RNA biology');
  });

  it('never sends tags without a catalog, and cancels the request for an older filter', () => {
    load('team', { catalog: null, q: '', tags: ['genomics'] });
    const firstRequest = http.expectOne('/api/workspaces/team/catalogs');
    load('team', { catalog: null, q: 'b', tags: [] });
    expect(firstRequest.cancelled).toBe(true);
    http.expectOne('/api/workspaces/team/catalogs?q=b').flush(page({ items: [entry('b')] }));
    expect(service.items().map((i) => i.id)).toEqual(['b']);
  });

  it('loads the current filter again on reload', () => {
    load('team', { catalog: null, q: '', tags: [] });
    http.expectOne('/api/workspaces/team/catalogs').flush(page());
    service.reload();
    TestBed.tick();
    http.expectOne('/api/workspaces/team/catalogs').flush(page({ items: [entry('b')] }));
    expect(service.items().map((i) => i.id)).toEqual(['b']);
  });

  it('shows the directory’s counts with no entries for a catalog that doesn’t exist', () => {
    load('team', { catalog: 'invented', q: '', tags: ['x'] });
    http
      .expectOne('/api/workspaces/team/catalogs?catalog=invented&tags=x')
      .flush(
        { type: 'catalog-filter', filter: 'catalog' },
        { status: 400, statusText: 'Bad Request' }
      );
    http.expectOne('/api/workspaces/team/catalogs').flush(page());
    expect(service.status()).toBe('ready');
    expect(service.unknownCatalog()).toBe(true);
    expect(service.items()).toEqual([]);
    expect(service.total()).toBe(0);
    expect(service.catalogs()).toHaveLength(1);
    expect(service.hasMore()).toBe(false);
  });

  it('reports a workspace without Catalogs, and other failures, as errors', () => {
    load('team', { catalog: null, q: '', tags: [] });
    http
      .expectOne('/api/workspaces/team/catalogs')
      .flush({}, { status: 403, statusText: 'Forbidden' });
    expect(service.status()).toBe('error');
    expect(service.error()).toContain('not available for this workspace');
    load('team', { catalog: null, q: '', tags: [] });
    http
      .expectOne('/api/workspaces/team/catalogs')
      .flush({}, { status: 429, statusText: 'Too Many Requests' });
    expect(service.error()).toContain('couldn’t load');
  });

  it('fetches one entry by its id', async () => {
    const found = firstValueFrom(service.item('team', 'a b'));
    http.expectOne('/api/workspaces/team/catalogs/items/a%20b').flush(entry('a b'));
    expect((await found).id).toBe('a b');
  });

  it('posts a suggestion to the workspace', async () => {
    const sent = service.suggest('team', {
      name: 'Tool',
      url: 'https://tool.example.org/',
      catalogId: 'datasets',
      description: 'x',
    });
    const request = http.expectOne('/api/workspaces/team/catalogs/suggestions');
    expect(request.request.method).toBe('POST');
    expect(request.request.body.url).toBe('https://tool.example.org/');
    request.flush({ id: '1', status: 'pending' });
    expect((await sent).status).toBe('pending');
  });
});

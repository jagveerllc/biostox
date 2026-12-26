import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ExploreState } from './explore.state';
import {
  testCard,
  testDevelopment,
  testPlaces,
  testQueryResult,
  testSubjects,
  testTaxonomy,
} from './explore.testing';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

const base = '/api/workspaces/acme/explore';

function setup() {
  TestBed.configureTestingModule({
    providers: [ExploreState, provideBiostox()],
  });
  const state = TestBed.inject(ExploreState);
  const http = TestBed.inject(HttpTestingController);
  const tick = () => TestBed.tick();
  tick();
  http.expectOne(`${base}/taxonomy`).flush(testTaxonomy());
  tick();
  return { state, http, tick };
}

describe('ExploreState', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('queries once the taxonomy is in, with the server’s total, facets and freshness', () => {
    const { state, http, tick } = setup();
    expect(state.status()).toBe('loading');
    const query = http.expectOne(`${base}/query`);
    expect(query.request.body).toEqual({ since: 'all', lens: 'body', limit: 50 });
    query.flush(testQueryResult());
    tick();
    expect(state.status()).toBe('ready');
    expect(state.total()).toBe(2);
    expect(state.items().map((i) => i.id)).toEqual(['test-announcement', 'ctg-nct0000002']);
    expect(state.facets()?.lenses.globe).toBe(1);
    expect(state.freshness()?.sources).toBe(4);
    expect(state.structures().map((s) => s.id)).toContain('heart');
  });

  it('sends every filter, counts edits but not restores, and doesn’t ask twice for the same filters', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    state.discover('heart');
    state.toggleDomain('biopharma');
    state.setSince('1y');
    tick();
    const query = http.expectOne(`${base}/query`);
    expect(query.request.body).toEqual({
      structure: 'heart',
      domains: ['biopharma'],
      since: '1y',
      lens: 'body',
      limit: 50,
    });
    expect(state.edits()).toBe(3);
    expect(state.focusedStructure()?.id).toBe('heart');
    state.restore({ ...state.currentFilters() });
    state.setSince('1y');
    tick();
    http.expectNone(`${base}/query`);
    expect(state.edits()).toBe(3);
    state.discover('not-a-structure');
    expect(state.currentFilters().structure).toBe('heart');
    query.flush(testQueryResult());
  });

  it('appends the next page, and drops a page that arrives after the filters changed', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult({ total: 3, nextCursor: 'page-2' }));
    tick();
    expect(state.hasMore()).toBe(true);
    state.loadMore();
    expect(state.moreStatus()).toBe('loading');
    const more = http.expectOne(`${base}/query`);
    expect(more.request.body).toEqual({ since: 'all', lens: 'body', cursor: 'page-2', limit: 50 });
    more.flush({
      ...testQueryResult({ total: 3 }),
      items: [testCard({ id: 'third' })],
      facets: null,
      nextCursor: null,
    });
    expect(state.items().map((i) => i.id)).toEqual([
      'test-announcement',
      'ctg-nct0000002',
      'third',
    ]);
    expect(state.hasMore()).toBe(false);
    expect(state.facets()?.lenses.network).toBe(2);

    state.discover('brain');
    tick();
    http.expectOne(`${base}/query`).flush(testQueryResult({ nextCursor: 'page-2b' }));
    tick();
    state.loadMore();
    const stale = http.expectOne(`${base}/query`);
    state.discover('heart');
    tick();
    stale.flush({ ...testQueryResult(), items: [testCard({ id: 'stale' })], facets: null });
    http.expectOne(`${base}/query`).flush(testQueryResult());
    expect(state.items().some((i) => i.id === 'stale')).toBe(false);
  });

  it('clears the filters, keeping the time window unless asked to widen it', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    expect(state.filtered()).toBe(false);
    state.discover('heart');
    state.setSince('30d');
    tick();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    expect(state.filtered()).toBe(true);
    state.clear();
    expect(state.currentFilters()).toMatchObject({ structure: null, since: '30d' });
    expect(state.filtered()).toBe(false);
    state.discover('heart');
    state.clear(true);
    expect(state.currentFilters()).toMatchObject({ structure: null, since: 'all' });
    expect(state.edits()).toBe(5);
    tick();
    http.expectOne(`${base}/query`).flush(testQueryResult());
  });

  it('retries a failed query without reloading the taxonomy', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(null, { status: 503, statusText: 'Unavailable' });
    expect(state.status()).toBe('error');
    state.retry();
    tick();
    http.expectNone(`${base}/taxonomy`);
    http.expectOne(`${base}/query`).flush(testQueryResult());
    expect(state.status()).toBe('ready');
  });

  it('keeps a failed page retryable', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult({ nextCursor: 'page-2' }));
    tick();
    state.loadMore();
    http.expectOne(`${base}/query`).flush(null, { status: 503, statusText: 'Unavailable' });
    expect(state.moreStatus()).toBe('error');
    state.loadMore();
    expect(http.expectOne(`${base}/query`).request.body.cursor).toBe('page-2');
  });

  it('loads Network subjects and connections only in the Network lens', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    http.expectNone(`${base}/subjects`);
    expect(state.facets()?.lenses.network).toBe(2);
    state.openLens('network', null);
    state.subjectSearch.set('test');
    state.subjectKind.set('Organization');
    tick();
    // The list follows the lens, and the counts stay while it loads.
    expect(state.status()).toBe('loading');
    expect(state.matches()).toBe(2);
    expect(http.expectOne(`${base}/query`).request.body.lens).toBe('network');
    const directory = http.expectOne(`${base}/subjects`);
    expect(directory.request.body).toEqual({
      since: 'all',
      search: 'test',
      kind: 'Organization',
      limit: 24,
    });
    directory.flush(testSubjects({ nextCursor: 'o2' }));
    expect(state.subjectDirectory().items).toHaveLength(2);
    expect(state.subjectDirectory().hasMore).toBe(true);

    state.selectSubject('organization-0123456789abcdef');
    tick();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    const connections = http.expectOne(
      (r) => r.url === `${base}/subjects` && r.body.subject === 'organization-0123456789abcdef'
    );
    expect(connections.request.body.search).toBeUndefined();
    connections.flush(testSubjects());
    // The directory ignores the subject filter, so it doesn't reload.
    http.expectNone(`${base}/subjects`);
    expect(state.subjectNode()?.label).toBe('Test Org');
    expect(state.connections().map((s) => s.label)).toEqual(['Test Drug']);

    state.openLens('body', null);
    tick();
    expect(state.currentFilters().subject).toBe('organization-0123456789abcdef');
    expect(http.expectOne(`${base}/query`).request.body.lens).toBe('body');
    state.listAll(true);
    tick();
    expect(http.expectOne(`${base}/query`).request.body.lens).toBeUndefined();
    // Every match is the same list in any lens.
    state.openLens('cell', null);
    tick();
    http.expectNone(`${base}/query`);
  });

  it('loads Globe clusters without the place filter, and a cell’s places', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    state.selectPlace('42.3601,-71.0589');
    tick();
    expect(http.expectOne(`${base}/query`).request.body).toMatchObject({
      place: '42.3601,-71.0589',
      lens: 'globe',
    });
    const places = http.expectOne(`${base}/places`);
    expect(places.request.body).toEqual({ since: 'all' });
    places.flush(testPlaces());
    expect(state.places()?.located).toBe(1);
    state.openCellKey.set('42.4,-71.1');
    tick();
    http
      .expectOne((r) => r.url === `${base}/places/42.4%2C-71.1`)
      .flush([{ key: '42.3601,-71.0589', label: 'Boston, MA', count: 1 }]);
    expect(state.cellPlaces()[0].label).toBe('Boston, MA');
  });

  it('keeps the Markets list while a company is selected', () => {
    const { state, http, tick } = setup();
    const companies = [
      { symbol: 'TEST', exchange: 'NASDAQ', name: 'Example Biotechnology', count: 1 },
      { symbol: 'OTHER', exchange: 'NYSE', name: 'Other', count: 3 },
    ];
    const result = testQueryResult();
    http.expectOne(`${base}/query`).flush({ ...result, facets: { ...result.facets!, companies } });
    tick();
    state.discoverCompany('TEST');
    tick();
    http
      .expectOne(`${base}/query`)
      .flush({ ...result, facets: { ...result.facets!, companies: [companies[0]] } });
    tick();
    expect(state.companies().map((c) => c.symbol)).toEqual(['TEST', 'OTHER']);
    expect(state.selectedCompany()?.name).toBe('Example Biotechnology');
  });

  it('loads the open item by id, whether or not it is in the results', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    state.select('older-record');
    tick();
    expect(state.selectedCard()).toBeNull();
    http
      .expectOne(`${base}/developments/older-record`)
      .flush(testDevelopment({ id: 'older-record' }));
    expect(state.selectedItem()?.id).toBe('older-record');
    state.closeItem();
    expect(state.selectedItemId()).toBeNull();
  });

  it('starts over in another workspace', () => {
    const { state, http, tick } = setup();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    state.discover('heart');
    state.select('test-announcement');
    tick();
    http.expectOne(`${base}/query`).flush(testQueryResult());
    http.expectOne(`${base}/developments/test-announcement`).flush(testDevelopment());
    state.subjectSearch.set('previous search');
    state.subjectKind.set('Organization');
    state.openCellKey.set('42.4,-71.1');
    openWorkspace(testTeam({ id: 'ws-2', slug: 'second' }));
    tick();
    expect(state.currentFilters().structure).toBeNull();
    expect(state.selectedItemId()).toBeNull();
    expect(state.subjectSearch()).toBe('');
    expect(state.subjectKind()).toBeNull();
    expect(state.openCellKey()).toBeNull();
    http.expectOne('/api/workspaces/second/explore/taxonomy').flush(testTaxonomy());
    tick();
    http.expectOne('/api/workspaces/second/explore/query').flush(testQueryResult());
  });
});

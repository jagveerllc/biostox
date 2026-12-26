import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { PaletteGroup } from '@jagveerllc/platform/palette';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import { Search } from './search';

const COMPANIES = [
  { symbol: 'MRK', name: 'Merck & Co., Inc.', exchange: 'NYSE', developmentCount: 9, quote: null },
  { symbol: 'PFE', name: 'Pfizer Inc.', exchange: 'NYSE', developmentCount: 7, quote: null },
];
const PROGRAMS = [
  {
    id: 'p-1',
    name: 'CASGEVY',
    aliases: ['exagamglogene autotemcel'],
    category: 'Gene editing',
    applications: [],
    organizations: [],
    evidenceCount: 3,
  },
];
const VIEWS = [
  {
    id: 'v-1',
    name: 'Lupus trials',
    query: {
      lens: 'network',
      structure: null,
      q: 'lupus',
      domains: [],
      kinds: ['ClinicalStudy'],
      company: null,
      subject: null,
      place: null,
      since: 'all',
    },
    createdBy: { id: 'user-1', name: 'Ada' },
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    canEdit: true,
  },
];

const names = (groups: readonly PaletteGroup[]) =>
  groups.filter((group) => group.items.length).map((group) => group.name);
const item = (groups: readonly PaletteGroup[], key: string) =>
  groups.flatMap((group) => group.items).find((entry) => entry.key === key);

describe('Search', () => {
  let search: Search;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideBiostox({
          workspaces: [testTeam(), testTeam({ id: 'ws-2', slug: 'other', name: 'Other' })],
        }),
      ],
    });
    search = TestBed.inject(Search);
    http = TestBed.inject(HttpTestingController);
  });

  function open(slug = 'acme') {
    search.opened();
    http.expectOne(`/api/workspaces/${slug}/markets`).flush(COMPANIES);
    http.expectOne(`/api/workspaces/${slug}/programs`).flush(PROGRAMS);
    http.expectOne(`/api/workspaces/${slug}/views`).flush(VIEWS);
  }

  /** What the server answers, as the box fills it in: a part that failed stays missing. */
  function ask(query: string) {
    const found: NonNullable<Parameters<Search['groups']>[1]> = {};
    const { subjects, tools, records } = search.find(query);
    const missing = { error: () => undefined };
    subjects.subscribe({ next: (answer) => (found.subjects = answer), ...missing });
    tools.subscribe({ next: (answer) => (found.tools = answer), ...missing });
    records.subscribe({ next: (answer) => (found.records = answer), ...missing });
    return found;
  }

  it('offers the saved views before anything is typed', () => {
    open();
    const groups = search.groups('', null);
    expect(names(groups)).toEqual(['Saved views']);
    expect(item(groups, 'view:v-1')).toMatchObject({
      label: 'Lupus trials',
      link: ['/w', 'acme', 'explore'],
      queryParams: { lens: 'network', q: 'lupus', kinds: 'ClinicalStudy' },
    });
  });

  it('finds companies by name or ticker, and programs by any of their names', () => {
    open();
    expect(item(search.groups('merck', null), 'company:MRK')?.link).toEqual([
      '/w',
      'acme',
      'c',
      'MRK',
    ]);
    expect(names(search.groups('pfe', null))).toEqual(['Companies', 'Records']);
    expect(item(search.groups('exagam', null), 'program:p-1')?.label).toBe('CASGEVY');
  });

  it('asks the server for treatments, conditions, Catalogs entries and records, and always offers the whole search', () => {
    const found = ask('keytruda');
    const subjects = http.expectOne('/api/workspaces/acme/explore/subjects');
    expect(subjects.request.body).toMatchObject({ search: 'keytruda' });
    subjects.flush({
      total: 1,
      items: [
        {
          id: 'intervention:pembrolizumab',
          label: 'Pembrolizumab',
          kind: 'Intervention',
          count: 1200,
          alsoCalled: ['Keytruda'],
        },
      ],
      kindCounts: {},
      nextCursor: null,
      subjectId: null,
    });
    http.expectOne('/api/workspaces/acme/catalogs?q=keytruda').flush({
      catalogs: [{ id: 'datasets', name: 'Datasets', description: '', count: 1 }],
      items: [{ id: 'kn-data', name: 'KEYNOTE data', memberships: [{ catalogId: 'datasets' }] }],
    });
    const records = http.expectOne('/api/workspaces/acme/explore/query');
    expect(records.request.body).toMatchObject({ q: 'keytruda' });
    records.flush({ items: [{ id: 'd-1', title: 'A lung cancer study', date: '2026-12-01' }] });

    const groups = search.groups('keytruda', found);
    expect(item(groups, 'subject:intervention:pembrolizumab')).toMatchObject({
      label: 'Pembrolizumab',
      detail: 'Treatment · 1,200',
      link: ['/w', 'acme', 's', 'intervention:pembrolizumab'],
    });
    expect(item(groups, 'tool:kn-data')).toMatchObject({
      label: 'KEYNOTE data',
      detail: 'Datasets',
      link: ['/w', 'acme', 'catalogs'],
      queryParams: { item: 'kn-data' },
    });
    expect(item(groups, 'record:d-1')?.link).toEqual(['/w', 'acme', 'd', 'd-1']);
    expect(groups.at(-1)?.items.slice(-4)).toMatchObject([
      { label: 'Search Explore for “keytruda”', queryParams: { q: 'keytruda' } },
      {
        label: 'Who gets research funding for “keytruda”',
        link: ['/w', 'acme', 'funding'],
        queryParams: { q: 'keytruda' },
      },
      {
        label: 'Trials recruiting near a place for “keytruda”',
        link: ['/w', 'acme', 'nearby'],
        queryParams: { q: 'keytruda' },
      },
      {
        label: 'What changed this quarter for “keytruda”',
        link: ['/w', 'acme', 'quarter'],
        queryParams: { q: 'keytruda' },
      },
    ]);
  });

  it('offers the closest names when nothing is called that', () => {
    const found = ask('pembrolizumb');
    http
      .expectOne('/api/workspaces/acme/explore/subjects')
      .flush({ total: 0, items: [], kindCounts: {}, nextCursor: null, subjectId: null });
    http.expectOne('/api/workspaces/acme/catalogs?q=pembrolizumb').flush({ items: [] });
    http.expectOne('/api/workspaces/acme/explore/query').flush({
      items: [],
      closestNames: [{ id: 'intervention:pembrolizumab', label: 'Pembrolizumab' }],
    });
    expect(
      item(search.groups('pembrolizumb', found), 'subject:intervention:pembrolizumab')
    ).toMatchObject({
      label: 'Pembrolizumab',
      detail: 'Did you mean this?',
      link: ['/w', 'acme', 's', 'intervention:pembrolizumab'],
    });
  });

  it('shows what was found when a part of it could not be loaded', () => {
    const found = ask('lung');
    const failed = { status: 500, statusText: 'Error' };
    http.expectOne('/api/workspaces/acme/explore/subjects').flush('', failed);
    http.expectOne('/api/workspaces/acme/catalogs?q=lung').flush('', failed);
    http.expectOne('/api/workspaces/acme/explore/query').flush({
      items: [{ id: 'd-1', title: 'A lung cancer study', date: '2026-12-01' }],
    });
    const groups = search.groups('lung', found);
    expect(names(groups)).toEqual(['Records']);
    expect(item(groups, 'record:d-1')?.label).toBe('A lung cancer study');
  });

  it('finds the pages that the app bar does not show', () => {
    expect(item(search.groups('saved', null), 'page:views')?.link).toEqual(['/w', 'acme', 'views']);
    expect(item(search.groups('grants', null), 'page:funding')?.label).toBe('Funding');
    expect(names(search.groups('quarter', null))).toEqual(['More pages', 'Records']);
  });

  it("loads the lists once, and never shows another workspace's", () => {
    open();
    search.opened();
    http.verify();
    TestBed.inject(WorkspaceService).select('other');
    expect(names(search.groups('', null))).toEqual([]);
    open('other');
    expect(names(search.groups('', null))).toEqual(['Saved views']);
  });

  it('still searches when a list cannot be loaded, and asks for it again at the next opening', () => {
    search.opened();
    http.expectOne('/api/workspaces/acme/programs').flush(PROGRAMS);
    http.expectOne('/api/workspaces/acme/views').flush(VIEWS);
    http.expectOne('/api/workspaces/acme/markets').flush('', { status: 500, statusText: 'Error' });
    expect(names(search.groups('lupus', null))).toEqual(['Records']);
    open();
    expect(names(search.groups('', null))).toEqual(['Saved views']);
  });
});

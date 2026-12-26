import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ExploreApi, filterBody, rejectedFilter } from './explore.api';
import { DEFAULT_SINCE, NO_FILTERS } from './explore.types';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

const none = NO_FILTERS;

describe('Explore API client', () => {
  it('sends only the filters that are set, and the time window always', () => {
    expect(DEFAULT_SINCE).toBe('all');
    expect(filterBody(none)).toEqual({ since: 'all' });
    expect(
      filterBody({
        structure: 'heart',
        q: 'CRISPR',
        domains: ['biopharma'],
        kinds: ['Approval', 'Preprint'],
        study: ['Phase3', 'Oncology'],
        company: 'MRNA',
        subject: 'organization-0123456789abcdef',
        with: 'intervention-0123456789abcdef',
        place: '42.3601,-71.0589',
        since: '1y',
      })
    ).toEqual({
      structure: 'heart',
      q: 'CRISPR',
      domains: ['biopharma'],
      kinds: ['Approval', 'Preprint'],
      study: ['Phase3', 'Oncology'],
      company: 'MRNA',
      subject: 'organization-0123456789abcdef',
      with: 'intervention-0123456789abcdef',
      place: '42.3601,-71.0589',
      since: '1y',
    });
  });

  it('reads the filter a 400 explore-filter names, and nothing from other errors', () => {
    const problem = (status: number, body: unknown) =>
      new HttpErrorResponse({ status, error: body });
    expect(rejectedFilter(problem(400, { type: 'explore-filter', filter: 'subject' }))).toBe(
      'subject'
    );
    expect(rejectedFilter(problem(400, { type: 'validation', errors: {} }))).toBeNull();
    expect(rejectedFilter(problem(404, { type: 'explore-filter', filter: 'place' }))).toBeNull();
    expect(rejectedFilter(new Error('offline'))).toBeNull();
  });

  it('calls the C11 paths, the cell with its filters in the query string', () => {
    TestBed.configureTestingModule({
      providers: [provideBiostox()],
    });
    const api = TestBed.inject(ExploreApi);
    const http = TestBed.inject(HttpTestingController);
    const list = { lens: 'body', sort: 'newest' } as const;
    api.query('acme', { ...none, q: 'rna' }, list, 'next', 50).subscribe();
    const query = http.expectOne('/api/workspaces/acme/explore/query');
    expect(query.request.method).toBe('POST');
    expect(query.request.body).toEqual({
      q: 'rna',
      since: 'all',
      ...list,
      cursor: 'next',
      limit: 50,
    });
    api.exportCsv('acme', none, 'cell').subscribe();
    const csv = http.expectOne('/api/workspaces/acme/explore/export');
    expect(csv.request.body).toEqual({ since: 'all', lens: 'cell' });
    api
      .cell('acme', '42.4,-71.1', { ...none, domains: ['biopharma', 'tools'], since: '90d' })
      .subscribe();
    const cell = http.expectOne(
      (r) => r.url === '/api/workspaces/acme/explore/places/42.4%2C-71.1'
    );
    expect(cell.request.params.get('domains')).toBe('biopharma,tools');
    expect(cell.request.params.get('since')).toBe('90d');
    api.subjects('acme', none, { search: 'mod', kind: 'Organization', limit: 24 }).subscribe();
    expect(http.expectOne('/api/workspaces/acme/explore/subjects').request.body).toEqual({
      since: 'all',
      search: 'mod',
      kind: 'Organization',
      limit: 24,
    });
    api.development('acme', 'ctg-nct01').subscribe();
    http.expectOne('/api/workspaces/acme/explore/developments/ctg-nct01');
    http.verify();
  });
});

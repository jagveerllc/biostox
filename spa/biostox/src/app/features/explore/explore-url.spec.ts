import { convertToParamMap } from '@angular/router';
import { exploreQueryParams, readExploreUrl } from './explore-url';

describe('Explore URL', () => {
  it('reads and writes every parameter, leaving defaults out', () => {
    const state = readExploreUrl(
      convertToParamMap({
        lens: 'production',
        structure: 'bioreactor',
        q: '  CRISPR  ',
        domains: 'tools,biopharma,unknown',
        kinds: 'Preprint,Patent,Approval',
        study: 'Oncology,Phase9,Phase3',
        company: 'MRNA',
        subject: 'organization-0123456789abcdef',
        with: 'intervention-0123456789abcdef',
        place: '42.36,-71.0589',
        item: 'ctg-nct01',
        since: '1y',
        sort: 'newest',
        list: 'all',
      })
    );
    expect(state).toEqual({
      lens: 'bioprocess',
      structure: 'bioreactor',
      q: 'CRISPR',
      domains: ['biopharma', 'tools'],
      kinds: ['Approval', 'Preprint'],
      study: ['Phase3', 'Oncology'],
      company: 'MRNA',
      subject: 'organization-0123456789abcdef',
      with: 'intervention-0123456789abcdef',
      place: '42.3600,-71.0589',
      item: 'ctg-nct01',
      since: '1y',
      sort: 'newest',
      all: true,
    });
    expect(exploreQueryParams(state)).toEqual({
      lens: 'production',
      structure: 'bioreactor',
      q: 'CRISPR',
      domains: 'biopharma,tools',
      kinds: 'Approval,Preprint',
      study: 'Phase3,Oncology',
      company: 'MRNA',
      subject: 'organization-0123456789abcdef',
      with: 'intervention-0123456789abcdef',
      place: '42.3600,-71.0589',
      item: 'ctg-nct01',
      since: '1y',
      sort: 'newest',
      list: 'all',
    });
  });

  it('has a second subject only beside a first', () => {
    expect(readExploreUrl(convertToParamMap({ with: 'condition-1' })).with).toBeNull();
  });

  it('keeps an order only with a search', () => {
    const state = readExploreUrl(convertToParamMap({ sort: 'newest', list: 'lens' }));
    expect(exploreQueryParams(state)).toMatchObject({ sort: null, list: null });
  });

  it('drops unknown values and omits the default lens and time window', () => {
    const state = readExploreUrl(
      convertToParamMap({ lens: 'nope', since: '2w', company: 'lower', place: '95,10' })
    );
    expect(state.lens).toBe('body');
    expect(state.since).toBe('all');
    expect(state.company).toBeNull();
    expect(state.place).toBeNull();
    const params = exploreQueryParams(state);
    expect(params['lens']).toBeNull();
    expect(params['since']).toBeNull();
    expect(params['kinds']).toBeNull();
    expect(
      exploreQueryParams(readExploreUrl(convertToParamMap({ since: 'all' })))['since']
    ).toBeNull();
  });

  it('keeps an older link’s 90-day window, and a quarter', () => {
    for (const since of ['90d', '2026q3']) {
      const state = readExploreUrl(convertToParamMap({ since }));
      expect(state.since).toBe(since);
      expect(exploreQueryParams(state)['since']).toBe(since);
    }
    expect(readExploreUrl(convertToParamMap({ since: '2026q5' })).since).toBe('all');
  });
});

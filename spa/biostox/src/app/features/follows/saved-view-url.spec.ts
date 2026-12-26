import { NO_FILTERS } from '@/core/intelligence/explore.types';
import { testTaxonomy } from '@/core/intelligence/explore.testing';
import { testFollow, testSavedView } from '@/core/follows/follows.testing';
import { describeView, followLink, savedViewQuery, viewQueryParams } from './saved-view-url';

describe('Saved view URLs', () => {
  it('saves Explore’s state without the open item, the Production lens as the URL names it', () => {
    expect(
      savedViewQuery({
        ...NO_FILTERS,
        sort: 'best',
        all: true,
        lens: 'bioprocess',
        structure: 'prod-fermentation',
        domains: ['industrial'],
        kinds: ['Approval'],
        study: ['Recruiting'],
        subject: 'organization-0123456789abcdef',
        with: 'intervention-0123456789abcdef',
        place: '42.3601,-71.0589',
        item: 'ctg-nct0000001',
        since: '1y',
      })
    ).toEqual({
      lens: 'production',
      structure: 'prod-fermentation',
      q: null,
      domains: ['industrial'],
      kinds: ['Approval'],
      study: ['Recruiting'],
      company: null,
      subject: 'organization-0123456789abcdef',
      with: 'intervention-0123456789abcdef',
      place: '42.3601,-71.0589',
      since: '1y',
    });
  });

  it('opens a view with Explore’s own query parameters, leaving out defaults', () => {
    expect(viewQueryParams(testSavedView().query)).toEqual({
      structure: 'heart',
      q: 'gene therapy',
      domains: 'biopharma',
    });
    expect(
      viewQueryParams({
        ...testSavedView().query,
        lens: 'network',
        structure: null,
        q: null,
        domains: ['tools', 'biopharma'],
        kinds: ['Preprint', 'Patent', 'Approval'],
        study: ['Oncology', 'Phase9', 'Phase3'],
        subject: 'organization-0123456789abcdef',
        with: 'intervention-0123456789abcdef',
        since: '90d',
      })
    ).toEqual({
      lens: 'network',
      domains: 'biopharma,tools',
      kinds: 'Approval,Preprint',
      study: 'Phase3,Oncology',
      subject: 'organization-0123456789abcdef',
      with: 'intervention-0123456789abcdef',
      since: '90d',
    });
  });

  it('describes a view in one line', () => {
    expect(describeView(testSavedView().query, testTaxonomy().structures)).toBe(
      'Body · Heart · “gene therapy” · Biopharma · All time'
    );
    expect(
      describeView({
        ...testSavedView().query,
        lens: 'markets',
        structure: null,
        q: null,
        domains: [],
        company: 'AZN',
        since: '90d',
      })
    ).toBe('Markets · AZN · 90 days');
    expect(describeView({ ...testSavedView().query, kinds: ['Approval', 'Preprint'] }, [])).toBe(
      'Body · heart · “gene therapy” · Biopharma · Approvals, Preprints · All time'
    );
  });

  it('opens each follow on its own page, or where it belongs in Explore', () => {
    const structures = testTaxonomy().structures;
    expect(followLink('acme', testFollow({ targetId: 'cell-rna' }), structures)).toEqual({
      commands: ['/w', 'acme', 'explore'],
      queryParams: { lens: 'cell', structure: 'cell-rna' },
    });
    expect(followLink('acme', testFollow(), structures).queryParams).toEqual({
      structure: 'heart',
    });
    expect(followLink('acme', testFollow({ kind: 'company', targetId: 'AZN' })).commands).toEqual([
      '/w',
      'acme',
      'c',
      'AZN',
    ]);
    expect(
      followLink('acme', testFollow({ kind: 'subject', targetId: 'condition-1' })).commands
    ).toEqual(['/w', 'acme', 's', 'condition-1']);
    expect(
      followLink('acme', testFollow({ kind: 'domain', targetId: 'food' })).queryParams
    ).toEqual({ domains: 'food', list: 'all' });
    expect(followLink('acme', testFollow({ kind: 'view', targetId: 'view-1' })).commands).toEqual([
      '/w',
      'acme',
      'views',
    ]);
  });
});

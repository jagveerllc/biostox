import { NO_FILTERS, type ExploreFilters } from '@/core/intelligence/explore.types';
import { exploreAskContext } from './ask-context';

const none: ExploreFilters = { ...NO_FILTERS, since: '90d' };

describe('exploreAskContext', () => {
  it('passes the filters that are set and the open development', () => {
    expect(
      exploreAskContext(
        {
          ...none,
          structure: 'heart',
          q: 'gene',
          domains: ['biopharma'],
          kinds: ['Preprint'],
          study: ['Phase2'],
          since: '1y',
        },
        'ctg-nct1'
      )
    ).toEqual({
      filters: {
        structure: 'heart',
        q: 'gene',
        domains: ['biopharma'],
        kinds: ['Preprint'],
        study: ['Phase2'],
        since: '1y',
      },
      itemId: 'ctg-nct1',
    });
  });

  it('always says the time window, and nothing without filters or an item', () => {
    expect(exploreAskContext(none, null)).toEqual({ filters: { since: '90d' } });
    expect(exploreAskContext(null, null)).toBeNull();
    expect(exploreAskContext(null, 'nih-1')).toEqual({ itemId: 'nih-1' });
  });
});

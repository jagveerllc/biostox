import { testPlaces } from '@/core/intelligence/explore.testing';
import { placeCell } from '@/core/intelligence/place-cell';
import { placeSites } from './discovery-geography';
import { locationKey } from './explore-url';

describe('Globe clusters', () => {
  it('makes one dot per cell, labelled with its most common place and count', () => {
    const cells = [
      ...testPlaces().cells,
      { key: '37.9,-122.3', latitude: 37.87, longitude: -122.27, count: 3, label: 'Berkeley, CA' },
    ];
    const sites = placeSites(cells, []);
    expect(sites.map((s) => [s.entityId, s.label])).toEqual([
      ['42.4,-71.1', 'Boston, MA · 1 item'],
      ['37.9,-122.3', 'Berkeley, CA · 3 items'],
    ]);
    expect(sites[1].latitude).toBe(37.87);
    expect(sites[0].domainIds).toEqual(['biopharma']);
    expect(placeSites(cells, ['food'])[0].domainIds).toEqual(['food']);
    expect(placeSites(cells, ['food', 'tools'])[0].domainIds).toEqual(['biopharma']);
  });

  it('finds the cell holding a place key', () => {
    const cells = testPlaces().cells;
    expect(placeCell(cells, '42.3601,-71.0589')).toBe('42.4,-71.1');
    expect(placeCell(cells, '40.7128,-74.0060')).toBeNull();
    expect(placeCell(cells, 'nowhere')).toBeNull();
    const adjacent = { ...cells[0], key: '42.3,-71.0' };
    expect(placeCell([adjacent, ...cells], '42.3500,-71.0500')).toBe('42.4,-71.1');
  });

  it('writes place keys as the store does: exactly four decimals, no negative zero', () => {
    expect(locationKey(42.36, -71.0589)).toBe('42.3600,-71.0589');
    expect(locationKey(37.865749, -122.298751)).toBe('37.8657,-122.2988');
    expect(locationKey(-0.00001, 0)).toBe('0.0000,0.0000');
  });
});

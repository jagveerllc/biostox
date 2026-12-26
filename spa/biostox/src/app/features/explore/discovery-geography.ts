import type { ExplorePlaceCell } from '@/core/intelligence/explore.types';
import type { GlobeSite } from './globe/globe.types';

/**
 * The globe's dots: one per 0.1° cell of the filtered set (`places`), at its places' mean, keyed by
 * the cell key. Coordinates are never scattered to separate records. Dots take the colour of the one selected
 * domain, else Biopharma's.
 */
export function placeSites(
  cells: readonly ExplorePlaceCell[],
  domains: readonly string[]
): GlobeSite[] {
  const domainIds = domains.length === 1 ? [domains[0]] : ['biopharma'];
  return cells.map((cell) => ({
    entityId: cell.key,
    count: cell.count,
    label: `${cell.label || 'Unnamed place'} · ${cell.count} ${cell.count === 1 ? 'item' : 'items'}`,
    latitude: cell.latitude,
    longitude: cell.longitude,
    domainIds,
  }));
}

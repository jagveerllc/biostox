import type { ExplorePlaceCell } from './explore.types';

/** Find the 0.1° cell of a place, using the store's half-away-from-zero rounding at cell edges. */
export function placeCell(cells: readonly ExplorePlaceCell[], place: string | null): string | null {
  if (!place) return null;
  const [latitude, longitude] = place.split(',').map(Number);
  if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) return null;
  const round = (x: number) => ((Math.sign(x) * Math.round(Math.abs(x) * 10)) / 10).toFixed(1);
  const key = round(latitude) + ',' + round(longitude);
  if (cells.some((c) => c.key === key)) return key;
  // A four-decimal place key can lie on an edge even if the source point was just inside it.
  return (
    cells.find((cell) => {
      const [lat, lon] = cell.key.split(',').map(Number);
      return Math.max(Math.abs(lat - latitude), Math.abs(lon - longitude)) <= 0.05 + 1e-9;
    })?.key ?? null
  );
}

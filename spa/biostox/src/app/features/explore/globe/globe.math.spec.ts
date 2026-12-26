import { globeCoordinates, globePosition } from './globe.math';
import { GlobeSite, validGlobeSites } from './globe.types';

const site = (entityId: string, latitude = 42.36, longitude = -71.06): GlobeSite => ({
  entityId,
  label: entityId,
  latitude,
  longitude,
  domainIds: ['biopharma'],
});

describe('geographic globe geometry', () => {
  it('aligns longitude/latitude with SphereGeometry texture coordinates', () => {
    expect(globePosition(0, 0).x).toBeCloseTo(1);
    expect(globePosition(0, 90).z).toBeCloseTo(-1);
    expect(globePosition(90, 0).y).toBeCloseTo(1);
    for (const [latitude, longitude] of [
      [42.36, -71.06],
      [-33.87, 151.21],
      [47.56, 7.59],
    ]) {
      const position = globePosition(latitude, longitude, 1.02);
      expect(position.length()).toBeCloseTo(1.02);
      expect(globeCoordinates(position).latitude).toBeCloseTo(latitude);
      expect(globeCoordinates(position).longitude).toBeCloseTo(longitude);
    }
  });

  it('excludes invalid coordinates and duplicate entity locations without inventing sites', () => {
    expect(
      validGlobeSites([
        site('a'),
        site('a', 10, 10),
        site('b', 91),
        site('c', 0, 181),
        site('d', NaN),
        site('e', -90, -180),
      ]).map((site) => site.entityId)
    ).toEqual(['a', 'e']);
    expect(validGlobeSites([])).toEqual([]);
  });

  it('retains all locations in a collection larger than the old 500-site limit', () => {
    const sites = Array.from({ length: 600 }, (_, i) => site(`location-${i}`));
    expect(validGlobeSites(sites)).toHaveLength(600);
    expect(validGlobeSites(sites).at(-1)?.entityId).toBe('location-599');
  });
});

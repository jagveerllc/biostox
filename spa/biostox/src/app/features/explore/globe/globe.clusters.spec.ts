import { PerspectiveCamera } from 'three';
import { projectClusters } from './globe.clusters';
import { globePosition } from './globe.math';

describe('projected Globe clusters', () => {
  it('counts visible places once, excludes the far side and separates neighbours as the view zooms', () => {
    const camera = new PerspectiveCamera(40, 1, 0.1, 50);
    const sites = [0, 3, 25, 179].map((longitude, i) => ({
      entityId: String(i),
      label: String(i),
      count: 10,
      latitude: 0,
      longitude,
      domainIds: [],
    }));
    const positions = sites.map((s) => globePosition(0, s.longitude, 1.012));
    const clusters = (distance: number) => {
      camera.position.set(distance, 0, 0);
      camera.lookAt(0, 0, 0);
      camera.updateMatrixWorld();
      return projectClusters(sites, positions, camera, 720, 720);
    };
    expect(clusters(3.8)).toEqual([
      { x: expect.closeTo(360), y: expect.closeTo(360), ids: ['0', '1'] },
    ]);
    expect(clusters(1.75)).toEqual([]);
  });
});

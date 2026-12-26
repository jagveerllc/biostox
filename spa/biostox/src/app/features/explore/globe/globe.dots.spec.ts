import * as THREE from 'three';
import { GlobeDotMarkers } from './globe.dots';
import { globePosition } from './globe.math';
import type { GlobeSite } from './globe.types';

const site = (entityId: string, longitude = 0, latitude = 0): GlobeSite => ({
  entityId,
  label: entityId,
  latitude,
  longitude,
  domainIds: ['biopharma'],
});

describe('discovery globe dots without GPU dependence', () => {
  it('retains every supplied location in shared solid geometry, including large collections', () => {
    const sites = Array.from({ length: 700 }, (_, index) =>
      site(`location-${index}`, (index % 360) - 180, (index % 170) - 85)
    );
    const markers = new GlobeDotMarkers(sites);
    expect(markers.children).toHaveLength(2);
    expect(markers.dots.count).toBe(700);
    expect(markers.targets.count).toBe(700);
    expect(markers.dots.material.transparent).toBe(false);
    expect(markers.dots.material.blending).toBe(THREE.NormalBlending);
    expect(markers.targets.visible).toBe(false);
    const matrix = new THREE.Matrix4();
    for (let index = 0; index < sites.length; index++) {
      markers.dots.getMatrixAt(index, matrix);
      expect(
        new THREE.Vector3()
          .setFromMatrixPosition(matrix)
          .distanceTo(globePosition(sites[index].latitude, sites[index].longitude, 1.012))
      ).toBeLessThan(0.000001);
    }
  });

  it('visibly selects one dot and restores its original scale/color after clearing', () => {
    const markers = new GlobeDotMarkers([site('a'), site('b', 40)]);
    const initialColor = new THREE.Color();
    markers.dots.getColorAt(0, initialColor);
    markers.setSelected('a');
    const matrix = new THREE.Matrix4();
    markers.dots.getMatrixAt(0, matrix);
    expect(new THREE.Vector3().setFromMatrixScale(matrix).x).toBeCloseTo(1.9);
    const selectedColor = new THREE.Color();
    markers.dots.getColorAt(0, selectedColor);
    expect(selectedColor.equals(initialColor)).toBe(false);
    markers.setSelected('b');
    markers.dots.getMatrixAt(0, matrix);
    expect(new THREE.Vector3().setFromMatrixScale(matrix).x).toBeCloseTo(1);
    markers.dots.getColorAt(0, selectedColor);
    expect(selectedColor.toArray()).toEqual(initialColor.toArray());
    markers.setSelected(null);
    markers.dots.getMatrixAt(1, matrix);
    expect(new THREE.Vector3().setFromMatrixScale(matrix).x).toBeCloseTo(1);
  });

  it('picks the closest dot through generous targets and excludes the hidden hemisphere', () => {
    const markers = new GlobeDotMarkers([site('nearby', 1), site('center'), site('back', 180)]);
    markers.updateMatrixWorld();
    const ray = new THREE.Raycaster(new THREE.Vector3(3, 0, 0), new THREE.Vector3(-1, 0, 0));
    expect(markers.pick(ray, 2)).toBe('center');
    // Offset outside the visible dot (radius .007), but inside its .028 picking target.
    ray.ray.origin.set(3, 0.018, 0);
    expect(markers.pick(ray, 2)).toBe('center');
    const hidden = new GlobeDotMarkers([site('back', 180)]);
    hidden.updateMatrixWorld();
    expect(hidden.pick(ray, 2)).toBeNull();
    expect(new GlobeDotMarkers([]).pick(ray, 2)).toBeNull();
  });
});

describe('Globe analytics layers', () => {
  it('reuses the marker geometry and preserves picking across replay, missing values and density', () => {
    const markers = new GlobeDotMarkers([site('one'), site('two', 40)]);
    const texture = new THREE.Texture();
    const initial = new THREE.Color();
    markers.dots.getColorAt(0, initial);
    const positions = markers.dots.instanceMatrix;
    markers.setLayer(
      new Map([['one', { value: 3, direction: 1, intensity: 1, label: '3' }]]),
      true,
      texture
    );
    expect(markers.children).toHaveLength(3);
    const density = markers.children[2] as THREE.InstancedMesh;
    const matrix = new THREE.Matrix4();
    density.getMatrixAt(0, matrix);
    expect(new THREE.Vector3().setFromMatrixScale(matrix).x).toBeGreaterThan(0);
    markers.setLayer(new Map([['one', null]]), true, texture);
    density.getMatrixAt(0, matrix);
    expect(new THREE.Vector3().setFromMatrixScale(matrix).x).toBe(0);
    expect(markers.children[2]).toBe(density);
    expect(markers.dots.instanceMatrix).toBe(positions);
    markers.updateMatrixWorld();
    const ray = new THREE.Raycaster(new THREE.Vector3(3, 0, 0), new THREE.Vector3(-1, 0, 0));
    expect(markers.pick(ray, 2)).toBe('one');
    markers.setLayer(null, false, texture);
    expect(density.visible).toBe(false);
    const restored = new THREE.Color();
    markers.dots.getColorAt(0, restored);
    expect(restored).toEqual(initial);
    texture.dispose();
  });
});

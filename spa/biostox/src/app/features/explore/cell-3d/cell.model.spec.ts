import * as THREE from 'three';
import { buildCellModel } from './cell.model';
import { CELL } from './cell.lens';

describe('Authored cell geometry', () => {
  it('provides finite selectable geometry and focus targets for every discovery scope', () => {
    const model = buildCellModel();
    expect([...model.parts.keys()]).toEqual(CELL.parts.map((p) => p.id));
    const geometries = new Set<THREE.BufferGeometry>();
    const materials = new Set<THREE.Material>();
    let vertices = 0;
    for (const [id, group] of model.parts) {
      expect(group.userData['part']).toBe(id);
      const bounds = new THREE.Box3().setFromObject(group);
      expect(bounds.isEmpty()).toBe(false);
      expect(bounds.min.toArray().every(Number.isFinite)).toBe(true);
      expect(bounds.max.toArray().every(Number.isFinite)).toBe(true);
      expect(model.focuses.get(id)).toBeDefined();
      expect(model.anchors.get(id)?.toArray().every(Number.isFinite)).toBe(true);
      group.traverse((object) => {
        if (!(object instanceof THREE.Mesh)) return;
        const position = object.geometry.getAttribute('position');
        vertices += position.count;
        expect(Array.from(position.array).every(Number.isFinite)).toBe(true);
        const indices = object.geometry.index;
        if (indices) {
          expect(
            Array.from(indices.array, Number).every((index) => index >= 0 && index < position.count)
          ).toBe(true);
        } else {
          expect(position.count % 3).toBe(0);
        }
        geometries.add(object.geometry);
        materials.add(object.material);
      });
    }
    // Guard mobile-memory regressions without locking the authored shapes to one tessellation.
    expect(vertices).toBeLessThan(250_000);
    geometries.forEach((g) => g.dispose());
    materials.forEach((m) => m.dispose());
  });
});

import * as THREE from 'three';
import { pickPart } from '../model/model-picking';
import { SYSTEMS, type SystemsLens } from './systems.lenses';
import { systemsScene } from './systems.scene';

/** A model must stay small enough for phones: how many corners each may have, and how tall it is. */
const LIMITS: Record<SystemsLens, { vertices: number; height: number }> = {
  ecosystem: { vertices: 400_000, height: 10 },
  bioprocess: { vertices: 400_000, height: 6 },
  industry: { vertices: 180_000, height: 5 },
  consumer: { vertices: 300_000, height: 4 },
  laboratory: { vertices: 200_000, height: 4 },
};

function meshes(root: THREE.Object3D): THREE.Mesh[] {
  const found: THREE.Mesh[] = [];
  root.traverse((object) => {
    if (object instanceof THREE.Mesh) found.push(object);
  });
  return found;
}

describe('Systems scenes', () => {
  it.each(Object.keys(LIMITS) as SystemsLens[])(
    'builds %s from finite geometry, with an anchor at every part',
    (lens) => {
      const { root, parts, anchors } = systemsScene(lens);
      const ids = SYSTEMS[lens].parts.map((part) => part.id);
      expect([...parts.keys()]).toEqual(ids);
      expect([...anchors.keys()].sort()).toEqual([...ids].sort());
      for (const [id, part] of parts) {
        const bounds = new THREE.Box3().setFromObject(part);
        expect(bounds.isEmpty()).toBe(false);
        expect(bounds.distanceToPoint(anchors.get(id)!)).toBeLessThan(2);
      }
      let vertices = 0;
      for (const { geometry } of meshes(root)) {
        const positions = geometry.getAttribute('position');
        expect(Array.from(positions.array).every(Number.isFinite)).toBe(true);
        expect(Array.from(geometry.index?.array ?? []).every((i) => i < positions.count)).toBe(
          true
        );
        vertices += positions.count;
      }
      expect(vertices).toBeLessThan(LIMITS[lens].vertices);
      const size = new THREE.Box3().setFromObject(root).getSize(new THREE.Vector3());
      expect(size.y).toBeLessThan(LIMITS[lens].height);
    }
  );

  it('picks agriculture on the farm and climate on the clouds', () => {
    const { root, parts } = systemsScene('ecosystem');
    root.updateMatrixWorld(true);
    for (const [id, x, z] of [
      ['agriculture', -4.6, 1.65],
      ['climate', 0.6, -3.1],
    ] as const) {
      const ray = new THREE.Raycaster(new THREE.Vector3(x, 10, z), new THREE.Vector3(0, -1, 0));
      expect(pickPart(root, ray)).toBe(id);
      parts.get(id)!.visible = false;
      expect(pickPart(root, ray)).not.toBe(id);
    }
    expect(root.getObjectByName('mountain-ridge')?.parent?.userData['part']).toBeUndefined();
  });

  it('dims everything but the selection, and hides it when isolated', () => {
    const { parts, style } = systemsScene('laboratory');
    const overlay = { values: null, apply: () => undefined } as never;
    style({ selected: 'lab-benches', isolated: false, shell: true }, null, overlay);
    const glow = (id: string) =>
      Math.max(
        ...meshes(parts.get(id)!).map(
          (mesh) => (mesh.material as THREE.MeshStandardMaterial).emissiveIntensity
        )
      );
    expect(glow('lab-benches')).toBeGreaterThan(0);
    expect(glow('lab-sequencing')).toBe(0);
    style({ selected: 'lab-benches', isolated: true, shell: true }, null, overlay);
    expect([...parts].filter(([, part]) => part.visible).map(([id]) => id)).toEqual([
      'lab-benches',
    ]);
  });
});

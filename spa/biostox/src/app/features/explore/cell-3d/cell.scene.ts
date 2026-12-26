import * as THREE from 'three';
import type { ModelScene } from '../model/model.types';
import { buildCellModel } from './cell.model';

export function cellScene(): ModelScene {
  const { root, parts, anchors, focuses } = buildCellModel();
  const key = new THREE.DirectionalLight(0xffeddb, 3.5);
  key.position.set(-5, 5, 4);
  key.castShadow = true;
  key.shadow.mapSize.set(1024, 1024);
  key.shadow.camera.left = key.shadow.camera.bottom = -3.5;
  key.shadow.camera.right = key.shadow.camera.top = 3.5;
  key.shadow.normalBias = 0.018;
  key.shadow.radius = 4;
  key.shadow.intensity = 0.65;
  const rim = new THREE.DirectionalLight(0x4af4fc, 3.8);
  rim.position.set(4, -2, -1);
  const fill = new THREE.DirectionalLight(0xc5d6ee, 0.45);
  fill.position.set(2, 2, 5);

  const camera: ModelScene['camera'] = {
    fov: 36,
    planes: [0.05, 60],
    distance: [1.1, 24],
    tilt: [0.05, Math.PI - 0.05],
  };
  return {
    root,
    parts,
    anchors,
    focuses,
    lights: [new THREE.HemisphereLight(0xcde6ff, 0x6842ad, 1.0), key, rim, fill],
    camera,
    fine: 'cell-rna',
    overview: (aspect) => {
      const span = Math.max(6.85, 7.9 / aspect);
      const distance = span / (2 * Math.tan(THREE.MathUtils.degToRad(camera.fov / 2)));
      return {
        target: new THREE.Vector3(0, 0, -0.2),
        offset: new THREE.Vector3(-1.2, 1.9, distance + 0.2),
      };
    },
    style: (view, hoveredId, overlay) => {
      for (const [id, group] of parts) {
        const membrane = id === 'cell-boundary',
          selected = id === view.selected,
          hovered = id === hoveredId,
          faded = !!view.selected && !selected;
        group.visible =
          selected || (!(view.isolated && view.selected) && (!membrane || view.shell));
        group.traverse((object) => {
          if (!(object instanceof THREE.Mesh)) return;
          const material = object.material as THREE.MeshStandardMaterial;
          material.transparent = faded;
          material.depthWrite = !faded;
          material.opacity = !faded ? 1 : hovered ? 0.28 : 0.09;
          material.emissive.copy(material.color);
          material.emissiveIntensity = selected ? 0.28 : hovered ? 0.36 : 0;
          overlay.apply(id, material, selected || hovered);
          object.castShadow = !membrane && !faded;
          object.receiveShadow = !membrane;
        });
      }
    },
  };
}

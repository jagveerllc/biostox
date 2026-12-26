import * as THREE from 'three';
import type { ModelScene } from '../model/model.types';
import { buildConsumerModel } from './consumer.model';
import { buildEcosystemModel } from './ecosystem.model';
import { buildIndustryModel } from './industry.model';
import { buildLaboratoryModel } from './laboratory.model';
import { buildProductionModel } from './production.model';
import type { ModelParts } from './shapes';
import { SYSTEMS, type SystemsLens } from './systems.lenses';

const BUILD: Record<SystemsLens, (parts: ModelParts) => void> = {
  ecosystem: buildEcosystemModel,
  bioprocess: buildProductionModel,
  industry: buildIndustryModel,
  consumer: buildConsumerModel,
  laboratory: buildLaboratoryModel,
};

/** Where the camera stands for the whole model, and how wide a stage must be to need no step back. */
const OVERVIEW: Record<SystemsLens, { from: [number, number, number]; width: number }> = {
  ecosystem: { from: [14.3, 11, 15.4], width: 1.05 },
  bioprocess: { from: [10, 8, 14], width: 1.34 },
  industry: { from: [13, 10.4, 14.8], width: 1.34 },
  consumer: { from: [13, 10.4, 14.8], width: 1.34 },
  laboratory: { from: [13, 10.4, 14.8], width: 1.34 },
};

/** Original conceptual geometry. Scene coordinates are presentation units, never source evidence. */
export function systemsScene(lens: SystemsLens): ModelScene {
  const root = new THREE.Group();
  const groups = new Map<string, THREE.Group>();
  const anchors = new Map<string, THREE.Vector3>();
  for (const { id } of SYSTEMS[lens].parts) {
    const group = new THREE.Group();
    group.userData['part'] = id;
    groups.set(id, group);
    root.add(group);
  }
  BUILD[lens]({ root, groups, anchors });

  const colors = new Map<THREE.MeshStandardMaterial, THREE.Color>();
  root.traverse((object) => {
    if (!(object instanceof THREE.Mesh)) return;
    object.castShadow = !object.userData['noShadow'];
    object.receiveShadow = true;
    const material = object.material as THREE.MeshStandardMaterial;
    if (colors.has(material)) return;
    const { h, s, l } = material.color.getHSL({ h: 0, s: 0, l: 0 });
    colors.set(material, material.color.setHSL(h, s * 1.35, l).clone());
  });

  return {
    root,
    parts: groups,
    anchors,
    lights: lights(lens),
    camera: { fov: 36, planes: [0.1, 120], distance: [6, 48], tilt: [0.3, Math.PI * 0.53] },
    overview: (aspect) => {
      const { from, width } = OVERVIEW[lens];
      return {
        target: new THREE.Vector3(0, lens === 'bioprocess' ? 0.65 : 0.1, 0),
        offset: new THREE.Vector3(...from).multiplyScalar(Math.max(1, width / aspect)),
      };
    },
    style: (view, hoveredId, overlay) => {
      for (const [id, group] of groups) {
        const selected = id === view.selected,
          hovered = id === hoveredId;
        group.visible = !view.isolated || !view.selected || selected;
        group.traverse((object) => {
          if (!(object instanceof THREE.Mesh)) return;
          const material = object.material as THREE.MeshStandardMaterial;
          material.color.copy(colors.get(material)!);
          material.emissive.set(selected ? 0xb7ae80 : 0x43e7ce);
          material.emissiveIntensity = selected ? 0.24 : hovered ? 0.15 : 0;
          overlay.apply(id, material, selected || hovered);
          if (view.selected && !selected && !hovered) material.color.multiplyScalar(0.45);
        });
      }
    },
  };
}

function lights(lens: SystemsLens): THREE.Light[] {
  const key = new THREE.DirectionalLight(0xffdec0, 3.3);
  key.position.set(-9, 13, 8);
  key.castShadow = true;
  key.shadow.mapSize.set(1024, 1024);
  key.shadow.camera.left = key.shadow.camera.bottom = -11;
  key.shadow.camera.right = key.shadow.camera.top = 11;
  key.shadow.normalBias = 0.035;
  key.shadow.radius = 3;
  key.shadow.bias = -0.0002;
  const rim = new THREE.DirectionalLight(0x67e1ff, 2.7);
  rim.position.set(8, 5, -12);
  const fill = new THREE.DirectionalLight(0xc3d8ff, lens === 'bioprocess' ? 1.2 : 0.65);
  fill.position.set(3, 1, 6);
  const all = [new THREE.HemisphereLight(0xb0dfff, 0x684f82, 1.45), key, rim, fill];
  if (lens === 'industry' || lens === 'bioprocess') {
    // A low strip of reflected light separates cylindrical steel surfaces.
    const reflection = new THREE.DirectionalLight(0xc3f9ff, 1.4);
    reflection.position.set(6, -2, 3);
    all.push(reflection);
  }
  return all;
}

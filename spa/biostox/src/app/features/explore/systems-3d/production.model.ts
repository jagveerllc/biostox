import * as THREE from 'three';
import { box, cylinder, mesh, ring, sphere, tube, type ModelParts } from './shapes';

/** A reference bioprocess from the seed vessel to recovery, with a quality station beside it. */
export function buildProductionModel({ root, groups, anchors }: ModelParts): void {
  const cultivation = groups.get('cultivation')!;
  const products = groups.get('products')!;
  const quality = groups.get('quality')!;
  box(root, [13.4, 0.28, 8.1], [0, -0.2, 0], 0x344b51, 0.25);
  box(root, [13.1, 0.08, 7.8], [0, -0.02, 0], 0x4d6366, 0.18);
  const grid = new THREE.GridHelper(12.8, 16, 0x70918d, 0x5d7777);
  grid.position.y = 0.03;
  grid.scale.z = 0.6;
  root.add(grid);
  // Feed / seed vessel, then a cutaway main stirred tank with visible working volume.
  vessel(cultivation, -4.65, -0.9, 0.57, 2.1, false);
  vessel(cultivation, -2.2, 0.15, 1.05, 3.45, true);
  tube(
    cultivation,
    [
      [-4.65, 2.4, -0.9],
      [-4.65, 3.15, -0.9],
      [-3.8, 3.3, -0.9],
      [-2.2, 3.3, -0.9],
      [-2.2, 3.1, 0.15],
    ],
    0.075,
    0xb0c5bd,
    0.65
  );
  tube(
    cultivation,
    [
      [-5.8, 0.3, 2],
      [-5.8, 0.45, 1.6],
      [-4.65, 0.45, 1.6],
      [-4.65, 0.75, -0.9],
    ],
    0.09,
    0x98ad9f,
    0.6
  );
  for (const x of [-5.65, -5.05]) cylinder(cultivation, 0.2, 0.72, [x, 0.4, 2], 0x83b6b2, 0.45);
  // Service platform and ladder; physical reference only, no live process values.
  box(cultivation, [3.3, 0.12, 0.55], [-2.5, 2.8, -1.2], 0x6d8588, 0.65);
  for (const x of [-4, -1]) {
    cylinder(cultivation, 0.035, 3.6, [x, 1.8, -1.4], 0x8fa4a5, 0.7);
    cylinder(cultivation, 0.05, 2.75, [x, 1.37, -1.05], 0x667b80, 0.65);
  }
  tube(
    cultivation,
    [
      [-4, 3.6, -1.4],
      [-2.5, 3.6, -1.4],
      [-1, 3.6, -1.4],
    ],
    0.035,
    0xb9c9c9,
    0.7
  );
  for (let i = 0; i < 9; i++)
    box(cultivation, [0.44, 0.04, 0.08], [-4, 0.2 + i * 0.31, -0.92], 0xb5c4c3, 0.65);
  tube(
    products,
    [
      [-1.15, 0.85, 0.15],
      [-0.65, 0.85, 0.15],
      [-0.35, 0.5, 0.15],
      [0.55, 0.5, 0.15],
      [0.9, 1, -0.7],
    ],
    0.095,
    0xc0b690,
    0.55
  );
  // Recovery skid: a bank of filter modules and two polished columns.
  box(products, [3.0, 0.18, 2.5], [1.55, 0.16, -0.65], 0x718789, 0.5);
  for (let i = 0; i < 5; i++) {
    box(products, [0.13, 1.3, 0.75], [0.55 + i * 0.24, 0.96, 0], 0xc3c8bb, 0.35);
    cylinder(products, 0.05, 1.3, [0.55 + i * 0.24, 0.96, 0.42], 0x39888b, 0.65);
  }
  for (const x of [1.7, 2.45]) {
    cylinder(products, 0.29, 2.4, [x, 1.52, -1.1], 0xbac9c5, 0.65);
    ring(products, 0.3, 0.035, [x, 0.55, -1.1], 0xc3965b);
    ring(products, 0.3, 0.035, [x, 2.5, -1.1], 0xc3965b);
    cylinder(products, 0.08, 0.35, [x, 2.9, -1.1], 0x96b6af, 0.6);
  }
  tube(
    products,
    [
      [1, 1.65, 0],
      [1.3, 2.8, -0.3],
      [1.7, 2.9, -1.1],
      [2.45, 2.9, -1.1],
    ],
    0.055,
    0x9bac97,
    0.6
  );
  tube(
    products,
    [
      [2.45, 0.5, -1.1],
      [3.3, 0.5, -1.1],
      [3.6, 0.65, 0.3],
      [4.45, 0.65, 0.3],
      [4.45, 1.5, 0.65],
    ],
    0.09,
    0xc0b690,
    0.6
  );
  vessel(products, 4.45, 0.65, 0.72, 1.85, false);
  box(products, [2.3, 0.18, 0.9], [4.35, 0.25, 2.3], 0x84958e, 0.4);
  for (let i = 0; i < 4; i++) {
    const x = 3.55 + i * 0.5;
    cylinder(products, 0.16, 0.5, [x, 0.58, 2.3], 0xd3c79e, 0.15);
    cylinder(products, 0.12, 0.07, [x, 0.87, 2.3], 0x7f9690, 0.5);
  }
  // Quality station with a tilted instrument display and sample rack.
  box(quality, [2.5, 1.05, 1.05], [1.6, 0.6, -3], 0x72808e, 0.25);
  box(quality, [2.65, 0.1, 1.18], [1.6, 1.18, -3], 0xb4bdc2, 0.5);
  box(quality, [0.98, 0.65, 0.65], [1.05, 1.55, -3.1], 0xb4c0c3, 0.3);
  const panel = box(quality, [0.75, 0.38, 0.025], [1.05, 1.57, -2.76], 0x374a60);
  panel.material.emissive.setHex(0x316579);
  panel.material.emissiveIntensity = 0.2;
  for (let i = 0; i < 5; i++) {
    const sample = cylinder(
      quality,
      0.045,
      0.32,
      [2 + (i % 3) * 0.14, 1.4, -3 + Math.floor(i / 3) * 0.15],
      0xd0a3ff,
      0.15
    );
    sample.material.roughness = 0.2;
  }
  box(quality, [0.56, 0.07, 0.5], [2.14, 1.25, -2.95], 0x737d9c, 0.4);
  // A separate cable tray suggests instrumentation, not material transport.
  tube(
    quality,
    [
      [-2.2, 3.8, 0.15],
      [-2.2, 4.2, -1.5],
      [-0.7, 4.2, -2.3],
      [1.6, 4.2, -2.3],
      [1.6, 1.6, -3],
    ],
    0.025,
    0xb398ea,
    0.2
  );
  anchors.set('cultivation', new THREE.Vector3(-2.2, 3.85, 0.5));
  anchors.set('products', new THREE.Vector3(4.45, 2.65, 0.8));
  anchors.set('quality', new THREE.Vector3(1.6, 2.2, -2.9));
}

function vessel(
  group: THREE.Group,
  x: number,
  z: number,
  radius: number,
  height: number,
  cutaway: boolean
): void {
  const bottom = 0.55,
    center = bottom + height / 2;
  const wall = new THREE.CylinderGeometry(
    radius,
    radius,
    height,
    64,
    1,
    true,
    cutaway ? 1.35 : 0,
    cutaway ? Math.PI * 2 - 1.65 : Math.PI * 2
  );
  const shell = mesh(group, wall, 0xb3cccc, [x, center, z], 0.64);
  shell.material.side = THREE.DoubleSide;
  sphere(group, radius, [1, 0.3, 1], [x, bottom, z], 0x7a989a).material.metalness = 0.6;
  sphere(group, radius, [1, 0.3, 1], [x, bottom + height, z], 0xa8baba).material.metalness = 0.6;
  ring(group, radius + 0.025, 0.055, [x, bottom + 0.15, z], 0x35767e);
  ring(group, radius + 0.025, 0.055, [x, bottom + height - 0.15, z], 0x35767e);
  for (const angle of [0.75, 2.85, 4.95]) {
    const px = x + Math.sin(angle) * radius * 0.8,
      pz = z + Math.cos(angle) * radius * 0.8;
    cylinder(group, 0.055, 0.55, [px, 0.275, pz], 0xa0b3b4, 0.65);
  }
  cylinder(group, radius * 0.23, 0.38, [x, bottom + height + 0.4, z], 0x435d64, 0.4);
  if (cutaway) {
    const broth = cylinder(
      group,
      radius * 0.92,
      height * 0.46,
      [x, bottom + height * 0.23, z],
      0x4edba9,
      0.1
    );
    broth.material.roughness = 0.26;
    cylinder(group, 0.045, height + 0.25, [x, center + 0.2, z], 0xc2d0cb, 0.7);
    for (const y of [bottom + height * 0.35, bottom + height * 0.7]) {
      box(group, [radius * 1.3, 0.07, 0.2], [x, y, z], 0xb5cbc3, 0.6);
      const blade = box(group, [radius * 1.3, 0.07, 0.2], [x, y, z], 0xb5cbc3, 0.6);
      blade.rotation.y = Math.PI / 2;
    }
  }
}

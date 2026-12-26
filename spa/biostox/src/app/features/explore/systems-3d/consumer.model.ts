import * as THREE from 'three';
import {
  cylinder,
  mesh,
  ring,
  sphere,
  tube,
  type ModelParts,
  type Point,
  type Solid,
} from './shapes';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';

/** An authored home cutaway. Furnishings are reference contexts, never product endorsements. */
export function buildConsumerModel({ root, groups, anchors }: ModelParts): void {
  const kitchen = groups.get('consumer-food')!;
  const bathroom = groups.get('consumer-care')!;
  const laundry = groups.get('consumer-cleaning')!;
  const living = groups.get('consumer-living')!;

  // A continuous foundation, open front and low internal partitions make the whole house legible.
  box(root, [14, 0.34, 9], [0, -0.3, 0], 0x425d56, 0.13);
  box(root, [12.1, 0.2, 7.25], [0, -0.04, -0.35], 0xa79b84, 0.04);
  box(root, [11.8, 0.1, 7.05], [0, 0.1, -0.35], 0xc7b59a, 0.02);
  // Kitchen and living floors have staggered planks; the two wet rooms have a tile grid.
  for (let row = 0; row < 16; row++) {
    const z = -3.68 + row * 0.43;
    for (let col = 0; col < 3; col++) {
      const x = -4.9 + col * 1.88;
      box(root, [1.85, 0.025, 0.4], [x, 0.163, z], row % 3 ? 0xc5ad88 : 0xb69c77);
    }
  }
  for (let x = 0.4; x < 5.8; x += 0.65)
    for (let z = -3.65; z < 3.1; z += 0.65)
      box(root, [0.625, 0.025, 0.625], [x, 0.164, z], z < 0.05 ? 0xa8bcb3 : 0xb9c2bc);
  // Window opening in the rear wall, with a timber lintel and a deep sill.
  box(root, [12, 0.76, 0.2], [0, 0.56, -3.92], 0xd9d6c7, 0.035);
  box(root, [12, 0.42, 0.2], [0, 2.68, -3.92], 0xd9d6c7, 0.035);
  for (const [x, width] of [
    [-5.4, 1.2],
    [-0.5, 2.2],
    [4.5, 3],
  ] as const)
    box(root, [width, 1.6, 0.2], [x, 1.68, -3.92], 0xd9d6c7, 0.03);
  windowFrame(root, [-3.3, 1.72, -3.9], 3.05, 1.48);
  windowFrame(root, [1.95, 1.72, -3.9], 2.05, 1.48);
  box(root, [0.2, 2.72, 7.25], [-6, 1.51, -0.35], 0xd3d2c3, 0.035);
  box(root, [0.24, 0.12, 7.28], [-6, 2.92, -0.35], 0xb8ac97, 0.025);
  // The near walls are removed at a consistent cut plane.
  box(root, [0.18, 0.5, 7.25], [6, 0.42, -0.35], 0xd9d6c7, 0.025);
  box(root, [0.2, 0.75, 2.55], [0, 0.55, -2.64], 0xd4d1c1, 0.025);
  box(root, [0.2, 0.75, 2.2], [0, 0.55, 2.04], 0xd4d1c1, 0.025);
  box(root, [4.5, 0.65, 0.17], [-3.7, 0.5, -0.02], 0xd4d1c1, 0.025);
  box(root, [3.7, 0.65, 0.17], [4.15, 0.5, -0.02], 0xd4d1c1, 0.025);
  for (const x of [-1.37, 2.18]) {
    box(root, [0.11, 2.18, 0.14], [x, 1.25, -0.02], 0xa89a7c, 0.02);
    box(root, [1.27, 0.1, 0.14], [x + (x < 0 ? 0.6 : -0.6), 2.38, -0.02], 0xa89a7c, 0.02);
  }
  // Front entry and small garden are common context rather than additional targets.
  box(root, [2.15, 0.1, 1.05], [0.6, -0.07, 3.65], 0xb7baa9, 0.025);
  box(root, [1.65, 0.06, 0.38], [0.6, -0.15, 4.22], 0xb7baa9, 0.025);
  for (const x of [-6.55, 6.55]) for (const z of [-2.8, 0, 2.8]) shrub(root, [x, 0.15, z], 0.36);
  planter(root, [-4.8, 0.2, 3.75], 1.65);
  planter(root, [4.5, 0.2, 3.75], 1.65);

  buildKitchen(kitchen);
  buildBathroom(bathroom);
  buildLaundry(laundry);
  buildLiving(living);

  anchors.set('consumer-food', new THREE.Vector3(-3.2, 2.7, -2));
  anchors.set('consumer-care', new THREE.Vector3(3.5, 2.5, -2.4));
  anchors.set('consumer-cleaning', new THREE.Vector3(3.9, 1.9, 2.45));
  anchors.set('consumer-living', new THREE.Vector3(-3.4, 1.7, 2.4));
}

function buildKitchen(group: THREE.Group): void {
  const sage = 0x479282,
    cream = 0xe0d9c8,
    brass = 0xe7bd6a;
  // A continuous back counter with individual fronts, induction hob, sink and food jars.
  box(group, [4.4, 0.92, 0.92], [-3.25, 0.66, -3.25], sage, 0.045);
  box(group, [4.52, 0.12, 1.04], [-3.25, 1.18, -3.25], cream, 0.04);
  for (let i = 0; i < 5; i++) {
    const x = -4.95 + i * 0.85;
    box(group, [0.81, 0.77, 0.04], [x, 0.68, -2.767], i % 2 ? 0x809f8f : sage, 0.015);
    box(group, [0.3, 0.025, 0.04], [x, 0.98, -2.725], brass, 0.01);
  }
  box(group, [1.04, 0.03, 0.72], [-4.4, 1.26, -3.26], 0x304348, 0.025);
  for (const x of [-4.64, -4.16])
    for (const z of [-3.45, -3.05]) ring(group, 0.13, 0.012, [x, 1.285, z], 0x7c9698);
  box(group, [0.94, 0.04, 0.62], [-2.6, 1.26, -3.25], 0x5b7474, 0.1);
  box(group, [0.79, 0.035, 0.47], [-2.6, 1.28, -3.25], 0x9ab4af, 0.09);
  tube(
    group,
    [
      [-2.6, 1.3, -3.59],
      [-2.6, 1.65, -3.59],
      [-2.6, 1.67, -3.35],
      [-2.6, 1.53, -3.3],
    ],
    0.022,
    brass
  );
  for (let i = 0; i < 3; i++)
    bottle(
      group,
      [-1.45 + i * 0.22, 1.25, -3.34],
      0.08,
      0.27 + i * 0.03,
      [0xbd9464, 0xe4ded1, 0x9cb6a0][i],
      true
    );
  // Tall refrigerator, inset doors and handles.
  box(group, [0.97, 2.14, 1.06], [-5.24, 1.25, -1.85], 0xc6d1c9, 0.07);
  box(group, [0.89, 1.31, 0.045], [-5.24, 1.63, -1.3], 0xd7dfd5, 0.035);
  box(group, [0.89, 0.65, 0.045], [-5.24, 0.6, -1.3], 0xd7dfd5, 0.035);
  box(group, [0.035, 0.43, 0.06], [-4.88, 1.6, -1.25], brass, 0.015);
  box(group, [0.035, 0.25, 0.06], [-4.88, 0.62, -1.25], brass, 0.015);
  // Island: oat drinks, a produce bowl and a bread board suggest food applications.
  box(group, [2.3, 0.86, 0.96], [-2.7, 0.66, -1.05], sage, 0.055);
  box(group, [2.5, 0.13, 1.16], [-2.7, 1.16, -1.05], cream, 0.05);
  for (const x of [-3.45, -2.85]) {
    box(group, [0.22, 0.38, 0.22], [x, 1.42, -1.16], 0xd4c596, 0.015);
    box(group, [0.22, 0.08, 0.22], [x, 1.65, -1.16], 0xf1e8d4, 0.015);
    box(group, [0.14, 0.1, 0.018], [x, 1.43, -1.04], 0x759c78, 0.005);
  }
  sphere(group, 0.32, [1, 0.35, 0.9], [-2.15, 1.3, -1.02], 0xb88363);
  for (const [x, z, color] of [
    [-2.26, -1.06, 0x9bab62],
    [-2.04, -1.11, 0xe3b45d],
    [-2.13, -0.9, 0xbd7858],
  ])
    sphere(group, 0.115, [1, 0.85, 1], [x, 1.43, z], color);
}

function buildBathroom(group: THREE.Group): void {
  const porcelain = 0xe2e3d6,
    sea = 0x66b6b6,
    wood = 0xa99c7c;
  // A freestanding bathtub is built with an open inset well, not an opaque solid block.
  box(group, [1.8, 0.24, 1], [4.55, 0.34, -2.67], porcelain, 0.12);
  for (const x of [3.73, 5.37]) box(group, [0.16, 0.55, 1], [x, 0.64, -2.67], porcelain, 0.07);
  for (const z of [-3.1, -2.24]) box(group, [1.65, 0.55, 0.16], [4.55, 0.64, z], porcelain, 0.07);
  box(group, [1.48, 0.02, 0.69], [4.55, 0.55, -2.67], 0x55bdd2, 0.07);
  tube(
    group,
    [
      [5.55, 0.25, -2.5],
      [5.55, 1.16, -2.5],
      [5.22, 1.2, -2.5],
    ],
    0.025,
    0xbaa570
  );
  // Vanity, inset basin and a framed mirror rising above the rear counter.
  box(group, [2, 0.82, 0.86], [1.55, 0.63, -3.25], wood, 0.04);
  box(group, [2.1, 0.11, 0.96], [1.55, 1.1, -3.25], porcelain, 0.04);
  sphere(group, 0.39, [1, 0.23, 0.7], [1.42, 1.19, -3.2], 0xa5beb9);
  tube(
    group,
    [
      [1.42, 1.17, -3.62],
      [1.42, 1.48, -3.62],
      [1.42, 1.5, -3.36],
    ],
    0.022,
    0xbaa570
  );
  box(group, [1.05, 1.04, 0.065], [1.5, 2.03, -3.77], wood, 0.09);
  box(group, [0.91, 0.9, 0.035], [1.5, 2.03, -3.72], 0x8caeb1, 0.08);
  bottle(group, [2.2, 1.17, -3.19], 0.09, 0.28, 0x809e8d);
  bottle(group, [2.43, 1.17, -3.36], 0.065, 0.35, 0xc4a487);
  // Care-products shelf with jars, dispensers and folded towels.
  box(group, [2.1, 0.08, 0.36], [3.85, 1.8, -3.69], wood, 0.025);
  for (let i = 0; i < 5; i++)
    bottle(
      group,
      [3.05 + i * 0.34, 1.85, -3.67],
      0.09,
      0.2 + (i % 3) * 0.08,
      [sea, 0xe3c395, 0xc69992, porcelain, 0x79988b][i]
    );
  for (let i = 0; i < 3; i++)
    box(group, [0.67, 0.1, 0.43], [4.65, 0.25 + i * 0.11, -1.1], i % 2 ? sea : porcelain, 0.045);
  box(group, [1.8, 0.035, 0.7], [3.25, 0.205, -1.05], 0x9fb9b0, 0.08);
  plant(group, [0.58, 0.2, -1.12], 0.55);
}

function buildLaundry(group: THREE.Group): void {
  const white = 0xe1dfcf,
    wood = 0xb38d5f;
  // Two front-loading appliances face the open elevation.
  for (const x of [2.72, 4.07]) {
    box(group, [1.16, 1.18, 1.05], [x, 0.8, 0.93], white, 0.065);
    box(group, [1.05, 0.18, 0.035], [x, 1.26, 1.478], 0xc5cec8, 0.02);
    const drum = cylinder(group, 0.355, 0.055, [x, 0.76, 1.49], 0x374f58);
    drum.rotation.x = Math.PI / 2;
    ring(group, 0.355, 0.055, [x, 0.76, 1.53], 0x8baba9).rotation.x = 0;
    const glass = cylinder(group, 0.27, 0.04, [x, 0.76, 1.54], 0x688f94);
    glass.rotation.x = Math.PI / 2;
    box(group, [0.24, 0.08, 0.03], [x - 0.28, 1.28, 1.51], 0x496b70, 0.01);
    const knob = cylinder(group, 0.055, 0.025, [x + 0.28, 1.28, 1.52], 0x91a8a6);
    knob.rotation.x = Math.PI / 2;
  }
  box(group, [3.75, 0.12, 1.2], [3.37, 1.45, 0.9], wood, 0.04);
  for (const x of [1.56, 5.18]) box(group, [0.1, 1.22, 1.1], [x, 0.8, 0.9], wood, 0.025);
  // Color-coded detergent bottles and a neatly folded stack stay with the cleaning target.
  bottle(group, [1.9, 1.52, 0.87], 0.14, 0.43, 0x8ba98a);
  bottle(group, [2.28, 1.52, 0.91], 0.12, 0.34, 0xcca66c);
  bottle(group, [2.61, 1.52, 0.79], 0.105, 0.39, 0x7da6b1);
  for (let i = 0; i < 3; i++)
    box(
      group,
      [0.82, 0.12, 0.58],
      [4.42, 1.58 + i * 0.13, 0.93],
      i % 2 ? 0xc3a4a2 : 0xd9d5c2,
      0.045
    );
  // Woven hamper, slats, cloth and wall rail make the room distinct from a generic utility bay.
  box(group, [0.85, 0.7, 0.72], [5.18, 0.56, 2.34], 0xb49c72, 0.085);
  for (let i = 0; i < 5; i++)
    box(group, [0.86, 0.025, 0.04], [5.18, 0.3 + i * 0.13, 2.71], 0xd3bd94, 0.01);
  box(group, [0.7, 0.13, 0.6], [5.18, 0.93, 2.34], 0xc7d0c2, 0.07);
  for (const x of [1.12, 1.92]) cylinder(group, 0.025, 1.55, [x, 0.97, 2.35], 0xb0aaa0);
  tube(
    group,
    [
      [1.12, 1.72, 2.35],
      [1.92, 1.72, 2.35],
    ],
    0.03,
    0xb0aaa0
  );
  box(group, [0.53, 0.68, 0.035], [1.53, 1.38, 2.35], 0x9eb5ac, 0.02);
  box(group, [1.9, 0.03, 0.71], [3.42, 0.21, 2.47], 0x9ba89b, 0.06);
}

function buildLiving(group: THREE.Group): void {
  const fabric = 0xba683f,
    cushion = 0xedb57f,
    oak = 0xa48a61;
  // Sofa, two separate seat cushions and an accent pillow.
  box(group, [2.85, 0.42, 1.12], [-4.5, 0.56, 1.64], fabric, 0.13);
  box(group, [0.34, 1.04, 1.12], [-5.77, 0.88, 1.64], fabric, 0.1);
  box(group, [2.7, 0.95, 0.28], [-4.5, 0.87, 1.13], fabric, 0.1);
  box(group, [0.25, 0.79, 1.12], [-3.17, 0.75, 1.64], fabric, 0.1);
  for (const x of [-5.14, -3.91]) box(group, [1.15, 0.2, 0.81], [x, 0.85, 1.76], cushion, 0.08);
  const pillow = box(group, [0.45, 0.45, 0.15], [-5.13, 1.16, 1.44], 0x48a398, 0.1);
  pillow.rotation.z = -0.17;
  for (const x of [-5.48, -3.51])
    for (const z of [1.32, 1.98]) cylinder(group, 0.055, 0.24, [x, 0.3, z], oak);
  // Patterned woven rug with border, low coffee table and a stack of books.
  box(group, [2.98, 0.025, 2.05], [-2.72, 0.2, 1.7], 0xc7b99c, 0.08);
  box(group, [2.7, 0.015, 1.77], [-2.72, 0.22, 1.7], 0xa6b4a2, 0.055);
  for (let i = 0; i < 5; i++)
    box(group, [0.025, 0.01, 1.64], [-3.7 + i * 0.49, 0.233, 1.7], 0xc8c3a6);
  box(group, [1.3, 0.13, 0.78], [-2.44, 0.72, 1.81], oak, 0.16);
  for (const x of [-2.92, -1.97])
    for (const z of [1.56, 2.07]) cylinder(group, 0.04, 0.4, [x, 0.45, z], 0x756c54);
  for (let i = 0; i < 3; i++)
    box(
      group,
      [0.4, 0.055, 0.29],
      [-2.61, 0.815 + i * 0.06, 1.75],
      [0xc5b991, 0x6c9697, 0xd0a88a][i],
      0.015
    );
  cylinder(group, 0.11, 0.13, [-2.12, 0.84, 1.9], 0xded8c6);
  // Standing lamp and a timber console with biomaterial objects near the open hall.
  cylinder(group, 0.18, 0.045, [-5.42, 0.23, 2.78], 0x938a70);
  cylinder(group, 0.025, 1.7, [-5.42, 1.08, 2.78], 0x938a70);
  mesh(
    group,
    new THREE.CylinderGeometry(0.22, 0.34, 0.44, 24, 1, false),
    0xd6ceb5,
    [-5.42, 1.95, 2.78]
  );
  box(group, [0.56, 0.65, 1.48], [-0.59, 0.55, 1.52], oak, 0.04);
  box(group, [0.64, 0.1, 1.56], [-0.59, 0.93, 1.52], 0xc4ae89, 0.035);
  for (let i = 0; i < 4; i++)
    box(
      group,
      [0.23, 0.36, 0.09],
      [-0.34, 0.55, 1.06 + i * 0.16],
      [0x7d9a8c, 0xc5ad84, 0x9aa7ad, 0xc18f79][i],
      0.01
    );
  plant(group, [-0.58, 1.01, 1.89], 0.33);
}
function box(group: THREE.Group, size: Point, position: Point, color: number, radius = 0): Solid {
  return mesh(
    group,
    radius
      ? new RoundedBoxGeometry(...size, 2, Math.min(radius, Math.min(...size) * 0.49))
      : new THREE.BoxGeometry(...size),
    color,
    position
  );
}
function bottle(
  group: THREE.Group,
  position: Point,
  radius: number,
  height: number,
  color: number,
  jar = false
): void {
  const [x, y, z] = position;
  cylinder(group, radius, height, [x, y + height / 2, z], color);
  cylinder(group, jar ? radius * 1.03 : radius * 0.48, 0.07, [x, y + height + 0.025, z], 0xded8bf);
  box(
    group,
    [radius * 1.3, height * 0.37, 0.018],
    [x, y + height * 0.5, z + radius],
    0xe5dfcb,
    0.01
  );
}
function windowFrame(group: THREE.Group, position: Point, width: number, height: number): void {
  const [x, y, z] = position;
  box(group, [width, height, 0.04], [x, y, z], 0x809c9b, 0.015);
  for (const offset of [-width / 2, 0, width / 2])
    box(group, [0.055, height + 0.1, 0.12], [x + offset, y, z + 0.05], 0xb9aa8c, 0.015);
  for (const offset of [-height / 2, height / 2])
    box(group, [width + 0.1, 0.055, 0.12], [x, y + offset, z + 0.05], 0xb9aa8c, 0.015);
  box(group, [width + 0.16, 0.08, 0.35], [x, y - height / 2, z + 0.13], 0xb9aa8c, 0.02);
}
function plant(group: THREE.Group, position: Point, scale: number): void {
  const [x, y, z] = position;
  mesh(group, new THREE.CylinderGeometry(scale * 0.32, scale * 0.23, scale * 0.58, 20), 0xb49073, [
    x,
    y + scale * 0.3,
    z,
  ]);
  for (let i = 0; i < 6; i++) {
    const angle = i * 2.4;
    const leaf = sphere(
      group,
      scale * 0.43,
      [0.5, 1, 0.32],
      [
        x + Math.cos(angle) * scale * 0.22,
        y + scale * (0.8 + (i % 2) * 0.2),
        z + Math.sin(angle) * scale * 0.22,
      ],
      i % 2 ? 0x829b68 : 0x607e64
    );
    leaf.rotation.z = Math.cos(angle) * 0.45;
    leaf.rotation.x = Math.sin(angle) * 0.45;
  }
}
function shrub(group: THREE.Group, position: Point, radius: number): void {
  sphere(group, radius, [0.85, 0.85, 1.25], position, 0x758d62);
  sphere(
    group,
    radius * 0.65,
    [1, 1, 1],
    [position[0] + 0.12, position[1] + radius * 0.65, position[2] - 0.08],
    0x8da477
  );
}
function planter(group: THREE.Group, position: Point, width: number): void {
  const [x, y, z] = position;
  box(group, [width, 0.24, 0.49], [x, y, z], 0x9a886c, 0.05);
  for (let i = 0; i < 4; i++)
    shrub(group, [x - width * 0.35 + i * width * 0.23, y + 0.22, z], 0.19);
}

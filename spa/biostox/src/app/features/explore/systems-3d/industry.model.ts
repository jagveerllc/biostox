import * as THREE from 'three';
import { box, cylinder, mesh, ring, tube, type ModelParts, type Point } from './shapes';

const palette = {
  pavement: 0x35464b,
  concrete: 0x718382,
  wall: 0xa6b3aa,
  trim: 0xd4d3bd,
  glass: 0x407b88,
  steel: 0x9cacaa,
  dark: 0x344e53,
  fuel: 0xe5ac59,
  material: 0x5bbba3,
  textile: 0xba98d7,
  chemical: 0x75b6d5,
};

/** An original, illustrative industrial campus. It depicts application areas, not an operating site. */
export function buildIndustryModel({ root, groups, anchors }: ModelParts): void {
  const fuels = groups.get('industry-fuels')!;
  const materials = groups.get('industry-materials')!;
  const textiles = groups.get('industry-textiles')!;
  const chemicals = groups.get('industry-chemicals')!;

  // Four working areas sit on a single site, connected by a service lane and pipe bridge.
  box(root, [14, 0.3, 9], [0, -0.23, 0], 0x26393e);
  box(root, [13.85, 0.1, 8.85], [0, -0.04, 0], 0x617573);
  box(root, [13.4, 0.025, 1.05], [0, 0.03, 0], palette.pavement);
  box(root, [1.05, 0.025, 8.45], [0, 0.035, 0], palette.pavement);
  for (let x = -6.1; x < 6.4; x += 1.1) box(root, [0.45, 0.008, 0.035], [x, 0.052, 0], 0xb0b99f);
  for (const x of [-6.55, 6.55]) {
    box(root, [0.3, 0.08, 7.9], [x, 0.07, 0], 0x87917a);
    for (const z of [-3.4, -1.65, 1.45, 3.3]) tree(root, x, z);
  }
  for (const z of [-4.05, 4.05]) {
    box(root, [12.4, 0.07, 0.35], [0, 0.065, z], 0x87917a);
    for (const x of [-4.8, -2.5, 2.5, 4.8]) shrub(root, x, z);
  }
  for (const x of [-5.9, -1.2, 1.2, 5.9]) {
    cylinder(root, 0.028, 2.3, [x, 1.2, -0.58], palette.dark);
    box(root, [0.33, 0.065, 0.12], [x + 0.12, 2.36, -0.58], palette.trim);
  }
  // One shared utility bridge spans the lane; it remains context when a sector is selected.
  for (const x of [-1.05, 1.05]) {
    for (const z of [-0.7, 0.7]) box(root, [0.055, 2.7, 0.055], [x, 1.4, z], palette.dark);
    box(root, [0.11, 0.1, 1.5], [x, 2.78, 0], palette.steel);
  }
  for (const z of [-0.23, 0, 0.23])
    tube(
      root,
      [
        [-1.9, 2.86, z],
        [0, 2.86, z],
        [1.9, 2.86, z],
      ],
      0.055,
      palette.steel
    );

  buildFuelYard(fuels);
  buildMaterialsWorkshop(materials);
  buildTextileMill(textiles);
  buildBiochemicalsLab(chemicals);

  anchors.set('industry-fuels', new THREE.Vector3(-4.4, 3.65, -2.15));
  anchors.set('industry-materials', new THREE.Vector3(-4.2, 1.65, 2.75));
  anchors.set('industry-textiles', new THREE.Vector3(3.8, 2.8, 2.3));
  anchors.set('industry-chemicals', new THREE.Vector3(3.65, 3.25, -2.65));
}

function buildFuelYard(group: THREE.Group): void {
  box(group, [5.1, 0.1, 3.05], [-3.7, 0.1, -2.25], palette.concrete);
  for (const x of [-5.15, -3.3]) {
    cylinder(group, 0.78, 2.05, [x, 1.22, -2.45], palette.steel, 0.42);
    const cap = mesh(
      group,
      new THREE.SphereGeometry(0.78, 28, 12, 0, Math.PI * 2, 0, Math.PI / 2),
      palette.trim,
      [x, 2.24, -2.45]
    );
    cap.scale.y = 0.24;
    cylinder(group, 0.81, 0.1, [x, 0.23, -2.45], palette.dark, 0.3);
    for (const y of [0.55, 1.88]) ring(group, 0.785, 0.028, [x, y, -2.45], palette.fuel);
    cylinder(group, 0.095, 0.2, [x, 2.48, -2.45], palette.dark, 0.35);
    // External ladder and roof rail give the storage vessels an architectural scale.
    for (const dx of [-0.16, 0.16])
      cylinder(group, 0.022, 2.3, [x + dx, 1.45, -1.64], palette.dark, 0.4);
    for (let i = 0; i < 8; i++)
      box(group, [0.34, 0.025, 0.04], [x, 0.45 + i * 0.27, -1.64], palette.trim);
    tube(
      group,
      [
        [x, 0.48, -1.7],
        [x, 0.48, -1.25],
        [-2, 0.48, -1.25],
      ],
      0.065,
      palette.fuel
    );
  }
  cylinder(group, 0.38, 3.05, [-1.85, 1.78, -2.8], palette.steel, 0.5);
  ring(group, 0.4, 0.035, [-1.85, 2.85, -2.8], palette.fuel);
  const top = mesh(group, new THREE.ConeGeometry(0.38, 0.4, 32), palette.trim, [-1.85, 3.5, -2.8]);
  top.material.metalness = 0.35;
  tube(
    group,
    [
      [-1.85, 3.1, -2.8],
      [-1.45, 3.1, -2.8],
      [-1.45, 0.52, -1.25],
      [-2, 0.52, -1.25],
    ],
    0.065,
    palette.steel
  );
  // Loading pump: compact cabinet, flexible hose and a simple delivery vehicle.
  box(group, [0.48, 0.85, 0.36], [-2.5, 0.58, -0.98], palette.fuel);
  box(group, [0.3, 0.2, 0.02], [-2.5, 0.79, -0.79], palette.dark);
  tube(
    group,
    [
      [-2.26, 0.8, -0.98],
      [-2.07, 0.5, -0.8],
      [-2.05, 0.25, -0.8],
      [-2.22, 0.47, -0.98],
    ],
    0.027,
    palette.dark
  );
  box(group, [1.2, 0.15, 0.52], [-4.7, 0.3, -0.92], palette.dark);
  box(group, [0.4, 0.5, 0.53], [-4.12, 0.6, -0.92], palette.fuel);
  box(group, [0.03, 0.22, 0.42], [-3.91, 0.7, -0.92], palette.glass);
  const tanker = cylinder(group, 0.28, 0.95, [-4.85, 0.62, -0.92], palette.trim, 0.25);
  tanker.rotation.z = Math.PI / 2;
  for (const x of [-5.15, -4.17])
    for (const z of [-1.2, -0.64]) {
      const wheel = cylinder(group, 0.14, 0.09, [x, 0.27, z], 0x263338);
      wheel.rotation.x = Math.PI / 2;
    }
}

function buildMaterialsWorkshop(group: THREE.Group): void {
  box(group, [5.15, 0.12, 3.05], [-3.75, 0.12, 2.25], palette.concrete);
  box(group, [4.9, 1.6, 0.13], [-3.75, 0.98, 0.88], palette.wall);
  box(group, [4.92, 0.12, 1.05], [-3.75, 1.86, 1.27], palette.material);
  for (const x of [-6.1, -1.4]) box(group, [0.1, 1.75, 0.1], [x, 0.99, 1.72], palette.dark);
  for (let i = 0; i < 6; i++)
    box(group, [0.64, 0.5, 0.02], [-5.73 + i * 0.79, 1.33, 0.955], palette.glass);
  // Open-front fabrication bay: hopper, extrusion barrel, cooling belt and stacked panels.
  box(group, [1.1, 0.65, 0.85], [-5.3, 0.61, 2], palette.material);
  const hopper = mesh(
    group,
    new THREE.CylinderGeometry(0.42, 0.16, 0.48, 24),
    palette.trim,
    [-5.3, 1.15, 2]
  );
  hopper.material.metalness = 0.25;
  const barrel = cylinder(group, 0.18, 1.2, [-4.38, 0.71, 2], palette.steel, 0.5);
  barrel.rotation.z = Math.PI / 2;
  for (const x of [-4.7, -4.4, -4.1]) {
    const collar = cylinder(group, 0.22, 0.1, [x, 0.71, 2], palette.dark, 0.3);
    collar.rotation.z = Math.PI / 2;
  }
  box(group, [2.0, 0.15, 0.8], [-2.9, 0.55, 2], palette.dark);
  for (let i = 0; i < 8; i++) {
    const roller = cylinder(group, 0.075, 0.72, [-3.72 + i * 0.23, 0.66, 2], palette.steel, 0.4);
    roller.rotation.x = Math.PI / 2;
  }
  box(group, [1.7, 0.035, 0.52], [-2.95, 0.75, 2], 0xb3caa9);
  for (const x of [-3.7, -2.05])
    for (const z of [1.7, 2.3]) box(group, [0.055, 0.5, 0.055], [x, 0.31, z], palette.dark);
  for (let i = 0; i < 5; i++)
    box(group, [1.2, 0.065, 0.85], [-2.2, 0.25 + i * 0.09, 3.15], i % 2 ? 0x8fa591 : 0xc5c5a3);
  // Freestanding shaped samples distinguish material outputs from processing vessels.
  box(group, [1.6, 0.12, 0.55], [-4.75, 0.27, 3.25], palette.dark);
  for (let i = 0; i < 4; i++) {
    const sheet = box(
      group,
      [0.27, 0.75 + i * 0.1, 0.055],
      [-5.3 + i * 0.36, 0.7 + i * 0.05, 3.25],
      [0x9bb6a0, 0xc2b38f, 0x74968e, 0xd3ccb3][i]
    );
    sheet.rotation.z = -0.12;
  }
}

function buildTextileMill(group: THREE.Group): void {
  box(group, [5.15, 0.12, 3.05], [3.75, 0.12, 2.25], palette.concrete);
  box(group, [5, 1.55, 0.13], [3.75, 0.95, 0.86], palette.wall);
  box(group, [0.12, 1.55, 2.85], [1.28, 0.95, 2.25], palette.wall);
  // Three north-light roof bays are a recognizable mill silhouette, leaving the floor exposed.
  for (let i = 0; i < 3; i++) {
    const x = 2.1 + i * 1.6;
    const roof = box(group, [1.64, 0.08, 1.2], [x, 2.05, 1.37], palette.textile);
    roof.rotation.z = -0.17;
    box(group, [0.06, 0.43, 1.12], [x + 0.8, 1.9, 1.37], palette.glass);
    for (const dx of [-0.62, 0, 0.62])
      box(group, [0.035, 0.035, 1.14], [x + dx, 2.06 - dx * 0.17, 1.37], palette.trim);
  }
  // Exposed loom with a broad ribbon of fabric and a visible bank of warp threads.
  box(group, [2.15, 0.28, 1.25], [3.1, 0.4, 2.35], palette.dark);
  for (const x of [2.08, 4.12]) box(group, [0.1, 1.05, 1.15], [x, 0.94, 2.35], palette.textile);
  for (const z of [1.84, 2.9]) {
    const beam = cylinder(group, 0.14, 1.9, [3.1, 1.06, z], palette.steel, 0.3);
    beam.rotation.z = Math.PI / 2;
  }
  box(group, [1.75, 0.035, 0.7], [3.1, 1.1, 2.55], 0xc9afbb);
  for (let i = 0; i < 18; i++)
    box(group, [0.013, 0.015, 0.44], [2.25 + i * 0.1, 1.105, 1.99], palette.trim);
  const cloth = new THREE.PlaneGeometry(1.75, 0.95, 1, 14);
  const positions = cloth.attributes['position'];
  for (let i = 0; i < positions.count; i++) {
    const distance = (positions.getY(i) + 0.475) / 0.95;
    positions.setY(i, 1.07 - 0.76 * distance);
    positions.setZ(i, 2.87 + 0.15 * Math.sin(distance * Math.PI));
    positions.setX(i, positions.getX(i) + 3.1);
  }
  cloth.computeVertexNormals();
  const hanging = mesh(group, cloth, 0xc9afbb);
  hanging.material.side = THREE.DoubleSide;
  // Standing and horizontal rolls make the textile output legible from several angles.
  for (let i = 0; i < 3; i++) {
    const x = 5 + i * 0.4;
    cylinder(
      group,
      0.17,
      1 + i * 0.12,
      [x, 0.73 + i * 0.06, 2.55],
      [0x9b8da6, 0xcbb6b5, 0x99aca0][i]
    );
    cylinder(group, 0.045, 1.1 + i * 0.12, [x, 0.73 + i * 0.06, 2.55], palette.trim);
  }
  box(group, [1.35, 0.1, 0.6], [5.2, 0.27, 3.3], palette.dark);
  for (let i = 0; i < 3; i++) {
    const roll = cylinder(
      group,
      0.16,
      1.15,
      [5.2, 0.46 + (i === 2 ? 0.27 : 0), 3.2 + (i % 2) * 0.32],
      i === 1 ? 0xb4c3a7 : palette.textile
    );
    roll.rotation.z = Math.PI / 2;
  }
}

function buildBiochemicalsLab(group: THREE.Group): void {
  box(group, [5.15, 0.12, 3.05], [3.75, 0.12, -2.25], palette.concrete);
  box(group, [4.95, 1.85, 0.13], [3.75, 1.1, -3.65], palette.wall);
  box(group, [0.12, 1.85, 2.85], [1.28, 1.1, -2.25], palette.wall);
  box(group, [4.95, 0.13, 1.0], [3.75, 2.09, -3.2], palette.chemical);
  for (let i = 0; i < 6; i++)
    box(group, [0.65, 0.6, 0.02], [1.8 + i * 0.79, 1.52, -3.57], palette.glass);
  // Roof service unit and louvres, behind the exposed biochemical processing bay.
  box(group, [1.1, 0.35, 0.65], [2.4, 2.33, -3.13], palette.dark);
  for (let i = 0; i < 6; i++)
    box(group, [0.07, 0.035, 0.56], [1.97 + i * 0.17, 2.52, -3.13], palette.steel);
  for (const [x, radius, height] of [
    [2.25, 0.4, 1.7],
    [3.5, 0.54, 2.2],
  ]) {
    cylinder(group, radius, height, [x, height / 2 + 0.45, -2.35], palette.steel, 0.5);
    const dome = mesh(group, new THREE.SphereGeometry(radius, 28, 12), palette.trim, [
      x,
      height + 0.43,
      -2.35,
    ]);
    dome.scale.y = 0.33;
    for (const y of [0.65, height + 0.27])
      ring(group, radius + 0.02, 0.035, [x, y, -2.35], palette.chemical);
    cylinder(group, 0.095, 0.25, [x, height + 0.68, -2.35], palette.dark, 0.5);
    for (const dx of [-radius * 0.7, radius * 0.7])
      box(group, [0.06, 0.45, 0.06], [x + dx, 0.4, -2.35], palette.dark);
  }
  tube(
    group,
    [
      [2.25, 2.43, -2.35],
      [2.25, 2.85, -2.35],
      [3.5, 2.85, -2.35],
      [3.5, 2.7, -2.35],
    ],
    0.05,
    palette.chemical
  );
  tube(
    group,
    [
      [3.5, 0.75, -2.35],
      [4.1, 0.75, -2.35],
      [4.35, 1.15, -2.35],
      [4.8, 1.15, -2.35],
    ],
    0.065,
    palette.chemical
  );
  // Chemistry bench: fume enclosure, small reagent vessels and a rack of packaged outputs.
  box(group, [1.5, 0.7, 0.85], [5.15, 0.6, -2.5], palette.dark);
  box(group, [1.6, 0.09, 0.95], [5.15, 1, -2.5], palette.trim);
  box(group, [1.6, 0.12, 0.92], [5.15, 1.92, -2.5], palette.chemical);
  for (const x of [4.4, 5.9]) box(group, [0.045, 0.9, 0.045], [x, 1.47, -2.94], palette.dark);
  for (let i = 0; i < 3; i++) {
    cylinder(group, 0.11, 0.26, [4.65 + i * 0.38, 1.18, -2.42], [0x8aa68e, 0xd0b98e, 0x89b4c5][i]);
    cylinder(group, 0.045, 0.15, [4.65 + i * 0.38, 1.38, -2.42], palette.trim);
  }
  box(group, [2.5, 0.12, 0.58], [4.25, 0.28, -1.05], palette.dark);
  for (let i = 0; i < 5; i++) {
    cylinder(group, 0.16, 0.47, [3.25 + i * 0.48, 0.58, -1.05], palette.chemical);
    cylinder(group, 0.11, 0.06, [3.25 + i * 0.48, 0.845, -1.05], palette.trim);
  }
}

function tree(group: THREE.Group, x: number, z: number): void {
  cylinder(group, 0.045, 0.6, [x, 0.4, z], 0x7c6e56);
  const crown = mesh(group, new THREE.IcosahedronGeometry(0.37, 1), 0x6d8b67, [x, 0.91, z]);
  crown.scale.set(0.85, 1.2, 0.85);
}

function shrub(group: THREE.Group, x: number, z: number): void {
  const plant = mesh(group, new THREE.IcosahedronGeometry(0.27, 1), 0x94a575, [x, 0.25, z]);
  plant.scale.set(1.6, 0.62, 0.85);
}

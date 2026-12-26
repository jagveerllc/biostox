import * as THREE from 'three';
import { box, cylinder, mesh, sphere, tube, type ModelParts, type Point } from './shapes';

const colors = {
  white: 0xd2dad4,
  counter: 0x334b61,
  cabinet: 0x9bbaca,
  dark: 0x344b54,
  metal: 0x9eb5b6,
  teal: 0x48baa9,
  blue: 0x51a0d0,
  violet: 0xaa8adc,
  amber: 0xe5ab57,
};

/** An original research-laboratory cutaway. Equipment illustrates research areas, not a facility. */
export function buildLaboratoryModel({ root, groups, anchors }: ModelParts): void {
  box(root, [14, 0.3, 9], [0, -0.22, 0], 0x354a50);
  box(root, [13.8, 0.1, 8.8], [0, -0.02, 0], 0x91a6a4);
  // Light floor tiles and an open circulation cross connect the four work areas.
  for (let x = -6.5; x <= 6.5; x += 1) box(root, [0.015, 0.008, 8.4], [x, 0.035, 0], 0xaebbb3);
  for (let z = -4; z <= 4; z += 1) box(root, [13.5, 0.008, 0.015], [0, 0.035, z], 0xaebbb3);
  box(root, [1.2, 0.012, 8.4], [0, 0.045, 0], 0xb8c5b9);
  box(root, [13.5, 0.012, 1.05], [0, 0.05, 0], 0xb8c5b9);
  for (const x of [-0.65, 0.65]) box(root, [0.035, 0.014, 8.4], [x, 0.06, 0], colors.teal);

  // Only the rear wall is full height; low side walls keep every workstation visible.
  box(root, [13.7, 0.9, 0.14], [0, 0.5, -4.25], colors.white);
  box(root, [13.7, 0.2, 0.18], [0, 2.77, -4.25], colors.white);
  for (let i = 0; i < 6; i++) {
    const x = -5.62 + i * 2.25;
    box(root, [2.1, 1.65, 0.045], [x, 1.85, -4.25], 0x477389);
    box(root, [0.065, 1.8, 0.12], [x - 1.09, 1.85, -4.17], colors.white);
    box(root, [2.14, 0.045, 0.08], [x, 1.8, -4.17], colors.white);
  }
  for (const x of [-6.8, 6.8]) {
    box(root, [0.15, 0.62, 8.5], [x, 0.36, 0], colors.white);
    box(root, [0.2, 0.07, 8.5], [x, 0.7, 0], colors.counter);
    box(root, [0.2, 2.6, 0.2], [x, 1.35, -4.2], colors.white);
  }
  // Shared service spine, floor-level thresholds and wall-mounted lighting.
  for (const x of [-3.6, 3.6]) {
    box(root, [4.9, 0.08, 0.15], [x, 2.59, -4.05], colors.counter);
    box(root, [4.7, 0.025, 0.18], [x, 2.53, -4.02], 0xfff8d1);
    box(root, [4.9, 0.07, 0.13], [x, 0.78, -4.02], colors.teal);
  }
  for (const x of [-6.1, 6.1]) {
    cylinder(root, 0.24, 0.45, [x, 0.3, 3.85], colors.counter);
    for (let i = 0; i < 5; i++) {
      const leaf = sphere(root, 1, [0.12, 0.48, 0.07], [x, 0.84, 3.85], 0x7e9b75);
      leaf.rotation.z = (i - 2) * 0.29;
      leaf.rotation.y = i * 1.8;
    }
  }

  wetBench(groups.get('lab-benches')!);
  sequencing(groups.get('lab-sequencing')!);
  automation(groups.get('lab-automation')!);
  microscopy(groups.get('lab-microscopy')!);
  anchors.set('lab-benches', new THREE.Vector3(-4.1, 2.9, -2.6));
  anchors.set('lab-sequencing', new THREE.Vector3(3.8, 2.8, -2.3));
  anchors.set('lab-automation', new THREE.Vector3(-3.8, 2.85, 2.2));
  anchors.set('lab-microscopy', new THREE.Vector3(3.75, 2.5, 2.65));
}

function wetBench(group: THREE.Group): void {
  bench(group, [-3.65, 0, -2.8], 5.2, 1.45, colors.cabinet);
  // Open-front extraction hood, with the sash lifted above the work surface.
  box(group, [1.85, 1.35, 0.1], [-5, 1.88, -3.43], colors.white);
  for (const x of [-5.88, -4.12]) box(group, [0.1, 1.35, 1.2], [x, 1.88, -2.88], colors.white);
  box(group, [1.96, 0.2, 1.35], [-5, 2.6, -2.88], colors.teal);
  box(group, [1.7, 0.28, 0.045], [-5, 2.3, -2.21], 0x89b6bd);
  box(group, [1.75, 0.045, 0.06], [-5, 2.15, -2.2], colors.counter);
  for (let i = 0; i < 9; i++)
    box(group, [0.1, 0.025, 0.35], [-5.7 + i * 0.18, 2.72, -2.94], colors.dark);
  flask(group, [-5.35, 1.14, -2.7], 0x91b9a4, 0.85);
  flask(group, [-4.7, 1.14, -2.7], colors.amber, 1.05);
  // Recessed sink and arched tap, placed beside the hood.
  box(group, [0.94, 0.05, 0.75], [-3.24, 1.155, -2.75], colors.metal, 0.4);
  box(group, [0.76, 0.055, 0.58], [-3.24, 1.18, -2.75], colors.dark);
  box(group, [0.62, 0.025, 0.44], [-3.24, 1.215, -2.75], 0x78989c);
  tube(
    group,
    [
      [-3.24, 1.2, -3.18],
      [-3.24, 1.64, -3.18],
      [-3.24, 1.72, -2.95],
      [-3.24, 1.58, -2.84],
    ],
    0.037,
    colors.metal,
    0.4
  );
  cylinder(group, 0.055, 0.15, [-2.96, 1.25, -3.17], colors.teal);
  // Pipette rack: a row of handheld tools, tip boxes and reagent bottles.
  box(group, [0.95, 0.075, 0.48], [-1.98, 1.2, -2.7], colors.teal);
  for (const x of [-2.38, -1.58])
    rod(group, [x, 1.23, -2.83], [x, 1.83, -2.83], 0.025, colors.dark);
  box(group, [0.95, 0.06, 0.18], [-1.98, 1.81, -2.83], colors.white);
  for (let i = 0; i < 4; i++) {
    const x = -2.31 + i * 0.22;
    rod(group, [x, 1.4, -2.66], [x, 1.84, -2.78], 0.045, colors.white);
    rod(group, [x, 1.24, -2.62], [x, 1.4, -2.66], 0.013, colors.metal, 0.4);
    cylinder(group, 0.05, 0.05, [x, 1.88, -2.79], i % 2 ? colors.blue : colors.teal);
  }
  box(group, [0.45, 0.2, 0.4], [-1.9, 1.27, -2.13], colors.blue);
  bottle(group, [-3.85, 1.15, -3.04], colors.amber, 0.7);
  bottle(group, [-3.53, 1.15, -3.04], colors.teal, 0.65);
  stool(group, -3.5, -1.35, colors.teal);
}

function sequencing(group: THREE.Group): void {
  bench(group, [3.65, 0, -2.65], 5.15, 1.75, 0xa5b8c3);
  // Benchtop sequencer, with a dark optical hood and exposed cartridge-loading drawer.
  box(group, [2.15, 1.15, 1.3], [2.55, 1.77, -2.77], colors.white);
  box(group, [1.92, 0.23, 1.15], [2.55, 2.45, -2.81], colors.blue);
  box(group, [1.68, 0.65, 0.035], [2.55, 1.9, -2.1], colors.dark);
  box(group, [1.5, 0.06, 0.65], [2.55, 1.52, -1.84], colors.metal, 0.4);
  for (let i = 0; i < 5; i++) {
    const x = 1.98 + i * 0.29;
    box(group, [0.19, 0.25, 0.32], [x, 1.67, -1.76], i % 2 ? 0xa2c9bd : colors.blue);
    box(group, [0.14, 0.025, 0.25], [x, 1.81, -1.76], colors.white);
  }
  for (let i = 0; i < 5; i++)
    box(group, [0.06, 0.3, 0.02], [3.26 + i * 0.06, 1.3, -2.09], colors.counter);
  cylinder(group, 0.045, 0.025, [1.68, 2.37, -2.76], colors.teal);
  monitor(group, [4.7, 1.17, -2.89], 1.2, colors.blue);
  box(group, [1, 0.045, 0.38], [4.7, 1.21, -2.04], colors.counter);
  for (let i = 0; i < 7; i++)
    box(group, [0.1, 0.012, 0.24], [4.32 + i * 0.125, 1.24, -2.04], colors.metal, 0.4);
  sampleRack(group, [5.45, 1.18, -3.15], 3, 3, colors.violet);
  stool(group, 4.5, -1.15, colors.blue);
}

function automation(group: THREE.Group): void {
  // Open liquid-handling workcell: deck, raised rails and an eight-channel pipette head.
  box(group, [4.65, 0.63, 2.65], [-3.7, 0.47, 2.33], colors.white);
  box(group, [4.72, 0.12, 2.72], [-3.7, 0.85, 2.33], colors.dark);
  box(group, [4.35, 0.055, 2.4], [-3.7, 0.94, 2.33], colors.metal, 0.4);
  for (const x of [-5.85, -1.55])
    for (const z of [1.16, 3.48]) box(group, [0.085, 1.85, 0.085], [x, 1.82, z], colors.counter);
  for (const x of [-5.85, -1.55])
    box(group, [0.15, 0.15, 2.55], [x, 2.71, 2.33], colors.metal, 0.4);
  box(group, [4.4, 0.22, 0.3], [-3.7, 2.64, 2.35], colors.violet);
  box(group, [0.72, 0.28, 0.48], [-3.65, 2.41, 2.35], colors.white);
  box(group, [0.65, 0.55, 0.37], [-3.65, 2.02, 2.35], colors.counter);
  for (let i = 0; i < 8; i++)
    cylinder(group, 0.018, 0.4, [-3.92 + i * 0.078, 1.56, 2.35], colors.metal, 0.4);
  for (const [x, z, color] of [
    [-4.9, 1.65, colors.blue],
    [-3.65, 2.35, colors.violet],
    [-2.35, 1.65, colors.teal],
  ])
    plate(group, [x, 0.99, z], color);
  sampleRack(group, [-4.9, 0.99, 2.95], 4, 3, colors.amber);
  box(group, [0.85, 0.4, 0.65], [-2.35, 1.2, 2.95], colors.white);
  for (let i = 0; i < 5; i++)
    box(
      group,
      [0.68, 0.015, 0.48],
      [-2.35, 1.39 + i * 0.06, 2.95],
      i % 2 ? colors.violet : colors.metal,
      0.4
    );
  // Local control display is attached to the enclosure instead of floating in space.
  rod(group, [-1.45, 1.03, 2.9], [-1.18, 1.46, 2.9], 0.05, colors.counter);
  const control = box(group, [0.12, 0.5, 0.65], [-1.13, 1.63, 2.9], colors.dark);
  control.rotation.z = -0.15;
  const screen = box(group, [0.014, 0.36, 0.49], [-1.05, 1.64, 2.9], colors.violet);
  screen.rotation.z = -0.15;
}

function microscopy(group: THREE.Group): void {
  bench(group, [3.7, 0, 2.3], 5.1, 2.5, 0xaeb9aa);
  opticalMicroscope(group, [2.1, 1.18, 2.6]);
  // Enclosed imaging station complements the recognizable optical microscope.
  box(group, [1.35, 1.25, 1.35], [4.5, 1.83, 2.62], colors.white);
  box(group, [1.16, 0.11, 1.18], [4.5, 2.51, 2.62], colors.teal);
  box(group, [0.92, 0.66, 0.025], [4.5, 1.97, 3.31], colors.dark);
  box(group, [0.69, 0.4, 0.02], [4.5, 2.01, 3.33], 0x6c939a);
  box(group, [0.14, 0.42, 0.06], [5.05, 1.94, 3.32], colors.metal, 0.4);
  box(group, [0.67, 0.08, 0.38], [4.5, 1.43, 3.38], colors.counter);
  monitor(group, [5.55, 1.18, 1.62], 0.85, colors.teal);
  // A simple specimen mosaic conveys an imaging screen, without fabricated results or labels.
  for (let i = 0; i < 5; i++)
    sphere(
      group,
      1,
      [0.035, 0.05, 0.012],
      [5.28 + i * 0.125, 2.07 + (i % 2) * 0.12, 1.66],
      i % 2 ? colors.amber : colors.teal
    );
  for (let i = 0; i < 3; i++) {
    cylinder(group, 0.16, 0.035, [3.12, 1.215 + i * 0.045, 2.84], colors.teal);
    cylinder(group, 0.17, 0.018, [3.12, 1.24 + i * 0.045, 2.84], colors.white);
  }
  box(group, [0.75, 0.09, 0.45], [3.15, 1.24, 1.78], colors.violet);
  for (let i = 0; i < 5; i++)
    box(group, [0.055, 0.02, 0.3], [2.88 + i * 0.13, 1.3, 1.78], colors.white);
}

function opticalMicroscope(group: THREE.Group, origin: Point): void {
  const scope = new THREE.Group();
  scope.position.set(...origin);
  group.add(scope);
  sphere(scope, 1, [0.63, 0.1, 0.43], [0, 0.1, 0], colors.white);
  box(scope, [0.22, 0.8, 0.24], [0.35, 0.56, -0.17], colors.white);
  rod(scope, [0.35, 0.84, -0.17], [-0.12, 1.3, -0.05], 0.13, colors.white);
  box(scope, [0.74, 0.065, 0.57], [-0.15, 0.54, 0.08], colors.dark);
  box(scope, [0.36, 0.015, 0.14], [-0.15, 0.582, 0.08], colors.teal);
  cylinder(scope, 0.18, 0.08, [-0.15, 1.01, 0.05], colors.counter);
  for (let i = 0; i < 3; i++) {
    const angle = (i * Math.PI * 2) / 3;
    cylinder(
      scope,
      0.045,
      0.22,
      [-0.15 + Math.cos(angle) * 0.115, 0.86, 0.05 + Math.sin(angle) * 0.115],
      colors.metal,
      0.4
    );
  }
  for (const x of [-0.31, -0.06]) {
    rod(scope, [x, 1.18, -0.02], [x - 0.1, 1.5, 0.19], 0.07, colors.white);
    rod(scope, [x - 0.1, 1.5, 0.19], [x - 0.15, 1.62, 0.28], 0.085, colors.dark);
  }
  for (const x of [0.2, 0.5]) {
    const knob = cylinder(scope, 0.105, 0.075, [x, 0.64, -0.14], colors.dark);
    knob.rotation.z = Math.PI / 2;
  }
  cylinder(scope, 0.1, 0.12, [-0.15, 0.26, 0.08], colors.metal, 0.4);
}

function bench(
  group: THREE.Group,
  origin: Point,
  width: number,
  depth: number,
  color: number
): void {
  const [x, y, z] = origin;
  box(group, [width - 0.15, 0.82, depth - 0.12], [x, y + 0.64, z], color);
  box(group, [width, 0.1, depth], [x, y + 1.1, z], colors.counter);
  box(group, [width - 0.25, 0.14, depth - 0.26], [x, y + 0.18, z], colors.dark);
  const doors = Math.ceil(width / 0.85);
  for (let i = 0; i < doors; i++) {
    const doorX = x - width / 2 + (i + 0.5) * (width / doors);
    box(
      group,
      [width / doors - 0.05, 0.69, 0.025],
      [doorX, y + 0.65, z + depth / 2 - 0.04],
      colors.white
    );
    box(group, [0.25, 0.035, 0.035], [doorX, y + 0.86, z + depth / 2 - 0.015], colors.metal, 0.4);
  }
}

function monitor(group: THREE.Group, origin: Point, width: number, accent: number): void {
  const [x, y, z] = origin;
  box(group, [width * 0.52, 0.035, 0.33], [x, y + 0.025, z], colors.counter);
  box(group, [0.07, 0.45, 0.08], [x, y + 0.25, z], colors.metal, 0.4);
  box(group, [width, 0.72, 0.065], [x, y + 0.77, z], colors.dark);
  box(group, [width - 0.09, 0.6, 0.014], [x, y + 0.77, z + 0.04], 0x48666f);
  box(group, [width - 0.18, 0.035, 0.015], [x, y + 0.97, z + 0.052], accent);
  for (let i = 0; i < 4; i++)
    box(
      group,
      [(width - 0.2) * (0.45 + i * 0.12), 0.025, 0.015],
      [x - ((width - 0.2) * (0.55 - i * 0.12)) / 2, y + 0.82 - i * 0.09, z + 0.052],
      colors.metal,
      0.4
    );
}

function plate(group: THREE.Group, origin: Point, color: number): void {
  const [x, y, z] = origin;
  box(group, [0.84, 0.075, 0.58], [x, y + 0.04, z], colors.white);
  for (let row = 0; row < 4; row++)
    for (let column = 0; column < 6; column++)
      cylinder(
        group,
        0.042,
        0.025,
        [x - 0.32 + column * 0.128, y + 0.09, z - 0.19 + row * 0.128],
        color
      );
}

function sampleRack(
  group: THREE.Group,
  origin: Point,
  columns: number,
  rows: number,
  color: number
): void {
  const [x, y, z] = origin;
  box(group, [columns * 0.17 + 0.06, 0.11, rows * 0.17 + 0.06], [x, y + 0.07, z], colors.white);
  for (let row = 0; row < rows; row++)
    for (let column = 0; column < columns; column++) {
      const px = x + (column - (columns - 1) / 2) * 0.17;
      const pz = z + (row - (rows - 1) / 2) * 0.17;
      cylinder(group, 0.049, 0.25, [px, y + 0.19, pz], color);
      cylinder(group, 0.055, 0.035, [px, y + 0.33, pz], colors.dark);
    }
}

function flask(group: THREE.Group, origin: Point, color: number, scale: number): void {
  const shape = new THREE.Group();
  shape.position.set(...origin);
  shape.scale.setScalar(scale);
  group.add(shape);
  mesh(shape, new THREE.CylinderGeometry(0.07, 0.19, 0.3, 24), color, [0, 0.16, 0]);
  cylinder(shape, 0.07, 0.18, [0, 0.4, 0], colors.white);
  cylinder(shape, 0.08, 0.025, [0, 0.5, 0], colors.metal, 0.4);
}

function bottle(group: THREE.Group, origin: Point, color: number, scale: number): void {
  const [x, y, z] = origin;
  cylinder(group, 0.13 * scale, 0.35 * scale, [x, y + 0.175 * scale, z], color);
  cylinder(group, 0.075 * scale, 0.08 * scale, [x, y + 0.39 * scale, z], colors.white);
}

function stool(group: THREE.Group, x: number, z: number, color: number): void {
  cylinder(group, 0.33, 0.1, [x, 0.73, z], color);
  cylinder(group, 0.045, 0.55, [x, 0.4, z], colors.metal, 0.4);
  for (let i = 0; i < 4; i++) {
    const angle = (i * Math.PI) / 2;
    rod(
      group,
      [x, 0.16, z],
      [x + Math.cos(angle) * 0.3, 0.12, z + Math.sin(angle) * 0.3],
      0.025,
      colors.dark
    );
  }
}

function rod(
  group: THREE.Group,
  from: Point,
  to: Point,
  radius: number,
  color: number,
  metalness = 0
): void {
  const start = new THREE.Vector3(...from),
    end = new THREE.Vector3(...to);
  const direction = end.clone().sub(start);
  const part = cylinder(
    group,
    radius,
    direction.length(),
    start.clone().add(end).multiplyScalar(0.5).toArray(),
    color,
    metalness
  );
  part.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), direction.normalize());
}

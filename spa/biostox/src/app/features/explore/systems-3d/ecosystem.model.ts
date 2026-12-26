import * as THREE from 'three';
import { buildEcosystemContext } from './ecosystem.context';
import { box, cylinder, mesh, sphere, tube, type ModelParts } from './shapes';

/** Soil and water in a cutaway, with the farm, clouds and mountains of the context around them. */
export function buildEcosystemModel(parts: ModelParts): void {
  const { root, groups, anchors } = parts;
  const soil = groups.get('soil')!;
  const water = groups.get('water')!;
  box(root, [12.25, 0.22, 7.25], [0, -2.7, 0], 0x233038);
  box(root, [12, 0.55, 7], [0, -2.32, 0], 0x4b5350);
  box(water, [12, 1.25, 7], [0, -1.42, 0], 0x217daa);
  box(water, [12.03, 0.04, 7.03], [0, -0.78, 0], 0x8ed4de);
  box(soil, [12, 1.4, 7], [0, -0.05, 0], 0x9b8768);
  box(soil, [12, 0.5, 7], [0, 0.9, 0], 0x635545);
  const width = 12,
    depth = 7,
    steps = 48;
  const terrain = new THREE.PlaneGeometry(width, depth, steps, steps);
  terrain.rotateX(-Math.PI / 2);
  const vertices = terrain.attributes['position'];
  const colors: number[] = [];
  for (let i = 0; i < vertices.count; i++) {
    const x = vertices.getX(i),
      z = vertices.getZ(i);
    const riverZ = -1.1 + 0.45 * Math.sin(x * 0.55);
    const channel = Math.exp(-Math.pow((z - riverZ) / 0.55, 2));
    const y = 1.22 + 0.17 * Math.sin(x * 0.45) * Math.cos(z * 0.8) - 0.22 * channel;
    vertices.setY(i, y);
    const tint = new THREE.Color().setRGB(
      0.18 + 0.09 * channel,
      0.42 + 0.055 * Math.sin(x + z),
      0.11 + 0.03 * channel
    );
    colors.push(tint.r, tint.g, tint.b);
  }
  terrain.setAttribute('color', new THREE.Float32BufferAttribute(colors, 3));
  terrain.computeVertexNormals();
  const surface = new THREE.Mesh(
    terrain,
    new THREE.MeshStandardMaterial({
      vertexColors: true,
      roughness: 0.95,
      side: THREE.DoubleSide,
    })
  );
  soil.add(surface);
  // A narrow surface-water strip follows the terrain channel; its area is purely illustrative.
  const riverGeometry = new THREE.BufferGeometry();
  const riverPositions: number[] = [];
  const riverIndices: number[] = [];
  for (let i = 0; i <= 64; i++) {
    const x = -6 + (12 * i) / 64;
    const z = -1.1 + 0.45 * Math.sin(x * 0.55);
    riverPositions.push(x, 1.15, z - 0.36, x, 1.15, z + 0.36);
    if (i < 64) {
      const a = i * 2;
      riverIndices.push(a, a + 2, a + 1, a + 1, a + 2, a + 3);
    }
  }
  riverGeometry.setAttribute('position', new THREE.Float32BufferAttribute(riverPositions, 3));
  riverGeometry.setIndex(riverIndices);
  riverGeometry.computeVertexNormals();
  mesh(water, riverGeometry, 0x27dafe, [0, 0, 0], 0.35).material.side = THREE.DoubleSide;
  // Sediment grains on the cut faces communicate water held in pore spaces, not a blue cavern.
  const grainGeometry = new THREE.IcosahedronGeometry(1, 1);
  const grainMaterial = new THREE.MeshStandardMaterial({ color: 0x9cbaa9, roughness: 0.95 });
  const grains = new THREE.InstancedMesh(grainGeometry, grainMaterial, 200);
  const matrix = new THREE.Matrix4(),
    quaternion = new THREE.Quaternion();
  for (let i = 0; i < 200; i++) {
    const x = -5.88 + 11.76 * noise(i * 3 + 1);
    const y = -1.98 + 1.12 * noise(i * 3 + 2);
    const scale = 0.035 + 0.055 * noise(i * 3 + 3);
    const position =
      i < 150
        ? new THREE.Vector3(x, y, 3.51)
        : new THREE.Vector3(6.01, y, -3.4 + 6.8 * noise(i + 7));
    matrix.compose(position, quaternion, new THREE.Vector3(scale * 1.5, scale, scale * 0.65));
    grains.setMatrixAt(i, matrix);
  }
  water.add(grains);
  // Irregular root systems exposed on the front cut plane.
  for (const x of [-4.4, -1.4, 2.1, 4.8]) {
    tube(
      soil,
      [
        [x, 1.2, 3.4],
        [x + 0.15, 0.7, 3.53],
        [x - 0.1, 0.2, 3.54],
        [x + 0.25, -0.45, 3.54],
      ],
      0.033,
      0xd2c09b
    );
    for (let i = 0; i < 5; i++) {
      const y = 0.85 - i * 0.23,
        direction = i % 2 ? -1 : 1;
      tube(
        soil,
        [
          [x, y, 3.54],
          [x + direction * 0.28, y - 0.1, 3.55],
          [x + direction * (0.5 + i * 0.06), y - 0.34, 3.55],
        ],
        0.016,
        0xc1b291
      );
    }
  }
  // Tree trunks and layered irregular crowns are context, all part of the terrestrial scope.
  for (const [x, z, scale] of [
    [-4.7, -2.7, 0.9],
    [-2.4, -2.7, 0.72],
    [1.5, 1.9, 1],
    [4.7, 0.1, 0.65],
  ]) {
    const tree = new THREE.Group();
    tree.position.set(x, 1.23, z);
    tree.scale.setScalar(scale);
    soil.add(tree);
    cylinder(tree, 0.085, 1.5, [0, 0.65, 0], 0x88735a);
    for (let i = 0; i < 5; i++) {
      const angle = i * 2.4;
      sphere(
        tree,
        0.62,
        [1, 1.25, 0.9],
        [Math.cos(angle) * 0.3, 1.55 + (i % 2) * 0.45, Math.sin(angle) * 0.3],
        i % 2 ? 0x78b153 : 0x409b54
      );
    }
  }
  for (let i = 0; i < 30; i++) {
    const x = -0.8 + 6.6 * noise(i + 15),
      z = 0.4 + 2.7 * noise(i + 46);
    const blade = mesh(soil, new THREE.ConeGeometry(0.045, 0.28 + noise(i) * 0.24, 5), 0x9bad6a, [
      x,
      1.4,
      z,
    ]);
    blade.rotation.z = (noise(i + 8) - 0.5) * 0.4;
  }
  // Strata on the exposed bedrock, and a datum frame for a carefully composed cutaway.
  for (let i = 0; i < 4; i++) {
    const y = -2.52 + i * 0.12;
    tube(
      root,
      [
        [-6, y, 3.51],
        [-2, y + 0.035, 3.51],
        [2, y - 0.03, 3.51],
        [6, y, 3.51],
      ],
      0.009,
      0x78817c
    );
  }
  anchors.set('soil', new THREE.Vector3(-3.5, 0.75, 3.7));
  anchors.set('water', new THREE.Vector3(3.3, -1.3, 3.7));
  buildEcosystemContext(parts);
}

/** Fixed placement noise keeps reference geometry deterministic across visits and screenshots. */
function noise(seed: number): number {
  const n = Math.sin(seed * 12.9898 + 78.233) * 43758.5453;
  return n - Math.floor(n);
}

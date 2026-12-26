import * as THREE from 'three';
import { CELL } from './cell.lens';

/** Authored, conceptual mammalian-cell geometry. Positions and quantities are illustrative. */
export function buildCellModel() {
  const root = new THREE.Group();
  const parts = new Map<string, THREE.Group>();
  const focuses = new Map<string, THREE.Object3D>();
  const anchors = new Map<string, THREE.Vector3>([
    ['cell-genome', new THREE.Vector3(-0.7, 0.4, 1.02)],
    ['cell-boundary', membraneEdge((7 * Math.PI) / 8, 0.06)],
    ['cell-rna', new THREE.Vector3(-0.55, -1.33, 0.75)],
    ['cell-trafficking', new THREE.Vector3(1.05, 1.28, 0.4)],
  ]);
  for (const p of CELL.parts) {
    const group = new THREE.Group();
    group.name = p.id;
    group.userData['part'] = p.id;
    parts.set(p.id, group);
    focuses.set(p.id, group);
    root.add(group);
  }
  const material = (color: string, roughness = 0.4) =>
    new THREE.MeshStandardMaterial({ color, roughness, metalness: 0.04, side: THREE.DoubleSide });
  const mesh = (group: THREE.Group, geometry: THREE.BufferGeometry, color: string) => {
    const object = new THREE.Mesh(geometry, material(color));
    group.add(object);
    return object;
  };
  const tube = (
    group: THREE.Group,
    points: THREE.Vector3[],
    radius: number,
    color: string,
    closed = false
  ) =>
    mesh(
      group,
      new THREE.TubeGeometry(
        new THREE.CatmullRomCurve3(points, closed),
        points.length * 3,
        radius,
        7,
        closed
      ),
      color
    );
  const ellipsoid = (
    group: THREE.Group,
    radius: number,
    scale: [number, number, number],
    position: [number, number, number],
    color: string
  ) => {
    const m = mesh(group, new THREE.SphereGeometry(radius, 20, 14), color);
    m.scale.set(...scale);
    m.position.set(...position);
    return m;
  };

  // An open membrane cup, with a second inner surface and visible bilayer edge.
  const boundary = parts.get('cell-boundary')!;
  mesh(boundary, cutawaySurface(3.35, 2.85, 2.2, 0.4, membraneScale), '#188f95');
  const inner = mesh(boundary, cutawaySurface(3.23, 2.73, 2.1, 0.4, membraneScale), '#10475d');
  inner.material.side = THREE.BackSide;
  inner.material.roughness = 0.82;

  // Two rows of phospholipid heads follow the irregular cut edge. The individual
  // heads and bridging tails use two draw calls regardless of magnification.
  const count = 256;
  const heads = new THREE.InstancedMesh(
    new THREE.SphereGeometry(0.038, 8, 6),
    material('#5df9d8'),
    count * 2
  );
  const tails = new THREE.InstancedMesh(
    new THREE.CylinderGeometry(0.018, 0.018, 0.125, 6),
    material('#2fbbc4'),
    count
  );
  const lipid = new THREE.Object3D();
  for (let i = 0; i < count; i++) {
    const a = (i / count) * Math.PI * 2;
    for (let j = 0; j < 3; j++) {
      const point = membraneEdge(a, j === 2 ? 0.06 : j * 0.12);
      lipid.position.copy(point);
      lipid.rotation.z = a - Math.PI / 2;
      lipid.updateMatrix();
      if (j === 2) tails.setMatrixAt(i, lipid.matrix);
      else heads.setMatrixAt(i * 2 + j, lipid.matrix);
    }
  }
  boundary.add(heads, tails);
  for (const inset of [0, 0.12]) {
    const points = Array.from({ length: 100 }, (_, i) =>
      membraneEdge((i / 100) * Math.PI * 2, inset)
    );
    tube(boundary, points, 0.025, '#209892', true);
  }
  for (let i = 0; i < 22; i++) {
    const a = (i / 22) * Math.PI * 2 + 0.07 * Math.sin(i * 5);
    const protein = ellipsoid(
      boundary,
      0.09,
      [0.75, 1.7, 0.85],
      membraneEdge(a, 0.06).toArray(),
      '#a7ffe7'
    );
    protein.rotation.z = a - Math.PI / 2;
  }

  // Nucleus with a removed front cap, nucleolus and folded chromatin strands.
  const genome = parts.get('cell-genome')!;
  const nucleus = new THREE.Group();
  nucleus.position.set(-0.67, 0.4, 0.12);
  genome.add(nucleus);
  mesh(nucleus, cutawaySurface(1.03, 1.0, 0.9, 0.48), '#8653cc');
  mesh(nucleus, cutawaySurface(0.98, 0.95, 0.85, 0.47), '#53318a');
  const nuclearLip = Array.from({ length: 72 }, (_, i) => {
    const a = (i / 72) * Math.PI * 2;
    return new THREE.Vector3(0.87 * Math.cos(a), 0.85 * Math.sin(a), 0.48);
  });
  tube(nucleus, nuclearLip, 0.034, '#ca91ff', true);
  ellipsoid(nucleus, 0.28, [1, 0.9, 0.95], [0.21, 0.06, 0.25], '#ff82d6');
  for (let strand = 0; strand < 4; strand++) {
    const points = Array.from({ length: 45 }, (_, i) => {
      const t = i / 44;
      return new THREE.Vector3(
        0.53 * Math.sin(t * Math.PI * 4 + strand * 1.3) + 0.09 * Math.cos(t * 26 + strand),
        -0.57 + t * 1.14 + 0.11 * Math.sin(t * 28 + strand * 2),
        0.03 + 0.24 * Math.cos(t * Math.PI * 6 + strand)
      );
    });
    tube(nucleus, points, 0.022, strand % 2 ? '#ffa4dc' : '#c3b3ff');
  }
  // Pores on the exposed outer nuclear envelope.
  for (let i = 0; i < 14; i++) {
    const a = i * 2.39996;
    const pore = mesh(nucleus, new THREE.TorusGeometry(0.045, 0.013, 6, 12), '#c7b9d7');
    const direction = new THREE.Vector3(Math.cos(a) * 0.85, Math.sin(a) * 0.85, -0.46).normalize();
    pore.position.copy(direction).multiplyScalar(1.025);
    pore.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), direction);
  }

  const trafficking = parts.get('cell-trafficking')!;
  // Rough ER: nested, undulating membrane sheets beside the nuclear envelope.
  for (let layer = 0; layer < 5; layer++) {
    const sheet = foldedSheet(
      0.92 + layer * 0.24,
      1.29 + layer * 0.24,
      0.26 - layer * 0.12,
      1.18 + layer * 0.08,
      4.55 - layer * 0.08
    );
    const er = mesh(trafficking, sheet, layer % 2 ? '#357ece' : '#5da9f5');
    er.position.copy(nucleus.position);
  }
  // Smooth tubular extensions are continuous with the ER sheet region.
  for (let i = 0; i < 5; i++) {
    tube(
      trafficking,
      [
        new THREE.Vector3(-1.5, -0.55, -0.2 + i * 0.09),
        new THREE.Vector3(-1.9, -0.9, -0.1 + i * 0.1),
        new THREE.Vector3(-2.2 + i * 0.08, -0.6, 0.1),
        new THREE.Vector3(-2.5 + i * 0.09, -0.85, 0.13),
        new THREE.Vector3(-2.65 + i * 0.11, -0.45, -0.03),
      ],
      0.045,
      '#43b6ff'
    );
  }
  // Golgi: compact stacks of curved cisternae, surrounded by transport vesicles.
  const golgi = new THREE.Group();
  golgi.position.set(0.95, 1.05, 0.1);
  golgi.rotation.z = -0.3;
  trafficking.add(golgi);
  for (let layer = 0; layer < 6; layer++) {
    const points = Array.from({ length: 22 }, (_, i) => {
      const t = i / 21;
      return new THREE.Vector3(
        (t - 0.5) * (1.22 - layer * 0.06),
        layer * 0.15 + 0.17 * Math.cos(t * Math.PI * 2) + 0.05 * Math.sin(t * 11 + layer * 0.8),
        Math.sin(t * Math.PI) * 0.13
      );
    });
    const color = layer % 2 ? '#57d7f9' : '#3591d8';
    const cisterna = tube(golgi, points, 0.092, color);
    cisterna.scale.z = 2.5;
    for (const end of [points[0], points[points.length - 1]]) {
      ellipsoid(golgi, 0.11, [1, 1, 2.1], end.toArray(), color);
    }
  }
  for (let i = 0; i < 16; i++) {
    const a = i * 2.39996;
    ellipsoid(
      trafficking,
      0.045 + (i % 4) * 0.018,
      [1, 1, 1],
      [1.1 + Math.cos(a) * 0.9, 1.25 + Math.sin(a) * 0.75, 0.05 + (i % 4) * 0.13],
      '#57d7f9'
    );
  }

  // Open mitochondrial envelopes and distinct folded cristae.
  const energy = parts.get('cell-energy')!;
  const placements = [
    [1.7, -0.43, 0.23, -0.45],
    [-1.76, -1.35, 0.15, 0.6],
    [0.22, -2.01, -0.05, -0.22],
    [1.17, -1.36, -0.45, 0.48],
    [2.29, 0.8, -0.35, -0.78],
  ];
  placements.forEach(([x, y, z, angle], index) => {
    const mitochondrion = new THREE.Group();
    mitochondrion.position.set(x, y, z);
    mitochondrion.rotation.z = angle;
    mitochondrion.rotation.x = index % 2 ? 0.3 : -0.22;
    energy.add(mitochondrion);
    mesh(mitochondrion, cutawaySurface(0.65, 0.29, 0.3, 0.1), '#e26326');
    mesh(mitochondrion, cutawaySurface(0.6, 0.25, 0.26, 0.1), '#c14722');
    const lip = Array.from({ length: 56 }, (_, i) => {
      const a = (i / 56) * Math.PI * 2;
      return new THREE.Vector3(0.61 * Math.cos(a), 0.27 * Math.sin(a), 0.1);
    });
    tube(mitochondrion, lip, 0.025, '#ffa565', true);
    for (let fold = 0; fold < 7; fold++) {
      const fx = -0.44 + fold * 0.145;
      const height = Math.sqrt(1 - (fx / 0.61) ** 2) * 0.2;
      const points = Array.from({ length: 14 }, (_, i) => {
        const t = i / 13;
        return new THREE.Vector3(
          fx + Math.sin(t * Math.PI * 2) * 0.043,
          (t * 2 - 1) * height,
          0.04 + Math.sin(t * Math.PI) * 0.07
        );
      });
      tube(mitochondrion, points, 0.025, '#ffbb6b');
    }
    if (!index) {
      focuses.set('cell-energy', mitochondrion);
      anchors.set('cell-energy', mitochondrion.localToWorld(new THREE.Vector3(0, 0, 0.1)));
    }
  });

  const rna = parts.get('cell-rna')!;
  // Render the repeated pairs together so orbit and hover stay responsive.
  const ribosomeGeometry = new THREE.SphereGeometry(0.048, 10, 8);
  const large = new THREE.InstancedMesh(ribosomeGeometry, material('#f7b947'), 90);
  const small = new THREE.InstancedMesh(ribosomeGeometry, material('#ffea8d'), 90);
  const subunit = new THREE.Matrix4();
  for (let i = 0; i < large.count; i++) {
    const onEr = i < 60;
    const layer = Math.floor(i / 12);
    const a = onEr ? 1.4 + ((i % 12) / 11) * 2.65 + 0.09 * Math.sin(i) : i * 2.39996;
    const r = onEr ? 1.08 + layer * 0.24 + 0.08 * Math.cos(i * 3) : 1.8 + (i % 5) * 0.16;
    const x = onEr ? -0.67 + Math.cos(a) * r : Math.cos(a) * r * 1.16;
    const y = onEr ? 0.4 + Math.sin(a) * r * 0.85 : Math.sin(a) * r;
    const z = onEr ? 0.42 - layer * 0.12 + sheetWave(a, r) : 0.35 + (i % 3) * 0.13;
    large.setMatrixAt(i, subunit.makeScale(1, 0.8, 0.8).setPosition(x, y, z));
    small.setMatrixAt(
      i,
      subunit.makeScale(0.7, 0.65, 0.65).setPosition(x + 0.035, y + 0.02, z + 0.035)
    );
  }
  rna.add(large, small);
  const transcript = new THREE.Group();
  transcript.position.set(-0.6, -1.33, 0.65);
  rna.add(transcript);
  const strand = Array.from(
    { length: 30 },
    (_, i) =>
      new THREE.Vector3((i / 29) * 0.95 - 0.45, Math.sin(i * 0.4) * 0.1, Math.cos(i * 0.2) * 0.07)
  );
  tube(transcript, strand, 0.018, '#ffa527');
  for (const x of [-0.28, 0.04, 0.32]) {
    ellipsoid(transcript, 0.09, [1, 0.85, 0.7], [x, 0.02, 0.05], '#ffb82a');
    ellipsoid(transcript, 0.06, [1, 0.7, 0.7], [x, -0.06, 0.07], '#ffec88');
  }
  focuses.set('cell-rna', transcript);
  return { root, parts, focuses, anchors };
}

function membraneScale(angle: number): number {
  return (
    1 + 0.045 * Math.sin(3 * angle) + 0.025 * Math.cos(5 * angle) + 0.014 * Math.sin(11 * angle)
  );
}

function membraneEdge(angle: number, inset: number): THREE.Vector3 {
  const scale = membraneScale(angle);
  return new THREE.Vector3(
    (3.29 - inset) * scale * Math.cos(angle),
    (2.8 - inset) * scale * Math.sin(angle),
    0.4
  );
}

/** Ellipsoid with its front cap removed, optionally following an irregular perimeter. */
function cutawaySurface(
  rx: number,
  ry: number,
  rz: number,
  cut: number,
  scale?: (angle: number) => number
): THREE.BufferGeometry {
  const positions: number[] = [],
    indices: number[] = [];
  const rings = 26,
    segments = scale ? 128 : 64,
    start = Math.acos(cut / rz);
  for (let j = 0; j <= rings; j++) {
    const theta = start + ((Math.PI - start) * j) / rings;
    for (let i = 0; i <= segments; i++) {
      const phi = (i / segments) * Math.PI * 2;
      const r = Math.sin(theta) * (scale?.(phi) ?? 1);
      positions.push(rx * r * Math.cos(phi), ry * r * Math.sin(phi), rz * Math.cos(theta));
      if (j < rings && i < segments) {
        const a = j * (segments + 1) + i,
          b = a + segments + 1;
        indices.push(a, b, a + 1, b, b + 1, a + 1);
      }
    }
  }
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
  geometry.setIndex(indices);
  geometry.computeVertexNormals();
  return geometry;
}

function sheetWave(angle: number, radius: number): number {
  return Math.sin(angle * 6 + radius * 2) * 0.14 + Math.sin(angle * 13) * 0.05;
}

function foldedSheet(
  inner: number,
  outer: number,
  z: number,
  from: number,
  to: number
): THREE.BufferGeometry {
  const positions: number[] = [],
    indices: number[] = [];
  const around = 64,
    across = 8;
  for (let j = 0; j <= across; j++) {
    const radius = inner + ((outer - inner) * j) / across;
    for (let i = 0; i <= around; i++) {
      // Taper both ends of the ER sheets into rounded lobes.
      const edge = ((j / across) * 2 - 1) ** 2;
      const angle = from + ((to - from) * i) / around + edge * (0.11 - (0.22 * i) / around);
      const wave = sheetWave(angle, radius) + 0.075 * Math.sin((j / across) * Math.PI);
      positions.push(Math.cos(angle) * radius, Math.sin(angle) * radius * 0.85, z + wave);
      if (j < across && i < around) {
        const a = j * (around + 1) + i,
          b = a + around + 1;
        indices.push(a, b, a + 1, b, b + 1, a + 1);
      }
    }
  }
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
  geometry.setIndex(indices);
  geometry.computeVertexNormals();
  return geometry;
}

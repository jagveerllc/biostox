import * as THREE from 'three';
import type { ModelParts, Point } from './shapes';

/** Farm and cloud geometry navigate reviewed topics; mountains remain scenic context. */
export function buildEcosystemContext({ root, groups, anchors }: ModelParts): void {
  const landscape = new THREE.Group();
  landscape.name = 'landscape-context';
  root.add(landscape);
  const mesh = (geometry: THREE.BufferGeometry, color: number, at: Point, parent = landscape) => {
    const object = new THREE.Mesh(
      geometry,
      new THREE.MeshStandardMaterial({ color, roughness: 0.9 })
    );
    object.position.set(...at);
    parent.add(object);
    return object;
  };
  const box = (size: Point, at: Point, color: number, parent = landscape) =>
    mesh(new THREE.BoxGeometry(...size), color, at, parent);

  const mountains = new THREE.Group();
  mountains.name = 'mountain-ridge';
  landscape.add(mountains);
  for (const [x, z, radius, height, turn] of [
    [-0.25, -2.55, 1.25, 1.7, 0.3],
    [1.45, -2.55, 1.6, 3.1, 0.7],
    [3.7, -2.45, 1.55, 2.5, 0.2],
    [5.1, -2.65, 0.8, 1.25, 0.9],
  ]) {
    const geometry = new THREE.ConeGeometry(radius, height, 7, 1);
    geometry.rotateY(turn);
    const vertices = geometry.attributes['position'];
    for (let i = 0; i < vertices.count; i++)
      vertices.setZ(i, Math.max(-3.45 - z, vertices.getZ(i)));
    geometry.computeVertexNormals();
    const mountain = mesh(geometry, 0x728796, [x, 1.16 + height / 2, z], mountains);
    mountain.material.flatShading = true;
    // Snow occupies only the summit; the lower slopes keep their rocky facets.
    if (height > 2) {
      const cap = mesh(
        new THREE.ConeGeometry(radius * 0.305, height * 0.29, 7),
        0xdce7dd,
        [x, 1.17 + height * 0.855, z],
        mountains
      );
      cap.rotation.y = turn;
      cap.material.flatShading = true;
    }
  }

  const farm = groups.get('agriculture')!;
  farm.name = 'farmstead';
  anchors.set('agriculture', new THREE.Vector3(-4.1, 1.7, 1.6));
  // Two narrow fields follow the front bank, separated by a farm track.
  for (const [fieldX, color] of [
    [-4.6, 0x988658],
    [-2.65, 0x788d4b],
  ]) {
    box([1.7, 0.12, 1.65], [fieldX, 1.31, 1.65], 0x7d6a49, farm);
    for (let row = 0; row < 7; row++) {
      box([1.54, 0.09, 0.11], [fieldX, 1.41, 0.98 + row * 0.22], color, farm);
      for (let plant = 0; plant < 8; plant++) {
        const crop = mesh(
          new THREE.ConeGeometry(0.045, 0.18, 4),
          color,
          [fieldX - 0.67 + plant * 0.19, 1.53, 0.98 + row * 0.22],
          farm
        );
        crop.rotation.z = (plant % 2 ? 1 : -1) * 0.12;
      }
    }
  }
  box([0.23, 0.035, 2.1], [-3.6, 1.42, 1.75], 0xc5b598, farm);
  box([4.4, 0.035, 0.25], [-3.55, 1.3, 2.8], 0xbfb092, farm);
  // A compact gabled barn and silo keep agriculture readable at overview scale.
  const barn = new THREE.Group();
  barn.position.set(-4.6, 1.28, -0.05);
  farm.add(barn);
  box([1.2, 0.62, 0.68], [0, 0.31, 0], 0xb0785b, barn);
  for (const side of [-1, 1]) {
    const roof = box([1.34, 0.07, 0.51], [0, 0.77, side * 0.2], 0x536e71, barn);
    roof.rotation.x = (side * Math.PI) / 5;
  }
  box([0.38, 0.46, 0.035], [0, 0.23, 0.36], 0xefe0c3, barn);
  box([0.025, 0.46, 0.045], [0, 0.23, 0.38], 0x796850, barn);
  mesh(new THREE.CylinderGeometry(0.22, 0.22, 0.85, 20), 0xa3b1aa, [-3.65, 1.72, 0.05], farm);
  mesh(new THREE.ConeGeometry(0.24, 0.22, 20), 0x657f7e, [-3.65, 2.25, 0.05], farm);
  for (let post = 0; post < 10; post++)
    box([0.035, 0.26, 0.035], [-5.55 + post * 0.43, 1.45, 3.03], 0xccb994, farm);
  box([3.91, 0.035, 0.035], [-3.6, 1.5, 3.03], 0xccb994, farm);

  const clouds = groups.get('climate')!;
  clouds.name = 'clouds';
  anchors.set('climate', new THREE.Vector3(0.6, 6.05, -3.1));
  for (const [x, y, z, scale] of [
    [-3.9, 4.6, -2.3, 0.85],
    [0.6, 5.8, -3.1, 0.8],
    [4.4, 5.3, -2.5, 0.62],
  ]) {
    const cloud = new THREE.Group();
    cloud.position.set(x, y, z);
    cloud.scale.setScalar(scale);
    clouds.add(cloud);
    for (const [dx, dy, dz, radius] of [
      [-0.65, 0, 0, 0.55],
      [0, 0.13, 0, 0.76],
      [0.7, 0, 0.02, 0.5],
      [0.1, -0.12, 0.28, 0.52],
    ]) {
      const puff = mesh(new THREE.SphereGeometry(radius, 20, 12), 0xd7e4df, [dx, dy, dz], cloud);
      puff.scale.set(1.1, 0.58, 0.8);
      puff.userData['noShadow'] = true;
    }
  }
}

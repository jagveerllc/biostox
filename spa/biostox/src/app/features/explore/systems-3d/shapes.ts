import * as THREE from 'three';

export type Point = [number, number, number];
export type Solid = THREE.Mesh<THREE.BufferGeometry, THREE.MeshStandardMaterial>;

/** What a model adds its geometry to: the scenery's root and a group per part, with the points labels aim at. */
export interface ModelParts {
  root: THREE.Group;
  groups: Map<string, THREE.Group>;
  anchors: Map<string, THREE.Vector3>;
}

export function mesh(
  group: THREE.Object3D,
  geometry: THREE.BufferGeometry,
  color: number,
  position: Point = [0, 0, 0],
  metalness = 0
): Solid {
  const solid = new THREE.Mesh(
    geometry,
    new THREE.MeshStandardMaterial({ color, metalness, roughness: metalness ? 0.36 : 0.68 })
  );
  solid.position.set(...position);
  group.add(solid);
  return solid;
}

export function box(
  group: THREE.Object3D,
  size: Point,
  position: Point,
  color: number,
  metalness = 0
): Solid {
  return mesh(group, new THREE.BoxGeometry(...size), color, position, metalness);
}

export function cylinder(
  group: THREE.Object3D,
  radius: number,
  height: number,
  position: Point,
  color: number,
  metalness = 0
): Solid {
  const geometry = new THREE.CylinderGeometry(radius, radius, height, radius > 0.3 ? 40 : 20);
  return mesh(group, geometry, color, position, metalness);
}

export function sphere(
  group: THREE.Object3D,
  radius: number,
  scale: Point,
  position: Point,
  color: number
): Solid {
  const solid = mesh(group, new THREE.SphereGeometry(radius, 24, 14), color, position);
  solid.scale.set(...scale);
  return solid;
}

/** A flat ring, such as the collar of a tank. */
export function ring(
  group: THREE.Object3D,
  radius: number,
  thickness: number,
  position: Point,
  color: number,
  metalness = 0.4
): Solid {
  const geometry = new THREE.TorusGeometry(radius, thickness, 8, 40);
  const solid = mesh(group, geometry, color, position, metalness);
  solid.rotation.x = Math.PI / 2;
  return solid;
}

export function tube(
  group: THREE.Object3D,
  points: Point[],
  radius: number,
  color: number,
  metalness = 0
): Solid {
  const curve = new THREE.CatmullRomCurve3(points.map((point) => new THREE.Vector3(...point)));
  const steps = Math.max(12, points.length * 8);
  return mesh(
    group,
    new THREE.TubeGeometry(curve, steps, radius, 8, false),
    color,
    [0, 0, 0],
    metalness
  );
}

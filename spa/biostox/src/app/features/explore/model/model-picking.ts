import * as THREE from 'three';

/** The id of the part an object belongs to; null for scenery. */
function partOf(object: THREE.Object3D): string | null {
  for (let parent: THREE.Object3D | null = object; parent; parent = parent.parent)
    if (parent.userData['part']) return parent.userData['part'] as string;
  return null;
}

/**
 * The part under the ray. Scenery hides what is behind it, while hidden groups and guide lines don't, and a
 * `seeThrough` part is only picked where nothing else is.
 */
export function pickPart(
  root: THREE.Object3D,
  raycaster: THREE.Raycaster,
  seeThrough?: string
): string | null {
  const hits = raycaster.intersectObject(root, true).filter(({ object }) => {
    if (!(object instanceof THREE.Mesh)) return false;
    for (let parent: THREE.Object3D | null = object; parent; parent = parent.parent)
      if (!parent.visible) return false;
    return true;
  });
  const parts = hits.map(({ object }) => partOf(object));
  const first = parts.find((id) => id !== seeThrough);
  return first === undefined ? (parts[0] ?? null) : first;
}

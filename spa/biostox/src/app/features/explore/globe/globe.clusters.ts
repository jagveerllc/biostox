import { Vector3, type PerspectiveCamera } from 'three';
import type { GlobeCluster, GlobeSite } from './globe.types';

/** Group nearby projected cells, never creating a new geographic coordinate.
 * The first visible member anchors each circle. The count is places, not a
 * sum of records (one record can legitimately occur in several places). */
export function projectClusters(
  sites: readonly GlobeSite[],
  positions: readonly Vector3[],
  camera: PerspectiveCamera,
  width: number,
  height: number
): GlobeCluster[] {
  const radius = 42;
  const grid = new Map<number, GlobeCluster[]>();
  const columns = Math.ceil(width / radius) + 2;
  const projected = new Vector3();
  const clusters: GlobeCluster[] = [];
  const offsets = [
    -columns - 1,
    -columns,
    -columns + 1,
    -1,
    0,
    1,
    columns - 1,
    columns,
    columns + 1,
  ];
  for (let i = 0; i < sites.length; i++) {
    const center = positions[i];
    // Front-facing only. A screen-space neighbour across the limb is not a member.
    if (center.dot(camera.position) < center.lengthSq()) continue;
    projected.copy(center).project(camera);
    const x = ((projected.x + 1) * width) / 2;
    const y = ((1 - projected.y) * height) / 2;
    if (x < 18 || x > width - 18 || y < 18 || y > height - 18) continue;
    const key = Math.floor(x / radius) + Math.floor(y / radius) * columns;
    let nearest: GlobeCluster | undefined;
    let min = radius ** 2;
    for (const offset of offsets) {
      const bucket = grid.get(key + offset);
      if (!bucket) continue;
      for (const neighbor of bucket) {
        const distance = (x - neighbor.x) ** 2 + (y - neighbor.y) ** 2;
        if (distance < min) {
          nearest = neighbor;
          min = distance;
        }
      }
    }
    const id = sites[i].entityId;
    if (nearest) nearest.ids.push(id);
    else {
      const cluster = { x, y, ids: [id] };
      const bucket = grid.get(key) ?? [];
      bucket.push(cluster);
      grid.set(key, bucket);
      clusters.push(cluster);
    }
  }
  return clusters.filter((c) => c.ids.length > 1);
}

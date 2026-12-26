import * as THREE from 'three';
import { atlasDomainColor } from '@/core/intelligence/atlas.colors';
import { globePosition } from './globe.math';
import { metricColor, type SceneOverlay } from '../scene-overlay';
import type { GlobeSite } from './globe.types';

/** Shared instances retain every supplied location, including in density mode. */
export class GlobeDotMarkers extends THREE.Group {
  readonly dots: THREE.InstancedMesh<THREE.SphereGeometry, THREE.MeshBasicMaterial>;
  readonly targets: THREE.InstancedMesh<THREE.SphereGeometry, THREE.MeshBasicMaterial>;
  readonly positions: THREE.Vector3[];
  private readonly indices: Map<string, number>;
  private selectedIndex = -1;
  private overlay: SceneOverlay = null;
  private density?: THREE.InstancedMesh<THREE.PlaneGeometry, THREE.MeshBasicMaterial>;
  private readonly transform = new THREE.Matrix4();
  private readonly color = new THREE.Color();

  constructor(private readonly sites: readonly GlobeSite[]) {
    super();
    this.dots = new THREE.InstancedMesh(
      new THREE.SphereGeometry(0.007, 10, 8),
      new THREE.MeshBasicMaterial({ toneMapped: false }),
      sites.length
    );
    this.targets = new THREE.InstancedMesh(
      new THREE.SphereGeometry(0.028, 8, 6),
      new THREE.MeshBasicMaterial({ colorWrite: false, depthWrite: false }),
      sites.length
    );
    // Picking stays generous without drawing a larger marker or obscuring nearby locations.
    this.targets.visible = false;
    this.positions = sites.map((site) => globePosition(site.latitude, site.longitude, 1.012));
    this.indices = new Map(sites.map((site, index) => [site.entityId, index]));
    const matrix = new THREE.Matrix4();
    this.positions.forEach((position, index) => {
      matrix.makeTranslation(position.x, position.y, position.z);
      this.targets.setMatrixAt(index, matrix);
      this.paint(index);
    });
    this.dots.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    this.dots.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1.04);
    this.targets.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1.05);
    this.add(this.dots, this.targets);
  }

  setSelected(id: string | null): void {
    const next = id === null ? -1 : (this.indices.get(id) ?? -1);
    if (next === this.selectedIndex) return;
    const previous = this.selectedIndex;
    this.selectedIndex = next;
    if (previous >= 0) this.paint(previous);
    if (next >= 0) this.paint(next);
    this.refresh();
  }

  /** Update instance data in place on replay. No remeshing or camera changes. */
  setLayer(overlay: SceneOverlay, density: boolean, texture: THREE.Texture): void {
    this.overlay = overlay;
    if (density && !this.density) {
      this.density = new THREE.InstancedMesh(
        new THREE.PlaneGeometry(1, 1),
        new THREE.MeshBasicMaterial({
          map: texture,
          transparent: true,
          depthWrite: false,
          toneMapped: false,
          blending: THREE.AdditiveBlending,
          opacity: 0.32,
        }),
        this.sites.length
      );
      this.density.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1.1);
      this.add(this.density);
    }
    if (this.density) this.density.visible = density;
    let peak = 1;
    if (density && !overlay) {
      for (const site of this.sites) peak = Math.max(peak, site.count ?? 1);
    }
    const normal = new THREE.Vector3(0, 0, 1);
    const point = new THREE.Vector3();
    const orient = new THREE.Quaternion();
    const scale = new THREE.Vector3();
    this.sites.forEach((site, index) => {
      this.paint(index);
      if (!this.density?.visible) return;
      const value = overlay?.get(site.entityId);
      const weight = overlay ? (value?.intensity ?? 0) : (site.count ?? 1) / peak;
      const strength = Math.sqrt(weight);
      const size = strength ? 0.1 + 0.2 * strength : 0;
      point.copy(this.positions[index]).normalize();
      orient.setFromUnitVectors(normal, point);
      this.transform.compose(point.multiplyScalar(1.005), orient, scale.set(size, size, 1));
      this.density.setMatrixAt(index, this.transform);
      this.color
        .set(overlay ? metricColor(value) : '#38cfff')
        .multiplyScalar(0.28 + 0.72 * strength);
      this.density.setColorAt(index, this.color);
    });
    if (this.density?.visible) {
      this.density.instanceMatrix.needsUpdate = true;
      if (this.density.instanceColor) this.density.instanceColor.needsUpdate = true;
    }
    this.refresh();
  }

  private paint(index: number): void {
    const site = this.sites[index];
    const point = this.overlay?.get(site.entityId);
    const selected = index === this.selectedIndex;
    const scale = selected
      ? this.overlay
        ? 2.15
        : 1.9
      : this.overlay
        ? 0.62 + 1.35 * Math.sqrt(point?.intensity ?? 0)
        : 1;
    this.transform.makeScale(scale, scale, scale).setPosition(this.positions[index]);
    this.dots.setMatrixAt(index, this.transform);
    this.color.set(
      selected ? 0xffe2a3 : this.overlay ? metricColor(point) : atlasDomainColor(site.domainIds[0])
    );
    this.dots.setColorAt(index, this.color);
  }

  private refresh(): void {
    this.dots.instanceMatrix.needsUpdate = true;
    if (this.dots.instanceColor) this.dots.instanceColor.needsUpdate = true;
  }

  pick(raycaster: THREE.Raycaster, surfaceDistance: number): string | null {
    let closest = Infinity;
    let selected: string | null = null;
    for (const hit of raycaster.intersectObject(this.targets, false)) {
      if (hit.instanceId === undefined || hit.distance >= surfaceDistance + 0.035) continue;
      // In dense cities, favor the dot nearest the pointer rather than the largest hit sphere.
      const distance = raycaster.ray.distanceSqToPoint(this.positions[hit.instanceId]);
      if (distance < closest) {
        closest = distance;
        selected = this.sites[hit.instanceId].entityId;
      }
    }
    return selected;
  }
}

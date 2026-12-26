import * as THREE from 'three';
import { metricColor, type SceneOverlay } from '../scene-overlay';

/** Keep the authored colours intact when the analytical layer is toggled. */
export class ModelOverlay {
  values: SceneOverlay = null;
  private readonly colors = new WeakMap<THREE.MeshStandardMaterial, THREE.Color>();
  private readonly tint = new THREE.Color();
  private readonly neutral = new THREE.Color('#314661');

  apply(id: string, material: THREE.MeshStandardMaterial, active: boolean): void {
    const saved = this.colors.get(material);
    if (!this.values) {
      if (saved) {
        material.color.copy(saved);
        this.colors.delete(material);
      }
      return;
    }
    const base = saved ?? material.color.clone();
    if (!saved) this.colors.set(material, base);
    const point = this.values.get(id);
    const intensity = point?.intensity ?? 0;
    const tint = this.tint.set(metricColor(point));
    // Preserve the original light/dark variation (e.g. the dark back of
    // the cell and the brighter membrane edge) under the analytical tint.
    const light = 0.2126 * base.r + 0.7152 * base.g + 0.0722 * base.b;
    const strength = intensity * intensity;
    material.color
      .copy(this.neutral)
      .lerp(tint, strength)
      .multiplyScalar(0.06 + light * 1.65)
      .lerp(base, 0.22);
    material.emissive.copy(tint);
    material.emissiveIntensity = (0.03 + light * 0.32) * strength + (active ? 0.18 : 0);
  }
}

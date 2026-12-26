import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { OutlinePass } from 'three/addons/postprocessing/OutlinePass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';

/** A steady, screen-space outline follows the actual selected meshes through orbit and zoom. */
export class SelectionHighlight {
  private composer: EffectComposer | null = null;
  private outline: OutlinePass | null = null;
  private selected: THREE.Object3D[] = [];
  private disposed = false;
  private ratio = 1;

  constructor(
    private readonly renderer: THREE.WebGLRenderer,
    private readonly scene: THREE.Scene,
    private readonly camera: THREE.Camera
  ) {}

  select(objects: readonly THREE.Object3D[], style: 'standard' | 'fine' = 'standard'): void {
    if (this.disposed) return;
    this.selected = [...objects];
    // Allocate the offscreen buffers only when a target is first selected.
    if (objects.length && !this.composer) {
      const target = new THREE.WebGLRenderTarget(1, 1, {
        type: THREE.HalfFloatType,
        samples: Math.min(4, this.renderer.capabilities.maxSamples),
      });
      this.composer = new EffectComposer(this.renderer, target);
      this.composer.addPass(new RenderPass(this.scene, this.camera));
      this.outline = new OutlinePass(new THREE.Vector2(1, 1), this.scene, this.camera);
      this.outline.visibleEdgeColor.set('#ffe0a3');
      // Internal anatomy remains identifiable through the translucent reference surface.
      this.outline.hiddenEdgeColor.copy(this.outline.visibleEdgeColor).multiplyScalar(0.7);
      this.outline.pulsePeriod = 0;
      this.composer.addPass(this.outline);
      const output = new OutputPass();
      // Render targets contain premultiplied color. Convert straight color before
      // tone mapping, then restore alpha so translucent anatomy does not brighten.
      output.material.fragmentShader = output.material.fragmentShader
        .replace(
          'gl_FragColor = texture2D( tDiffuse, vUv );',
          `gl_FragColor = texture2D( tDiffuse, vUv );
           float coverage = clamp(gl_FragColor.a, 0.0, 1.0);
           gl_FragColor.rgb /= max(coverage, 0.00001);`
        )
        .replace(/}\s*$/, 'gl_FragColor.rgb *= coverage; gl_FragColor.a = coverage; }');
      this.composer.addPass(output);
      this.resize();
    }
    if (this.outline) {
      // Keep adjacent, tiny targets legible instead of merging their halos.
      this.outline.edgeStrength = style === 'fine' ? 1.15 : 4.5;
      this.outline.edgeThickness = style === 'fine' ? 0.65 : 1.8;
      this.outline.edgeGlow = style === 'fine' ? 0.08 : 0.9;
      this.outline.selectedObjects = this.selected;
    }
  }

  resize(): void {
    if (!this.composer || this.disposed) return;
    const ratio = Math.min(this.renderer.getPixelRatio(), 1.5);
    if (this.ratio !== ratio) {
      this.ratio = ratio;
      this.composer.setPixelRatio(ratio);
    }
    const size = this.renderer.getSize(new THREE.Vector2());
    this.composer.setSize(Math.max(1, size.x), Math.max(1, size.y));
  }

  render(): void {
    if (this.disposed) return;
    if (this.composer && this.selected.length) this.composer.render(0);
    else this.renderer.render(this.scene, this.camera);
  }

  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    this.selected = [];
    if (this.outline) this.outline.selectedObjects = [];
    this.composer?.passes.forEach((pass) => pass.dispose());
    this.composer?.dispose();
    this.composer = null;
    this.outline = null;
  }
}

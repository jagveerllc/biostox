import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { sizeScene } from '../scene-display';
import type { SceneOverlay } from '../scene-overlay';
import { ModelCamera } from './model-camera';
import { ModelOverlay } from './model-overlay';
import { pickPart } from './model-picking';
import type { ModelCallbacks, ModelController, ModelScene, ModelView } from './model.types';
import { SelectionHighlight } from './selection-highlight';

/** A pick walks every triangle of the model (about a million in the Body), so not on every move of the pointer. */
const HOVER_MS = 70;

/** Draws a lens's model in an element: camera, pointer, labels, and at most one draw per frame. */
export class ModelStage implements ModelController {
  private readonly renderer = new THREE.WebGLRenderer({
    alpha: true,
    antialias: true,
    powerPreference: 'low-power',
    // It is drawn only when something moves. Without this the picture of a bug report has nothing here.
    preserveDrawingBuffer: true,
  });
  private readonly canvas = this.renderer.domElement;
  private readonly world = new THREE.Scene();
  private readonly camera: THREE.PerspectiveCamera;
  private readonly controls: OrbitControls;
  private readonly motion: ModelCamera;
  private readonly highlight: SelectionHighlight;
  private readonly overlay = new ModelOverlay();
  private readonly raycaster = new THREE.Raycaster();
  private readonly resizeObserver: ResizeObserver;
  private readonly listeners = new AbortController();
  private view: ModelView = { selected: null, isolated: false, shell: true };
  private hovered: string | null = null;
  private hoverTimer?: ReturnType<typeof setTimeout>;
  private pointer: PointerEvent | null = null;
  private pressed: [number, number] | null = null;
  /** The camera still shows the whole model, so a new size frames it again. */
  private overview = true;
  private frame = 0;

  constructor(
    private readonly host: HTMLElement,
    label: string,
    private readonly model: ModelScene,
    private readonly callbacks: ModelCallbacks
  ) {
    const { fov, planes, distance, tilt } = model.camera;
    this.renderer.setClearColor(0x000000, 0);
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 0.98;
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.autoUpdate = false;
    this.canvas.tabIndex = 0;
    this.canvas.setAttribute('role', 'img');
    this.canvas.setAttribute('aria-label', label);
    host.append(this.canvas);
    this.world.add(model.root, ...model.lights);

    this.camera = new THREE.PerspectiveCamera(fov, 1, ...planes);
    this.highlight = new SelectionHighlight(this.renderer, this.world, this.camera);
    this.controls = new OrbitControls(this.camera, this.canvas);
    [this.controls.minDistance, this.controls.maxDistance] = distance;
    [this.controls.minPolarAngle, this.controls.maxPolarAngle] = tilt;
    this.controls.addEventListener('change', this.render);
    this.controls.addEventListener('start', () => (this.overview = false));
    this.motion = new ModelCamera(this.camera, this.controls);

    const { signal } = this.listeners;
    this.canvas.addEventListener('pointerdown', this.onDown, { signal });
    this.canvas.addEventListener('pointerup', this.onUp, { signal });
    this.canvas.addEventListener('pointermove', this.onMove, { signal });
    this.canvas.addEventListener('pointerleave', this.onLeave, { signal });
    this.canvas.addEventListener('webglcontextlost', this.onContextLost, { signal });
    this.restyle();
    this.resizeObserver = new ResizeObserver(this.resize);
    this.resizeObserver.observe(host);
    this.resize();
  }

  update(view: ModelView): void {
    if (view.selected !== this.view.selected)
      this.motion.preview(view.selected ? this.model.anchors.get(view.selected) : undefined);
    this.view = view;
    this.restyle();
  }

  setOverlay(values: SceneOverlay): void {
    if (this.overlay.values === values) return;
    this.overlay.values = values;
    this.restyle();
  }

  setMotion(reduced: boolean, orbit: boolean): void {
    this.motion.configure(reduced, orbit);
  }

  /** Goes close to a part, from the side the camera is on. */
  focus(id: string): void {
    const object = this.model.focuses?.get(id) ?? this.model.parts.get(id);
    if (!object) return;
    this.overview = false;
    const bounds = new THREE.Box3().setFromObject(object);
    const size = bounds.getSize(new THREE.Vector3());
    const span = Math.max(size.y, size.x / this.camera.aspect, size.z);
    const half = Math.tan(THREE.MathUtils.degToRad(this.camera.fov / 2));
    const distance = THREE.MathUtils.clamp(
      (span / (2 * half)) * 1.5,
      this.controls.minDistance * 1.2,
      this.controls.maxDistance
    );
    this.motion.move(bounds.getCenter(new THREE.Vector3()), this.offset().setLength(distance));
  }

  reset(animate = true): void {
    this.overview = true;
    const { target, offset } = this.model.overview(this.camera.aspect);
    this.motion.move(target, offset, animate);
  }

  rotate(horizontal: number, vertical: number): void {
    const spherical = new THREE.Spherical().setFromVector3(this.offset());
    spherical.theta += THREE.MathUtils.degToRad(horizontal);
    spherical.phi = THREE.MathUtils.clamp(
      spherical.phi + THREE.MathUtils.degToRad(vertical),
      this.controls.minPolarAngle,
      this.controls.maxPolarAngle
    );
    this.stand(new THREE.Vector3().setFromSpherical(spherical));
  }

  zoom(factor: number): void {
    const offset = this.offset();
    this.stand(
      offset.setLength(
        THREE.MathUtils.clamp(
          offset.length() * factor,
          this.controls.minDistance,
          this.controls.maxDistance
        )
      )
    );
  }

  dispose(): void {
    this.listeners.abort();
    cancelAnimationFrame(this.frame);
    clearTimeout(this.hoverTimer);
    this.resizeObserver.disconnect();
    this.highlight.dispose();
    this.motion.dispose();
    this.controls.dispose();
    this.world.traverse((object) => {
      if (object instanceof THREE.DirectionalLight) object.shadow.dispose();
      if (object instanceof THREE.InstancedMesh) object.dispose();
      if (object instanceof THREE.Mesh || object instanceof THREE.Line) {
        object.geometry.dispose();
        for (const material of [object.material].flat()) material.dispose();
      }
    });
    this.renderer.dispose();
    this.renderer.forceContextLoss();
    this.canvas.remove();
  }

  /** From what the camera looks at to the camera. */
  private offset(): THREE.Vector3 {
    return this.camera.position.clone().sub(this.controls.target);
  }

  private stand(offset: THREE.Vector3): void {
    this.motion.interrupt();
    this.overview = false;
    this.camera.position.copy(this.controls.target).add(offset);
    this.controls.update();
  }

  private restyle(): void {
    this.model.style(this.view, this.hovered, this.overlay);
    const { selected } = this.view;
    const object = selected ? this.model.parts.get(selected) : undefined;
    this.highlight.select(
      object ? [object] : [],
      selected === this.model.fine ? 'fine' : 'standard'
    );
    this.renderer.shadowMap.needsUpdate = true;
    this.render();
  }

  private readonly resize = (): void => {
    const { clientWidth: width, clientHeight: height } = this.host;
    if (!width || !height) return;
    sizeScene(this.renderer, width, height);
    this.highlight.resize();
    this.camera.aspect = width / height;
    this.camera.updateProjectionMatrix();
    if (this.overview) this.reset(false);
    this.render();
  };

  private readonly render = (): void => {
    this.frame ||= requestAnimationFrame(() => {
      this.frame = 0;
      this.highlight.render();
      this.callbacks.labels(
        [...this.model.anchors].map(([id, anchor]) => {
          const point = anchor.clone().project(this.camera);
          return {
            id,
            x: (point.x + 1) * 50,
            y: (1 - point.y) * 50,
            visible:
              this.model.parts.get(id)!.visible &&
              Math.abs(point.z) < 1 &&
              Math.max(Math.abs(point.x), Math.abs(point.y)) < 0.9,
          };
        })
      );
    });
  };

  private pick(event: PointerEvent): string | null {
    const rect = this.canvas.getBoundingClientRect();
    this.raycaster.setFromCamera(
      new THREE.Vector2(
        ((event.clientX - rect.left) / rect.width) * 2 - 1,
        1 - ((event.clientY - rect.top) / rect.height) * 2
      ),
      this.camera
    );
    const { seeThrough } = this.model;
    return pickPart(
      this.model.root,
      this.raycaster,
      seeThrough === this.view.selected ? undefined : seeThrough
    );
  }

  private readonly onDown = (event: PointerEvent): void => {
    this.pressed = [event.clientX, event.clientY];
  };

  private readonly onUp = (event: PointerEvent): void => {
    const start = this.pressed;
    this.pressed = null;
    if (!start || Math.hypot(event.clientX - start[0], event.clientY - start[1]) > 5) return;
    const id = this.pick(event);
    if (id) this.callbacks.select(id);
  };

  private readonly onMove = (event: PointerEvent): void => {
    this.pointer = event;
    this.hoverTimer ??= setTimeout(() => {
      this.hoverTimer = undefined;
      if (this.pointer) this.hover(this.pointer.buttons ? null : this.pick(this.pointer));
    }, HOVER_MS);
  };

  private readonly onLeave = (): void => {
    this.pointer = null;
    this.pressed = null;
    this.hover(null);
  };

  private hover(id: string | null): void {
    if (this.hovered === id) return;
    this.hovered = id;
    this.canvas.style.cursor = id ? 'pointer' : 'grab';
    this.restyle();
    this.callbacks.hover(id);
  }

  private readonly onContextLost = (event: Event): void => {
    event.preventDefault();
    this.callbacks.unavailable();
  };
}

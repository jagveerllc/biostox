import * as THREE from 'three';
import { sizeScene } from '../scene-display';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { globeCoordinates, globePosition } from './globe.math';
import { projectClusters } from './globe.clusters';
import { GlobeDotMarkers } from './globe.dots';
import type {
  GlobeSceneCallbacks,
  GlobeSceneController,
  GlobeSite,
  GlobeView,
} from './globe.types';

interface Flight {
  start: number;
  duration: number;
  from: THREE.Vector3;
  to: THREE.Vector3;
  fromRadius: number;
  toRadius: number;
}

// View-space lighting keeps the same legible contrast over every region as the user orbits.
const sphereVertex = `
  varying vec2 vUv;
  varying vec3 vNormal;
  varying vec3 vView;
  void main() {
    vec4 p = modelViewMatrix * vec4(position, 1.0);
    vUv = uv;
    vNormal = normalMatrix * normal;
    vView = -p.xyz;
    gl_Position = projectionMatrix * p;
  }`;

/** Actual WebGL sphere and geographic geometry. No map tiles, user data fetches or synthetic site links. */
export class AtlasGlobeScene implements GlobeSceneController {
  private readonly scene = new THREE.Scene();
  private readonly camera = new THREE.PerspectiveCamera(40, 1, 0.1, 50);
  private readonly renderer: THREE.WebGLRenderer;
  private readonly controls: OrbitControls;
  private readonly earth: THREE.Mesh<THREE.SphereGeometry, THREE.ShaderMaterial>;
  private readonly focus = new THREE.Mesh(
    new THREE.RingGeometry(0.036, 0.042, 48),
    new THREE.MeshBasicMaterial({ color: 0xffe2a3, toneMapped: false })
  );
  private readonly markers = new THREE.Group();
  private readonly glow = this.glowTexture();
  private readonly raycaster = new THREE.Raycaster();
  private readonly pointer = new THREE.Vector2();
  private dots?: GlobeDotMarkers;
  private readonly texture: THREE.Texture;
  private readonly resizeObserver?: ResizeObserver;
  private view?: GlobeView;
  private flight?: Flight;
  private frame = 0;
  private lastFrame = 0;
  private visible = true;
  private motion = true;
  private disposed = false;
  private pointerStart?: { x: number; y: number };
  private hovered: string | null = null;
  private hoverAt = 0;

  constructor(
    private readonly host: HTMLElement,
    private readonly callbacks: GlobeSceneCallbacks
  ) {
    const canvas = document.createElement('canvas');
    canvas.tabIndex = 0;
    canvas.setAttribute('role', 'img');
    canvas.setAttribute(
      'aria-label',
      'Interactive Earth globe with located biotech sites. Arrow keys orbit, plus and minus zoom, Home resets.'
    );
    const context = canvas.getContext('webgl2', {
      alpha: true,
      antialias: true,
      powerPreference: 'low-power',
      // It is drawn only when something moves. Without this the picture of a bug report has nothing here.
      preserveDrawingBuffer: true,
    });
    if (!context) {
      this.glow.dispose();
      throw new Error('WebGL 2 is unavailable.');
    }
    this.renderer = new THREE.WebGLRenderer({ canvas, context, alpha: true, antialias: true });
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.setClearColor(0x000000, 0);
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.15;
    this.controls = new OrbitControls(this.camera, canvas);
    this.controls.enablePan = false;
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.09;
    this.controls.rotateSpeed = 0.65;
    this.controls.zoomSpeed = 0.65;
    this.controls.minDistance = 1.65;
    this.controls.maxDistance = 5.5;
    this.controls.minPolarAngle = 0.08;
    this.controls.maxPolarAngle = Math.PI - 0.08;
    this.controls.touches.TWO = THREE.TOUCH.DOLLY_ROTATE;
    this.camera.position.copy(globePosition(48, -54, 3.8));
    this.controls.update();
    this.controls.addEventListener('change', this.requestFrame);
    this.controls.addEventListener('start', this.interactionStarted);
    canvas.addEventListener('pointerdown', this.pointerDown);
    canvas.addEventListener('pointerup', this.pointerUp);
    canvas.addEventListener('pointermove', this.pointerMove);
    canvas.addEventListener('pointerleave', this.pointerLeave);
    canvas.addEventListener('pointercancel', this.pointerLeave);
    canvas.addEventListener('webglcontextlost', this.contextLost);
    this.host.appendChild(canvas);

    this.texture = new THREE.TextureLoader().load(
      '/atlas/earth-natural-earth.svg',
      (texture) => {
        if (this.disposed) {
          texture.dispose();
          return;
        }
        texture.colorSpace = THREE.SRGBColorSpace;
        texture.anisotropy = Math.min(8, this.renderer.capabilities.getMaxAnisotropy());
        texture.wrapS = THREE.RepeatWrapping;
        this.requestFrame();
      },
      undefined,
      () => {
        if (!this.disposed) this.callbacks.surfaceUnavailable();
      }
    );
    this.texture.colorSpace = THREE.SRGBColorSpace;
    this.earth = new THREE.Mesh(new THREE.SphereGeometry(1, 128, 64), this.surface());
    this.focus.visible = false;
    this.scene.add(
      this.earth,
      this.focus,
      this.markers,
      this.atmosphere(),
      this.graticule(),
      this.stars()
    );
    if (typeof ResizeObserver !== 'undefined') {
      this.resizeObserver = new ResizeObserver(this.resize);
      this.resizeObserver.observe(host);
    } else window.addEventListener('resize', this.resize);
    this.resize();
    this.requestFrame();
  }

  update(view: GlobeView): void {
    if (this.disposed) return;
    const locationsChanged = this.view?.sites !== view.sites;
    if (locationsChanged) this.buildMarkers(view.sites);
    if (locationsChanged || this.view?.layer !== view.layer || this.view?.overlay !== view.overlay)
      this.dots?.setLayer(view.overlay ?? null, view.layer === 'density', this.glow);
    if (locationsChanged || this.view?.selectedId !== view.selectedId) {
      const site = view.sites.find((s) => s.entityId === view.selectedId);
      this.focus.visible = !!site;
      if (site) {
        const direction = globePosition(site.latitude, site.longitude);
        this.focus.position.copy(direction).multiplyScalar(1.021);
        this.focus.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), direction);
        this.flyTo(direction, 3.5);
      }
    }
    this.view = view;
    this.dots?.setSelected(view.selectedId);
    if (this.hovered) this.reportHover();
    this.requestFrame();
  }

  zoomToCluster(id: string): void {
    const site = this.view?.sites.find((s) => s.entityId === id);
    if (site) this.flyTo(globePosition(site.latitude, site.longitude), 1.75);
  }

  zoom(factor: number): void {
    this.flight = undefined;
    this.camera.position.setLength(
      THREE.MathUtils.clamp(
        this.camera.position.length() * factor,
        this.controls.minDistance,
        this.controls.maxDistance
      )
    );
    this.controls.update();
    this.requestFrame();
  }
  rotate(longitude: number, latitude: number): void {
    const position = globeCoordinates(this.camera.position);
    this.flyTo(
      globePosition(
        THREE.MathUtils.clamp(position.latitude + latitude, -82, 82),
        position.longitude + longitude
      ),
      this.camera.position.length(),
      350
    );
  }
  reset(): void {
    this.flyTo(globePosition(48, -54), 3.8);
  }
  setMotion(enabled: boolean): void {
    this.motion = enabled;
    this.controls.enableDamping = enabled;
    if (!enabled && this.flight) {
      this.camera.position.copy(this.flight.to).multiplyScalar(this.flight.toRadius);
      this.flight = undefined;
      this.controls.update();
    }
    this.requestFrame();
  }
  setVisible(visible: boolean): void {
    this.visible = visible;
    if (visible) this.requestFrame();
    else {
      cancelAnimationFrame(this.frame);
      this.frame = 0;
    }
  }

  private flyTo(direction: THREE.Vector3, radius: number, duration = 900): void {
    if (!this.motion) {
      this.camera.position.copy(direction).multiplyScalar(radius);
      this.controls.update();
    } else {
      this.flight = {
        start: performance.now(),
        duration,
        from: this.camera.position.clone().normalize(),
        to: direction.clone().normalize(),
        fromRadius: this.camera.position.length(),
        toRadius: radius,
      };
    }
    this.requestFrame();
  }
  private readonly requestFrame = (): void => {
    if (!this.disposed && this.visible && !this.frame)
      this.frame = requestAnimationFrame(this.tick);
  };
  private readonly tick = (now: number): void => {
    this.frame = 0;
    if (this.disposed || !this.visible) return;
    if (this.motion && now - this.lastFrame < 1000 / 30) {
      this.requestFrame();
      return;
    }
    this.lastFrame = now;
    if (this.flight) {
      const t = THREE.MathUtils.clamp((now - this.flight.start) / this.flight.duration, 0, 1);
      const eased = t * t * (3 - 2 * t);
      const rotation = new THREE.Quaternion().setFromUnitVectors(this.flight.from, this.flight.to);
      const partial = new THREE.Quaternion().slerp(rotation, eased);
      this.camera.position
        .copy(this.flight.from)
        .applyQuaternion(partial)
        .multiplyScalar(THREE.MathUtils.lerp(this.flight.fromRadius, this.flight.toRadius, eased));
      if (t === 1) this.flight = undefined;
    }
    this.controls.update();
    try {
      this.renderer.render(this.scene, this.camera);
      if (this.view?.layer === 'clusters' && this.dots) {
        this.callbacks.clusters?.(
          projectClusters(
            this.view.sites,
            this.dots.positions,
            this.camera,
            this.host.clientWidth,
            this.host.clientHeight
          )
        );
      }
    } catch {
      this.visible = false;
      queueMicrotask(() => {
        if (!this.disposed) this.callbacks.unavailable();
      });
      return;
    }
    // OrbitControls schedules changes while damping. Static dots need no idle frames.
    if (this.flight) this.requestFrame();
  };
  private readonly resize = (): void => {
    if (this.disposed) return;
    const { width, height } = this.host.getBoundingClientRect();
    this.camera.aspect = Math.max(1, width) / Math.max(1, height);
    // Keep the home view fully in frame even in tall, narrow lens panels.
    this.camera.zoom = Math.min(1, this.camera.aspect);
    this.camera.updateProjectionMatrix();
    // This canvas is created outside Angular's template, so component-scoped
    // canvas selectors do not apply. Set its CSS size as well as the high-DPI
    // drawing buffer; otherwise the buffer dimensions enlarge and crop Earth.
    sizeScene(this.renderer, Math.max(1, width), Math.max(1, height));
    this.requestFrame();
  };

  private buildMarkers(sites: readonly GlobeSite[]): void {
    this.hovered = null;
    this.callbacks.hover(null);
    this.clearGroup(this.markers);
    this.dots = new GlobeDotMarkers(sites);
    this.markers.add(this.dots);
  }

  private pick(event: PointerEvent): string | null {
    const rect = this.renderer.domElement.getBoundingClientRect();
    if (!rect.width || !rect.height) return null;
    this.pointer.set(
      ((event.clientX - rect.left) / rect.width) * 2 - 1,
      -((event.clientY - rect.top) / rect.height) * 2 + 1
    );
    this.scene.updateMatrixWorld();
    this.camera.updateMatrixWorld();
    this.raycaster.setFromCamera(this.pointer, this.camera);
    const surface = this.raycaster.intersectObject(this.earth)[0]?.distance ?? Infinity;
    return this.dots?.pick(this.raycaster, surface) ?? null;
  }
  private readonly pointerDown = (event: PointerEvent): void => {
    this.pointerStart = { x: event.clientX, y: event.clientY };
  };
  private readonly pointerUp = (event: PointerEvent): void => {
    const start = this.pointerStart;
    this.pointerStart = undefined;
    if (start && Math.hypot(event.clientX - start.x, event.clientY - start.y) < 6) {
      const id = this.pick(event);
      if (id) this.callbacks.select(id);
    }
  };
  private readonly pointerMove = (event: PointerEvent): void => {
    if (event.buttons || performance.now() - this.hoverAt < 70) return;
    this.hoverAt = performance.now();
    const id = this.pick(event);
    if (id !== this.hovered) {
      this.hovered = id;
      this.renderer.domElement.style.cursor = id ? 'pointer' : 'grab';
      this.reportHover();
    }
  };
  private reportHover(): void {
    const site = this.view?.sites.find((s) => s.entityId === this.hovered);
    if (site && this.view?.overlay) {
      const value = this.view.overlay.get(site.entityId);
      this.callbacks.hover(
        site.label + ' · ' + this.view.metricTitle + ' ' + (value?.label ?? '—')
      );
    } else this.callbacks.hover(site?.label ?? null);
  }

  private readonly pointerLeave = (): void => {
    this.pointerStart = undefined;
    this.hovered = null;
    this.callbacks.hover(null);
  };
  private readonly interactionStarted = (): void => {
    this.flight = undefined;
    this.callbacks.hover(null);
  };
  private readonly contextLost = (event: Event): void => {
    event.preventDefault();
    this.setVisible(false);
    this.callbacks.unavailable();
  };

  private surface(): THREE.ShaderMaterial {
    return new THREE.ShaderMaterial({
      uniforms: { atlas: { value: this.texture } },
      vertexShader: sphereVertex,
      fragmentShader: `
        uniform sampler2D atlas;
        varying vec2 vUv;
        varying vec3 vNormal;
        varying vec3 vView;
        void main() {
          vec3 n = normalize(vNormal);
          vec3 view = normalize(vView);
          float limb = max(0.0, 1.0 - dot(n, view));
          float light = smoothstep(-0.75, 0.92, dot(n, vec3(-0.40, 0.83, 0.38)));

          // The local Natural Earth SVG encodes ocean, land and fine administrative strokes.
          vec3 map = texture2D(atlas, vUv).rgb;
          float land = smoothstep(0.011, 0.032, map.g);
          vec3 ocean = mix(vec3(0.001, 0.002, 0.011), vec3(0.004, 0.018, 0.054), light);
          vec3 terrain = map * vec3(0.42, 1.36, 1.44) * (0.22 + light * light);
          // The lighter boundary strokes have more red relative to green than either fill.
          float border = smoothstep(0.0007, 0.005, map.r - 0.20 * map.g);
          vec3 color = mix(ocean, terrain, land) + vec3(0.009, 0.058, 0.083) * border;

          // Thin ice-blue atmospheric scattering over the horizon.
          color += vec3(0.005, 0.14, 0.39) * pow(limb, 2.4) * (0.35 + light);
          color = mix(color, vec3(0.4, 0.93, 1.0), pow(limb, 9.0) * (0.3 + 0.7 * light));
          gl_FragColor = vec4(color, 1.0);
          #include <colorspace_fragment>
        }`,
    });
  }

  private atmosphere(): THREE.Mesh {
    const radius = 1.18;
    return new THREE.Mesh(
      new THREE.SphereGeometry(radius, 128, 64),
      new THREE.ShaderMaterial({
        uniforms: { radius: { value: radius } },
        transparent: true,
        depthWrite: false,
        side: THREE.BackSide,
        vertexShader: sphereVertex,
        fragmentShader: `
          uniform float radius;
          varying vec3 vNormal;
          varying vec3 vView;
          void main() {
            vec3 n = normalize(vNormal);
            float angle = dot(n, normalize(vView));
            // Distance from the sight line to the surface of the unit sphere.
            float altitude = max(0.0, radius * sqrt(max(0.0, 1.0 - angle * angle)) - 1.0);
            float light = smoothstep(-0.7, 0.92, dot(n.xy, vec2(-0.40, 0.83)));
            float edge = exp(-150.0 * altitude);
            float scatter = exp(-23.0 * altitude) * (1.0 - smoothstep(0.13, 0.18, altitude));
            vec3 glow = mix(vec3(0.07, 0.46, 0.98), vec3(0.66, 0.98, 1.0), edge);
            gl_FragColor = vec4(glow, scatter * (0.3 + 0.7 * light));
          }`,
      })
    );
  }
  private graticule(): THREE.LineSegments {
    const points: THREE.Vector3[] = [];
    for (let lon = -180; lon < 180; lon += 15)
      for (let lat = -90; lat < 90; lat += 2)
        points.push(globePosition(lat, lon, 1.003), globePosition(lat + 2, lon, 1.003));
    for (let lat = -75; lat <= 75; lat += 15)
      for (let lon = -180; lon < 180; lon += 2)
        points.push(globePosition(lat, lon, 1.003), globePosition(lat, lon + 2, 1.003));
    return new THREE.LineSegments(
      new THREE.BufferGeometry().setFromPoints(points),
      new THREE.LineBasicMaterial({
        color: 0x347a98,
        transparent: true,
        opacity: 0.19,
        depthWrite: false,
      })
    );
  }
  private stars(): THREE.Points {
    const points: THREE.Vector3[] = [];
    for (let i = 1; i <= 420; i++) {
      const y = 1 - (i / 421) * 2,
        radius = Math.sqrt(1 - y * y),
        angle = i * Math.PI * (3 - Math.sqrt(5));
      points.push(
        new THREE.Vector3(Math.cos(angle) * radius, y, Math.sin(angle) * radius).multiplyScalar(15)
      );
    }
    return new THREE.Points(
      new THREE.BufferGeometry().setFromPoints(points),
      new THREE.PointsMaterial({
        color: 0x8aafca,
        size: 0.025,
        transparent: true,
        opacity: 0.56,
        depthWrite: false,
      })
    );
  }
  private glowTexture(): THREE.DataTexture {
    const bytes = new Uint8Array(64 * 64 * 4);
    for (let y = 0; y < 64; y++)
      for (let x = 0; x < 64; x++) {
        const index = (y * 64 + x) * 4;
        const distance = Math.hypot(x - 31.5, y - 31.5) / 31.5;
        bytes[index] = bytes[index + 1] = bytes[index + 2] = 255;
        bytes[index + 3] = Math.round(Math.max(0, 1 - distance) ** 3 * 255);
      }
    const texture = new THREE.DataTexture(bytes, 64, 64);
    texture.needsUpdate = true;
    return texture;
  }
  private clearGroup(group: THREE.Object3D): void {
    group.traverse((object) => {
      if (object instanceof THREE.InstancedMesh) object.dispose();
      if (
        object instanceof THREE.Mesh ||
        object instanceof THREE.Line ||
        object instanceof THREE.Points
      )
        object.geometry.dispose();
      if ('material' in object) {
        const materials = (object as THREE.Mesh).material;
        for (const material of Array.isArray(materials) ? materials : [materials])
          material.dispose();
      }
    });
    group.clear();
  }
  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    cancelAnimationFrame(this.frame);
    this.frame = 0;
    this.resizeObserver?.disconnect();
    window.removeEventListener('resize', this.resize);
    const canvas = this.renderer.domElement;
    canvas.removeEventListener('pointerdown', this.pointerDown);
    canvas.removeEventListener('pointerup', this.pointerUp);
    canvas.removeEventListener('pointermove', this.pointerMove);
    canvas.removeEventListener('pointerleave', this.pointerLeave);
    canvas.removeEventListener('pointercancel', this.pointerLeave);
    canvas.removeEventListener('webglcontextlost', this.contextLost);
    this.controls.removeEventListener('change', this.requestFrame);
    this.controls.removeEventListener('start', this.interactionStarted);
    this.controls.dispose();
    this.clearGroup(this.scene);
    this.texture.dispose();
    this.glow.dispose();
    this.renderer.dispose();
    this.renderer.forceContextLoss();
    canvas.remove();
  }
}

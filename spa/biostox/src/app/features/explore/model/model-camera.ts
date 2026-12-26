import * as THREE from 'three';
import type { OrbitControls } from 'three/addons/controls/OrbitControls.js';

interface Flight {
  start: number;
  from: THREE.Vector3;
  to: THREE.Vector3;
  fromRadius: number;
  toRadius: number;
  direction: THREE.Vector3;
  rotation: THREE.Quaternion;
}

/**
 * Camera motion for cutaways. Interpolate the target, direction and distance
 * separately so a return from the far side never travels through the model.
 * OrbitControls' change event remains the only source of camera redraws.
 */
export class ModelCamera {
  private flight?: Flight;
  private original?: { target: THREE.Vector3; offset: THREE.Vector3 };
  private frame = 0;
  private last = 0;
  private reduced = false;
  private orbiting = false;
  private visible = true;
  private observer?: IntersectionObserver;
  private readonly axis = new THREE.Vector3(0, 1, 0);
  private readonly rotation = new THREE.Quaternion();

  constructor(
    private readonly camera: THREE.PerspectiveCamera,
    private readonly controls: OrbitControls
  ) {
    controls.addEventListener('start', this.interrupt);
    if (typeof IntersectionObserver !== 'undefined') {
      this.observer = new IntersectionObserver(([entry]) => {
        this.visible = entry.isIntersecting;
        this.schedule();
      });
      this.observer.observe(controls.domElement!);
    }
    document.addEventListener('visibilitychange', this.schedule);
  }

  configure(reduced: boolean, orbit: boolean): void {
    this.reduced = reduced;
    this.orbiting = orbit && !reduced;
    if (reduced && this.flight) this.advance(1);
    this.schedule();
  }

  /** Take manual camera input immediately. Resume optional orbit after an idle interval. */
  readonly interrupt = (): void => {
    this.flight = undefined;
    this.original = undefined;
    this.last = performance.now() + 2000;
  };

  /** A slight reframe gives context on selection while explicit Focus goes in close. */
  preview(point?: THREE.Vector3): void {
    if (!point) {
      if (this.original) this.move(this.original.target, this.original.offset);
      this.original = undefined;
      return;
    }
    const home = this.original ?? {
      target: this.controls.target.clone(),
      offset: this.camera.position.clone().sub(this.controls.target),
    };
    this.move(home.target.clone().lerp(point, 0.32), home.offset.clone().multiplyScalar(0.92));
    this.original = home;
  }

  move(target: THREE.Vector3, offset: THREE.Vector3, animate = true): void {
    this.original = undefined;
    if (this.reduced || !animate || !this.visible || document.hidden) {
      this.flight = undefined;
      this.controls.target.copy(target);
      this.camera.position.copy(target).add(offset);
      this.controls.update();
      return;
    }
    const direction = this.camera.position.clone().sub(this.controls.target);
    this.flight = {
      start: performance.now(),
      from: this.controls.target.clone(),
      to: target.clone(),
      fromRadius: direction.length(),
      toRadius: THREE.MathUtils.clamp(
        offset.length(),
        this.controls.minDistance,
        this.controls.maxDistance
      ),
      direction: direction.normalize(),
      rotation: new THREE.Quaternion().setFromUnitVectors(direction, offset.clone().normalize()),
    };
    this.last = 0;
    this.schedule();
  }

  private advance(t: number): void {
    const flight = this.flight!;
    const progress = t * t * (3 - 2 * t);
    this.controls.target.lerpVectors(flight.from, flight.to, progress);
    this.rotation.identity().slerp(flight.rotation, progress);
    this.camera.position
      .copy(flight.direction)
      .applyQuaternion(this.rotation)
      .multiplyScalar(THREE.MathUtils.lerp(flight.fromRadius, flight.toRadius, progress))
      .add(this.controls.target);
    if (t === 1) this.flight = undefined;
    this.controls.update();
  }

  private readonly schedule = (): void => {
    if (this.frame || !this.visible || document.hidden || !(this.flight || this.orbiting)) return;
    this.frame = requestAnimationFrame(this.tick);
  };

  private readonly tick = (now: number): void => {
    this.frame = 0;
    if (!this.visible || document.hidden) return;
    if (this.flight) {
      this.advance(THREE.MathUtils.clamp((now - this.flight.start) / 530, 0, 1));
      this.last = now;
    } else if (this.orbiting && now - this.last > 50) {
      const seconds = Math.min(0.1, (now - this.last) / 1000);
      this.camera.position
        .sub(this.controls.target)
        .applyAxisAngle(this.axis, seconds * 0.055)
        .add(this.controls.target);
      this.controls.update();
      this.last = now;
    }
    this.schedule();
  };

  dispose(): void {
    this.flight = undefined;
    this.orbiting = false;
    this.controls.removeEventListener('start', this.interrupt);
    this.observer?.disconnect();
    document.removeEventListener('visibilitychange', this.schedule);
    cancelAnimationFrame(this.frame);
  }
}

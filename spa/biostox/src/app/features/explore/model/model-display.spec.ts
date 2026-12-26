import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { ModelCamera } from './model-camera';
import { ModelOverlay } from './model-overlay';
import { scenePixelRatio } from '../scene-display';

describe('Shared 3D model display', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('limits the drawing buffer on large screens without upsampling a 1x device', () => {
    expect(scenePixelRatio(640, 480, 1, false)).toBe(1);
    expect(scenePixelRatio(640, 480, 3, true)).toBe(1.5);
    expect(scenePixelRatio(3200, 2000, 2, false) ** 2 * 3200 * 2000).toBeCloseTo(3200000);
  });

  it('retains material detail across frames and restores the original colour', () => {
    const overlay = new ModelOverlay();
    const material = new THREE.MeshStandardMaterial({ color: '#7846be' });
    const authored = material.color.clone();
    overlay.values = new Map([
      ['rise', { value: 10, direction: 1, label: '+10%', intensity: 1 }],
      ['fall', { value: -1, direction: -1, label: '-1%', intensity: 0.1 }],
    ]);
    overlay.apply('rise', material, false);
    const first = material.color.clone();
    const glow = material.emissiveIntensity;
    expect(material.emissive.g).toBeGreaterThan(material.emissive.r);
    overlay.apply('fall', material, false);
    expect(material.emissive.r).toBeGreaterThan(material.emissive.g);
    expect(material.emissiveIntensity).toBeLessThan(glow);
    overlay.apply('rise', material, false);
    expect(material.color).toEqual(first);
    overlay.apply('missing', material, false);
    expect(material.emissiveIntensity).toBe(0);
    overlay.values = null;
    overlay.apply('rise', material, false);
    expect(material.color).toEqual(authored);
    material.dispose();
  });

  it('finishes a flight immediately on reduced motion and cancels pending orbit frames on teardown', () => {
    const frames = vi.fn(() => 23);
    vi.stubGlobal('requestAnimationFrame', frames);
    const cancel = vi.fn();
    vi.stubGlobal('cancelAnimationFrame', cancel);
    const camera = new THREE.PerspectiveCamera();
    camera.position.set(0, 0, 4);
    const controls = new OrbitControls(camera, document.createElement('canvas'));
    const view = new ModelCamera(camera, controls);
    view.move(new THREE.Vector3(2, 0, 0), new THREE.Vector3(0, 0, -3));
    expect(frames).toHaveBeenCalledOnce();
    view.configure(true, true);
    expect(camera.position.distanceTo(new THREE.Vector3(2, 0, -3))).toBeLessThan(0.001);
    view.preview(new THREE.Vector3(0.3, 0.2, 0));
    expect(controls.target.x).toBeLessThan(2);
    view.preview();
    expect(controls.target.x).toBeCloseTo(2);
    view.dispose();
    expect(cancel).toHaveBeenCalledWith(23);
    controls.dispose();
  });
});

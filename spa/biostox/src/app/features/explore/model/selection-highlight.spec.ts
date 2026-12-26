import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { OutlinePass } from 'three/addons/postprocessing/OutlinePass.js';
import { SelectionHighlight } from './selection-highlight';

function setup() {
  const renderer = {
    capabilities: { maxSamples: 4 },
    getPixelRatio: () => 2,
    getSize: (size: THREE.Vector2) => size.set(800, 500),
    render: vi.fn(),
  };
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera();
  const highlight = new SelectionHighlight(
    renderer as unknown as THREE.WebGLRenderer,
    scene,
    camera
  );
  const render = vi.spyOn(EffectComposer.prototype, 'render').mockImplementation(() => {});
  return {
    renderer,
    scene,
    camera,
    highlight,
    pipeline: () => render.mock.contexts.at(-1) as EffectComposer,
  };
}

describe('3D selection highlight lifecycle', () => {
  afterEach(() => vi.restoreAllMocks());

  it('uses normal rendering with no selection and removes the previous outline when selection clears', () => {
    const { highlight, renderer, scene, camera, pipeline } = setup();
    highlight.render();
    expect(renderer.render).toHaveBeenCalledWith(scene, camera);
    expect(pipeline()).toBeUndefined();
    const heart = new THREE.Mesh(new THREE.SphereGeometry(), new THREE.MeshStandardMaterial());
    highlight.select([heart]);
    highlight.render();
    const outline = pipeline().passes.find((pass) => pass instanceof OutlinePass) as OutlinePass;
    expect(outline.selectedObjects).toEqual([heart]);
    highlight.select([]);
    highlight.render();
    expect(outline.selectedObjects).toEqual([]);
    expect(renderer.render).toHaveBeenCalledTimes(2);
    highlight.dispose();
    heart.geometry.dispose();
    heart.material.dispose();
  });

  it('moves the outline between complete target groups and sizes its buffers to the viewport', () => {
    const { highlight, renderer, pipeline } = setup();
    const first = new THREE.Group(),
      next = new THREE.Group();
    highlight.select([first]);
    highlight.render();
    const composer = pipeline();
    const outline = composer.passes.find((pass) => pass instanceof OutlinePass) as OutlinePass;
    highlight.select([next]);
    highlight.render();
    expect(pipeline()).toBe(composer);
    expect(outline.selectedObjects).toEqual([next]);
    renderer.getSize = (size) => size.set(390, 600);
    highlight.resize();
    expect(outline.renderTargetMaskBuffer.width).toBe(585);
    expect(outline.renderTargetMaskBuffer.height).toBe(900);
    expect(outline.pulsePeriod).toBe(0);
    highlight.dispose();
  });

  it('uses a finer amber outline for dense targets and restores the default on the next selection', () => {
    const { highlight, pipeline } = setup();
    const nucleus = new THREE.Group();
    const ribosomes = new THREE.Group();
    highlight.select([nucleus]);
    highlight.render();
    const outline = pipeline().passes.find((pass) => pass instanceof OutlinePass) as OutlinePass;
    const { edgeStrength, edgeThickness, edgeGlow } = outline;
    const amber = outline.visibleEdgeColor.clone();
    highlight.select([ribosomes], 'fine');
    expect(outline.visibleEdgeColor).toEqual(amber);
    expect(outline.edgeStrength).toBeLessThan(edgeStrength);
    expect(outline.edgeThickness).toBeLessThan(edgeThickness);
    expect(outline.edgeGlow).toBeLessThan(edgeGlow);
    highlight.select([nucleus]);
    expect(outline).toMatchObject({ edgeStrength, edgeThickness, edgeGlow });
    highlight.dispose();
  });

  it('releases offscreen targets and passes once without disposing the borrowed scene geometry', () => {
    const { highlight, pipeline, renderer } = setup();
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
    const geometryDispose = vi.spyOn(mesh.geometry, 'dispose');
    highlight.select([mesh]);
    highlight.render();
    const composer = pipeline();
    const bufferDispose = vi.spyOn(composer.renderTarget1, 'dispose');
    const passDisposals = composer.passes.map((pass) => vi.spyOn(pass, 'dispose'));
    highlight.dispose();
    highlight.dispose();
    highlight.select([mesh]);
    highlight.render();
    expect(bufferDispose).toHaveBeenCalledOnce();
    passDisposals.forEach((dispose) => expect(dispose).toHaveBeenCalledOnce());
    expect(geometryDispose).not.toHaveBeenCalled();
    expect(renderer.render).not.toHaveBeenCalled();
    mesh.geometry.dispose();
    mesh.material.dispose();
  });
});

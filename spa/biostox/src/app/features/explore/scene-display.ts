import type { WebGLRenderer } from 'three';

/** Bound canvas memory on large monitors and high-density phones. */
export function scenePixelRatio(
  width: number,
  height: number,
  nativeRatio: number,
  constrained: boolean
): number {
  const pixels = constrained ? 1_400_000 : 3_200_000;
  return Math.min(
    nativeRatio || 1,
    constrained ? 1.5 : 2,
    Math.sqrt(pixels / Math.max(1, width * height))
  );
}

export function sizeScene(renderer: WebGLRenderer, width: number, height: number): void {
  const ratio = scenePixelRatio(
    width,
    height,
    window.devicePixelRatio,
    navigator.hardwareConcurrency <= 4
  );
  renderer.setDrawingBufferSize(width, height, ratio);
  renderer.domElement.style.width = '100%';
  renderer.domElement.style.height = '100%';
}

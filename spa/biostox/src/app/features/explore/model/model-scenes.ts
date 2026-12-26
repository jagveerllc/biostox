import { InjectionToken } from '@angular/core';
import type { ModelCallbacks, ModelController, ModelLensId } from './model.types';

export type OpenModel = (
  lens: ModelLensId,
  host: HTMLElement,
  label: string,
  callbacks: ModelCallbacks,
  variant?: string
) => Promise<ModelController>;

/** Opens a lens's model in an element. Three.js and the geometry load with the first one. */
export const OPEN_MODEL = new InjectionToken<OpenModel>('OPEN_MODEL', {
  providedIn: 'root',
  factory: () => async (lens, host, label, callbacks, variant) => {
    const { ModelStage } = await import('./model-stage');
    return new ModelStage(host, label, await sceneFor(lens, variant), callbacks);
  },
});

async function sceneFor(lens: ModelLensId, variant = '') {
  switch (lens) {
    case 'body':
      return (await import('../body/body.scene')).loadBodyScene(variant);
    case 'cell':
      return (await import('../cell-3d/cell.scene')).cellScene();
    default:
      return (await import('../systems-3d/systems.scene')).systemsScene(lens);
  }
}

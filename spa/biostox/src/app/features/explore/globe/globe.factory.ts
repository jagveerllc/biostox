import { InjectionToken } from '@angular/core';
import type { GlobeSceneCallbacks, GlobeSceneController } from './globe.types';

export type GlobeSceneFactory = (
  host: HTMLElement,
  callbacks: GlobeSceneCallbacks
) => Promise<GlobeSceneController>;

/** Three and controls are a separate lazy chunk; unit tests need no WebGL or browser automation. */
export const ATLAS_GLOBE_SCENE_FACTORY = new InjectionToken<GlobeSceneFactory>(
  'ATLAS_GLOBE_SCENE_FACTORY',
  {
    providedIn: 'root',
    factory: () => async (host, callbacks) => {
      const { AtlasGlobeScene } = await import('./globe.scene');
      return new AtlasGlobeScene(host, callbacks);
    },
  }
);

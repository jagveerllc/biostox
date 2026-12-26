import type { SceneOverlay } from '../scene-overlay';
export interface GlobeCluster {
  x: number;
  y: number;
  ids: string[];
}
export type GlobeLayer = 'sites' | 'clusters' | 'density';

export interface GlobeSite {
  entityId: string;
  count?: number;
  label: string;
  latitude: number;
  longitude: number;
  domainIds: readonly string[];
}

export interface GlobeView {
  sites: readonly GlobeSite[];
  selectedId: string | null;
  layer?: GlobeLayer;
  overlay?: SceneOverlay;
  metricTitle?: string;
}

export interface GlobeSceneController {
  update(view: GlobeView): void;
  zoomToCluster?(id: string): void;
  zoom(factor: number): void;
  rotate(longitude: number, latitude: number): void;
  reset(): void;
  setMotion(enabled: boolean): void;
  setVisible(visible: boolean): void;
  dispose(): void;
}

export interface GlobeSceneCallbacks {
  select(entityId: string): void;
  clusters?(clusters: GlobeCluster[]): void;
  hover(label: string | null): void;
  surfaceUnavailable(): void;
  unavailable(): void;
}

/** Preserve every distinct validated supplied location; never infer or truncate coordinates. */
export function validGlobeSites(sites: readonly GlobeSite[]): GlobeSite[] {
  const ids = new Set<string>();
  return sites.filter((site) => {
    if (
      !site ||
      typeof site.entityId !== 'string' ||
      !site.entityId.trim() ||
      typeof site.label !== 'string' ||
      !site.label.trim() ||
      !Array.isArray(site.domainIds) ||
      !Number.isFinite(site.latitude) ||
      !Number.isFinite(site.longitude) ||
      Math.abs(site.latitude) > 90 ||
      Math.abs(site.longitude) > 180 ||
      ids.has(site.entityId)
    )
      return false;
    ids.add(site.entityId);
    return true;
  });
}

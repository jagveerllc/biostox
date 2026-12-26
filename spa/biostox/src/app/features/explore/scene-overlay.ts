import type { MetricPoint } from './explore-metrics';

export type ScenePoint = MetricPoint;
export type SceneOverlay = ReadonlyMap<string, ScenePoint | null> | null;

export interface ModelDisplay {
  setMotion?(reduced: boolean, orbit: boolean): void;
  setOverlay?(values: SceneOverlay): void;
}

export const METRIC_TINT = { positive: '#34e0bb', negative: '#ffb756', neutral: '#8499ad' };

export function metricColor(point: ScenePoint | null | undefined): string {
  if (!point?.intensity) return METRIC_TINT.neutral;
  return point.direction < 0 ? METRIC_TINT.negative : METRIC_TINT.positive;
}

import { computed, inject, Injectable, linkedSignal, signal } from '@angular/core';
import { formatNumber } from '@jagveerllc/platform/i18n';
import { ExploreApi } from '@/core/intelligence/explore.api';
import type { MetricFrame, MetricSample } from '@/core/intelligence/explore-metrics.types';
import { ExploreState } from '@/core/intelligence/explore.state';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';

export type LensMetric = 'activity' | 'funding' | 'growth' | 'companies';
export type FundingMeasure = 'awards' | 'nih' | 'nsf';

export interface MetricPoint {
  value: number | null;
  intensity: number | null;
  label: string;
  direction: -1 | 0 | 1;
}

const titles = {
  activity: 'Developments',
  growth: 'Activity growth',
  companies: 'Distinct companies',
  awards: 'Research awards',
  nih: 'NIH awards · USD',
  nsf: 'NSF estimates · USD',
};

/** A value of the metric as the page writes it: a count, dollars or a change in percent. `compact` is for small labels. */
export function metricText(value: number, unit: string, compact = false): string {
  const short = compact ? ({ notation: 'compact', maximumFractionDigits: 1 } as const) : {};
  if (unit === 'growth')
    return formatNumber(value / 100, {
      style: 'percent',
      signDisplay: 'exceptZero',
      maximumFractionDigits: 1,
      ...short,
    });
  if (unit === 'nih' || unit === 'nsf')
    return formatNumber(value, {
      style: 'currency',
      currency: 'USD',
      maximumFractionDigits: 2,
      ...short,
    });
  return formatNumber(value, { maximumFractionDigits: 1, ...short });
}

/** Calendar dates are UTC day numbers, including both endpoints as in Explore. */
export function days(frame: MetricFrame): number {
  return (Date.parse(frame.through) - Date.parse(frame.from)) / 86400000 + 1;
}

export function measure(
  sample: MetricSample | undefined,
  metric: LensMetric,
  funding: FundingMeasure,
  comparison: { recent: number; prior: number } | null
): number | null {
  if (metric === 'activity') return sample?.activity ?? 0;
  if (metric === 'companies') return sample?.companies ?? 0;
  if (metric === 'funding') {
    if (funding === 'awards') return sample?.awards ?? 0;
    return (funding === 'nih' ? sample?.nihUsd : sample?.nsfUsd) ?? null;
  }
  if (!comparison?.prior) return null;
  return (100 * (comparison.recent - comparison.prior)) / comparison.prior;
}

function point(value: number | null, peak: number, unit: string): MetricPoint {
  return {
    value,
    intensity: value === null ? null : peak ? Math.min(1, Math.abs(value) / peak) : 0,
    label: value === null ? '—' : metricText(value, unit),
    direction: value === null || value === 0 ? 0 : value > 0 ? 1 : -1,
  };
}

/** Scoped to ExplorePage. Playback changes only the frame, never filters, pagination or the network request. */
@Injectable()
export class ExploreMetrics {
  private readonly state = inject(ExploreState);
  private readonly api = inject(ExploreApi);
  readonly enabled = linkedSignal(() => {
    this.state.accessKey();
    return false;
  });
  readonly metric = signal<LensMetric>('activity');
  readonly funding = signal<FundingMeasure>('awards');
  readonly unit = computed(() => {
    const metric = this.metric();
    return metric === 'funding' ? this.funding() : metric;
  });
  readonly title = computed(() => titles[this.unit()]);
  readonly retry = signal(0);
  readonly load = keyedLoad(
    keyedRequest(() => {
      const slug = this.state.slug();
      if (!this.enabled() || !slug || this.state.status() !== 'ready') return null;
      const lens = this.state.lens();
      const filters = this.state.currentFilters();
      return {
        slug,
        lens,
        filters,
        key: JSON.stringify([this.state.accessKey(), lens, filters, this.retry()]),
      };
    }),
    (r) => this.api.metrics(r.slug, r.lens, r.filters)
  );

  readonly series = computed(() => this.load().value);
  readonly periods = computed(() => this.series()?.periods ?? []);
  readonly index = linkedSignal(() => this.periods().length);
  readonly overview = computed(() => this.index() === this.periods().length);
  readonly frame = computed(() => this.periods()[this.index()] ?? this.series()?.full ?? null);
  readonly active = computed(() => !!this.frame());
  readonly previous = computed(() => {
    const before = this.periods()[this.index() - 1];
    const now = this.frame();
    return !this.overview() && before && now && days(before) === days(now) ? before : null;
  });
  private readonly measures = computed(() => {
    const current = this.frame();
    const full = this.series()?.full;
    if (!current || !full) return null;
    const values = new Map(current.values.map((v) => [v.key, v]));
    const previous = this.previous();
    const prior = new Map(previous?.values.map((v) => [v.key, v]));
    const keys = new Set(full.values.map((v) => v.key));
    for (const s of this.state.structures()) {
      if (s.lens === this.state.lens()) keys.add(s.id);
    }
    const read = (s?: MetricSample, p?: MetricSample) =>
      measure(
        s,
        this.metric(),
        this.funding(),
        this.overview()
          ? (s ?? null)
          : previous
            ? { recent: s?.activity ?? 0, prior: p?.activity ?? 0 }
            : null
      );
    const raw = new Map<string, number | null>();
    let peak: number | null = null;
    for (const key of keys) {
      const value = read(values.get(key), prior.get(key));
      raw.set(key, value);
      if (value !== null) peak = Math.max(peak ?? 0, Math.abs(value));
    }
    const points = new Map<string, MetricPoint>();
    for (const [key, value] of raw) points.set(key, point(value, peak ?? 0, this.unit()));
    return {
      points,
      peak,
      summary: point(read(current.summary, previous?.summary), peak ?? 0, this.unit()),
    };
  });

  readonly summary = computed(() => this.measures()?.summary ?? null);
  readonly peak = computed(() => {
    const peak = this.measures()?.peak;
    return peak == null ? null : point(peak, peak, this.unit()).label;
  });
  point(key: string): MetricPoint | null {
    return this.measures()?.points.get(key) ?? null;
  }
}

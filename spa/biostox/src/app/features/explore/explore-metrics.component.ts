import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  linkedSignal,
} from '@angular/core';
import { formatDay } from './development/development-text';
import { days, ExploreMetrics, type LensMetric } from './explore-metrics';

@Component({
  selector: 'app-explore-metrics',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './explore-metrics.component.html',
  styleUrl: './explore-metrics.component.css',
})
export class ExploreMetricsComponent {
  readonly m = inject(ExploreMetrics);
  readonly increment = (value: number) => value + 1;
  readonly modes = [
    { id: 'activity', label: 'Activity' },
    { id: 'funding', label: 'Funding' },
    { id: 'growth', label: 'Growth' },
    { id: 'companies', label: 'Companies' },
  ] as const;
  readonly playing = linkedSignal(() => {
    this.m.series();
    return false;
  });
  readonly dates = computed(() => {
    const frame = this.m.frame();
    if (!frame) return '';
    const from = formatDay(frame.from);
    return frame.from === frame.through ? from : from + ' – ' + formatDay(frame.through);
  });
  readonly bars = computed(() => {
    const counts = this.m.periods().map((period) => period.summary.activity);
    const peak = Math.max(1, ...counts);
    return counts.map((n) => (100 * n) / peak);
  });
  readonly comparison = computed(() => {
    const frame = this.m.frame();
    if (!frame) return '';
    if (!this.m.overview()) {
      const earlier = this.m.previous();
      return earlier
        ? 'vs. ' + formatDay(earlier.from) + ' – ' + formatDay(earlier.through)
        : 'No equal earlier period';
    }
    const n = Math.floor(days(frame) / 2);
    return n ? 'Last vs. first ' + n + (n === 1 ? ' day' : ' days') : 'One day only';
  });
  readonly coverage = computed(() => {
    const v = this.m.frame()?.summary;
    if (!v) return '';
    switch (this.m.unit()) {
      case 'nih':
        return v.nihReported + ' of ' + v.nihAwards + ' NIH amounts reported';
      case 'nsf':
        return v.nsfReported + ' of ' + v.nsfAwards + ' NSF estimates reported';
      case 'awards':
        return (
          v.nihAwards +
          ' NIH · ' +
          v.nsfAwards +
          ' NSF · ' +
          (v.nihReported + v.nsfReported) +
          ' with amounts'
        );
      case 'growth':
        return this.comparison();
      case 'companies':
        return v.linked + ' of ' + v.activity + ' records linked to issuers';
      default:
        return 'By record date';
    }
  });

  constructor() {
    effect((cleanup) => {
      if (!this.playing()) return;
      const timer = setInterval(() => {
        const last = this.m.periods().length - 1;
        this.m.index.update((i) => Math.min(i + 1, last));
        if (this.m.index() >= last) this.playing.set(false);
      }, 1600);
      cleanup(() => clearInterval(timer));
    });
  }

  select(metric: LensMetric) {
    const close = this.m.enabled() && this.m.metric() === metric;
    this.m.metric.set(metric);
    this.m.enabled.set(!close);
  }

  seek(index: number) {
    this.playing.set(false);
    this.m.index.set(index);
  }

  play() {
    if (this.m.index() >= this.m.periods().length - 1) this.m.index.set(0);
    this.playing.update((on) => !on);
  }
}

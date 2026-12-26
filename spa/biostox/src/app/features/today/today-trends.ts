import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ATLAS_DOMAINS } from '@/core/intelligence/atlas.types';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { NO_FILTERS, type ExploreSince } from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { formatDay } from '../explore/development/development-text';
import { days, measure, metricText } from '../explore/explore-metrics';
import { compactUsd } from '../explore/funding/usd';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

@Component({
  selector: 'app-today-trends',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RegionNumberPipe, RouterLink],
  styleUrl: './today-trends.css',
  templateUrl: './today-trends.html',
})
export class TodayTrends {
  readonly slug = input.required<string>();
  readonly since = input.required<ExploreSince>();
  readonly revision = input.required<number>();
  private readonly ws = inject(WorkspaceService);
  private readonly access = inject(WorkspaceService).access;
  private readonly api = inject(ExploreApi);
  readonly history = keyedLoad(
    keyedRequest(() => {
      const access = this.access();
      const slug = this.slug();
      return access && slug === this.ws.current()?.slug
        ? {
            slug,
            since: this.since(),
            key: JSON.stringify([access, this.since(), this.revision()]),
          }
        : null;
    }),
    (r) => this.api.metrics(r.slug, 'domains', { ...NO_FILTERS, since: r.since })
  );
  readonly frame = computed(() => this.history().value?.full);
  readonly format = formatDay;
  readonly span = computed(() => {
    const frame = this.frame();
    return frame ? Math.floor(days(frame) / 2) : 0;
  });
  readonly rows = computed(() => {
    const series = this.history().value;
    if (!series?.full) return [];
    return series.full.values
      .map((sample) => {
        const label = ATLAS_DOMAINS.find((domain) => domain.id === sample.key)?.label ?? sample.key;
        const counts = series.periods.map(
          (frame) => frame.values.find((x) => x.key === sample.key)?.activity ?? 0
        );
        const peak = Math.max(1, ...counts);
        const growth = measure(sample, 'growth', 'awards', sample);
        const amounts = [
          sample.nihUsd != null ? compactUsd(sample.nihUsd) + ' NIH' : '',
          sample.nsfUsd != null ? compactUsd(sample.nsfUsd) + ' NSF est.' : '',
        ]
          .filter(Boolean)
          .join(' · ');
        return {
          ...sample,
          label,
          amounts,
          growth,
          change: growth === null ? '—' : metricText(growth, 'growth'),
          bars: counts.map((n) => (100 * n) / peak),
          description: 'Record counts in date order, ' + counts.join(', '),
        };
      })
      .sort((a, b) => b.activity - a.activity || a.label.localeCompare(b.label))
      .slice(0, 5);
  });
}

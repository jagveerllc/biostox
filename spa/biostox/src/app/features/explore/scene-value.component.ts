import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ExploreMetrics, metricText } from './explore-metrics';

/** Compact metric for small labels. Expose the precise value and unit as well. */
@Component({
  selector: 'app-scene-value',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[style.color]': 'color()',
    '[attr.title]': 'description()',
  },
  template: `
    <span aria-hidden="true">{{ label() }}</span>
    <span class="sr-only">{{ description() }}</span>
  `,
  styles: `
    :host {
      display: inline-block;
      font: 600 11px/1.25 var(--font-mono, monospace);
      font-variant-numeric: tabular-nums;
      white-space: nowrap;
    }
  `,
})
export class SceneValueComponent {
  readonly id = input.required<string>();
  private readonly metrics = inject(ExploreMetrics);
  private readonly point = computed(() => this.metrics.point(this.id()));
  /** The page's own shades of the models' colours (`metricColor`), readable on either theme. */
  readonly color = computed(() => {
    const point = this.point();
    if (!point?.intensity) return 'var(--color-fg-3)';
    return point.direction < 0 ? 'var(--color-warning-fg)' : 'var(--accent-fg)';
  });
  readonly description = computed(
    () => this.metrics.title() + ' · ' + (this.point()?.label ?? '—')
  );
  readonly label = computed(() => {
    const point = this.point();
    if (point?.value == null) return '—';
    if (point.label.length <= 8) return point.label;
    return metricText(point.value, this.metrics.unit(), true);
  });
}

import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ExploreMetrics } from './explore-metrics';

/** Shared by subject and company cards. The per-frame value stays distinct from the total result count. */
@Component({
  selector: 'span[appRecordMetric]',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[hidden]': '!point()' },
  template: `
    @if (point(); as value) {
      <span [class.loss]="value.direction < 0" [style.--fill]="(value.intensity ?? 0) * 100 + '%'">
        {{ metrics?.title() }} · {{ value.label }}
      </span>
    }
  `,
  styles: `
    span {
      display: block;
      padding: 5px 7px;
      font-size: 11px;
      color: var(--color-fg);
      overflow-wrap: anywhere;
      background: linear-gradient(
        90deg,
        var(--color-accent-soft) var(--fill),
        transparent var(--fill)
      );
      border-left: 2px solid currentColor;
    }
    .loss {
      color: var(--color-danger-fg);
      background: linear-gradient(
        90deg,
        color-mix(in srgb, var(--color-danger-fg) 12%, transparent) var(--fill),
        transparent var(--fill)
      );
    }
  `,
})
export class RecordMetricComponent {
  readonly key = input.required<string>({ alias: 'appRecordMetric' });
  readonly metrics = inject(ExploreMetrics, { optional: true });
  readonly point = computed(() => (this.metrics?.active() ? this.metrics.point(this.key()) : null));
}

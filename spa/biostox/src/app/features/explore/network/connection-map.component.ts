import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  output,
} from '@angular/core';
import {
  type ExploreSubject,
  SUBJECT_KINDS,
  type SubjectKind,
} from '@/core/intelligence/explore.types';
import { ExploreMetrics } from '../explore-metrics';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

const palette: Record<SubjectKind, string> = {
  Organization: 'var(--color-data-1)',
  Intervention: 'var(--color-data-2)',
  Condition: 'var(--color-data-3)',
  Technology: 'var(--color-data-4)',
  Product: 'var(--color-data-5)',
  Other: 'var(--color-fg-2)',
};
const pageSize = 6;

/** One hop at a time. Every edge is supported by records naming both ends in these results. */
@Component({
  selector: 'app-connection-map',
  imports: [RegionNumberPipe],
  templateUrl: './connection-map.component.html',
  styleUrl: './connection-map.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ConnectionMapComponent {
  readonly focus = input.required<ExploreSubject>();
  readonly connections = input.required<ExploreSubject[]>();
  readonly picked = output<string>();
  readonly read = output<void>();
  readonly metrics = inject(ExploreMetrics, { optional: true });
  readonly active = linkedSignal(() => {
    this.connections();
    return '';
  });
  readonly page = linkedSignal(() => {
    this.connections();
    return 0;
  });
  readonly pages = computed(() => Math.ceil(this.connections().length / pageSize));
  readonly kindNames = SUBJECT_KINDS;
  readonly hubColor = computed(() => palette[this.focus().kind]);
  readonly nodes = computed(() => {
    const start = this.page() * pageSize;
    const items = this.connections().slice(start, start + pageSize);
    const max = Math.max(1, ...this.connections().map((n) => n.count));
    return items.map((n, index) => {
      const left = index % 2 === 0;
      const rows = left ? Math.ceil(items.length / 2) : Math.floor(items.length / 2);
      const y =
        items.length === 2 ? (left ? 32 : 68) : 50 + (Math.floor(index / 2) - (rows - 1) / 2) * 32;
      const x = left ? 16 : 84;
      const bend = left ? 29 : 71;
      const point = this.metrics?.active() ? this.metrics.point(n.id) : null;
      const scale = this.metrics?.active() ? (point?.intensity ?? 0) : n.count / max;
      return {
        ...n,
        x,
        y,
        color: palette[n.kind],
        width: 1.5 + 5 * Math.sqrt(scale),
        value: this.metrics?.active() ? (point?.label ?? '—') : n.count,
        path: 'M50 50 C' + bend + ' 50 ' + (left ? 35 : 65) + ' ' + y + ' ' + x + ' ' + y,
      };
    });
  });
  readonly highlighted = computed(() => this.nodes().find((n) => n.id === this.active()));
  turn(delta: number) {
    this.active.set('');
    this.page.update((p) => Math.max(0, Math.min(this.pages() - 1, p + delta)));
  }
}

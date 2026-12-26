import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { ExploreMetrics } from '../explore-metrics';
import type { MarketRow } from './discovery-markets.component';
import { formatPercent, formatAsOf } from './market-format';

interface Box {
  x: number;
  y: number;
  width: number;
  height: number;
}
export interface Tile extends Box {
  row: MarketRow;
}

/** Partition the longer side near half the remaining weight. Area represents the number of matched records. */
export function marketTiles(
  rows: readonly MarketRow[],
  box: Box = { x: 0, y: 0, width: 100, height: 100 }
): Tile[] {
  if (!rows.length) return [];
  if (rows.length === 1) return [{ row: rows[0], ...box }];
  const total = rows.reduce((sum, r) => sum + r.matches, 0);
  let left = rows[0].matches;
  let i = 1;
  while (i < rows.length - 1 && left + rows[i].matches / 2 < total / 2) {
    left += rows[i++].matches;
  }
  const fraction = left / total;
  const { x, y, width, height } = box;
  const across = width >= height;
  return [
    ...marketTiles(
      rows.slice(0, i),
      across
        ? { x, y, width: width * fraction, height }
        : { x, y, width, height: height * fraction }
    ),
    ...marketTiles(
      rows.slice(i),
      across
        ? { x: x + width * fraction, y, width: width * (1 - fraction), height }
        : { x, y: y + height * fraction, width, height: height * (1 - fraction) }
    ),
  ];
}

const shade = (token: string, percent: number) =>
  `color-mix(in srgb, var(--color-${token}) ${percent}%, var(--color-surface))`;

@Component({
  selector: 'app-market-map',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './market-map.component.html',
  styleUrl: './market-map.component.css',
})
export class MarketMapComponent {
  readonly rows = input.required<readonly MarketRow[]>();
  readonly selected = input<string | null>(null);
  readonly chosen = output<string>();
  readonly highlighted = signal<string | null>(null);
  readonly metrics = inject(ExploreMetrics, { optional: true });
  readonly tiles = computed(() =>
    marketTiles(
      this.rows()
        .filter((r) => r.matches > 0)
        .sort((a, b) => b.matches - a.matches || a.company.symbol.localeCompare(b.company.symbol))
        .slice(0, 16)
    )
  );
  readonly focus = computed(
    () =>
      this.tiles().find((t) => t.row.company.symbol === (this.highlighted() ?? this.selected()))
        ?.row ?? this.tiles()[0]?.row
  );
  readonly quotes = computed(() => this.tiles().some((t) => t.row.quote));
  readonly percent = formatPercent;
  readonly asOf = formatAsOf;
  tint(row: MarketRow): string {
    const point = this.metrics?.point(row.company.symbol);
    if (this.metrics?.active()) {
      if (point?.intensity == null) return 'var(--color-surface-2)';
      return shade(point.direction < 0 ? 'danger-fg' : 'accent-fg', 8 + point.intensity * 32);
    }
    if (this.quotes())
      return !row.quote || row.quote.changePercent === 0
        ? 'var(--color-surface-2)'
        : shade(row.quote.changePercent > 0 ? 'accent-fg' : 'danger-fg', 28);
    const exchange = row.company.exchange.toLowerCase();
    return `color-mix(in srgb, var(--color-data-${exchange === 'nasdaq' ? 1 : exchange === 'nyse' ? 2 : 3}) 24%, var(--color-surface))`;
  }
}

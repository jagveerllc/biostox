import { Component, computed, effect, input, signal } from '@angular/core';
import { formatPercent, formatPrice } from './market-format';
import type { CompanyEvent } from './company-facts.api';
import type { MarketBar } from './markets.api';
import { formatDate, formatNumber } from '@jagveerllc/platform/i18n';

export type MarketPeriod = 1 | 3 | 6;

/**
 * A company's daily closes for the last 1, 3 or 6 months as an inline SVG line. Pointer movement over the chart, or
 * {@link move} from the arrow keys on the focused card, inspects a single close.
 */
@Component({
  selector: 'app-market-price-chart',
  templateUrl: './market-price-chart.component.html',
  styleUrl: './market-price-chart.component.css',
})
export class MarketPriceChartComponent {
  readonly history = input<readonly MarketBar[]>([]);
  readonly period = input<MarketPeriod>(6);
  readonly symbol = input.required<string>();
  /** ISO 4217 code for the axis and inspected prices; null shows bare numbers. */
  readonly currency = input<string | null>('USD');
  /** The closes are still loading. */
  readonly loading = input(false);
  readonly events = input<readonly CompanyEvent[]>([]);
  readonly inspectable = input(false);
  readonly markers = computed(() => {
    const chart = this.chart();
    if (!chart) return [];
    const start = Date.parse(chart.first.date);
    const span = Date.parse(chart.last.date) - start;
    const dates = new Map<string, string[]>();
    for (const event of this.events()) {
      if (event.date < chart.first.date || event.date > chart.last.date) continue;
      dates.set(event.date, [...(dates.get(event.date) ?? []), event.title]);
    }
    return [...dates].map(([date, titles]) => ({
      date,
      label: date + ' · ' + titles.join(' · '),
      x: 4 + (268 * (Date.parse(date) - start)) / span,
    }));
  });
  readonly activeIndex = signal<number | null>(null);
  readonly gradientId = computed(
    () => `market-area-${this.symbol().replace(/[^a-zA-Z0-9-]/g, '-')}`
  );
  readonly points = computed(() => {
    const valid = this.history()
      .filter(
        (p) =>
          /^\d{4}-\d{2}-\d{2}$/.test(p.date) &&
          Number.isFinite(Date.parse(p.date)) &&
          Number.isFinite(p.close) &&
          p.close > 0
      )
      .sort((a, b) => a.date.localeCompare(b.date))
      .filter((p, index, all) => index === 0 || p.date !== all[index - 1].date);
    const last = valid.at(-1);
    if (!last) return [];
    const cutoff = new Date(`${last.date}T00:00:00Z`);
    const day = cutoff.getUTCDate();
    cutoff.setUTCDate(1);
    cutoff.setUTCMonth(cutoff.getUTCMonth() - this.period());
    const monthEnd = new Date(
      Date.UTC(cutoff.getUTCFullYear(), cutoff.getUTCMonth() + 1, 0)
    ).getUTCDate();
    cutoff.setUTCDate(Math.min(day, monthEnd));
    return valid.filter((p) => Date.parse(p.date) >= cutoff.getTime());
  });
  readonly chart = computed(() => {
    const points = this.points();
    if (points.length < 2) return null;
    const first = points[0];
    const last = points[points.length - 1];
    const min = Math.min(...points.map((p) => p.close));
    const max = Math.max(...points.map((p) => p.close));
    const padding = Math.max((max - min) * 0.12, max * 0.002);
    const low = Math.max(0, min - padding);
    const high = max + padding;
    const start = Date.parse(first.date);
    const duration = Date.parse(last.date) - start;
    const plotted = points.map((point) => ({
      ...point,
      x: 4 + ((Date.parse(point.date) - start) / duration) * 268,
      y: 102 - ((point.close - low) / (high - low)) * 92,
    }));
    const line = plotted
      .map((p, i) => `${i ? 'L' : 'M'}${p.x.toFixed(2)},${p.y.toFixed(2)}`)
      .join(' ');
    const change = ((last.close - first.close) / first.close) * 100;
    return { first, last, low, high, plotted, line, area: `${line} L272,112 L4,112 Z`, change };
  });
  readonly activePoint = computed(() => {
    const index = this.activeIndex();
    return index === null ? null : (this.chart()?.plotted[index] ?? null);
  });
  readonly description = computed(() => {
    const chart = this.chart();
    return chart
      ? `${this.symbol()} daily closing prices, ${this.date(chart.first.date)} to ${this.date(chart.last.date)}. ${this.price(chart.first.close)} to ${this.price(chart.last.close)}, ${this.change(chart.change)} over the displayed period. Use left and right arrow keys to inspect prices.`
      : `${this.symbol()}: price history unavailable.`;
  });

  constructor() {
    effect(() => {
      this.points();
      this.activeIndex.set(null);
    });
  }
  inspect(event: PointerEvent): void {
    const chart = this.chart();
    if (!chart) return;
    const bounds = (event.currentTarget as SVGSVGElement).getBoundingClientRect();
    if (!bounds.width) return;
    const x = ((event.clientX - bounds.left) / bounds.width) * 320;
    let nearest = 0;
    for (let i = 1; i < chart.plotted.length; i++) {
      if (Math.abs(chart.plotted[i].x - x) < Math.abs(chart.plotted[nearest].x - x)) nearest = i;
    }
    this.activeIndex.set(nearest);
  }
  move(direction: number, event: Event): void {
    const chart = this.chart();
    if (!chart) return;
    event.preventDefault();
    const current = this.activeIndex() ?? (direction < 0 ? chart.plotted.length : -1);
    this.activeIndex.set(Math.max(0, Math.min(chart.plotted.length - 1, current + direction)));
  }
  clear(): void {
    this.activeIndex.set(null);
  }
  price(value: number): string {
    return formatPrice(value, this.currency());
  }
  axis(value: number): string {
    return formatNumber(value, { maximumFractionDigits: value < 10 ? 2 : 0 });
  }
  date(value: string): string {
    return formatDate(value);
  }
  shortDate(value: string): string {
    return formatDate(value, { month: 'short', day: 'numeric', timeZone: 'UTC' });
  }
  change(value: number): string {
    return formatPercent(value);
  }
}

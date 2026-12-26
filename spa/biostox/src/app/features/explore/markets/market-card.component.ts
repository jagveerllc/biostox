import { RecordMetricComponent } from '../record-metric.component';
import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { APP_CONFIG } from '@/core/config';
import { formatAsOf, formatChange, formatPercent, formatPrice } from './market-format';
import { MarketPriceChartComponent, type MarketPeriod } from './market-price-chart.component';
import type { MarketRow } from './discovery-markets.component';
import { RegionNumberPipe, formatDate } from '@jagveerllc/platform/i18n';

/**
 * One company in the Markets lens: its identity, the developments in the results that name it and, with market data,
 * its price and chart with their provider and time. The card is one button; the arrow keys on it step through the
 * chart's closes.
 */
@Component({
  selector: 'app-market-card',
  imports: [RegionNumberPipe, MarketPriceChartComponent, RecordMetricComponent],
  templateUrl: './market-card.component.html',
  styleUrl: './market-card.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MarketCardComponent {
  readonly row = input.required<MarketRow>();
  readonly maxMatches = input(0);
  readonly selected = input(false);
  readonly period = input<MarketPeriod>(6);
  readonly listLoading = input(false);
  readonly chosen = output<void>();
  readonly marketData = inject(APP_CONFIG).settings.marketData;
  readonly chart = viewChild(MarketPriceChartComponent);

  readonly price = formatPrice;
  readonly signed = formatChange;
  readonly percent = formatPercent;
  readonly asOf = formatAsOf;
  readonly tradingDay = formatDate;
}

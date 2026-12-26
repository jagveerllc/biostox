import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  output,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { catchError, forkJoin, of } from 'rxjs';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { CompanyFactsApi, METRICS, displayAmount, displayPeriod } from './company-facts.api';
import type { MarketRow } from './discovery-markets.component';
import { formatPercent } from './market-format';
import { MarketsApi } from './markets.api';
import { milestone, stageLabel } from './pipeline-text';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

const colors = [
  'var(--color-data-1)',
  'var(--color-data-2)',
  'var(--color-data-3)',
  'var(--color-data-4)',
  'var(--color-data-5)',
];

/** Compare closes only on shared trading days. Never carry a missing observation forward. */
export function relativeCloses(rows: readonly MarketRow[], months: number) {
  const histories = rows.map(
    (r) =>
      new Map(
        (r.history?.bars ?? [])
          .filter(
            (b) => b.close > 0 && Number.isFinite(b.close) && Number.isFinite(Date.parse(b.date))
          )
          .map((b) => [b.date, b.close])
      )
  );
  if (histories.length < 2) return null;
  const common = [...histories[0].keys()]
    .filter((date) => histories.every((h) => h.has(date)))
    .sort();
  const last = common.at(-1);
  if (!last) return null;
  const cutoff = new Date(last + 'T00:00:00Z');
  const day = cutoff.getUTCDate();
  cutoff.setUTCDate(1);
  cutoff.setUTCMonth(cutoff.getUTCMonth() - months);
  cutoff.setUTCDate(
    Math.min(
      day,
      new Date(Date.UTC(cutoff.getUTCFullYear(), cutoff.getUTCMonth() + 1, 0)).getUTCDate()
    )
  );
  const dates = common.filter((date) => Date.parse(date) >= cutoff.getTime());
  if (dates.length < 2) return null;
  const first = dates[0];
  const series = histories.map((h) => dates.map((d) => 100 * (h.get(d)! / h.get(first)! - 1)));
  const min = Math.min(0, ...series.flat());
  const max = Math.max(0, ...series.flat());
  const x = (d: string) =>
    4 + (492 * (Date.parse(d) - Date.parse(first))) / (Date.parse(last) - Date.parse(first));
  const y = (v: number) => (max === min ? 80 : 150 - (140 * (v - min)) / (max - min));
  return {
    first,
    last,
    baseline: y(0),
    min,
    max,
    lines: series.map((values, i) => ({
      symbol: rows[i].company.symbol,
      provider: rows[i].history?.provider,
      color: colors[i],
      change: values.at(-1)!,
      points: values.map((v, j) => x(dates[j]) + ',' + y(v)).join(' '),
    })),
  };
}

@Component({
  selector: 'app-market-peers',
  imports: [RegionNumberPipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './market-peers.component.html',
  styleUrl: './market-peers.component.css',
})
export class MarketPeersComponent {
  readonly rows = input.required<readonly MarketRow[]>();
  readonly options = input.required<readonly MarketRow[]>();
  readonly slug = input.required<string>();
  readonly period = input.required<number>();
  readonly priced = input.required<boolean>();
  readonly selected = input<string | null>(null);
  /** The symbols of the companies that are compared, now and after each change. */
  readonly compared = output<readonly string[]>();
  readonly choices = linkedSignal<string, string[]>({
    source: () => JSON.stringify([this.slug(), this.rows().map((r) => r.company.symbol)]),
    computation: (_, prior) => {
      const symbols = this.rows().map((r) => r.company.symbol);
      const keep = prior?.value.filter((s) => symbols.includes(s)) ?? [];
      const initial = [this.selected(), ...this.options().map((r) => r.company.symbol), ...symbols];
      return [
        ...new Set([
          ...keep,
          ...initial.filter((s): s is string => s !== null && symbols.includes(s)),
        ]),
      ].slice(0, Math.max(keep.length, 2));
    },
  });
  readonly peers = computed(() =>
    this.choices()
      .map((s) => this.rows().find((r) => r.company.symbol === s)!)
      .filter(Boolean)
  );
  readonly pricesLoading = computed(() =>
    this.peers().some((row) => !row.history || row.history.status === 'loading')
  );
  readonly comparison = computed(() => relativeCloses(this.peers(), this.period()));
  private readonly api = inject(MarketsApi);
  private readonly financials = inject(CompanyFactsApi);
  readonly load = keyedLoad(
    keyedRequest(() => {
      const slug = this.slug();
      const choices = this.choices();
      return choices.length >= 2 ? { slug, choices, key: JSON.stringify([slug, choices]) } : null;
    }),
    ({ slug, choices }) =>
      forkJoin(
        choices.map((symbol) =>
          forkJoin({
            pipeline: this.api.pipeline(slug, symbol).pipe(catchError(() => of(null))),
            financials: this.financials.get(slug, symbol).pipe(catchError(() => of(null))),
          })
        )
      )
  );
  readonly columns = computed(() =>
    this.peers().map((row, index) => {
      const data = this.load().value?.[index];
      const studies = data?.pipeline?.studies ?? [];
      const phases = ['EARLY_PHASE1', 'PHASE1', 'PHASE2', 'PHASE3', 'PHASE4', 'NA']
        .map((stage) => ({
          label: stageLabel(stage),
          count: studies.filter((s) => s.stage === stage).length,
        }))
        .filter((p) => p.count > 0);
      const next = data?.pipeline?.upcoming[0];
      const facts = Object.entries(METRICS).map(([metric, label]) => ({
        label,
        fact: data?.financials?.facts.find((f) => f.metric === metric),
      }));
      return {
        row,
        symbol: row.company.symbol,
        color: colors[index],
        data,
        phases,
        studies,
        next,
        nextDate: next && milestone(next),
        facts,
      };
    })
  );
  readonly amount = displayAmount;
  readonly span = displayPeriod;
  readonly percent = formatPercent;

  constructor() {
    effect(() => this.compared.emit(this.choices()));
  }

  change(index: number, symbol: string): void {
    if (
      !this.rows().some((r) => r.company.symbol === symbol) ||
      this.choices().includes(symbol) ||
      index >= 5
    )
      return;
    const next = [...this.choices()];
    next[index] = symbol;
    this.choices.set(next);
  }
  remove(symbol: string): void {
    if (this.choices().length > 2) this.choices.update((rows) => rows.filter((s) => s !== symbol));
  }
}

import {
  Component,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  output,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, map, mergeMap, of } from 'rxjs';
import { APP_CONFIG } from '@/core/config';
import type { ExploreCompanyCount } from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { formatAsOf, formatPercent, formatPrice } from './market-format';
import { IexCreditComponent } from './iex-credit.component';
import { MarketMapComponent } from './market-map.component';
import { MarketPeersComponent } from './market-peers.component';
import { MarketCardComponent } from './market-card.component';
import type { MarketPeriod } from './market-price-chart.component';
import { type MarketBar, type MarketQuote, MarketsApi } from './markets.api';
import { RegionNumberPipe, formatDate } from '@jagveerllc/platform/i18n';

/** A company's daily closes as loaded for its card. */
export interface MarketHistory {
  status: 'loading' | 'ready' | 'error';
  bars: readonly MarketBar[];
  provider: string | null;
  currency: string | null;
}

export interface MarketRow {
  company: ExploreCompanyCount;
  matches: number;
  /** Developments naming the company over everything stored; null until the list loads. */
  linked: number | null;
  following: boolean;
  quote: MarketQuote | null;
  history: MarketHistory | null;
  /** The latest close, shown as the price when there is no quote (Polygon or IEX without Finnhub). */
  lastClose: MarketBar | null;
  currency: string | null;
}

/** How many cards show at first, and how many more each time. */
const CARDS = 24;
/** How many companies' closes load at once. */
const HISTORY_CONCURRENCY = 4;
const LOADING: MarketHistory = { status: 'loading', bars: [], provider: null, currency: null };

/**
 * Public companies linked to developments, with how many of the current results name each one (server facets).
 * With market data on the instance it adds each company's cached quote, attributed to its provider and time, and a
 * 1/3/6 month chart of daily closes, loaded for the companies on screen; without it, it requests no prices. Peer comparisons can read studies
 * and SEC data independently.
 */
@Component({
  selector: 'app-discovery-markets',
  imports: [
    RegionNumberPipe,
    RouterLink,
    IexCreditComponent,
    MarketCardComponent,
    MarketMapComponent,
    MarketPeersComponent,
  ],
  templateUrl: './discovery-markets.component.html',
  styleUrl: './discovery-markets.component.css',
})
export class DiscoveryMarketsComponent {
  readonly companies = input<readonly ExploreCompanyCount[]>([]);
  /** The workspace whose markets endpoints to read. */
  readonly slug = input<string | null>(null);
  readonly selectedSymbol = input<string | null>(null);
  readonly followingSymbols = input<readonly string[]>([]);
  readonly companySelected = output<string | null>();
  readonly search = signal('');
  readonly sortByTicker = signal(false);
  readonly pane = signal<'Cards' | 'Treemap' | 'Compare'>('Cards');
  readonly panes = ['Cards', 'Treemap', 'Compare'] as const;
  private readonly hasFollows = computed(() => this.followingSymbols().length > 0);
  readonly followingOnly = linkedSignal(() => {
    this.slug();
    this.hasFollows();
    return false;
  });
  readonly followingCount = computed(() => this.rows().filter((row) => row.following).length);
  readonly period = signal<MarketPeriod>(6);
  readonly periods: readonly MarketPeriod[] = [1, 3, 6];
  readonly marketData = inject(APP_CONFIG).settings.marketData;
  private readonly api = inject(MarketsApi);

  private readonly listing = keyedLoad(
    keyedRequest(() => {
      const slug = this.slug();
      return this.marketData && slug ? { key: slug, slug } : null;
    }),
    (r) => this.api.companies(r.slug)
  );
  private readonly listed = computed(
    () => new Map((this.listing().value ?? []).map((c) => [c.symbol, c]))
  );
  readonly listLoading = computed(() => this.listing().status === 'loading');

  private readonly histories = signal<{
    slug: string | null;
    bySymbol: Record<string, MarketHistory>;
  }>({ slug: null, bySymbol: {} });
  private readonly wanted = new Subject<{ slug: string; symbol: string }>();

  readonly rows = computed<MarketRow[]>(() => {
    const listed = this.listed();
    const histories = this.histories();
    const current = histories.slug === this.slug() ? histories.bySymbol : {};
    return this.companies().map((company) => {
      const entry = listed.get(company.symbol);
      const quote = entry?.quote ?? null;
      const history = current[company.symbol] ?? null;
      return {
        company,
        matches: company.count,
        linked: entry?.developmentCount ?? null,
        following: this.followingSymbols().includes(company.symbol),
        quote,
        history,
        lastClose: !quote && history?.bars.length ? history.bars[history.bars.length - 1] : null,
        currency: quote?.currency ?? history?.currency ?? null,
      };
    });
  });
  readonly closeProviders = computed(() => this.rows().map((row) => row.history?.provider));
  /** Keep the comparison scale stable when searching or switching to a watchlist. */
  readonly maxMatches = computed(() =>
    this.companies().reduce((max, company) => Math.max(max, company.count), 0)
  );
  readonly visibleRows = computed(() => {
    const query = this.search().trim().toLocaleLowerCase();
    const rows = this.rows().filter(
      (row) =>
        (!this.followingOnly() || row.following) &&
        (!query ||
          `${row.company.name} ${row.company.symbol} ${row.company.exchange}`
            .toLocaleLowerCase()
            .includes(query))
    );
    return this.sortByTicker()
      ? rows.sort((a, b) => a.company.symbol.localeCompare(b.company.symbol))
      : rows.sort((a, b) => b.matches - a.matches);
  });
  /** Another search, order or workspace starts at the top. */
  private readonly cards = linkedSignal(() => {
    this.slug();
    this.search();
    this.followingOnly();
    this.sortByTicker();
    return CARDS;
  });
  readonly shownRows = computed(() => this.visibleRows().slice(0, this.cards()));
  readonly selected = computed(
    () => this.rows().find((row) => row.company.symbol === this.selectedSymbol()) ?? null
  );
  /** The companies in Compare. */
  readonly compared = signal<readonly string[]>([]);
  /** The companies on screen, whose closes load. */
  private readonly charted = computed(
    () => {
      const pane = this.pane();
      const symbols =
        pane === 'Cards'
          ? this.shownRows().map((row) => row.company.symbol)
          : pane === 'Compare'
            ? this.compared()
            : [];
      const selected = this.selected()?.company.symbol;
      return [...new Set(selected ? [selected, ...symbols] : symbols)];
    },
    { equal: (a, b) => a.join() === b.join() }
  );

  /** The companies on screen whose price history couldn't be loaded. */
  readonly failedHistories = computed(() => {
    const failed = new Set(
      this.rows()
        .filter((row) => row.history?.status === 'error')
        .map((row) => row.company.symbol)
    );
    return this.charted().filter((symbol) => failed.has(symbol));
  });

  readonly price = formatPrice;
  readonly percent = formatPercent;
  readonly asOf = formatAsOf;
  readonly tradingDay = formatDate;

  constructor() {
    this.wanted
      .pipe(
        mergeMap(
          ({ slug, symbol }) =>
            this.api.detail(slug, symbol, '6M').pipe(
              map((detail): MarketHistory => ({
                status: 'ready',
                bars: detail.bars ?? [],
                provider: detail.barsProvider,
                currency: detail.quote?.currency ?? detail.issuer.currency,
              })),
              catchError(() => of<MarketHistory>({ ...LOADING, status: 'error' })),
              map((history) => ({ slug, symbol, history }))
            ),
          HISTORY_CONCURRENCY
        ),
        takeUntilDestroyed()
      )
      .subscribe(({ slug, symbol, history }) =>
        this.histories.update((h) =>
          h.slug === slug ? { slug, bySymbol: { ...h.bySymbol, [symbol]: history } } : h
        )
      );

    // Each company's closes load once per workspace, when it first shows.
    effect(() => {
      const slug = this.slug();
      const symbols = this.charted();
      if (!this.marketData || !slug) return;
      untracked(() => {
        const known = this.histories();
        const bySymbol = known.slug === slug ? { ...known.bySymbol } : {};
        const missing = symbols.filter((symbol) => !bySymbol[symbol]);
        if (known.slug === slug && !missing.length) return;
        for (const symbol of missing) bySymbol[symbol] = LOADING;
        this.histories.set({ slug, bySymbol });
        for (const symbol of missing) this.wanted.next({ slug, symbol });
      });
    });
  }

  /** Asks again for the price histories that failed. */
  retryHistories(): void {
    const { slug, bySymbol } = this.histories();
    const failed = this.failedHistories();
    if (!slug || !failed.length) return;
    this.histories.set({
      slug,
      bySymbol: { ...bySymbol, ...Object.fromEntries(failed.map((symbol) => [symbol, LOADING])) },
    });
    for (const symbol of failed) this.wanted.next({ slug, symbol });
  }

  showMore(): void {
    this.cards.update((cards) => cards + CARDS);
  }

  select(company: ExploreCompanyCount): void {
    this.companySelected.emit(company.symbol);
  }
  reset(): void {
    this.search.set('');
    this.followingOnly.set(false);
    this.companySelected.emit(null);
  }
  updateSearch(event: Event): void {
    this.search.set((event.target as HTMLInputElement).value);
  }
}

import { relativeCloses } from './market-peers.component';
import { marketTiles } from './market-map.component';
import { testPipeline, testStudy } from './markets.testing';
import { TestBed } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import type { ExploreCompanyCount } from '@/core/intelligence/explore.types';
import { DiscoveryMarketsComponent } from './discovery-markets.component';
import type { MarketCompany, MarketDetail } from './markets.api';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

const companies: ExploreCompanyCount[] = [
  { symbol: 'TEST', exchange: 'NASDAQ', name: 'Example Biotechnology', count: 5 },
  { symbol: 'OTHER', exchange: 'NYSE', name: 'Other Example Company', count: 2 },
];
const listed: MarketCompany[] = [
  {
    symbol: 'OTHER',
    exchange: 'NYSE',
    name: 'Other Example Company',
    developmentCount: 2,
    quote: null,
  },
  {
    symbol: 'TEST',
    exchange: 'NASDAQ',
    name: 'Example Biotechnology',
    developmentCount: 9,
    quote: {
      price: 228.5,
      change: 1.25,
      changePercent: 0.55,
      currency: 'USD',
      asOf: '2026-11-25T11:55:00Z',
      provider: 'Finnhub',
    },
  },
];
function detail(
  symbol: string,
  bars: MarketDetail['bars'],
  barsProvider: string | null
): MarketDetail {
  const company = listed.find((c) => c.symbol === symbol)!;
  return {
    issuer: {
      symbol,
      exchange: company.exchange,
      name: company.name,
      identitySourceUrl: 'https://example.org/listing',
      developmentCount: company.developmentCount,
      currency: 'USD',
    },
    quote: company.quote,
    bars,
    barsProvider,
  };
}
const closes = [
  { date: '2026-05-26', close: 100 },
  { date: '2026-08-24', close: 90 },
  { date: '2026-10-26', close: 110 },
  { date: '2026-11-23', close: 120 },
  { date: '2026-11-24', close: 125 },
];

function render(marketData: boolean, slug: string | null = 'acme', shown = companies) {
  TestBed.configureTestingModule({
    imports: [DiscoveryMarketsComponent],
    providers: [provideBiostox({ settings: { marketData } }), provideRouter([])],
  });
  const fixture = TestBed.createComponent(DiscoveryMarketsComponent);
  fixture.componentRef.setInput('companies', shown);
  fixture.componentRef.setInput('slug', slug);
  fixture.detectChanges();
  return {
    fixture,
    component: fixture.componentInstance,
    element: fixture.nativeElement as HTMLElement,
    http: TestBed.inject(HttpTestingController),
  };
}
const card = (element: HTMLElement, symbol: string) =>
  element.querySelector<HTMLElement>(`.market-card[data-symbol="${symbol}"]`)!;

describe('Discovery markets', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  describe('without market data', () => {
    it('allocates treemap area by matching records and selects the underlying company', () => {
      const { fixture, component, element } = render(false);
      const picked: string[] = [];
      component.companySelected.subscribe((symbol) => picked.push(symbol ?? ''));
      component.pane.set('Treemap');
      fixture.detectChanges();
      const tiles = marketTiles(component.rows());
      expect(tiles[0].width * tiles[0].height).toBeCloseTo((10000 * 5) / 7);
      expect(tiles[1].width * tiles[1].height).toBeCloseTo((10000 * 2) / 7);
      element.querySelector<HTMLButtonElement>('.tiles button')!.click();
      expect(picked).toEqual(['TEST']);
    });

    it('compares only common trading dates and keeps gaps out of the baseline', () => {
      const { component } = render(false);
      const rows = component.rows().map((r, i) => ({
        ...r,
        history: {
          status: 'ready' as const,
          bars: i ? closes.slice(1) : closes,
          provider: 'example',
          currency: 'USD',
        },
      }));
      const chart = relativeCloses(rows, 6)!;
      expect(chart.first).toBe('2026-08-24');
      expect(chart.lines[0].change).toBeCloseTo((100 * 35) / 90);
      expect(relativeCloses(rows.slice(0, 1), 6)).toBeNull();
    });

    it('compares studies even without price keys and with unavailable SEC data', () => {
      const { fixture, component, http, element } = render(false);
      component.pane.set('Compare');
      fixture.detectChanges();
      for (const c of companies) {
        const path = '/api/workspaces/acme/markets/' + c.symbol;
        http
          .expectOne(path + '/pipeline')
          .flush(testPipeline({ studyCount: 1, studies: [testStudy({ stage: 'PHASE3' })] }));
        http
          .expectOne(path + '/fundamentals')
          .flush({}, { status: 429, statusText: 'Too Many Requests' });
      }
      fixture.detectChanges();
      expect(element.querySelectorAll('app-market-peers article')).toHaveLength(2);
      expect(element.querySelector('app-market-peers article')?.textContent).toContain('Phase 3');
      expect(element.querySelector('app-market-peers article')?.textContent).toContain(
        'No figures available'
      );
    });
    it('lists companies with their development counts, says prices aren’t configured, and asks for none', () => {
      const { element, http } = render(false);
      const cards = element.querySelectorAll('.market-grid .market-card');
      expect(cards).toHaveLength(2);
      expect(cards[0].textContent).toContain('TEST');
      expect(cards[0].textContent).toContain('Example Biotechnology');
      expect(cards[0].textContent).toContain('5 developments');
      expect(element.querySelector('.market-note')?.textContent).toContain(
        "Market data isn't configured on this instance."
      );
      expect(element.querySelector('.card-price, .card-source, app-market-price-chart')).toBeNull();
      expect(element.querySelector('.period-controls')).toBeNull();
      expect(element.textContent).not.toMatch(/\$|snapshot/i);
      http.expectNone(() => true);
    });

    it('emits company selection and reset, with the selected company’s count in these results', () => {
      const { fixture, component, element } = render(false);
      const selected: (string | null)[] = [];
      component.companySelected.subscribe((symbol) => selected.push(symbol));
      fixture.componentRef.setInput('selectedSymbol', 'TEST');
      fixture.detectChanges();
      element.querySelector<HTMLButtonElement>('.company-button')!.click();
      expect(selected).toEqual(['TEST']);
      expect(element.querySelector('.selected-company')?.textContent).toContain('5 developments');
      expect(element.querySelector('.selected-company .company-link')?.getAttribute('href')).toBe(
        '/w/acme/c/TEST'
      );
      component.search.set('other');
      fixture.detectChanges();
      expect(element.querySelectorAll('.company-button')).toHaveLength(1);
      expect(element.querySelector('.company-button')?.textContent).toContain('OTHER');
      component.reset();
      expect(selected).toEqual(['TEST', null]);
      expect(component.search()).toBe('');
    });

    it('sorts by ticker or development count and keeps the same comparison scale while searching', () => {
      const { fixture, component, element } = render(false);
      const buttons = element.querySelectorAll<HTMLButtonElement>('.sort-controls button');
      const order = () =>
        [...element.querySelectorAll<HTMLElement>('.market-card')].map((entry) =>
          entry.getAttribute('data-symbol')
        );
      expect(order()).toEqual(['TEST', 'OTHER']);
      buttons[1].click();
      fixture.detectChanges();
      expect(buttons[1].getAttribute('aria-pressed')).toBe('true');
      expect(order()).toEqual(['OTHER', 'TEST']);
      component.search.set('other');
      fixture.detectChanges();
      expect(order()).toEqual(['OTHER']);
      expect(
        card(element, 'OTHER').querySelector<HTMLElement>('.comparison span')?.style.width
      ).toBe('40%');
      component.search.set('');
      buttons[0].click();
      fixture.detectChanges();
      expect(order()).toEqual(['TEST', 'OTHER']);
    });

    it('narrows to followed companies and resets when the last follow is removed', () => {
      const { fixture, element } = render(false);
      fixture.componentRef.setInput('followingSymbols', ['OTHER']);
      fixture.detectChanges();
      const following = [
        ...element.querySelectorAll<HTMLButtonElement>('.scope-controls button'),
      ].find((button) => button.textContent?.includes('Following'))!;
      following.click();
      fixture.detectChanges();
      expect(element.querySelectorAll('.market-card')).toHaveLength(1);
      expect(element.querySelector('.market-card')?.textContent).toContain('Following');
      fixture.componentRef.setInput('followingSymbols', []);
      fixture.detectChanges();
      expect(element.querySelectorAll('.market-card')).toHaveLength(2);
    });
  });

  describe('with market data', () => {
    it('shows each quote with its change, provider and time, and charts the cached closes', () => {
      const { fixture, element, http } = render(true);
      expect(card(element, 'TEST').textContent).toContain('Loading price…');
      http.expectOne('/api/workspaces/acme/markets').flush(listed);
      http
        .expectOne('/api/workspaces/acme/markets/TEST?range=6M')
        .flush(detail('TEST', closes, 'Polygon'));
      http
        .expectOne('/api/workspaces/acme/markets/OTHER?range=6M')
        .flush(detail('OTHER', closes.slice(-2), 'IEX and SEC'));
      expect(element.querySelector('app-iex-credit p')).toBeNull();
      fixture.detectChanges();

      const test = card(element, 'TEST');
      expect(test.querySelector('.quote-price')?.textContent).toContain('$228.50');
      expect(test.querySelector('.day-change')?.textContent).toContain('+1.25 (+0.55%)');
      expect(test.querySelector('.day-change')?.classList).toContain('positive');
      const source = test.querySelector('.card-source')!;
      expect(source.textContent).toContain('Prices from Finnhub, as of');
      expect(source.querySelector('time')?.getAttribute('datetime')).toBe('2026-11-25T11:55:00Z');
      expect(source.textContent).toContain('Chart: daily closes from Polygon');
      expect(test.querySelector('svg path.price-line')).not.toBeNull();
      expect(test.querySelector('.chart-caption')?.textContent).toContain('+25.00%');
      expect(test.textContent).toContain('of 9 linked');

      // Without a quote the last close is the price, attributed and dated.
      const other = card(element, 'OTHER');
      expect(other.querySelector('.quote-price')?.textContent).toContain('$125.00');
      expect(other.textContent).toContain('Last close');
      expect(other.querySelector('.card-source')?.textContent).toContain(
        'Prices from IEX and SEC, as of the close on Nov 24, 2026'
      );
      expect(element.querySelector('app-iex-credit')?.textContent).toContain(
        'Data provided for free by IEX.'
      );
      expect(other.textContent).not.toContain('linked');
    });

    it('slices the chart to 1, 3 or 6 months and inspects closes from the keyboard', () => {
      const { fixture, element, http } = render(true);
      http.expectOne('/api/workspaces/acme/markets').flush(listed);
      http
        .expectOne('/api/workspaces/acme/markets/TEST?range=6M')
        .flush(detail('TEST', closes, 'Polygon'));
      http
        .expectOne('/api/workspaces/acme/markets/OTHER?range=6M')
        .flush(detail('OTHER', [], null));
      fixture.detectChanges();

      const periods = element.querySelectorAll<HTMLButtonElement>('.period-controls button');
      // Named by their visible text ("1M"), which the hidden words complete.
      expect([...periods].map((b) => b.textContent?.trim())).toEqual([
        '1M price history',
        '3M price history',
        '6M price history',
      ]);
      expect([...periods].map((b) => b.getAttribute('aria-label'))).toEqual([null, null, null]);
      periods[0].click();
      fixture.detectChanges();
      expect(card(element, 'TEST').querySelector('.chart-caption')?.textContent).toContain('/ 1M');
      expect(card(element, 'TEST').querySelector('svg')?.getAttribute('aria-label')).toContain(
        'Oct 26, 2026 to Nov 24, 2026'
      );

      const button = card(element, 'TEST').querySelector<HTMLButtonElement>('.company-button')!;
      const key = new KeyboardEvent('keydown', { key: 'ArrowLeft', cancelable: true });
      button.dispatchEvent(key);
      fixture.detectChanges();
      expect(key.defaultPrevented).toBe(true);
      expect(card(element, 'TEST').querySelector('.chart-caption')?.textContent).toContain(
        '$125.00'
      );
      button.dispatchEvent(new FocusEvent('blur'));
      fixture.detectChanges();
      expect(card(element, 'TEST').querySelector('.chart-caption')?.textContent).toContain('/ 1M');

      // A company without closes keeps its card, without a trend.
      const other = card(element, 'OTHER');
      expect(other.textContent).toContain('Price unavailable');
      expect(other.textContent).toContain('Price history unavailable');
      expect(other.querySelector('.card-source')?.textContent).toContain(
        'No price from the provider yet'
      );
    });

    it('shows unavailable prices when the cache is empty or a request fails, without toasting', () => {
      const { fixture, element, http } = render(true);
      http
        .expectOne('/api/workspaces/acme/markets')
        .flush(listed.map((c) => ({ ...c, quote: null })));
      http
        .expectOne('/api/workspaces/acme/markets/TEST?range=6M')
        .flush(null, { status: 429, statusText: 'Too Many Requests' });
      http
        .expectOne('/api/workspaces/acme/markets/OTHER?range=6M')
        .flush(detail('OTHER', [], null));
      fixture.detectChanges();

      for (const symbol of ['TEST', 'OTHER']) {
        expect(card(element, symbol).textContent).toContain('Price unavailable');
        expect(card(element, symbol).querySelector('svg')).toBeNull();
      }

      const retry = element.querySelector<HTMLButtonElement>('.retry')!;
      expect(retry.textContent).toContain('1 couldn’t be loaded. Try again');
      retry.click();
      fixture.detectChanges();
      http
        .expectOne('/api/workspaces/acme/markets/TEST?range=6M')
        .flush(detail('TEST', closes, 'Polygon'));
      fixture.detectChanges();
      expect(element.querySelector('.retry')).toBeNull();
      expect(card(element, 'TEST').querySelector('svg')).not.toBeNull();
    });

    it('shows and prices 24 companies at a time, and those that are compared', () => {
      const many = Array.from({ length: 60 }, (_, i) => ({
        ...companies[0],
        symbol: `C${String(i).padStart(2, '0')}`,
        count: 100 - i,
      }));
      const { fixture, component, element, http } = render(true, 'acme', many);
      http.expectOne('/api/workspaces/acme/markets').flush([]);
      /** Answers what is asked for, which is four at a time, and says for whom. */
      const priced = () => {
        const symbols: string[] = [];
        for (;;) {
          const calls = http.match((r) => r.url.startsWith('/api/workspaces/acme/markets/'));
          if (!calls.length) break;
          expect(calls.length).toBeLessThanOrEqual(4);
          for (const call of calls) {
            const symbol = call.request.url.split('/').at(-1)!;
            symbols.push(symbol);
            call.flush({
              ...detail('TEST', closes, 'Polygon'),
              issuer: { ...detail('TEST', [], null).issuer, symbol },
            });
          }
        }
        fixture.detectChanges();
        return symbols;
      };
      expect(priced()).toEqual(many.slice(0, 24).map((c) => c.symbol));
      expect(element.querySelectorAll('.market-card')).toHaveLength(24);
      expect(element.querySelector('.more p')?.textContent?.trim()).toBe('Showing 24 of 60');

      element.querySelector<HTMLButtonElement>('.more button')!.click();
      fixture.detectChanges();
      expect(element.querySelectorAll('.market-card')).toHaveLength(48);
      expect(priced()).toEqual(many.slice(24, 48).map((c) => c.symbol));

      component.pane.set('Treemap');
      fixture.detectChanges();
      expect(priced()).toEqual([]);

      component.search.set('C5');
      component.pane.set('Compare');
      fixture.detectChanges();
      TestBed.tick();
      http.match((r) => /\/(pipeline|fundamentals)$/.test(r.url)).forEach((c) => c.flush(null));
      expect(element.textContent).toContain('Loading prices…');
      expect(priced()).toEqual(['C50', 'C51']);
      expect(element.querySelector('app-market-peers figure')).not.toBeNull();

      component.search.set('');
      component.pane.set('Cards');
      fixture.detectChanges();
      expect(element.querySelectorAll('.market-card'), 'a new search starts over').toHaveLength(24);
      expect(priced()).toEqual([]);
    });

    it('loads each company once per workspace and starts over in another workspace', () => {
      const { fixture, http } = render(true);
      http.expectOne('/api/workspaces/acme/markets').flush(listed);
      http.expectOne('/api/workspaces/acme/markets/TEST?range=6M').flush(detail('TEST', [], null));
      http
        .expectOne('/api/workspaces/acme/markets/OTHER?range=6M')
        .flush(detail('OTHER', [], null));

      fixture.componentRef.setInput('companies', [companies[1]]);
      fixture.detectChanges();
      http.expectNone(() => true);

      fixture.componentRef.setInput('slug', 'team');
      fixture.detectChanges();
      http.expectOne('/api/workspaces/team/markets').flush(listed);
      http
        .expectOne('/api/workspaces/team/markets/OTHER?range=6M')
        .flush(detail('OTHER', [], null));
    });
  });
});

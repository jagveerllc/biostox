import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { TitleStrategy, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { provideTestFollows } from '@/core/follows/follows.testing';
import { PageTitle } from '@jagveerllc/platform/shell';
import { CompanyPage, STAGE_SHOWN } from './company.page';
import { testFdaDate, testMarketDetail, testPipeline, testStudy } from './markets.testing';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

const base = '/api/workspaces/acme/markets/ABBV';

async function render(symbol = 'ABBV', marketData = false) {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ settings: { marketData } }),
      provideRouter([{ path: 'w/:slug/c/:symbol', title: 'Company', component: CompanyPage }]),
      { provide: TitleStrategy, useExisting: PageTitle },
      provideTestFollows(),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(`/w/acme/c/${symbol}`, CompanyPage);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  return { harness, http, element, detect };
}

function texts(element: Element, selector: string): string[] {
  return [...element.querySelectorAll(selector)].map((e) =>
    (e.textContent ?? '').replace(/\s+/g, ' ').trim()
  );
}

/** The company's studies by treatment and phase, which the subject page's tests cover. */
function studied(http: HttpTestingController): unknown {
  const request = http.expectOne('/api/workspaces/acme/explore/landscape');
  request.flush({ studies: 0, total: 0, rows: [] });
  return request.request.body;
}

describe('Company page', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('shows the company, its records by kind, readouts, studies by stage and changes', async () => {
    const { http, element, detect } = await render();
    expect(element.textContent).toContain('Loading the company');
    http.expectOne(`${base}/fundamentals`).flush({ symbol: 'ABBV', facts: [], events: [] });
    http.expectOne(`${base}?range=6M`).flush(testMarketDetail());
    http.expectOne(`${base}/pipeline`).flush(
      testPipeline({
        kinds: [
          { kind: 'ClinicalStudy', count: 3 },
          { kind: 'Approval', count: 1 },
        ],
        studyCount: 3,
        studies: [
          testStudy({
            id: 'ctg-nct00000001',
            title: 'A Late Study',
            stage: 'PHASE3',
            phases: ['PHASE2', 'PHASE3'],
            enrollment: 300,
            interventions: ['Drug A'],
            conditions: ['Asthma'],
            primaryCompletionDate: '2027-03',
            primaryCompletionDateType: 'ESTIMATED',
          }),
          testStudy({
            id: 'ctg-nct00000002',
            title: 'A Finished Study',
            stage: 'PHASE3',
            phases: ['PHASE3'],
            status: 'COMPLETED',
            statusGroup: 'completed',
            hasResults: true,
          }),
          testStudy({
            id: 'ctg-nct00000003',
            title: 'An Early Study',
            stage: 'PHASE1',
            phases: ['PHASE1'],
          }),
        ],
        upcoming: [
          testStudy({
            id: 'ctg-nct00000001',
            title: 'A Late Study',
            stage: 'PHASE3',
            phases: ['PHASE2', 'PHASE3'],
            primaryCompletionDate: '2027-03',
            primaryCompletionDateType: 'ESTIMATED',
          }),
        ],
        fdaDates: [testFdaDate({ due: '2027-03-31' })],
        changes: [
          {
            developmentId: 'ctg-nct00000001',
            title: 'A Late Study',
            field: 'status',
            before: 'NOT_YET_RECRUITING',
            after: 'RECRUITING',
            detectedAt: '2026-12-08T10:00:00Z',
          },
        ],
      })
    );
    await detect();
    expect(studied(http)).toEqual({
      company: 'ABBV',
      since: 'all',
      rows: 'Intervention',
      limit: 200,
    });

    expect(element.querySelector('h1')?.textContent).toContain('AbbVie Inc.');
    expect(element.querySelector('.eyebrow')?.textContent).toContain('NYSE');
    expect(texts(element, '.kinds a')).toEqual(['3 clinical studies', '1 approval']);
    expect(element.querySelector('.kinds a')?.getAttribute('href')).toBe(
      '/w/acme/explore?lens=markets&company=ABBV&kinds=ClinicalStudy'
    );
    const upcoming = element.querySelector('[data-testid="company-upcoming"]')!;
    expect(texts(upcoming, '.due')).toEqual([
      'Mar 31, 2027 FDA decision, target date',
      'Mar 2027 Primary completion, estimated',
    ]);
    expect(upcoming.querySelector('app-fda-date-row a')?.getAttribute('href')).toBe(
      '/w/acme/d/fda-decision-0001551152-2027-03-31'
    );
    expect(upcoming.querySelector('app-study-row a')?.getAttribute('href')).toBe(
      '/w/acme/d/ctg-nct00000001'
    );
    expect(upcoming.querySelector('.note a')?.getAttribute('href')).toBe(
      '/w/acme/calendar?company=ABBV&within=365'
    );
    const pipeline = element.querySelector('[data-testid="company-pipeline"]')!;
    expect(texts(pipeline, 'h3')).toEqual(['Phase 3 2', 'Phase 1 1']);
    expect(texts(pipeline, '.bar-label')).toEqual(['Phase 3', 'Phase 1']);
    expect(texts(pipeline, '.bar-count')).toEqual(['2 , 1 active , 1 completed', '1 , 1 active']);
    const late = pipeline.querySelector('app-study-row')!.textContent!.replace(/\s+/g, ' ');
    expect(late).toContain('Recruiting');
    expect(late).toContain('Phase 2/3');
    expect(late).toContain('300 enrolled');
    expect(late).toContain('Drug A · Asthma');
    expect(texts(pipeline, '.status')).toEqual(['Recruiting', 'Completed', 'Recruiting']);
    expect(pipeline.textContent).toContain('Results posted');
    expect(texts(element, '[data-testid="company-changes"] li span')).toEqual([
      'Status: Not yet recruiting → Recruiting',
    ]);
    expect(element.textContent).toContain('Market data isn’t configured');
    expect(element.querySelector('[data-testid="company-quote"]')).toBeNull();
    const crumbs = [...element.querySelectorAll<HTMLAnchorElement>('.crumbs a')].map((a) =>
      a.getAttribute('href')
    );
    expect(crumbs).toEqual([
      '/w/acme/explore?lens=markets',
      '/w/acme/explore?lens=markets&company=ABBV',
    ]);
  });

  it('shows the quote and closes with market data, and the newest studies when there are more', async () => {
    const { http, element, detect } = await render('ABBV', true);
    http.expectOne(`${base}/fundamentals`).flush({
      symbol: 'ABBV',
      cik: '0001551152',
      facts: [
        {
          metric: 'cash',
          currency: 'USD',
          value: 2000000,
          start: null,
          end: '2026-09-30',
          filed: '2026-11-03',
          form: '10-Q',
          sourceUrl: 'https://www.sec.gov/Archives/test',
          concept: 'us-gaap:CashAndCashEquivalentsAtCarryingValue',
        },
      ],
      events: [{ id: 'sec-1', kind: 'Filing', date: '2026-11-24', title: 'New report' }],
    });
    http.expectOne(`${base}?range=6M`).flush(
      testMarketDetail({
        quote: {
          price: 228.5,
          change: -1.25,
          changePercent: -0.55,
          currency: 'USD',
          asOf: '2026-11-25T11:55:00Z',
          provider: 'Finnhub',
        },
        bars: [
          { date: '2026-11-23', close: 226 },
          { date: '2026-11-24', close: 229 },
        ],
        barsProvider: 'Polygon',
      })
    );
    const studies = Array.from({ length: STAGE_SHOWN + 2 }, (_, i) =>
      testStudy({ id: `ctg-nct0000010${i}`, title: `Study ${i}` })
    );
    http
      .expectOne(`${base}/pipeline`)
      .flush(
        testPipeline({ studyCount: 400, studies, kinds: [{ kind: 'ClinicalStudy', count: 400 }] })
      );
    await detect();
    studied(http);

    expect(element.querySelector('[data-testid="company-quote"]')?.textContent).toContain('-0.55%');
    expect(element.querySelector('app-market-price-chart')).not.toBeNull();
    expect(element.querySelector('app-iex-credit p')).toBeNull();
    expect(element.querySelector('.event-marker')?.textContent).toContain('New report');
    expect(element.querySelector('.facts summary')?.textContent).toContain('2M USD');
    expect(element.querySelector('.facts a')?.getAttribute('href')).toBe(
      'https://www.sec.gov/Archives/test'
    );
    element.querySelector<HTMLInputElement>('.chart-controls input')!.click();
    await detect();
    expect(element.querySelector('.event-marker')).toBeNull();
    expect(element.textContent).not.toContain('Market data isn’t configured');
    expect(element.textContent).toContain(`The newest ${STAGE_SHOWN + 2} of 400 studies.`);
    expect(element.querySelector('[data-testid="company-upcoming"]')).toBeNull();
    const pipeline = element.querySelector('[data-testid="company-pipeline"]')!;
    expect(pipeline.querySelectorAll('.studies li')).toHaveLength(STAGE_SHOWN);
    const more = pipeline.querySelector<HTMLButtonElement>('.more')!;
    expect(more.textContent?.trim()).toBe(`Show all ${STAGE_SHOWN + 2} phase 2 studies`);
    more.click();
    await detect();
    expect(pipeline.querySelectorAll('.studies li')).toHaveLength(STAGE_SHOWN + 2);
    expect(more.textContent?.trim()).toBe('Show fewer');
  });

  it('shows the last close without a quote, and IEX’s credit under its prices', async () => {
    const { http, element, detect } = await render('ABBV', true);
    http.expectOne(`${base}/fundamentals`).flush({ symbol: 'ABBV', facts: [], events: [] });
    http.expectOne(`${base}?range=6M`).flush(
      testMarketDetail({
        bars: [
          { date: '2026-11-02', close: 226 },
          { date: '2026-11-24', close: 229 },
        ],
        barsProvider: 'IEX and SEC',
      })
    );
    http.expectOne(`${base}/pipeline`).flush(testPipeline());
    await detect();
    const quote = element.querySelector('[data-testid="company-quote"]')!;
    expect(quote.textContent).toContain('$229.00');
    expect(quote.textContent).toContain('Close · Nov 24, 2026');
    expect(quote.textContent).not.toContain('1D');
    expect(element.querySelector('.chart')?.textContent).toContain('Daily closes · IEX and SEC');
    const credit = element.querySelector('app-iex-credit')!;
    expect(credit.textContent?.replace(/\s+/g, ' ')).toContain(
      'Data provided for free by IEX. By accessing or using IEX Historical Data, you agree to the IEX Historical Data Terms of Use.'
    );
    expect(credit.querySelector('a')?.href).toBe('https://www.iex.io/legal/hist-data-terms');
  });

  it('says when a company has no studies yet', async () => {
    const { http, element, detect } = await render();
    http.expectOne(`${base}/fundamentals`).flush({ symbol: 'ABBV', facts: [], events: [] });
    http.expectOne(`${base}?range=6M`).flush(testMarketDetail());
    http.expectOne(`${base}/pipeline`).flush(testPipeline());
    await detect();
    expect(element.textContent).toContain('No records name this company yet.');
    expect(element.textContent).toContain('No clinical studies name this company yet.');
    expect(element.querySelector('[data-testid="company-changes"]')).toBeNull();
  });

  it('titles the tab with the company, and explains a symbol it doesn’t know', async () => {
    const { harness, http, element, detect } = await render();
    const title = TestBed.inject(Title);
    expect(title.getTitle()).toBe('Company · Biostox');
    http.expectOne(`${base}/fundamentals`).flush({ symbol: 'ABBV', facts: [], events: [] });
    http.expectOne(`${base}?range=6M`).flush(testMarketDetail());
    http.expectOne(`${base}/pipeline`).flush(testPipeline());
    await detect();
    expect(title.getTitle()).toBe('ABBV · AbbVie Inc. · Biostox');

    await harness.navigateByUrl('/w/acme/c/ZZZZ');
    http
      .expectOne('/api/workspaces/acme/markets/ZZZZ/fundamentals')
      .flush({}, { status: 404, statusText: 'Not found' });
    http
      .expectOne('/api/workspaces/acme/markets/ZZZZ?range=6M')
      .flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
    http
      .expectOne('/api/workspaces/acme/markets/ZZZZ/pipeline')
      .flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
    await detect();
    expect(element.querySelector('[role="alert"] h1')?.textContent).toContain(
      'This company isn’t available'
    );
    expect(title.getTitle()).toBe('Company not found · Biostox');
  });

  it('offers to try again when the company fails to load', async () => {
    const { http, element, detect } = await render();
    http
      .expectOne(`${base}/fundamentals`)
      .flush({}, { status: 429, statusText: 'Too Many Requests' });
    http
      .expectOne(`${base}?range=6M`)
      .flush({ title: 'Oops' }, { status: 429, statusText: 'Too Many Requests' });
    http.expectOne(`${base}/pipeline`).flush(testPipeline());
    await detect();
    const retry = element.querySelector<HTMLButtonElement>('[role="alert"] button')!;
    expect(retry.textContent).toContain('Try again');
    retry.click();
    await detect();
    http.expectOne(`${base}/fundamentals`).flush({ symbol: 'ABBV', facts: [], events: [] });
    http.expectOne(`${base}?range=6M`).flush(testMarketDetail());
    http.expectOne(`${base}/pipeline`).flush(testPipeline());
    await detect();
    expect(element.querySelector('h1')?.textContent).toContain('AbbVie Inc.');
  });
});

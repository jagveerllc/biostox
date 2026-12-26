import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { testFunding } from '@/core/intelligence/explore.testing';
import { NO_FILTERS } from '@/core/intelligence/explore.types';
import { provideBiostox } from '@/core/workspaces/workspace.testing';
import { fundingParams } from './funding-url';
import { FundingPage } from './funding.page';

const url = '/api/workspaces/acme/explore/funding';
const text = (element: Element | null | undefined) =>
  element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

async function render(query = '') {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      provideRouter([{ path: 'w/:slug/funding', component: FundingPage }]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(`/w/acme/funding${query}`, FundingPage);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const settle = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  const press = async (name: string) => {
    [...element.querySelectorAll<HTMLElement>('a, button')].find((b) => text(b) === name)!.click();
    await settle();
  };
  return { http, element, settle, press };
}

describe('Funding page', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('adds a topic’s awards up by organization and keeps the agencies apart', async () => {
    const { http, element, settle, press } = await render('?q=lupus&structure=kidney&kinds=News');
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({
      structure: 'kidney',
      q: 'lupus',
      since: 'all',
      sort: 'Awards',
      limit: 200,
    });
    request.flush(testFunding());
    await settle();
    expect(text(element.querySelector('app-funding .note'))).toBe(
      '14 research awards to 2 organizations, Mar 4, 2024 to Dec 9, 2026'
    );
    expect([...element.querySelectorAll('.sums li')].map(text)).toEqual([
      '$5.3M from NIH 12 awards, for one year of each award (11 of 12 give an amount)',
      'not given from NSF 2 awards',
    ]);
    expect(
      [...element.querySelectorAll('tbody tr')].map((row) => [...row.children].map(text))
    ).toEqual([
      [
        'Harbor University Boston, MA',
        '13 awards to Harbor University',
        '$5.3M*',
        'not given',
        'Dec 9, 2026',
      ],
      ['Lake Institute', '1 awards to Lake Institute', 'none', 'not given', 'Mar 4, 2024'],
    ]);
    const [name, awards] = element.querySelectorAll('tbody a');
    expect(name.getAttribute('href')).toBe('/w/acme/s/organization-1');
    expect(awards.getAttribute('href')).toBe(
      '/w/acme/explore?lens=network&structure=kidney&q=lupus&kinds=ResearchAward&subject=organization-1'
    );

    await press('NIH dollars');
    const ranked = http.expectOne(url);
    expect(ranked.request.body).toMatchObject({ q: 'lupus', sort: 'Nih' });
    expect(element.querySelector('[aria-busy="true"] table')).not.toBeNull();
    ranked.flush(testFunding());
    await press('Show all awards →');
    const all = http.expectOne(url);
    expect(all.request.body).toEqual({ q: 'lupus', since: 'all', sort: 'Awards', limit: 200 });
    all.flush(testFunding({ awards: 0, total: 0, rows: [] }));
    await settle();
    expect(text(element.querySelector('app-funding'))).toBe('No research awards found.');
  });

  it('searches for another topic, and tries again after a failure', async () => {
    const { http, element, settle, press } = await render('?since=1y');
    http.expectOne(url).flush({}, { status: 409, statusText: 'Conflict' });
    await settle();
    await press('Try again');
    const rows = Array.from({ length: 12 }, (_, i) => ({
      ...testFunding().rows[0],
      id: `organization-${i}`,
    }));
    http.expectOne(url).flush(testFunding({ total: 12, rows }));
    await settle();
    expect(element.querySelectorAll('tbody tr')).toHaveLength(10);
    await press('Show all 12');
    expect(element.querySelectorAll('tbody tr')).toHaveLength(12);

    const topic = element.querySelector<HTMLInputElement>('#topic')!;
    topic.value = ' CRISPR ';
    topic.dispatchEvent(new Event('input'));
    await press('Search');
    expect(http.expectOne(url).request.body).toMatchObject({ q: 'CRISPR', since: '1y' });
  });

  it('takes Explore’s filters in its address, but not the kinds', () => {
    TestBed.configureTestingModule({ providers: [provideBiostox()] });
    const params = fundingParams({
      ...NO_FILTERS,
      q: 'lupus',
      kinds: ['ResearchAward'],
      since: '90d',
    });
    expect(Object.entries(params).filter(([, value]) => value !== null)).toEqual([
      ['q', 'lupus'],
      ['since', '90d'],
    ]);
  });
});

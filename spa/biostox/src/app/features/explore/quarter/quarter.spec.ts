import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { testQuarter } from '@/core/intelligence/explore.testing';
import { quarterOn } from '@/core/intelligence/quarter';
import { provideBiostox } from '@/core/workspaces/workspace.testing';
import { copyElement } from './copy-element';
import { QuarterPage } from './quarter.page';

const url = '/api/workspaces/acme/explore/quarter';
const text = (element: Element | null | undefined) =>
  element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

async function render(query = '') {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      provideRouter([{ path: 'w/:slug/quarter', component: QuarterPage }]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(`/w/acme/quarter${query}`, QuarterPage);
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

describe('Quarter page', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: Date.UTC(2026, 11, 22) });
  });
  afterEach(() => {
    vi.useRealTimers();
    TestBed.inject(HttpTestingController).verify();
  });

  it('compares the running quarter of a topic with the one before', async () => {
    const { http, element, settle, press } = await render('?q=lupus&since=30d&kinds=News');
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({ q: 'lupus', since: '2026q4' });
    request.flush(testQuarter());
    await settle();
    expect(text(element.querySelector('h1'))).toBe('What changed in Q4 2026');
    expect(text(element.querySelector('article .note'))).toBe(
      'Oct 1, 2026 to Dec 22, 2026, against Jul 1, 2026 to Sep 21, 2026. The quarter isn’t over, so both have 83 days. Sources publish some records weeks late.'
    );
    expect([...element.querySelectorAll('tr')].map((row) => [...row.children].map(text))).toEqual([
      ['What', 'Q4 2026', 'Same days before', 'Change'],
      ['New clinical studies', '1,240 New clinical studies in Explore', '1,300', '-60'],
      ['Phase 3', '12 Phase 3 in Explore', '9', '+3'],
      ['Reached their main completion date', '4', '4', '0'],
      ['Stopped early', '1', 'not known'],
      ['Research awards', '3 Research awards in Explore', '0', '+3'],
      ['NIH, for one year of each award', '$1.2M', 'not given', ''],
    ]);
    expect(element.querySelectorAll('td a')[1].getAttribute('href')).toBe(
      '/w/acme/explore?lens=network&q=lupus&kinds=ClinicalStudy&study=Phase3&since=2026q4'
    );
    const [stopped, phase3] = element.querySelectorAll('article section');
    expect(text(stopped.querySelector('li'))).toBe(
      'Drug A in lupus Nov 3, 2026 · Harbor Bio · Phase 2 and Phase 3 · “Slow enrollment”'
    );
    expect(text(phase3.querySelector('h2'))).toBe('New phase 3 studies');
    expect(text(phase3.querySelector('li'))).toBe('Drug B in lupus Dec 1, 2026 · Phase 3');
    expect(text(phase3.querySelector('.note'))).toBe('These are 1 of 12. See all in Explore →');
    const newcomers = element.querySelector('[data-testid="quarter-new-Organization"]')!;
    expect(text(newcomers.querySelector('li'))).toBe('Harbor Bio 2 studies');
    expect(text(newcomers.querySelector('.note'))).toBe('These are 1 of 30.');

    expect([...element.querySelectorAll('.segment')].map(text)).toEqual([
      'Q4 2026',
      'Q3 2026',
      'Q2 2026',
      'Q1 2026',
    ]);
    await press('Q3 2026');
    const earlier = http.expectOne(url);
    expect(earlier.request.body).toEqual({ q: 'lupus', since: '2026q3' });
    expect(element.querySelector('article[aria-busy="true"] table')).not.toBeNull();
    earlier.flush(testQuarter({ label: 'Q3 2026', running: false }));
    await settle();
    expect(text(element.querySelectorAll('th')[2])).toBe('Quarter before');
  });

  it('keeps an older quarter and what a link narrowed it to, with a way out', async () => {
    const { http, element, settle, press } = await render('?subject=drug-a&since=2024q1');
    http.expectOne(url).flush({}, { status: 409, statusText: 'Conflict' });
    await settle();
    await press('Try again');
    const counts = testQuarter().counts.map((count) => ({ ...count, now: 0, before: 0 }));
    http.expectOne(url).flush(testQuarter({ counts, lists: [], subjects: ['Drug A'] }));
    await settle();
    expect(text(element.querySelector('.segment-active'))).toBe('Q1 2024');
    expect(text(element.querySelector('app-topic-form > p'))).toBe(
      'Only records that name Drug A. Show everything →'
    );
    expect(text(element.querySelector('.message'))).toBe('Nothing found in either quarter.');
    await press('Show everything →');
    const all = http.expectOne(url);
    expect(all.request.body).toEqual({ since: '2024q1' });
    all.flush(testQuarter());
  });

  it('copies the page as tables, lists and whole links', async () => {
    TestBed.configureTestingModule({ providers: [provideBiostox()] });
    const written: Record<string, Blob>[] = [];
    vi.stubGlobal('ClipboardItem', function (this: object, item: Record<string, Blob>) {
      written.push(item);
    });
    const write = vi.fn(() => Promise.resolve());
    vi.stubGlobal('navigator', { clipboard: { write } });
    const element = document.createElement('div');
    element.innerHTML =
      '<p class="x">Sum <a href="/w/acme/s/1" class="y">Harbor</a><i data-not-copied>no</i></p>' +
      '<table><tbody><tr><td class="z" colspan="2">not known</td></tr></tbody></table>';
    expect(await copyElement(element)).toBe(true);
    expect(await written[0]['text/html'].text()).toBe(
      `<p>Sum <a href="${location.origin}/w/acme/s/1">Harbor</a></p>` +
        '<table><tbody><tr><td colspan="2">not known</td></tr></tbody></table>'
    );
    write.mockRejectedValueOnce(new Error('denied'));
    expect(await copyElement(element)).toBe(false);
    vi.unstubAllGlobals();
  });

  it('knows the quarter of a day', () => {
    TestBed.configureTestingModule({ providers: [provideBiostox()] });
    expect(quarterOn(new Date('2026-01-01T00:00:00Z'))).toBe('2026q1');
    expect(quarterOn(new Date('2026-01-01T00:00:00Z'), 1)).toBe('2025q4');
    expect(quarterOn(new Date('2026-12-31T23:59:59Z'), 3)).toBe('2026q1');
  });
});

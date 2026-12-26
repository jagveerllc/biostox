import { Location } from '@angular/common';
import { provideLocationMocks } from '@angular/common/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { Component, type WritableSignal, input, output } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { FollowService } from '@/core/follows/follow.service';
import { provideTestFollows, testFollow, testSavedView } from '@/core/follows/follows.testing';
import {
  testCard,
  testDevelopment,
  testPlaces,
  testQueryResult,
  testSources,
  testSubjects,
  testTaxonomy,
} from '@/core/intelligence/explore.testing';
import type { ExploreQueryResult } from '@/core/intelligence/explore.types';
import { SEARCH_DEBOUNCE_MS } from './explore-view';
import { ExplorePage } from './explore.page';
import { journeyFragment, readJourney } from './journeys/journey-link';
import { AtlasGlobeComponent, type GlobeSite } from './globe/atlas-globe.component';
import { OPEN_MODEL } from './model/model-scenes';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

@Component({ selector: 'app-atlas-globe', template: '' })
class GlobeDouble {
  readonly sites = input<GlobeSite[]>([]);
  readonly selectedId = input<string | null>(null);
  readonly developments = input<number | null>(null);
  readonly siteSelected = output<string>();
}

const base = '/api/workspaces/acme/explore';
const text = (element: Element | null) => element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
const pause = () => new Promise((resolve) => setTimeout(resolve, SEARCH_DEBOUNCE_MS + 20));

/** Explore on a real route, as a pasted URL opens it, with in-memory browser history. */
async function openAt(
  url: string,
  first: ExploreQueryResult | null = testQueryResult(),
  follows = provideTestFollows()
) {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ settings: { marketData: true } }),
      provideRouter([{ path: 'w/:slug/explore', component: ExplorePage }]),
      provideLocationMocks(),
      {
        provide: OPEN_MODEL,
        useValue: () => Promise.reject(new Error('No WebGL in page tests')),
      },
      follows,
    ],
  });
  TestBed.overrideComponent(ExplorePage, {
    remove: { imports: [AtlasGlobeComponent] },
    add: { imports: [GlobeDouble] },
  });
  const ensure = vi.spyOn(TestBed.inject(FollowService), 'ensureLoaded');
  const harness = await RouterTestingHarness.create();
  const router = TestBed.inject(Router);
  // Back and Forward reach the router as they do in the browser.
  router.setUpLocationChangeListener();
  const page = await harness.navigateByUrl(url, ExplorePage);
  const http = TestBed.inject(HttpTestingController);
  const location = TestBed.inject(Location);
  const element = harness.routeNativeElement as HTMLElement;
  const settle = async () => {
    // The router handles Back and Forward in a timer task.
    await new Promise((resolve) => setTimeout(resolve));
    for (let i = 0; i < 3; i++) {
      harness.detectChanges();
      await harness.fixture.whenStable();
    }
  };
  /** Answers the one request in flight to `path` and returns what it asked for. */
  const answer = async (path: string, body: object | null, status = 200) => {
    await settle();
    const request = http.expectOne((r) => r.url === `${base}/${path}`);
    request.flush(body, status === 200 ? {} : { status, statusText: 'Error' });
    await settle();
    return request.request.body as Record<string, unknown> | null;
  };
  const query = (result: ExploreQueryResult = testQueryResult()) => answer('query', result);
  const click = async (selector: string) => {
    const el = element.querySelector<HTMLElement>(selector);
    if (!el) throw new Error(`Missing ${selector}`);
    el.click();
    await settle();
  };
  await answer('taxonomy', testTaxonomy());
  if (first) await query(first);
  return { page, http, router, location, element, settle, answer, query, click, ensure };
}

/** No development matches the filters, in any lens. */
const NOTHING = testQueryResult({
  total: 0,
  items: [],
  facets: { ...testQueryResult().facets!, lenses: {} },
});

describe('Explore', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('counts every lens from the server facets and names each tab with its count', async () => {
    const { element } = await openAt('/w/acme/explore');
    const tabs = [...element.querySelectorAll<HTMLButtonElement>('#discovery-views button')];
    expect(tabs).toHaveLength(10);
    expect(tabs.filter((tab) => tab.getAttribute('aria-pressed') === 'true')).toHaveLength(1);
    const network = tabs.find((t) => t.textContent?.includes('Network'))!;
    expect(network.getAttribute('aria-label')).toBe('Network, 2 results');
    // The name starts with the text as shown (WCAG 2.5.3): label, a space, then the count.
    expect(network.textContent?.trim()).toBe('Network 2');
    expect(network.querySelector('.lens-count')?.textContent).toBe('2');
    const globe = tabs.find((t) => t.textContent?.includes('Globe'))!;
    expect(globe.getAttribute('aria-label')).toBe('Globe, 1 result');
    expect(element.querySelectorAll('[data-testid="discovery-result"]')).toHaveLength(2);
    expect(element.querySelector('.results-heading h2')?.textContent).toContain('2 developments');
    expect(element.querySelector('[data-testid="freshness"]')?.textContent).toMatch(
      /Updated .* · 4 sources/
    );
    const window = element.querySelector('[data-testid="time-window"] [aria-pressed="true"]');
    expect(window?.textContent?.trim()).toBe('All time');
  });

  it('keeps company, subject and place through a lens change and removes only one chip', async () => {
    const subject = 'organization-0123456789abcdef';
    const place = '42.3601,-71.0589';
    const { page, router, query, click, element } = await openAt(
      `/w/acme/explore?company=TEST&subject=${subject}&place=${place}`,
      null
    );
    expect(await query()).toEqual({
      company: 'TEST',
      subject,
      place,
      since: 'all',
      lens: 'body',
      limit: 50,
    });
    await click('#discovery-views button[aria-label^="Cell"]');
    expect(await query()).toMatchObject({ lens: 'cell', subject, place });
    expect(page.view.url()).toMatchObject({ lens: 'cell', subject, place, company: 'TEST' });
    expect(router.url).toContain('subject=' + subject);
    expect(element.querySelector('.breadcrumbs')?.textContent).toContain(place);
    await click('[aria-label="Clear network subject"]');
    expect(await query()).toEqual({
      company: 'TEST',
      place,
      since: 'all',
      lens: 'cell',
      limit: 50,
    });
    expect(page.data.lens()).toBe('cell');
    expect(router.url).not.toContain('subject=');
  });

  it('offers the open record’s other lenses without clearing the selection', async () => {
    const { page, element, answer, query } = await openAt('/w/acme/explore?item=test-announcement');
    await answer('developments/test-announcement', testDevelopment());
    const next = [...element.querySelectorAll<HTMLButtonElement>('.next button')].find((b) =>
      b.textContent?.includes('Cell')
    )!;
    next.click();
    expect(await query()).toMatchObject({ lens: 'cell' });
    expect(page.data.selectedItemId()).toBe('test-announcement');
    expect(page.data.focusedStructure()?.id).toBe('cell-rna');
    expect(page.data.lens()).toBe('cell');
  });

  it('keeps compact panels exclusive and preserves desktop choices when reading', async () => {
    const { page, click, element, settle, router } = await openAt(
      '/w/acme/explore?structure=heart'
    );
    page.layout.toggle('guide');
    page.layout.compact.set(true);
    await settle();
    const surface = element.querySelector('.discovery')!;
    expect(surface.classList).toContain('hide-results');
    await click('.mobile-filter');
    expect(element.querySelector('.domain-filters')).not.toBeNull();
    await click('.mobile-lenses');
    expect(element.querySelector('.domain-filters')).toBeNull();
    expect(page.layout.panel()).toBe('lenses');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle();
    expect(page.layout.panel()).toBeNull();
    await click('[data-toggle="guide"]');
    expect(surface.classList).not.toContain('hide-guide');
    await click('.mobile-results');
    expect(surface.classList).toContain('reading');
    expect(surface.classList).not.toContain('hide-results');
    expect(surface.classList).toContain('hide-guide');
    await click('.mobile-jump');
    expect(surface.classList).toContain('hide-results');
    expect(page.layout.visible()).toEqual({ guide: false, filters: true, results: true });
    expect(router.url).toBe('/w/acme/explore?structure=heart');
  });

  it('opens a compact evidence link in the reader and keeps its record on the model', async () => {
    const { page, click, answer, settle, query, element, location } = await openAt(
      '/w/acme/explore?item=test-announcement'
    );
    page.layout.compact.set(true);
    await answer('developments/test-announcement', testDevelopment());
    expect(page.layout.reading()).toBe(true);
    await click('.mobile-jump');
    expect(page.layout.reading()).toBe(false);
    expect(page.data.selectedItemId()).toBe('test-announcement');
    page.view.type('unrelated');
    page.view.search();
    await query(NOTHING);
    expect(page.layout.reading()).toBe(true);
    expect(page.data.selectedItemId()).toBeNull();
    expect(element.querySelector('[data-testid="no-results"]')).toBeTruthy();
    location.back();
    await query();
    await settle();
    expect(page.data.selectedItemId()).toBe('test-announcement');
    await answer('developments/test-announcement', testDevelopment());
  });

  it('returns from immersive mode to the previous panels without changing the URL', async () => {
    const { page, router, click, settle } = await openAt('/w/acme/explore?structure=heart');
    await click('[aria-label="Results panel"]');
    await click('.focus-toggle');
    expect(page.layout.visible()).toEqual({ guide: false, filters: false, results: false });
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle();
    expect(page.layout.visible()).toEqual({ guide: true, filters: true, results: false });
    await click('[aria-label="Restore all panels"]');
    expect(page.layout.changed()).toBe(false);
    expect(router.url).toBe('/w/acme/explore?structure=heart');
  });

  it('opens curated stops on real filtered views and restores the original search', async () => {
    const { element, page, click, query } = await openAt('/w/acme/explore?q=original');
    await click('.journeys-toggle');
    expect(element.querySelectorAll('app-explore-journeys .choices button')).toHaveLength(6);
    await click('app-explore-journeys .choices button');
    expect(await query()).toEqual({
      structure: 'cell-genome',
      since: 'all',
      lens: 'cell',
      limit: 50,
    });
    expect(page.data.lens()).toBe('cell');
    await click('app-explore-journeys .primary');
    expect(await query()).toEqual({
      structure: 'lab-sequencing',
      since: 'all',
      lens: 'laboratory',
      limit: 50,
    });
    expect(page.data.lens()).toBe('laboratory');
    await click('app-explore-journeys .actions button:last-child');
    expect(await query()).toEqual({
      q: 'original',
      since: 'all',
      lens: 'body',
      sort: 'best',
      limit: 50,
    });
    expect(page.view.journeysOpen()).toBe(false);
  });

  it('opens the journey of a link, from its first stop to the view before it', async () => {
    const link = journeyFragment({
      title: 'CAR-T in class',
      stops: [
        { title: 'Studies', hint: 'Who pays?', view: { lens: 'cell', q: 'CAR-T' } },
        { title: 'A record', hint: '', view: { item: 'test-announcement' } },
      ],
    });
    const { element, page, router, click, query, answer, settle } = await openAt(
      `/w/acme/explore?q=original#${link}`
    );
    const panel = () => text(element.querySelector('app-explore-journeys .current'));
    expect(panel()).toContain('CAR-T in class');
    expect(panel()).toContain('2 stops with real records.');
    await click('app-explore-journeys .primary');
    expect(await query()).toMatchObject({ q: 'CAR-T', lens: 'cell' });
    expect(panel()).toBe('CAR-T in class · 1 / 2StudiesWho pays?');
    expect(router.url).toBe('/w/acme/explore?q=CAR-T&lens=cell');
    await click('app-explore-journeys .primary');
    await query();
    expect(page.data.selectedItemId()).toBe('test-announcement');
    await answer('developments/test-announcement', testDevelopment());
    await click('app-explore-journeys .actions button:last-child');
    expect(await query()).toMatchObject({ q: 'original' });
    await settle();
    expect(page.view.journeysOpen()).toBe(false);
    expect(page.view.linkedJourney()).toBeNull();
  });

  it('makes a journey from views of Explore, and its link holds it', async () => {
    const { element, page, click, query, settle } = await openAt('/w/acme/explore?q=CAR-T');
    const type = async (selector: string, value: string) => {
      const field = element.querySelector<HTMLInputElement>(selector)!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
      await settle();
    };
    const made = () => {
      const field = element.querySelector<HTMLInputElement>('app-copy-field input')!;
      return readJourney(field.value.split('#')[1]);
    };
    await click('.journeys-toggle');
    await click('app-explore-journeys .make');
    await click('app-journey-editor .side .btn-primary');
    await type('#journey-title', 'In class');
    await type('#stop-hint', 'Who pays?');
    expect(made()).toMatchObject({
      title: 'In class',
      stops: [{ hint: 'Who pays?', view: { q: 'CAR-T', lens: 'body' } }],
    });

    // Another view of Explore becomes the second stop, and moves to the front.
    page.view.openLens('cell');
    await query();
    await settle();
    await click('app-journey-editor .side .btn-primary');
    await type('#stop-title', 'In the cell');
    await click('app-journey-editor .main .actions button:nth-child(2)');
    expect(made()).toMatchObject({
      stops: [{ title: 'In the cell', view: { lens: 'cell' } }, { view: { lens: 'body' } }],
    });

    // Choosing a stop shows it. Closing keeps the view, and the journey for later.
    await click('app-journey-editor ol li:nth-child(2) button');
    expect(await query()).toMatchObject({ q: 'CAR-T', lens: 'body' });
    await settle();
    expect(element.querySelector('app-journey-editor')).not.toBeNull();
    await click('app-journey-editor .main > .actions:last-child button');
    expect(page.view.journeysOpen()).toBe(false);
    await click('.journeys-toggle');
    expect(text(element.querySelector('.make'))).toBe('Continue your journey +');
  });

  it('keeps the time window in the URL, and Back restores the default, all time', async () => {
    const { element, router, location, query, settle } = await openAt('/w/acme/explore');
    const year = [
      ...element.querySelectorAll<HTMLButtonElement>('[data-testid="time-window"] button'),
    ].find((b) => b.textContent?.includes('1 year'))!;
    year.click();
    expect(await query()).toEqual({ since: '1y', lens: 'body', limit: 50 });
    expect(router.url).toBe('/w/acme/explore?since=1y');
    location.back();
    expect(await query()).toEqual({ since: 'all', lens: 'body', limit: 50 });
    await settle();
    expect(router.url).toBe('/w/acme/explore');
    const pressed = element.querySelector('[data-testid="time-window"] [aria-pressed="true"]');
    expect(pressed?.textContent?.trim()).toBe('All time');
  });

  it('opens an older link’s 90-day window', async () => {
    const { element, router, query } = await openAt('/w/acme/explore?since=90d', null);
    expect(await query()).toEqual({ since: '90d', lens: 'body', limit: 50 });
    expect(router.url).toBe('/w/acme/explore?since=90d');
    const pressed = element.querySelector('[data-testid="time-window"] [aria-pressed="true"]');
    expect(pressed?.textContent?.trim()).toBe('90 days');
  });

  it('says when the lens has nothing in the window, and widens the window to all time', async () => {
    const { element, router, query, click } = await openAt(
      '/w/acme/explore?lens=laboratory&since=30d',
      NOTHING
    );
    const notice = element.querySelector('[data-testid="lens-empty"]');
    expect(notice?.textContent).toContain('No Laboratory developments in the last 30 days.');
    await click('[data-testid="lens-empty"] button');
    expect(await query(NOTHING)).toEqual({ since: 'all', lens: 'laboratory', limit: 50 });
    expect(router.url).toBe('/w/acme/explore?lens=laboratory');
    expect(element.querySelector('[data-testid="lens-empty"]')?.textContent).toContain(
      'No Laboratory developments in the collection yet.'
    );
    expect(element.querySelector('[data-testid="lens-empty"] button')).toBeNull();
    const workspace = element.querySelector<HTMLElement>('.visual-workspace')!;
    workspace.scrollTop = 1500;
    await click('#discovery-views button[aria-label^="Cell"]');
    await query();
    expect(workspace.scrollTop).toBe(0);
    expect(element.querySelector('#discovery-views [aria-pressed="true"]')?.textContent).toContain(
      'Cell'
    );
    expect(element.querySelector('[data-testid="lens-empty"]')).toBeNull();
  });

  it('offers the names that a misspelled search may mean', async () => {
    const { element, router, query, click } = await openAt('/w/acme/explore?q=pembrolizumb', {
      ...NOTHING,
      closestNames: [{ id: 'intervention:pembrolizumab', label: 'Pembrolizumab' }],
    });
    expect(element.querySelector('[aria-label="Did you mean"]')?.textContent).toContain(
      'Pembrolizumab'
    );
    await click('[aria-label="Did you mean"] button');
    expect(await query()).toMatchObject({ q: 'Pembrolizumab' });
    expect(router.url).toBe('/w/acme/explore?q=Pembrolizumab');
    expect(element.querySelector('[aria-label="Did you mean"]')).toBeNull();
  });

  it('distinguishes a lens without placements from empty search results', async () => {
    const { element, router, query, click } = await openAt(
      '/w/acme/explore?lens=ecosystem&q=cancer',
      testQueryResult({ total: 0, items: [] })
    );
    expect(element.querySelector('.lens-empty')?.textContent).toContain(
      'None of the 2 results appear in Ecosystem.'
    );
    expect(element.querySelector('[data-testid="no-results"]')).toBeNull();
    expect(element.querySelector('#discovery-results h3')?.textContent).toBe(
      'No matches in Ecosystem'
    );
    await click('.query-message button');
    expect(await query()).toEqual({ q: 'cancer', since: 'all', sort: 'best', limit: 50 });
    expect(router.url).toBe('/w/acme/explore?lens=ecosystem&q=cancer&list=all');
    expect(element.querySelectorAll('.result-open')).toHaveLength(2);
  });

  it('lists the lens’s own records, or all of them, in the chosen order', async () => {
    const own = testQueryResult({ total: 1, items: testQueryResult().items.slice(0, 1) });
    const { element, router, query, click } = await openAt('/w/acme/explore?lens=cell&q=rna', null);
    expect(await query(own)).toMatchObject({ lens: 'cell', sort: 'best' });
    const scope = () =>
      [...element.querySelectorAll('[aria-label="Results listed"] button')].map((b) => [
        b.textContent?.replace(/\s+/g, ' ').trim(),
        b.getAttribute('aria-pressed'),
      ]);
    expect(scope()).toEqual([
      ['Cell 1', 'true'],
      ['All results 2', 'false'],
    ]);
    await click('[aria-label="Results listed"] button:last-child');
    expect(await query()).not.toHaveProperty('lens');
    expect(scope().map(([, pressed]) => pressed)).toEqual(['false', 'true']);
    await click('[aria-label="Order"] button:last-child');
    expect(await query()).toMatchObject({ q: 'rna', sort: 'newest' });
    expect(router.url).toBe('/w/acme/explore?lens=cell&q=rna&list=all&sort=newest');
  });

  it('says which names a search also finds', async () => {
    const { element, query } = await openAt('/w/acme/explore?q=testia', null);
    await query(testQueryResult({ searchedNames: ['Test Drug', 'Lung Cancer'] }));
    expect(element.querySelector('.results-note')?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Also finds records that use another name of Test Drug and Lung Cancer.'
    );
  });

  it('narrows clinical studies from the filter panel and drops a filter from its crumb', async () => {
    const { element, router, query, click } = await openAt('/w/acme/explore');
    await click('.filter-toggle');
    const chip = [...element.querySelectorAll<HTMLButtonElement>('app-study-filters button')].find(
      (b) => b.textContent?.includes('University')
    )!;
    chip.click();
    expect(await query()).toMatchObject({ study: ['Institution'] });
    expect(router.url).toBe('/w/acme/explore?study=Institution');
    expect(element.querySelector('.filter-toggle span')?.textContent).toBe('1');
    await click('[aria-label="Clear Sponsor: university, hospital or other"]');
    expect(await query()).not.toHaveProperty('study');
  });

  it('restores the list offset and focuses the original card unless the results changed', async () => {
    const { element, page, answer, click, query } = await openAt('/w/acme/explore');
    const panel = element.querySelector<HTMLElement>('#discovery-results')!;
    panel.scrollTop = 525;
    await click('.result-open');
    await answer('developments/test-announcement', testDevelopment());
    expect(panel.scrollTop).toBe(0);
    await click('.detail-actions .back');
    expect(panel.scrollTop).toBe(525);
    expect(document.activeElement).toBe(element.querySelector('.result-open'));
    await click('.result-open');
    await answer('developments/test-announcement', testDevelopment());
    page.data.setSince('1y');
    await query();
    await click('.detail-actions .back');
    expect(panel.scrollTop).toBe(0);
  });

  it('confirms an active watch when a clinical study is reopened', async () => {
    const follows = provideTestFollows({
      follows: [testFollow({ kind: 'development', targetId: 'ctg-nct0000002' })],
    });
    const { element, answer } = await openAt(
      '/w/acme/explore?item=ctg-nct0000002',
      testQueryResult(),
      follows
    );
    await answer(
      'developments/ctg-nct0000002',
      testDevelopment({ id: 'ctg-nct0000002', kind: 'ClinicalStudy' })
    );
    const watch = element.querySelector('.record-actions button')!;
    expect(watch.textContent?.trim()).toBe('Watching');
    expect(watch.getAttribute('aria-pressed')).toBe('true');
    expect(watch.getAttribute('aria-label')).toBe('Watching Test development');
    expect(element.querySelector('.record-actions')?.textContent).toContain('will appear in New.');
  });

  it('offers a way out of empty results that clears the filters and the window', async () => {
    const { element, router, query, click } = await openAt(
      '/w/acme/explore?structure=heart&q=nothing&since=1y',
      NOTHING
    );
    const message = element.querySelector('[data-testid="no-results"]')!;
    expect(message.querySelector('h3')?.textContent?.trim()).toBe('No matches in this window');
    expect(message.querySelector('button')?.textContent?.trim()).toBe(
      'Clear the filters and show all time →'
    );
    await click('[data-testid="no-results"] button');
    expect(await query(NOTHING)).toEqual({ since: 'all', lens: 'body', limit: 50 });
    expect(router.url).toBe('/w/acme/explore');
    expect(element.querySelector('[data-testid="no-results"] h3')?.textContent?.trim()).toBe(
      'No matches'
    );
    expect(element.querySelector('[data-testid="no-results"] button')).toBeNull();
  });

  it('names each result card by its title and describes it with its kind, date, publisher and summary', async () => {
    const { element } = await openAt('/w/acme/explore');
    const card = element.querySelector<HTMLElement>('[data-testid="discovery-result"]')!;
    const open = card.querySelector<HTMLButtonElement>('button.result-open')!;
    const text = (ids: string) =>
      ids
        .split(' ')
        .map((id) => element.querySelector(`#${id}`)?.textContent?.trim())
        .join(' ');
    // The button's text is the title alone, so its name is what it shows (WCAG 2.5.3).
    expect(card.querySelectorAll('button')).toHaveLength(1);
    expect(open.hasAttribute('aria-label') || open.hasAttribute('aria-labelledby')).toBe(false);
    expect(open.textContent?.trim()).toBe('Test development');
    const description = text(open.getAttribute('aria-describedby')!);
    expect(description).toContain('Announcement, 2026-11-01, Test publisher.');
    expect(description).toContain(testCard().summary);
    expect(card.textContent).toContain('Read evidence →');
    expect(card.textContent).not.toContain('↗');
  });

  it('shows domain counts on the chips and filters by domain', async () => {
    const { page, element, router, query, click } = await openAt('/w/acme/explore');
    await click('.filter-toggle');
    const chip = element.querySelector<HTMLButtonElement>('.domain-filters button')!;
    expect(chip.textContent).toContain('Biopharma');
    expect(chip.textContent).toContain('2');
    chip.click();
    expect(await query()).toMatchObject({ domains: ['biopharma'] });
    expect(router.url).toBe('/w/acme/explore?domains=biopharma');
    expect(page.data.currentFilters().domains).toEqual(['biopharma']);
  });

  it('filters by record kind, with counts that ignore the kinds filter', async () => {
    const { page, element, router, query, click } = await openAt('/w/acme/explore');
    await click('.filter-toggle');
    const chips = [...element.querySelectorAll<HTMLButtonElement>('.kind-filters button')];
    expect(chips.map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
      'Clinical studies 0',
      'Research awards 0',
      'Approvals 1',
      'FDA dates 0',
      'Preprints 0',
      'SEC filings 0',
      'News 0',
      'Announcements 1',
    ]);
    chips[4].click();
    expect(await query()).toMatchObject({ kinds: ['Preprint'] });
    chips[2].click();
    expect(await query()).toMatchObject({ kinds: ['Approval', 'Preprint'] });
    expect(router.url).toBe('/w/acme/explore?kinds=Approval,Preprint');
    expect(page.data.filtered()).toBe(true);
    expect(element.querySelector('.filter-toggle')!.textContent).toContain('2');
  });

  it('downloads the filtered results as CSV under the name the API gives', async () => {
    const { element, http, settle } = await openAt('/w/acme/explore?kinds=ClinicalStudy');
    const saved: { name: string; size: number }[] = [];
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:test');
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement
    ) {
      saved.push({ name: this.download, size: this.href.length });
    });
    const button = element.querySelector<HTMLButtonElement>('[data-testid="download"]')!;
    expect(button.textContent?.trim()).toBe('Download CSV');
    button.click();
    await settle();
    expect(button.disabled).toBe(true);
    const request = http.expectOne(`${base}/export`);
    expect(request.request.body).toEqual({
      kinds: ['ClinicalStudy'],
      since: 'all',
      lens: 'body',
    });
    request.flush(new Blob(['id,kind\r\n'], { type: 'text/csv' }), {
      headers: {
        'Content-Disposition':
          "attachment; filename=x.csv; filename*=UTF-8''biostox-acme-2026-12-10.csv",
      },
    });
    await settle();
    expect(saved.map((s) => s.name)).toEqual(['biostox-acme-2026-12-10.csv']);
    expect(button.disabled).toBe(false);
    create.mockRestore();
    click.mockRestore();
  });

  it('loads more results on request, announcing how many are shown', async () => {
    const { element, http, settle } = await openAt(
      '/w/acme/explore',
      testQueryResult({ total: 3, nextCursor: 'page-2' })
    );
    expect(element.querySelector('.more [role="status"]')?.textContent).toContain('Showing 2 of 3');
    element.querySelector<HTMLButtonElement>('[data-testid="load-more"]')!.click();
    await settle();
    const more = http.expectOne(`${base}/query`);
    expect(more.request.body).toEqual({
      since: 'all',
      lens: 'body',
      cursor: 'page-2',
      limit: 50,
    });
    more.flush({
      ...testQueryResult({ total: 3 }),
      items: [testCard({ id: 'third', title: 'Third' })],
      facets: null,
    });
    await settle();
    expect(element.querySelectorAll('[data-testid="discovery-result"]')).toHaveLength(3);
    expect(element.querySelector('.more [role="status"]')?.textContent).toContain('Showing 3 of 3');
    expect(element.querySelector('[data-testid="load-more"]')).toBeNull();
  });

  it('opens a result in the aside from its page, with the qualifier once, and Back closes it', async () => {
    const { page, element, router, location, answer, click, settle } =
      await openAt('/w/acme/explore');
    await click('[data-testid="discovery-result"] button');
    expect(router.url).toBe('/w/acme/explore?item=test-announcement');
    expect(page.data.focusedStructure()?.id).toBe('brain');
    expect(element.querySelector('[data-testid="discovery-evidence"] h2')?.textContent).toContain(
      'Test development'
    );
    await answer('developments/test-announcement', testDevelopment());
    const aside = element.querySelector('[data-testid="discovery-evidence"]')!;
    expect(aside.querySelectorAll('[data-testid="record-note"]')).toHaveLength(1);
    expect(aside.querySelector('mark')?.textContent).toBe('Brain');
    expect(aside.querySelector('.open-page')?.getAttribute('href')).toBe(
      '/w/acme/d/test-announcement'
    );
    expect(element.querySelector('.item-continuity')?.textContent).toContain('Test development');
    expect(element.querySelector('.item-continuity span')?.textContent).toBe('SELECTED');
    location.back();
    await settle();
    expect(router.url).toBe('/w/acme/explore');
    expect(element.querySelector('[data-testid="discovery-evidence"]')).toBeNull();
  });

  it('shows personal company follows in Markets independently of the open record', async () => {
    const result = testQueryResult();
    result.facets!.companies.push({
      symbol: 'OTHER',
      name: 'Other Co',
      exchange: 'NYSE',
      count: 2,
    });
    const follows = provideTestFollows({
      follows: [testFollow({ kind: 'company', targetId: 'OTHER' }), testFollow()],
    });
    const { element, http, click, page, answer, ensure } = await openAt(
      '/w/acme/explore?lens=markets',
      result,
      follows
    );
    http.expectOne('/api/workspaces/acme/markets').flush([]);
    for (const symbol of ['TEST', 'OTHER']) {
      http
        .expectOne('/api/workspaces/acme/markets/' + symbol + '?range=6M')
        .flush({ bars: [], issuer: {} });
    }
    expect(ensure).toHaveBeenCalled();
    expect(element.querySelector('[data-symbol="OTHER"] .following-badge')).toBeTruthy();
    page.view.select(testCard());
    await answer('developments/test-announcement', testDevelopment());
    expect(element.querySelector('[data-symbol="TEST"] .following-badge')).toBeNull();
    await click('.scope-controls button:nth-child(2)');
    expect(element.querySelector('.market-card')?.getAttribute('data-symbol')).toBe('OTHER');
    expect(element.querySelectorAll('.market-card')).toHaveLength(1);
  });

  it('follows the aside into a structure’s lens, a company and a related record', async () => {
    const { page, router, http, answer, query, settle } = await openAt(
      '/w/acme/explore?item=test-announcement'
    );
    await answer('developments/test-announcement', testDevelopment());
    page.view.follow(testDevelopment().associations[1]);
    await query();
    expect(page.data.lens()).toBe('cell');
    expect(page.data.focusedStructure()?.id).toBe('cell-rna');
    // Parameters keep their place in the URL; new ones are added at the end.
    expect(router.url).toBe('/w/acme/explore?item=test-announcement&lens=cell');

    page.view.followCompany('TEST');
    expect(await query()).toMatchObject({ company: 'TEST', lens: 'markets' });
    expect(page.data.lens()).toBe('markets');
    expect(router.url).toBe('/w/acme/explore?item=test-announcement&lens=markets&company=TEST');
    // With market data on, the Markets lens reads the workspace's cached prices.
    http.expectOne('/api/workspaces/acme/markets').flush([]);
    http
      .expectOne('/api/workspaces/acme/markets/TEST?range=6M')
      .flush(null, { status: 404, statusText: 'Not Found' });
    await settle();

    page.view.openRelated('ctg-nct0000002');
    await answer('developments/ctg-nct0000002', testDevelopment({ id: 'ctg-nct0000002' }));
    expect(router.url).toBe('/w/acme/explore?item=ctg-nct0000002&lens=markets&company=TEST');
  });

  it('restores a pasted link: the structure after the taxonomy, the item by id, and the time window', async () => {
    const { page, router, element, answer, query } = await openAt(
      '/w/acme/explore?lens=cell&structure=cell-rna&q=test&domains=tools,biopharma&company=TEST&since=90d&item=older',
      null
    );
    expect(await query()).toEqual({
      structure: 'cell-rna',
      q: 'test',
      domains: ['biopharma', 'tools'],
      company: 'TEST',
      since: '90d',
      lens: 'cell',
      sort: 'best',
      limit: 50,
    });
    await answer('developments/older', testDevelopment({ id: 'older' }));
    expect(page.data.lens()).toBe('cell');
    expect(page.view.searchDraft()).toBe('test');
    expect(page.data.queryStructure()?.id).toBe('cell-rna');
    expect(page.data.focusedStructure()?.id).toBe('cell-rna');
    expect(page.data.selectedItem()?.id).toBe('older');
    expect(element.querySelector('.query-bar')?.textContent).toContain('RNA biology');
    expect(router.url).toBe(
      '/w/acme/explore?lens=cell&structure=cell-rna&q=test&domains=biopharma,tools&company=TEST&since=90d&item=older'
    );
  });

  it('drops unknown values from a pasted link, and a subject or item the store doesn’t know', async () => {
    const { page, router, http, settle, query, answer } = await openAt(
      '/w/acme/explore?lens=network&structure=nope&domains=fake,tools&subject=organization-ffffffffffffffff&since=2w&item=missing&ref=mail',
      null
    );
    const first = http.expectOne((r) => r.url === `${base}/query`);
    expect(first.request.body).toEqual({
      domains: ['tools'],
      subject: 'organization-ffffffffffffffff',
      since: 'all',
      lens: 'network',
      limit: 50,
    });
    const connections = http.expectOne((r) => r.url === `${base}/subjects` && !!r.body.subject);
    const directory = http.expectOne((r) => r.url === `${base}/subjects` && !r.body.subject);
    expect(directory.request.body).toEqual({ domains: ['tools'], since: 'all', limit: 24 });
    first.flush(
      { type: 'explore-filter', filter: 'subject', status: 400 },
      { status: 400, statusText: 'Bad Request' }
    );
    await settle();
    expect(connections.cancelled).toBe(true);
    directory.flush(testSubjects());
    expect(await query()).toEqual({
      domains: ['tools'],
      since: 'all',
      lens: 'network',
      limit: 50,
    });
    await answer('developments/missing', { type: 'not-found' }, 404);
    expect(page.data.currentFilters().subject).toBeNull();
    expect(page.data.currentFilters().structure).toBeNull();
    expect(page.data.selectedItemId()).toBeNull();
    expect(router.url).toBe('/w/acme/explore?lens=network&domains=tools&ref=mail');
  });

  it('shows Globe clusters and narrows to the one place in a selected cell', async () => {
    const { page, element, router, answer, query } = await openAt('/w/acme/explore?lens=globe');
    expect(await answer('places', testPlaces())).toEqual({ since: 'all' });
    expect(page.sites().map((s) => s.label)).toEqual(['Boston, MA · 1 item']);
    expect(element.querySelector('.view-note')?.textContent).toContain('1 located development');
    page.data.openCellKey.set('42.4,-71.1');
    await answer('places/42.4%2C-71.1', [
      { key: '42.3601,-71.0589', label: 'Boston, MA', count: 1 },
    ]);
    expect(await query()).toMatchObject({ place: '42.3601,-71.0589', lens: 'globe' });
    expect(router.url).toBe('/w/acme/explore?lens=globe&place=42.3601,-71.0589');
    expect(page.data.selectedSite()).toBe('42.4,-71.1');
    expect(element.querySelector('.query-bar')?.textContent).toContain('Boston, MA');
  });

  it('resolves an exact Globe place from a deep link without selecting another place', async () => {
    const url = '/w/acme/explore?lens=globe&place=42.3736,-71.1097';
    const { page, router, answer } = await openAt(url);
    await answer('places', testPlaces());
    expect(page.view.placeLabel()).toBe('42.3736,-71.1097');
    await answer('places/42.4%2C-71.1', [
      { key: '42.3601,-71.0589', label: 'Boston, MA', count: 3 },
    ]);
    expect(router.url).toBe(url);
    expect(page.view.placeLabel()).toBe('42.3736,-71.1097');
  });

  it('lets you choose among the places in a cell', async () => {
    const { page, element, router, answer, query, click } = await openAt(
      '/w/acme/explore?lens=globe'
    );
    await answer('places', testPlaces());
    page.data.openCellKey.set('42.4,-71.1');
    await answer('places/42.4%2C-71.1', [
      { key: '42.3601,-71.0589', label: 'Boston, MA', count: 3 },
      { key: '42.3736,-71.1097', label: 'Cambridge, MA', count: 1 },
    ]);
    const choices = element.querySelectorAll<HTMLButtonElement>('.cell-places li button');
    expect([...choices].map((c) => c.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
      'Boston, MA3',
      'Cambridge, MA1',
    ]);
    await click('.cell-places li:nth-child(2) button');
    expect(await query()).toMatchObject({ place: '42.3736,-71.1097' });
    expect(router.url).toBe('/w/acme/explore?lens=globe&place=42.3736,-71.1097');
    expect(element.querySelector('.cell-places')).toBeNull();
    expect(page.view.placeLabel()).toBe('Cambridge, MA');
    await click('#discovery-views button[aria-label^="Body"]');
    await query();
    expect(page.view.placeLabel()).toBe('Cambridge, MA');
  });

  it('browses Network subjects from the server and narrows to one, listing its connections', async () => {
    const { page, element, router, answer, query } = await openAt('/w/acme/explore?lens=network');
    expect(await answer('subjects', testSubjects())).toEqual({ since: 'all', limit: 24 });
    expect(element.querySelectorAll('app-discovery-network .subject-card')).toHaveLength(2);
    page.data.selectSubject('organization-0123456789abcdef');
    expect(await query()).toEqual({
      subject: 'organization-0123456789abcdef',
      since: 'all',
      lens: 'network',
      limit: 50,
    });
    expect(await answer('subjects', testSubjects())).toEqual({
      subject: 'organization-0123456789abcdef',
      since: 'all',
      limit: 50,
    });
    expect(router.url).toBe('/w/acme/explore?lens=network&subject=organization-0123456789abcdef');
    expect(element.querySelector('.query-bar')?.textContent).toContain('Test Org');
    expect(element.querySelector('.focus-card h2')?.textContent).toContain('Test Org');
  });

  it('narrows to records that name two subjects, and keeps the other when one is cleared', async () => {
    const { element, router, query, click } = await openAt(
      '/w/acme/explore?subject=condition-1&with=organization-1',
      testQueryResult({ subjectLabel: 'Lung Cancer', withLabel: 'Merck' })
    );
    const names = () =>
      [...element.querySelectorAll('.breadcrumbs strong')].map((e) => e.textContent?.trim());
    expect(names()).toEqual(['Lung Cancer', 'Merck']);
    expect(element.querySelector('.results-heading .eyebrow')?.textContent).toContain(
      'Lung Cancer and Merck'
    );
    await click('[aria-label="Clear network subject"]');
    expect(await query(testQueryResult({ subjectLabel: 'Merck' }))).toEqual({
      subject: 'organization-1',
      since: 'all',
      lens: 'body',
      limit: 50,
    });
    expect(names()).toEqual(['Merck']);
    expect(router.url).toBe('/w/acme/explore?subject=organization-1');
  });

  it('opens an old link to a name that means another subject by now', async () => {
    const { page, element, http, settle } = await openAt(
      '/w/acme/explore?lens=network&subject=intervention-fedcba9876543210'
    );
    await settle();
    // The directory's subjects and the open one's connections.
    for (const load of http.match((r) => r.url.endsWith('/subjects')))
      load.flush(
        testSubjects({ subjectId: load.request.body.subject && 'intervention-0123456789abcdef' })
      );
    await settle();
    expect(element.querySelector('.focus-card h2')?.textContent).toContain('Test Drug');
    expect(page.data.connections().map((s) => s.label)).toEqual(['Test Org']);
  });

  it('opens the Sources drawer from the freshness line and closes it with Escape', async () => {
    const { element, answer, settle } = await openAt('/w/acme/explore');
    element.querySelector<HTMLButtonElement>('[data-testid="freshness"]')!.click();
    await answer('sources', testSources());
    expect(element.querySelector('[data-testid="sources-drawer"]')?.textContent).toContain(
      'ClinicalTrials.gov'
    );
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle();
    expect(element.querySelector('[data-testid="sources-drawer"]')).toBeNull();
  });

  it('keeps the exploration when a query fails, and retries it', async () => {
    const { element, answer, query, click } = await openAt('/w/acme/explore', null);
    await answer('query', null, 503);
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('could not be loaded');
    await click('app-load-error button');
    await query();
    expect(element.querySelectorAll('[data-testid="discovery-result"]')).toHaveLength(2);
  });

  it('maps the Production lens to production in the URL', async () => {
    const { page, router, query } = await openAt('/w/acme/explore?lens=production');
    expect(page.data.lens()).toBe('bioprocess');
    page.view.openLens('laboratory');
    await query();
    expect(router.url).toBe('/w/acme/explore?lens=laboratory');
    page.view.openLens('bioprocess');
    await query();
    expect(router.url).toBe('/w/acme/explore?lens=production');
    page.view.openLens('body');
    await query();
    expect(router.url).toBe('/w/acme/explore');
  });

  it('records each change in history so Back and Forward restore lens, structure and item', async () => {
    const { page, router, location, settle, query, answer } = await openAt('/w/acme/explore');
    page.view.openLens('cell');
    await query();
    page.data.discover('cell-rna');
    expect(await query()).toMatchObject({ structure: 'cell-rna' });
    expect(router.url).toBe('/w/acme/explore?lens=cell&structure=cell-rna');
    page.view.select(page.data.items()[0]);
    await answer('developments/test-announcement', testDevelopment());
    expect(router.url).toBe('/w/acme/explore?lens=cell&structure=cell-rna&item=test-announcement');

    location.back();
    await settle();
    expect(page.data.selectedItemId()).toBeNull();
    expect(page.data.focusedStructure()?.id).toBe('cell-rna');
    location.back();
    expect(await query()).toEqual({ since: 'all', lens: 'cell', limit: 50 });
    expect(page.data.lens()).toBe('cell');
    location.back();
    await query();
    expect(router.url).toBe('/w/acme/explore');
    expect(page.data.lens()).toBe('body');

    location.forward();
    await query();
    location.forward();
    expect(await query()).toMatchObject({ structure: 'cell-rna' });
    location.forward();
    await answer('developments/test-announcement', testDevelopment());
    expect(page.data.selectedItem()?.id).toBe('test-announcement');
    expect(page.data.focusedStructure()?.id).toBe('cell-rna');
  });

  it('searches while typing in one history entry, which Back leaves', async () => {
    const { page, router, location, settle, query, http } = await openAt(
      '/w/acme/explore?lens=cell'
    );
    page.view.type('te');
    await pause();
    expect(await query()).toMatchObject({ q: 'te' });
    expect(router.url).toBe('/w/acme/explore?lens=cell&q=te');
    page.view.type('test');
    await pause();
    expect(await query()).toMatchObject({ q: 'test' });
    expect(router.url).toBe('/w/acme/explore?lens=cell&q=test');
    page.view.search();
    await settle();
    http.expectNone(`${base}/query`);

    location.back();
    expect(await query()).toEqual({ since: 'all', lens: 'cell', limit: 50 });
    expect(router.url).toBe('/w/acme/explore?lens=cell');
    expect(page.view.searchDraft()).toBe('');
    location.forward();
    expect(await query()).toMatchObject({ q: 'test' });
    expect(page.view.searchDraft()).toBe('test');
  });

  it('cancels an unfinished search when the workspace changes', async () => {
    const { page, router, settle, http } = await openAt('/w/acme/explore?q=original');
    page.view.type('unsubmitted');
    openWorkspace(testTeam({ id: 'ws-2', slug: 'second' }));
    await router.navigateByUrl('/w/second/explore');
    await settle();
    http.expectOne('/api/workspaces/second/explore/taxonomy').flush(testTaxonomy());
    await settle();
    const request = http.expectOne('/api/workspaces/second/explore/query');
    expect(request.request.body).toEqual({ since: 'all', lens: 'body', limit: 50 });
    request.flush(testQueryResult());
    await pause();
    expect(page.view.searchDraft()).toBe('');
    expect(router.url).toBe('/w/second/explore');
  });

  it('restores identical URL filters in another workspace and closes the previous sharing dialog', async () => {
    const { page, router, http, click, element, settle } = await openAt(
      '/w/acme/explore?structure=heart&q=research'
    );
    await click('[data-testid="save-view"]');
    expect(element.querySelector('[data-testid="save-view-dialog"]')).toBeTruthy();
    openWorkspace(testTeam({ id: 'ws-2', slug: 'second' }));
    await router.navigateByUrl('/w/second/explore?structure=heart&q=research');
    await settle();
    expect(page.data.facets()).toBeNull();
    expect(element.querySelector('[data-testid="save-view-dialog"]')).toBeNull();
    http.expectOne('/api/workspaces/second/explore/taxonomy').flush(testTaxonomy());
    await settle();
    const request = http.expectOne('/api/workspaces/second/explore/query');
    expect(request.request.body).toMatchObject({ structure: 'heart', q: 'research' });
    request.flush(testQueryResult());
    expect(page.view.searchDraft()).toBe('research');
    expect(router.url).toBe('/w/second/explore?structure=heart&q=research');
  });

  it('saves the current view to the workspace and offers Follow on its structure', async () => {
    const { element, http, settle, click } = await openAt(
      '/w/acme/explore?lens=cell&structure=cell-rna&q=test&since=all'
    );
    const follow = element.querySelector('.query-bar [data-testid="follow-button"]');
    expect(follow?.getAttribute('aria-label')).toBe('Follow RNA biology');
    expect(element.querySelector('app-explore-view-actions a')?.getAttribute('href')).toBe(
      '/w/acme/views'
    );

    expect(element.querySelector('[data-testid="save-view"]')?.textContent?.trim()).toBe(
      'Save & share'
    );
    await click('[data-testid="save-view"]');
    const dialog = element.querySelector('[data-testid="save-view-dialog"]')!;
    expect(dialog.querySelector('#view-summary')?.textContent).toContain(
      'Cell · RNA biology · “test” · All time'
    );
    const name = dialog.querySelector<HTMLInputElement>('#view-name')!;
    name.value = 'RNA work';
    name.dispatchEvent(new Event('input'));
    await settle();
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const post = http.expectOne({ method: 'POST', url: '/api/workspaces/acme/views' });
    expect(post.request.body).toEqual({
      name: 'RNA work',
      query: {
        lens: 'cell',
        structure: 'cell-rna',
        q: 'test',
        domains: [],
        kinds: [],
        study: [],
        company: null,
        subject: null,
        with: null,
        place: null,
        since: 'all',
      },
    });
    post.flush(testSavedView({ name: 'RNA work' }));
    await settle();
    expect(element.querySelector('[data-testid="save-view-dialog"]')).toBeNull();

    (TestBed.inject(FollowService).canSaveViews as WritableSignal<boolean>).set(false);
    await settle();
    expect(element.querySelector('[data-testid="save-view"]')).toBeNull();
  });

  it('pushes a submitted search at once and starts a new entry for the next typing', async () => {
    const { page, router, location, settle, query } = await openAt('/w/acme/explore');
    page.view.type('rna');
    page.view.search();
    expect(await query()).toMatchObject({ q: 'rna' });
    expect(router.url).toBe('/w/acme/explore?q=rna');
    page.view.type('dna');
    await pause();
    expect(await query()).toMatchObject({ q: 'dna' });
    location.back();
    expect(await query()).toMatchObject({ q: 'rna' });
    await settle();
    expect(router.url).toBe('/w/acme/explore?q=rna');
  });
});

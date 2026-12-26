import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { testSources } from '@/core/intelligence/explore.testing';
import { SourcesDrawerComponent } from './sources-drawer.component';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

function render() {
  TestBed.configureTestingModule({ providers: [provideBiostox()] });
  const fixture = TestBed.createComponent(SourcesDrawerComponent);
  fixture.componentRef.setInput('slug', 'acme');
  fixture.detectChanges();
  let closed = 0;
  fixture.componentInstance.closed.subscribe(() => closed++);
  return {
    fixture,
    http: TestBed.inject(HttpTestingController),
    element: fixture.nativeElement as HTMLElement,
    closed: () => closed,
  };
}

describe('Sources drawer', () => {
  it('lists each source with its state in plain words, counts and terms', () => {
    const { fixture, http, element } = render();
    expect(element.querySelector('[role="dialog"]')?.getAttribute('aria-labelledby')).toBe(
      'sources-title'
    );
    http.expectOne('/api/workspaces/acme/explore/sources').flush(testSources());
    fixture.detectChanges();
    const [ctgov, nsf] = [...element.querySelectorAll<HTMLElement>('[data-testid="source"]')];
    expect(ctgov.dataset['health']).toBe('failing');
    expect(ctgov.textContent).toContain('Failing');
    expect(ctgov.textContent).toContain('The last check failed');
    expect(ctgov.querySelector('.error')?.textContent?.trim()).toMatch(
      /^The source answered 503 Service Unavailable\.\s+http-503$/
    );
    expect(ctgov.querySelector('.error code')?.textContent).toBe('http-503');
    expect(ctgov.textContent).toContain('1,200 developments');
    expect(ctgov.textContent).toContain('14 new in the last 24 h');
    expect(ctgov.querySelector('.terms a')?.getAttribute('href')).toBe(
      'https://www.nlm.nih.gov/databases/download.html'
    );
    expect(nsf.textContent).toContain('Turned off on this instance.');
    expect(nsf.querySelector('.terms a')).toBeNull();
  });

  it('opens each source’s terms with a button, which the drawer’s focus trap counts', () => {
    const { fixture, http, element } = render();
    http.expectOne('/api/workspaces/acme/explore/sources').flush(testSources());
    fixture.detectChanges();
    expect(element.querySelector('details, summary')).toBeNull();
    const [toggle] = [...element.querySelectorAll<HTMLButtonElement>('.terms-toggle')];
    const terms = element.querySelector<HTMLElement>(`#${toggle.getAttribute('aria-controls')}`)!;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(terms.hidden).toBe(true);
    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(terms.hidden).toBe(false);
    expect(terms.textContent).toContain('Factual fields only');
    toggle.click();
    fixture.detectChanges();
    expect(terms.hidden).toBe(true);
  });

  it('distinguishes live trials, partial active history and a failed known trial refresh', () => {
    const { fixture, http, element } = render();
    const [source] = testSources();
    http.expectOne('/api/workspaces/acme/explore/sources').flush([
      {
        ...source,
        lastError: null,
        trialCoverage: {
          liveFrom: '2026-09-08',
          liveCaughtUp: true,
          activeFrom: '2026-06-10',
          target: '2021-12-08',
          refreshChecked: 100,
          missing: 3,
          refreshCompletedAt: '2026-12-01T12:00:00Z',
          refreshError: 'Registry unavailable.',
        },
      },
    ]);
    fixture.detectChanges();
    expect(element.querySelector('[data-testid="source"]')?.getAttribute('data-health')).toBe(
      'failing'
    );
    const text = element.querySelector('.coverage')?.textContent?.replace(/\s+/g, ' ');
    expect(text).toContain('Tracking eligible registrations since 2026-09-08');
    expect(text).toContain('searched back to 2026-06-10');
    expect(text).toContain('Working back to 2021-12-08');
    expect(text).toContain('100 checked this pass');
    expect(text).toContain('3 missing from the last pass');
    expect(text).toContain('Registry unavailable.');
  });

  it('says which older studies are loading first', () => {
    const { fixture, http, element } = render();
    const [source] = testSources();
    http.expectOne('/api/workspaces/acme/explore/sources').flush([
      {
        ...source,
        trialCoverage: {
          liveFrom: '2026-09-08',
          liveCaughtUp: true,
          activeFrom: null,
          target: '2021-12-08',
          loading: 'Company',
          loadedFrom: '2019-03-04',
          refreshChecked: 0,
        },
      },
    ]);
    fixture.detectChanges();
    const text = element.querySelector('.coverage')?.textContent?.replace(/\s+/g, ' ');
    expect(text).toContain("Loading companies' active Phase 2 and 3 studies of any age.");
    expect(text).toContain('Registrations back to 2019-03-04 are in.');
    expect(text).not.toContain('Working back to');
  });

  it('counts a catalog source’s tools, not developments', () => {
    const { fixture, http, element } = render();
    const [source] = testSources();
    http
      .expectOne('/api/workspaces/acme/explore/sources')
      .flush([
        { ...source, key: 'biotools', label: 'bio.tools', lastError: null, itemCount: 9876 },
      ]);
    fixture.detectChanges();
    const counts = element.querySelector('.counts')?.textContent ?? '';
    expect(counts).toContain('9,876 tools in Catalogs');
    expect(counts).not.toContain('developments');
  });

  it('counts PubMed’s articles on studies, not developments', () => {
    const { fixture, http, element } = render();
    const [source] = testSources();
    http
      .expectOne('/api/workspaces/acme/explore/sources')
      .flush([{ ...source, key: 'pubmed', label: 'PubMed', lastError: null, itemCount: 1 }]);
    fixture.detectChanges();
    expect(element.querySelector('.counts')?.textContent).toContain('1 article on a study');
  });

  it('shows an error’s message in words and its code apart, from either shape', () => {
    const { fixture, http, element } = render();
    const [failing] = testSources();
    http.expectOne('/api/workspaces/acme/explore/sources').flush([
      { ...failing, lastError: 'The feed answered HTTP 503.', code: 'http-503' },
      { ...failing, key: 'other', lastError: 'The source could not be read.' },
      { ...failing, key: 'third', lastError: 'timeout: no answer in 30 s.', code: 'http-504' },
      { ...failing, key: 'fourth', lastError: 'http-503: Unavailable.', code: 'http-503' },
    ]);
    fixture.detectChanges();
    const errors = [...element.querySelectorAll('.error')];
    // A message that happens to start with a word and a colon keeps it when the code comes apart.
    expect(errors[2].firstChild?.textContent?.trim()).toBe('timeout: no answer in 30 s.');
    expect(errors[2].querySelector('code')?.textContent).toBe('http-504');
    expect(errors[3].firstChild?.textContent?.trim()).toBe('Unavailable.');
    expect(errors[0].firstChild?.textContent?.trim()).toBe('The feed answered HTTP 503.');
    expect(errors[0].querySelector('code')?.textContent).toBe('http-503');
    expect(errors[1].textContent?.trim()).toBe('The source could not be read.');
    expect(errors[1].querySelector('code')).toBeNull();
  });

  it('closes on Escape, the close button and the backdrop, and retries a failed load', () => {
    const { fixture, http, element, closed } = render();
    http
      .expectOne('/api/workspaces/acme/explore/sources')
      .flush(null, { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('app-load-error button')!.click();
    fixture.detectChanges();
    http.expectOne('/api/workspaces/acme/explore/sources').flush([]);
    fixture.detectChanges();
    expect(element.textContent).toContain('No sources are configured');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    element.querySelector<HTMLButtonElement>('.close')!.click();
    element.querySelector<HTMLElement>('.backdrop')!.click();
    expect(closed()).toBe(3);
  });
});

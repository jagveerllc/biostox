import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { testDevelopment, testResults } from '@/core/intelligence/explore.testing';
import { provideBiostox } from '@/core/workspaces/workspace.testing';
import { ComparePage } from './compare.page';
import { comparedIds, studyId } from './compare-url';

const base = '/api/workspaces/acme/explore/developments';
const text = (element: Element | null | undefined) =>
  element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

function study(number: number, facts: Record<string, unknown>) {
  return testDevelopment({
    id: `ctg-nct0000000${number}`,
    kind: 'ClinicalStudy',
    title: `Study ${number}`,
    facts: { nctId: `NCT0000000${number}`, ...facts },
  });
}

async function render(query: string) {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      provideRouter([{ path: 'w/:slug/compare', component: ComparePage }]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl('/w/acme/compare' + query, ComparePage);
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  const add = async (number: string) => {
    const input = element.querySelector<HTMLInputElement>('#trial-number')!;
    input.value = number;
    input.dispatchEvent(new Event('input'));
    element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await detect();
  };
  return { http: TestBed.inject(HttpTestingController), element, detect, add };
}

describe('Compare trials', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('puts the studies of its address side by side, with the results each posted', async () => {
    const { http, element, detect } = await render('?records=ctg-nct00000001,ctg-nct00000002');
    http.expectOne(`${base}/ctg-nct00000001`).flush(
      study(1, {
        phases: ['PHASE3'],
        enrollment: 616,
        whyStopped: 'Funding',
        hasResults: true,
        results: testResults(),
      })
    );
    http
      .expectOne(`${base}/ctg-nct00000002`)
      .flush(
        study(2, { phases: ['PHASE2'], enrollment: 40, primaryOutcomes: [{ measure: 'Safety' }] })
      );
    await detect();
    expect(
      [...element.querySelectorAll('thead th')].map((th) => [
        text(th),
        ...[...th.querySelectorAll('a')].map((a) => a.getAttribute('href')),
      ])
    ).toEqual([
      [
        'Study 1 NCT00000001 Remove',
        '/w/acme/d/ctg-nct00000001',
        '/w/acme/compare?records=ctg-nct00000002',
      ],
      [
        'Study 2 NCT00000002 Remove',
        '/w/acme/d/ctg-nct00000002',
        '/w/acme/compare?records=ctg-nct00000001',
      ],
    ]);
    const rows = [...element.querySelectorAll('tbody tr')];
    expect(rows.slice(0, -1).map((tr) => [...tr.children].map(text))).toEqual([
      ['Phase', 'Phase 3', 'Phase 2'],
      ['Why it stopped', 'Funding', '–'],
      ['Enrollment', '616', '40'],
      ['What it measures', '–', 'Safety'],
    ]);
    const results = [...rows.at(-1)!.querySelectorAll('td')];
    expect(results[0].querySelectorAll('app-trial-results dd')).toHaveLength(2);
    expect(results[0].querySelector('a')?.getAttribute('href')).toBe(
      'https://clinicaltrials.gov/study/NCT00000001?tab=results'
    );
    expect(text(results[1])).toBe('No results posted');
  });

  it('starts empty, and adds a trial by its number', async () => {
    const { http, element, add, detect } = await render('');
    expect(element.querySelector('table')).toBeNull();
    await add('semaglutide');
    expect(text(element.querySelector('[role="alert"]'))).toBe(
      'Enter a number such as NCT01234567.'
    );
    await add(' nct00000001 ');
    expect(TestBed.inject(Router).url).toBe('/w/acme/compare?records=ctg-nct00000001');
    http
      .expectOne(`${base}/ctg-nct00000001`)
      .flush({ type: 'not-found' }, { status: 404, statusText: 'Not found' });
    await detect();
    expect(text(element.querySelector('[role="status"]'))).toBe(
      'Not a trial in Biostox: NCT00000001.'
    );
    await add('NCT00000001');
    expect(text(element.querySelector('[role="alert"]'))).toBe('That trial is here already.');
  });
});

it('reads four records at most from an address, each once', () => {
  expect(comparedIds('a, b,a,,c,d,e')).toEqual(['a', 'b', 'c', 'd']);
  expect(comparedIds(null)).toEqual([]);
  expect(studyId('NCT0123456')).toBeNull();
});

import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { TitleStrategy, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PageTitle } from '@jagveerllc/platform/shell';
import { provideTestFollows } from '@/core/follows/follows.testing';
import { testCard, testFunding, testQueryResult } from '@/core/intelligence/explore.testing';
import type { Landscape, SubjectPageData } from '@/core/intelligence/explore.types';
import { provideBiostox } from '@/core/workspaces/workspace.testing';
import { testStudy } from '../markets/markets.testing';
import { SubjectPage } from './subject.page';

const base = '/api/workspaces/acme/explore';
const companyDrugs = ['Company', 'Drug', 'Biologic', 'GeneTherapy'];

function subject(overrides: Partial<SubjectPageData> = {}): SubjectPageData {
  return {
    id: 'condition-1',
    label: 'Lung Cancer',
    kind: 'Condition',
    count: 41,
    alsoCalled: ['NSCLC', 'Lung Carcinoma'],
    kinds: { ClinicalStudy: 40, News: 1 },
    symbol: null,
    programId: null,
    labels: [],
    expiries: null,
    ...overrides,
  };
}

function landscape(overrides: Partial<Landscape> = {}): Landscape {
  return {
    studies: 12,
    total: 2,
    rows: [
      {
        id: 'organization-1',
        label: 'Merck',
        kind: 'Organization',
        studies: 9,
        phases: { Phase1: 0, Phase2: 4, Phase3: 6, Phase4: 0 },
        noPhase: 1,
      },
      {
        id: 'organization-2',
        label: 'Example Bio',
        kind: 'Organization',
        studies: 1,
        phases: { Phase1: 1, Phase2: 0, Phase3: 0, Phase4: 0 },
        noPhase: 0,
      },
    ],
    ...overrides,
  };
}

const text = (element: Element | null | undefined) =>
  element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

async function render(url = '/w/acme/s/condition-1') {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      provideRouter([{ path: 'w/:slug/s/:id', title: 'Subject', component: SubjectPage }]),
      { provide: TitleStrategy, useExisting: PageTitle },
      provideTestFollows(),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(url, SubjectPage);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  const ready = async (page = subject()) => {
    http.expectOne(`${base}/subjects/${page.id}`).flush(page);
    await detect();
  };
  /** The requests beside the landscape's. */
  const rest = (awards = testFunding({ awards: 0, total: 0, rows: [] })) => {
    const due = http.expectOne(`${base}/readouts`);
    const newest = http.expectOne(`${base}/query`);
    const funding = http.expectOne(`${base}/funding`);
    funding.flush(awards);
    due.flush({
      total: 9,
      items: [{ study: testStudy(), fdaDate: null, companies: [], following: [], stoppedAt: null }],
    });
    newest.flush(testQueryResult({ items: [testCard({ title: 'The newest record' })] }));
    return {
      due: due.request.body,
      newest: newest.request.body,
      funding: funding.request.body,
    };
  };
  return { harness, http, element, detect, ready, rest };
}

describe('Subject page', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('shows a condition’s names, records, what is due and its newest records', async () => {
    const { http, element, detect, ready, rest } = await render();
    await ready();
    expect(rest()).toEqual({
      due: { subject: 'condition-1', study: companyDrugs, days: 365, limit: 5 },
      newest: { subject: 'condition-1', since: 'all', limit: 8 },
      funding: { q: 'Lung Cancer', since: 'all', sort: 'Awards', limit: 200 },
    });
    http.expectOne(`${base}/landscape`).flush(landscape());
    await detect();
    expect(TestBed.inject(Title).getTitle()).toBe('Lung Cancer · Biostox');
    expect(text(element.querySelector('h1'))).toBe('Lung Cancer');
    expect(text(element.querySelector('.eyebrow'))).toBe('Condition');
    expect(text(element.querySelector('.names'))).toBe('Also called NSCLC, Lung Carcinoma');
    expect(
      [...element.querySelectorAll('.kinds a')].map((a) => [text(a), a.getAttribute('href')])
    ).toEqual([
      [
        '40 clinical studies',
        '/w/acme/explore?lens=network&subject=condition-1&kinds=ClinicalStudy',
      ],
      ['1 news', '/w/acme/explore?lens=network&subject=condition-1&kinds=News'],
    ]);
    const due = element.querySelector('[data-testid="subject-due"]');
    expect(due?.querySelectorAll('app-study-row')).toHaveLength(1);
    expect(text(due?.querySelector('.note a'))).toBe('All 9 in Calendar →');
    expect(due?.querySelector('.note a')?.getAttribute('href')).toBe(
      '/w/acme/calendar?subject=condition-1&within=365'
    );
    expect(text(element.querySelector('.newest a'))).toBe('The newest record');
    expect(element.querySelector('app-funding')!.className).toBe('empty');
  });

  it('shows an organization only what it was awarded itself', async () => {
    const { http, element, detect, ready, rest } = await render('/w/acme/s/organization-1');
    await ready(subject({ id: 'organization-1', kind: 'Organization', kinds: {} }));
    expect(rest(testFunding()).funding).toEqual({
      subject: 'organization-1',
      since: 'all',
      sort: 'Awards',
      limit: 1,
    });
    await detect();
    const funding = element.querySelector('[data-testid="subject-funding"]')!;
    expect(funding.querySelector('.empty')).toBeNull();
    expect(text(funding.querySelector('h2'))).toBe('Research awards');
    expect(text(funding.querySelector('.note'))).toBe(
      '14 research awards, Mar 4, 2024 to Dec 9, 2026'
    );
    expect(funding.querySelector('table')).toBeNull();
    http.expectNone(`${base}/landscape`);
  });

  it('counts who studies it by phase, each cell with its studies in Explore', async () => {
    const { http, element, detect, ready, rest } = await render();
    await ready();
    rest();
    const request = http.expectOne(`${base}/landscape`);
    expect(request.request.body).toEqual({
      subject: 'condition-1',
      study: companyDrugs,
      since: 'all',
      rows: 'Organization',
      limit: 200,
    });
    request.flush(landscape());
    await detect();
    const table = element.querySelector('app-landscape table')!;
    expect([...table.querySelectorAll('thead th')].map(text)).toEqual([
      'Organizations',
      'Phase 1',
      'Phase 2',
      'Phase 3',
      'Phase 4',
      'No phase',
      'Studies',
    ]);
    const merck = table.querySelector('tbody tr')!;
    expect(merck.querySelector('th a')?.getAttribute('href')).toBe('/w/acme/s/organization-1');
    expect([...merck.querySelectorAll('td')].map(text)).toEqual([
      '0',
      '4 Phase 2 studies of Lung Cancer and Merck',
      '6 Phase 3 studies of Lung Cancer and Merck',
      '0',
      '1',
      '9 studies of Lung Cancer and Merck',
    ]);
    const links = [...merck.querySelectorAll<HTMLAnchorElement>('td a')];
    expect(links.map((a) => a.getAttribute('href'))).toEqual([
      '/w/acme/explore?lens=network&study=Phase2,Company,Drug,Biologic,GeneTherapy&subject=condition-1&with=organization-1',
      '/w/acme/explore?lens=network&study=Phase3,Company,Drug,Biologic,GeneTherapy&subject=condition-1&with=organization-1',
      '/w/acme/explore?lens=network&study=Company,Drug,Biologic,GeneTherapy&subject=condition-1&with=organization-1',
    ]);
    expect(links[1].style.getPropertyValue('--shade')).toBe('34%');
  });

  it('lists the trials with posted results, to compare two to four of them', async () => {
    const { http, element, detect, ready } = await render();
    await ready();
    http.expectOne(`${base}/readouts`).flush({ total: 0, items: [] });
    http.expectOne(`${base}/funding`).flush(testFunding());
    http.expectOne(`${base}/landscape`).flush(landscape());
    const facets = testQueryResult().facets!;
    http
      .expectOne(`${base}/query`)
      .flush(testQueryResult({ facets: { ...facets, study: { ResultsPosted: 6 } } }));
    await detect();
    const request = http.expectOne(`${base}/query`);
    expect(request.request.body).toEqual({
      subject: 'condition-1',
      study: ['ResultsPosted'],
      since: 'all',
      limit: 8,
    });
    const items = Array.from({ length: 5 }, (_, i) =>
      testCard({ id: `ctg-${i}`, title: `Trial ${i}` })
    );
    request.flush(testQueryResult({ total: 6, items, nextCursor: 'next' }));
    await detect();
    const section = element.querySelector('[data-testid="subject-results"]')!;
    const boxes = [...section.querySelectorAll('input')];
    const compare = () => section.querySelector('.actions a');
    boxes[1].click();
    await detect();
    expect(compare()).toBeNull();
    for (const box of [boxes[0], boxes[2], boxes[3]]) box.click();
    await detect();
    expect(text(compare())).toBe('Compare 4 trials');
    expect(compare()?.getAttribute('href')).toBe('/w/acme/compare?records=ctg-1,ctg-0,ctg-2,ctg-3');
    expect(boxes.map((box) => box.disabled)).toEqual([false, false, false, false, true]);
    section.querySelector<HTMLButtonElement>('.actions button')!.click();
    await detect();
    expect(http.expectOne(`${base}/query`).request.body).toMatchObject({ cursor: 'next' });
  });

  it('counts by treatment, and every study, as its address says', async () => {
    const { http, element, detect, ready, rest, harness } = await render(
      '/w/acme/s/condition-1?by=treatments&study=any'
    );
    await ready();
    rest();
    const request = http.expectOne(`${base}/landscape`);
    expect(request.request.body).toEqual({
      subject: 'condition-1',
      since: 'all',
      rows: 'Intervention',
      limit: 200,
    });
    request.flush(landscape());
    await detect();
    expect([...element.querySelectorAll('app-landscape [aria-current="true"]')].map(text)).toEqual([
      'Treatments',
      'Every study',
    ]);
    expect(element.querySelector('tbody td:last-child a')?.getAttribute('href')).toBe(
      '/w/acme/explore?lens=network&kinds=ClinicalStudy&subject=condition-1&with=organization-1'
    );

    await harness.navigateByUrl('/w/acme/s/condition-1?study=any');
    await detect();
    expect(element.querySelector('.counts')?.getAttribute('aria-busy')).toBe('true');
    http.expectOne(`${base}/landscape`).flush(landscape({ studies: 0, total: 0, rows: [] }));
    await detect();
    expect(text(element.querySelector('app-landscape .note'))).toBe(
      'No studies of Lung Cancer here.'
    );
  });

  it('shows the most studied rows first, and the rest when asked', async () => {
    const { http, element, detect, ready, rest } = await render();
    await ready();
    rest();
    const row = landscape().rows[0];
    http.expectOne(`${base}/landscape`).flush(
      landscape({
        total: 20,
        rows: Array.from({ length: 20 }, (_, i) => ({ ...row, id: `organization-${i}` })),
      })
    );
    await detect();
    expect(element.querySelectorAll('tbody tr')).toHaveLength(15);
    const more = [...element.querySelectorAll('button')].find((b) => text(b) === 'Show all 20')!;
    more.click();
    await detect();
    expect(element.querySelectorAll('tbody tr')).toHaveLength(20);
  });

  it('counts all of an organization’s studies, and links to its company page', async () => {
    const { http, element, detect, ready, rest } = await render('/w/acme/s/organization-1');
    await ready(
      subject({
        id: 'organization-1',
        label: 'Merck',
        kind: 'Organization',
        alsoCalled: [],
        symbol: 'MRK',
      })
    );
    expect(rest().due).toEqual({ subject: 'organization-1', days: 365, limit: 5 });
    const request = http.expectOne(`${base}/landscape`);
    expect(request.request.body).toMatchObject({ rows: 'Intervention' });
    expect(request.request.body.study).toBeUndefined();
    request.flush(null, { status: 503, statusText: 'Unavailable' });
    await detect();
    expect(text(element.querySelector('app-landscape app-load-error'))).toContain(
      'The studies could not be counted.'
    );
    expect(element.querySelector('header .actions a')?.getAttribute('href')).toBe('/w/acme/c/MRK');
    expect(element.querySelector('.names')).toBeNull();
    expect(element.querySelector('[data-testid="subject-due"] .note a')?.getAttribute('href')).toBe(
      '/w/acme/calendar?subject=organization-1&within=365&study=any'
    );
  });

  it('shows what an approved drug’s labels say it is for, and which patents and exclusivities expire', async () => {
    const { http, element, detect, ready, rest } = await render('/w/acme/s/intervention-1');
    const label = (n: number, indications: string[]) => ({
      url: `https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=${n}`,
      date: '2026-10-08',
      products: [`BRAND ${n}`],
      indications,
      approvals: [{ id: `fda-nda${n}-1`, number: `NDA ${n}`, approved: '2019-08-16' }],
    });
    const uses = Array.from({ length: 9 }, (_, i) => `Use ${i + 1}`);
    await ready(
      subject({
        id: 'intervention-1',
        label: 'Upadacitinib',
        kind: 'Intervention',
        kinds: { Approval: 3 },
        labels: [
          label(1, ['BRAND 1 is a kinase inhibitor indicated for:', ...uses]),
          label(2, ['Only <b>this</b>']),
          label(3, ['Not shown yet']),
        ],
        expiries: {
          lists: [
            { name: 'Orange Book', date: '2026-12-11', url: 'https://www.fda.gov/orange' },
            { name: 'Purple Book', date: '2026-10', url: 'https://www.fda.gov/purple' },
          ],
          items: Array.from({ length: 7 }, (_, i) => ({
            date: `203${i}-08-16`,
            application: 'NDA 1',
            products: ['001'],
            name: 'BRAND 1',
            applicant: 'Example Bio',
            kind: 'Patent expiry',
            detail: '1, 2, 3, 4, 5, 6, 7',
          })),
        },
      })
    );
    rest();
    await detect();
    const labels = element.querySelector('[data-testid="subject-labels"]')!;
    expect([...labels.querySelectorAll('h3')].map(text)).toEqual(['BRAND 1', 'BRAND 2']);
    expect(text(labels.querySelector('app-indications p'))).toBe(
      'BRAND 1 is a kinase inhibitor indicated for:'
    );
    expect([...labels.querySelectorAll('app-indications li')].map(text)).toEqual(uses.slice(0, 6));
    expect(text(labels.querySelectorAll('app-indications')[1])).toBe('Only <b>this</b>');
    expect(text(labels.querySelector('.note'))).toBe(
      'Label at DailyMed ↗ of Oct 8, 2026 · Approved Aug 16, 2019 (NDA 1)'
    );
    expect([...labels.querySelectorAll('.note a')].map((a) => a.getAttribute('href'))).toEqual([
      'https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=1',
      '/w/acme/d/fda-nda1-1',
      'https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=2',
      '/w/acme/d/fda-nda2-1',
    ]);
    const press = async (name: string) => {
      [...element.querySelectorAll('button')].find((b) => text(b) === name)!.click();
      await detect();
    };
    await press('Show all 9');
    expect(labels.querySelectorAll('app-indications li')).toHaveLength(9);
    await press('Show all 3 labels');
    expect(labels.querySelectorAll('h3')).toHaveLength(3);

    const expiries = element.querySelector('[data-testid="subject-expiries"]')!;
    expect(expiries.querySelectorAll('li')).toHaveLength(5);
    expect(text(expiries.querySelector('li'))).toBe(
      'Aug 16, 2030 Patent expiry · 1, 2, 3, 4, 5 and 2 more BRAND 1 · NDA 1 · Example Bio'
    );
    expect(text(expiries.querySelector('.note'))).toContain(
      'From the FDA: Orange Book (Dec 11, 2026) ↗ · Purple Book (Oct 2026) ↗'
    );
    await press('Show all 7 dates');
    expect(expiries.querySelectorAll('li')).toHaveLength(7);
    http.expectNone(`${base}/landscape`);
  });

  it('says so when no record names it', async () => {
    const { http, element, detect } = await render('/w/acme/s/gone');
    http.expectOne(`${base}/subjects/gone`).flush(null, { status: 404, statusText: 'Not Found' });
    await detect();
    expect(text(element.querySelector('[role="alert"] h1'))).toBe('This page isn’t available');
  });
});

import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { convertToParamMap, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { testTaxonomy } from '@/core/intelligence/explore.testing';
import type { StudyFilter } from '@/core/intelligence/explore.types';
import { studyParams } from '../study-scope.component';
import { type PipelineStudy, type Readout, type ReadoutsResult, usualStudies } from './markets.api';
import { testFdaDate, testStudy } from './markets.testing';
import {
  CalendarPage,
  describeReadoutFilters,
  readCalendarUrl,
  readoutMonths,
} from './calendar.page';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

const url = '/api/workspaces/acme/explore/readouts';
const companyDrugs = ['Company', 'Drug', 'Biologic', 'GeneTherapy'] as const;

function readout(
  overrides: Partial<Pick<Readout, 'companies' | 'following' | 'stoppedAt'>> = {},
  study: Partial<PipelineStudy> = {}
): Readout {
  return {
    study: testStudy(study),
    fdaDate: null,
    companies: [],
    following: [],
    stoppedAt: null,
    ...overrides,
  };
}

function result(overrides: Partial<ReadoutsResult> = {}): ReadoutsResult {
  return {
    from: '2026-12-10',
    until: '2027-03-10',
    following: false,
    followCount: null,
    items: [],
    total: overrides.items?.length ?? 0,
    nextCursor: null,
    ...overrides,
  };
}

async function render(path = '/w/acme/calendar') {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      provideRouter([{ path: 'w/:slug/calendar', component: CalendarPage }]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(path, CalendarPage);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  return { harness, http, element, detect };
}

function text(element: Element | null): string {
  return (element?.textContent ?? '').replace(/\s+/g, ' ').trim();
}

describe('Calendar URL', () => {
  it('reads the window, following and Explore’s filters, dropping what Explore would drop', () => {
    expect(
      readCalendarUrl(
        convertToParamMap({
          within: '365',
          following: '1',
          company: 'AZN',
          structure: 'heart',
          q: ' kinase ',
          domains: 'tools,nope,biopharma',
          study: 'Phase3,nope,Phase2',
          place: '91,0',
          lens: 'globe',
          kinds: 'Approval',
          since: '30d',
        })
      )
    ).toEqual({
      list: 'Upcoming',
      filters: {
        structure: 'heart',
        q: 'kinase',
        domains: ['biopharma', 'tools'],
        study: ['Phase2', 'Phase3'],
        company: 'AZN',
        subject: null,
        place: null,
      },
      days: 365,
      following: true,
    });
    const plain = readCalendarUrl(
      convertToParamMap({ within: '45', following: 'yes', company: 'a b' })
    );
    const list = (value: string) => readCalendarUrl(convertToParamMap({ list: value })).list;
    expect(['fda', 'overdue', 'waiting', 'stopped', 'Stopped'].map(list)).toEqual([
      'FdaDates',
      'Overdue',
      'AwaitingResults',
      'Stopped',
      'Upcoming',
    ]);
    expect(plain.days).toBe(90);
    expect(plain.following).toBe(false);
    expect(plain.filters.company).toBeNull();
  });

  it('lists company drug trials, or every study among follows, unless the URL says otherwise', () => {
    const study = (params: Record<string, string>) =>
      readCalendarUrl(convertToParamMap(params)).filters.study;
    expect(study({})).toEqual(companyDrugs);
    expect(study({ following: '1' })).toEqual([]);
    expect(study({ study: 'any' })).toEqual([]);
    const param = (study: readonly StudyFilter[], following: boolean) =>
      studyParams(study, usualStudies(following))['study'];
    expect(param(['GeneTherapy', 'Drug', 'Company', 'Biologic'], false)).toBeNull();
    expect(param(companyDrugs, true)).toBe('Company,Drug,Biologic,GeneTherapy');
    expect(param([], true)).toBeNull();
    expect(param([], false)).toBe('any');
  });

  it('describes the filters with structure and domain labels, or null without any', () => {
    expect(
      describeReadoutFilters(
        {
          structure: 'heart',
          q: 'kinase',
          domains: ['biopharma'],
          company: 'AZN',
          subject: 's',
          place: '1.0000,2.0000',
        },
        testTaxonomy().structures
      )
    ).toBe('Heart · “kinase” · Biopharma · AZN · one subject · one place');
    expect(describeReadoutFilters({ structure: 'gone' })).toBe('One structure');
    expect(describeReadoutFilters({ domains: [] })).toBeNull();
  });

  it('groups readouts by the month they are due, in the order they come', () => {
    const months = readoutMonths([
      readout({}, { id: 'a', primaryCompletionDate: '2027-01-05' }),
      readout({}, { id: 'b', completionDate: '2027-01' }),
      readout({}, { id: 'c', primaryCompletionDate: '2027-03-01' }),
    ]);
    expect(months.map((m) => [m.month, m.label, m.items.map((i) => i.study?.id)])).toEqual([
      ['2027-01', 'January 2027', ['a', 'b']],
      ['2027-03', 'March 2027', ['c']],
    ]);
  });
});

describe('Calendar page', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    vi.useRealTimers();
  });

  it('lists the studies by month with their due dates, companies and follows', async () => {
    // "in 1 month" is relative to today: fix the date to the window's start.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-10T12:00:00Z'));
    const { http, element, detect } = await render();
    expect(text(element.querySelector('[role="status"]'))).toBe('Loading the calendar…');
    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ days: 90, study: companyDrugs });
    request.flush(
      result({
        items: [
          readout(
            { companies: ['AZN', 'MRNA'] },
            {
              id: 'ctg-nct00000001',
              title: 'A Heart Study',
              primaryCompletionDate: '2027-01-15',
              primaryCompletionDateType: 'ESTIMATED',
              interventions: ['Drug A'],
              conditions: ['Heart failure'],
            }
          ),
          readout({}, { id: 'ctg-nct00000002', title: 'A Later Study', completionDate: '2027-02' }),
        ],
      })
    );
    await detect();

    expect(text(element.querySelector('.summary'))).toBe(
      '2 studies due Dec 10, 2026 to Mar 10, 2027'
    );
    expect([...element.querySelectorAll('.month h2')].map(text)).toEqual([
      'January 2027 1',
      'February 2027 1',
    ]);
    const [first, second] = [...element.querySelectorAll('[data-testid="readout"]')];
    expect(text(first.querySelector('.due'))).toMatch(
      /^Jan 15, 2027 Primary completion, estimated ?in 1 month$/
    );
    expect(first.querySelector('app-study-row a')?.getAttribute('href')).toBe(
      '/w/acme/d/ctg-nct00000001'
    );
    expect(text(first.querySelector('app-study-row'))).toContain('Drug A · Heart failure');
    expect([...first.querySelectorAll('.company')].map((a) => a.getAttribute('href'))).toEqual([
      '/w/acme/c/AZN',
      '/w/acme/c/MRNA',
    ]);
    expect(text(second.querySelector('.due'))).toBe('Feb 2027 Completion');
    expect(second.querySelector('.tags')).toBeNull();
    expect(element.querySelector('[data-testid="calendar-filters"]')).toBeNull();
    const windows = [...element.querySelectorAll('[aria-label="In the next"] a')];
    expect(windows.map(text)).toEqual(['30 days', '90 days', 'A year']);
    expect(windows.map((a) => a.getAttribute('aria-current'))).toEqual([null, 'true', null]);
    expect(windows[2].getAttribute('href')).toBe('/w/acme/calendar?within=365');
  });

  it('sends the filters and following, names them and keeps them when the window changes', async () => {
    const { http, element, detect } = await render(
      '/w/acme/calendar?company=AZN&structure=heart&following=1&within=30'
    );
    http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({
      structure: 'heart',
      company: 'AZN',
      following: true,
      days: 30,
    });
    request.flush(
      result({
        following: true,
        followCount: 2,
        items: [
          readout({ following: ['AZN · AstraZeneca'] }, { primaryCompletionDate: '2026-12-20' }),
        ],
        total: 2,
        nextCursor: 'next',
      })
    );
    await detect();

    expect(text(element.querySelector('[data-testid="calendar-filters"] span'))).toBe(
      'Filtered: Heart · AZN'
    );
    expect(element.querySelector('[data-testid="calendar-filters"] a')?.getAttribute('href')).toBe(
      '/w/acme/calendar?within=30&following=1'
    );
    expect(text(element.querySelector('.tag'))).toBe('AZN · AstraZeneca');
    expect(text(element.querySelector('.summary'))).toContain('2 studies due');
    // December may go on after "Show more", so it has no count yet.
    expect(text(element.querySelector('.month h2'))).toBe('December 2026');
    element.querySelector<HTMLButtonElement>('.more button')!.click();
    await detect();
    const more = http.expectOne(url);
    expect(more.request.body).toMatchObject({ company: 'AZN', cursor: 'next' });
    more.flush(
      result({ total: 2, items: [readout({}, { id: 'b', primaryCompletionDate: '2026-12-21' })] })
    );
    await detect();
    expect(text(element.querySelector('.month h2'))).toBe('December 2026 2');
    expect(element.querySelector('.more')).toBeNull();
    const studies = [...element.querySelectorAll('[aria-label="Whose dates"] a')];
    expect(studies.map((a) => a.getAttribute('aria-current'))).toEqual([null, 'true']);
    expect(studies[0].getAttribute('href')).toBe(
      '/w/acme/calendar?company=AZN&structure=heart&within=30'
    );
  });

  it('says when the person follows nothing, and when nothing is due', async () => {
    const { http, element, detect, harness } = await render('/w/acme/calendar?following=1');
    http.expectOne(url).flush(result({ following: true, followCount: 0 }));
    await detect();
    expect(text(element.querySelector('[data-testid="calendar-follow-nothing"] h2'))).toBe(
      'You follow nothing in this workspace yet'
    );

    await harness.navigateByUrl('/w/acme/calendar?company=AZN');
    http.expectOne(url).flush(result());
    await detect();
    expect(element.querySelector('[data-testid="calendar-follow-nothing"]')).toBeNull();
    expect(text(element.querySelector('.empty p'))).toBe(
      'From Dec 10, 2026 to Mar 10, 2027, with these filters.'
    );
    expect([...element.querySelectorAll('.empty a')].map((a) => a.getAttribute('href'))).toEqual([
      '/w/acme/calendar?company=AZN&study=any',
      '/w/acme/calendar?company=AZN&within=365',
    ]);
  });

  it('lists what is overdue, waits for results or stopped, each looking back', async () => {
    const { http, element, detect } = await render('/w/acme/calendar?company=AZN');
    http.expectOne(url).flush(result());
    await detect();
    const lists = () => [...element.querySelectorAll('[aria-label="Lists"] a')];
    expect(lists().map((a) => [text(a), a.getAttribute('href')])).toEqual([
      ['Coming up', '/w/acme/calendar?company=AZN'],
      ['FDA dates', '/w/acme/calendar?company=AZN&list=fda'],
      ['Overdue', '/w/acme/calendar?company=AZN&list=overdue'],
      ['Waiting for results', '/w/acme/calendar?company=AZN&list=waiting'],
      ['Stopped', '/w/acme/calendar?company=AZN&list=stopped'],
    ]);
    (lists()[4] as HTMLAnchorElement).click();
    await detect();
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({
      list: 'Stopped',
      company: 'AZN',
      days: 90,
      study: companyDrugs,
    });
    request.flush(
      result({
        from: '2026-09-11',
        until: '2026-12-10',
        items: [
          readout(
            { stoppedAt: '2026-11-18T12:00:00Z' },
            {
              status: 'TERMINATED',
              statusGroup: 'stopped',
              primaryCompletionDate: '2027-06',
              whyStopped: 'Business decision',
            }
          ),
        ],
      })
    );
    await detect();
    expect(lists().map((a) => a.getAttribute('aria-current'))).toEqual([
      null,
      null,
      null,
      null,
      'page',
    ]);
    expect(text(element.querySelector('.summary'))).toBe(
      '1 study seen to stop Sep 11, 2026 to Dec 10, 2026'
    );
    expect(text(element.querySelector('.month h2'))).toBe('November 2026 1');
    expect(text(element.querySelector('.due'))).toMatch(/^Nov 18, 2026 Seen to stop/);
    expect(text(element.querySelector('app-study-row'))).toContain(
      'Why it stopped: Business decision'
    );
    expect(element.querySelector('[aria-label="In the last"]')).not.toBeNull();
    [...element.querySelectorAll('button')].find((b) => text(b) === 'More filters')!.click();
    await detect();
    expect(
      [...element.querySelectorAll('app-study-filters .name')].map(text),
      'the list says the status'
    ).toEqual(['Phase', 'Sponsor', 'Treatment', 'Disease area']);
  });

  it('lists the FDA’s decisions and meetings ahead, without the choices about studies', async () => {
    const { http, element, detect } = await render(
      '/w/acme/calendar?list=fda&company=ABBV&study=Phase3'
    );
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({ list: 'FdaDates', company: 'ABBV', days: 90 });
    const common = { study: null, companies: ['ABBV'], following: [], stoppedAt: null };
    const meeting = testFdaDate({
      id: 'fda-meeting-2026-25515',
      title: 'Oncologic Drugs Advisory Committee: Drug B',
      event: 'ADVISORY_COMMITTEE',
      due: '2027-02-10',
      dateChanged: true,
    });
    request.flush(
      result({
        items: [
          { ...common, fdaDate: testFdaDate({ due: '2027-01-15' }) },
          { ...common, companies: [], fdaDate: meeting },
        ],
      })
    );
    await detect();
    expect(text(element.querySelector('.summary'))).toBe(
      '2 FDA dates from Dec 10, 2026 to Mar 10, 2027'
    );
    const [decision, moved] = [...element.querySelectorAll('[data-testid="readout"]')];
    expect(text(decision.querySelector('.due'))).toMatch(/^Jan 15, 2027 FDA decision, target date/);
    expect(decision.querySelector('app-fda-date-row a')?.getAttribute('href')).toBe(
      '/w/acme/d/fda-decision-0001551152-2027-03-31'
    );
    expect(text(decision)).toContain('The company said so in an SEC filing of Dec 1, 2026');
    expect(decision.querySelector('.company')?.getAttribute('href')).toBe('/w/acme/c/ABBV');
    expect(text(moved)).toContain('Announced in the Federal Register on Dec 1, 2026');
    expect(text(moved)).toContain('The FDA has moved this meeting.');
    expect(element.querySelector('[aria-label="In the next"]')).not.toBeNull();
    expect(element.querySelector('[aria-label="Kind of study"]')).toBeNull();
    expect([...element.querySelectorAll('button')].map(text)).not.toContain('More filters');
    expect(text(element.querySelector('.source'))).not.toContain('ClinicalTrials.gov');
  });

  it('narrows the studies by phase, status, sponsor, treatment and area', async () => {
    const { http, element, detect } = await render();
    http.expectOne(url).flush(result());
    await detect();
    const kinds = () => [...element.querySelectorAll('[aria-label="Kind of study"] a')];
    expect(kinds().map((a) => a.getAttribute('aria-current'))).toEqual(['true', null]);
    [...element.querySelectorAll('button')].find((b) => text(b) === 'More filters')!.click();
    await detect();
    const chips = [...element.querySelectorAll<HTMLButtonElement>('app-study-filters button')];
    expect(chips.map(text)).not.toContain('Completed');
    expect(chips.filter((c) => c.getAttribute('aria-pressed') === 'true').map(text)).toEqual([
      'Company',
      'Drug',
      'Biologic',
      'Gene therapy',
    ]);
    chips.find((c) => text(c) === 'Cancer')!.click();
    await detect();
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({ days: 90, study: [...companyDrugs, 'Oncology'] });
    request.flush(result({ total: 1, items: [readout()] }));
    await detect();
    expect(kinds().map((a) => a.getAttribute('aria-current'))).toEqual([null, null]);
    expect(text(element.querySelector('.summary'))).toContain('Sponsor: company, Drug');
  });

  it('offers to clear a filter the store refuses, and to try again after other errors', async () => {
    const { http, element, detect } = await render('/w/acme/calendar?subject=gone');
    http
      .expectOne(url)
      .flush({ type: 'explore-filter' }, { status: 400, statusText: 'Bad Request' });
    await detect();
    expect(text(element.querySelector('[role="alert"] h2'))).toBe(
      'A filter in this link isn’t known'
    );
    expect(element.querySelector('[role="alert"] a')?.getAttribute('href')).toBe(
      '/w/acme/calendar'
    );

    const retry = async () => {
      http.expectOne(url).flush(null, { status: 503, statusText: 'Unavailable' });
      await detect();
    };
    element.querySelector<HTMLAnchorElement>('[role="alert"] a')!.click();
    await detect();
    await retry();
    expect(text(element.querySelector('[role="alert"]'))).toContain('could not be loaded');
    element.querySelector<HTMLButtonElement>('app-load-error button')!.click();
    await detect();
    http.expectOne(url).flush(result());
    await detect();
    expect(element.querySelector('[role="alert"]')).toBeNull();
  });
});

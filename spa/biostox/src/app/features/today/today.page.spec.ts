import { type ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../../app.routes';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { FollowService } from '@/core/follows/follow.service';
import type { Follow } from '@/core/follows/follows.types';
import type { NotedRecords } from '@/core/notes/notes.api';
import { testNotedRecord } from '@/core/notes/notes.testing';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { testQueryResult } from '@/core/intelligence/explore.testing';
import { testFollow, testNewItem } from '@/core/follows/follows.testing';
import { ATLAS_GLOBE_SCENE_FACTORY } from '../explore/globe/globe.factory';
import { testFdaDate, testStudy } from '../explore/markets/markets.testing';
import { TodayPage } from './today.page';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

describe('TodayPage', () => {
  let auth: StubAuthProvider;
  beforeEach(() => {
    localStorage.clear();
    auth = new StubAuthProvider().signIn();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        {
          provide: ATLAS_GLOBE_SCENE_FACTORY,
          useValue: () => Promise.reject(new Error('No WebGL in unit tests')),
        },
        provideBiostox({
          auth,
          workspaces: [testTeam(), testTeam({ id: 'ws-2', slug: 'beta' })],
        }),
      ],
    });
  });
  afterEach(() => localStorage.clear());

  /** Answers what the person follows, which decides what the page shows. */
  const following = (fixture: ComponentFixture<TodayPage>, ...follows: Follow[]) => {
    TestBed.inject(HttpTestingController)
      .expectOne((r) => r.url === '/api/workspaces/acme/follows')
      .flush(follows);
    fixture.detectChanges();
  };

  it('opens first, and leaves deep links alone', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/');
    expect(TestBed.inject(Router).url).toBe('/w/acme/today');
    await harness.navigateByUrl('/w/beta');
    expect(TestBed.inject(Router).url).toBe('/w/beta/today');
    await harness.navigateByUrl('/w/acme/explore?lens=globe');
    expect(TestBed.inject(Router).url).toContain('/w/acme/explore?lens=globe');
  });

  it('asks someone who follows nothing what to follow, until they are done', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    const page: HTMLElement = fixture.nativeElement;
    const setup = () => page.querySelector('[data-testid="follow-setup"]');
    const readouts = '/api/workspaces/acme/explore/readouts';
    fixture.detectChanges();
    expect(setup()).toBeNull();
    http.expectNone(readouts);
    following(fixture);
    expect(setup()).not.toBeNull();
    expect(page.textContent).not.toContain('From your follows');
    expect(page.textContent).not.toContain('Following only');
    const asked = () => http.match(readouts).map(({ request: { body } }) => body);
    expect(asked()).toEqual([
      { study: ['Company', 'Drug', 'Biologic', 'GeneTherapy'], days: 90, limit: 5 },
      { list: 'FdaDates', days: 90, limit: 5 },
    ]);

    TestBed.inject(FollowService).toggle('structure', 'heart');
    http
      .expectOne((r) => r.method === 'POST' && r.url === '/api/workspaces/acme/follows')
      .flush(testFollow());
    fixture.detectChanges();
    expect(setup()).not.toBeNull();
    expect(page.textContent).toContain('From your follows');
    expect(asked().map((body) => body.following)).toEqual([true, true]);

    page.querySelector<HTMLButtonElement>('[data-testid="follow-setup-done"]')!.click();
    fixture.detectChanges();
    expect(setup()).toBeNull();
    page.querySelector<HTMLButtonElement>('[data-testid="follow-more"]')!.click();
    fixture.detectChanges();
    expect(setup()).not.toBeNull();
  });

  it('shows what the person looks after in the team, and nothing when that is nothing', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    const page: HTMLElement = fixture.nativeElement;
    const section = () => page.querySelector('[data-testid="assigned-to-you"]');
    const answer = (list: Partial<NotedRecords>) => {
      const call = http.expectOne((r) => r.url === '/api/workspaces/acme/notes');
      expect(call.request.params.get('assignee')).toBe('me');
      call.flush(list);
      fixture.detectChanges();
    };
    fixture.detectChanges();
    following(fixture, testFollow());
    answer({ items: [] });
    expect(section()).toBeNull();
    page.querySelector<HTMLButtonElement>('.actions button')!.click();
    fixture.detectChanges();
    answer({ items: [testNotedRecord()], nextCursor: 'more' });
    expect(section()?.querySelector('.story')?.getAttribute('href')).toBe('/w/acme/d/ctg-1');
    expect(section()?.textContent).toContain('priority');
    const all = section()!.querySelector('.more')!;
    expect(all.textContent).toContain('All in Notes');
    expect(all.getAttribute('href')).toBe('/w/acme/notes?assignee=me');
  });

  it('opens the team’s list from a link, until they are done', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/w/acme/today?choose=team');
    const http = TestBed.inject(HttpTestingController);
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/follows')
      .flush([testFollow({ team: true })]);
    harness.detectChanges();
    const element = harness.routeNativeElement as HTMLElement;
    expect(element.textContent).toContain('From your follows and your team’s');
    expect(
      element.querySelector('[data-testid="follow-for-team"]')?.getAttribute('aria-pressed')
    ).toBe('true');
    element.querySelector<HTMLButtonElement>('[data-testid="follow-setup-done"]')!.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/w/acme/today');
    expect(element.querySelector('[data-testid="follow-setup"]')).toBeNull();
  });

  it('shows the five soonest dates of the next 90 days, studies’ and the FDA’s together', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    const page: HTMLElement = fixture.nativeElement;
    fixture.detectChanges();
    following(fixture, testFollow());
    const study = (day: number) => ({
      study: testStudy({ id: `s${day}`, title: `Study ${day}`, completionDate: `2027-01-0${day}` }),
      fdaDate: null,
    });
    const [studies, fdaDates] = http.match('/api/workspaces/acme/explore/readouts');
    studies.flush({ items: [1, 3, 4, 5, 6].map(study) });
    fdaDates.flush({ items: [{ study: null, fdaDate: testFdaDate({ due: '2027-01-02' }) }] });
    fixture.detectChanges();
    const section = [...page.querySelectorAll('section')].find((s) =>
      s.textContent?.includes('Next 90 days')
    )!;
    const stories = [...section.querySelectorAll('.story')];
    expect(stories.map((s) => s.querySelector('small')?.textContent?.trim())).toEqual([
      'Jan 1, 2027 · Completion',
      'Jan 2, 2027 · FDA decision, target date',
      'Jan 3, 2027 · Completion',
      'Jan 4, 2027 · Completion',
      'Jan 5, 2027 · Completion',
    ]);
    expect(stories[1].getAttribute('href')).toBe(`/w/acme/d/${testFdaDate().id}`);
  });

  it('immediately removes the previous account’s briefing in the same workspace', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    following(fixture, testFollow());
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush({ items: [testNewItem({ title: 'Only for Ada' })] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Only for Ada');
    auth.signIn({ sub: 'another-user' });
    const workspaces = TestBed.inject(WorkspaceService);
    workspaces.setWorkspaces([testTeam()]);
    workspaces.select('acme');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Only for Ada');
    http.expectOne((r) => r.url === '/api/workspaces/acme/new');
  });
  it('labels a tracked change the way New does, never by its raw field key', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    following(fixture, testFollow());
    const { firstSeenAt: _, ...card } = testNewItem({ title: 'Changed study' });
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush({
        items: [],
        changes: [
          {
            ...card,
            latestAt: '2026-12-07T09:30:00Z',
            changes: [
              {
                field: 'primaryCompletionDate',
                before: '2027-01-01',
                after: '2027-06-01',
                detectedAt: '2026-12-07T09:30:00Z',
              },
            ],
          },
        ],
      });
    fixture.detectChanges();
    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('Changed study');
    expect(text).not.toContain('primaryCompletionDate');
    expect(text).toMatch(/primary completion/i);
  });
  it.each([null, 'older-changes'])(
    'reports an empty scan truthfully for changes cursor %s',
    (cursor) => {
      const fixture = TestBed.createComponent(TodayPage);
      const http = TestBed.inject(HttpTestingController);
      fixture.detectChanges();
      following(fixture, testFollow());
      http
        .expectOne((r) => r.url === '/api/workspaces/acme/new')
        .flush({ total: 0, items: [], changes: [], nextChangesCursor: cursor });
      fixture.detectChanges();
      const text = fixture.nativeElement.textContent;
      expect(text.includes('You’re up to date')).toBe(!cursor);
      expect(text.includes('Continue in New')).toBe(!!cursor);
    }
  );
  it('says that records may be missing when a source fails', () => {
    const fixture = TestBed.createComponent(TodayPage);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    const freshness = { updatedAt: '2026-11-25T10:00:00Z', sources: 4, failing: 1 };
    http.expectOne('/api/workspaces/acme/explore/query').flush(testQueryResult({ freshness }));
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent.replace(/\s+/g, ' ');
    expect(text).toContain('1 source couldn’t be read, so recent records may be missing.');
  });

  it('says when the follows can’t be loaded, and asks again only when told to', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    const follows = '/api/workspaces/acme/follows';
    fixture.detectChanges();
    http.expectOne(follows).flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    const error: HTMLElement = fixture.nativeElement.querySelector('app-load-error');
    expect(error.textContent).toContain('What you follow could not be loaded.');
    http.expectNone(follows);
    error.querySelector('button')!.click();
    http.expectOne(follows).flush([testFollow()]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-load-error')).toBeNull();
  });

  it('previews without marking New seen, and clears private results on workspace switch', () => {
    const fixture = TestBed.createComponent(TodayPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    following(fixture, testFollow());
    const root = '/api/workspaces/acme/';
    http
      .expectOne((r) => r.url === root + 'new')
      .flush({ items: [testNewItem({ title: 'Personal alert' })] });
    http.expectOne(root + 'explore/query').flush(testQueryResult());
    http.expectOne(root + 'views').flush([]);
    const late = http.match(root + 'explore/readouts');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Personal alert');
    http.expectNone(root + 'new/seen');
    TestBed.inject(WorkspaceService).select('beta');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Personal alert');
    expect(late.map((request) => request.cancelled)).toEqual([true, true]);
  });
});

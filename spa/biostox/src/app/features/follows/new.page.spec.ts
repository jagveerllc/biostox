import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { BriefingsApi } from '@/core/follows/briefings.api';
import { FollowService } from '@/core/follows/follow.service';
import { provideTestFollows, testFollow, testNewItem } from '@/core/follows/follows.testing';
import type { Follow, NewChange, NewResult } from '@/core/follows/follows.types';
import { testTaxonomy } from '@/core/intelligence/explore.testing';
import { NewPage } from './new.page';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

const heart = testFollow();
const moderna = testFollow({
  id: 'follow-2',
  kind: 'subject',
  targetId: 'organization-0123456789abcdef',
  label: 'Moderna',
});

function result(overrides: Partial<NewResult> = {}): NewResult {
  return {
    snapshotAt: '2026-12-06T10:00:00.536718+00:00',
    seenUpTo: '2026-12-05T08:00:00Z',
    since: '2026-12-05T08:00:00Z',
    total: 3,
    groups: [
      { followId: 'follow-1', kind: 'structure', label: 'Heart', count: 2 },
      { followId: 'follow-2', kind: 'subject', label: 'Moderna', count: 1 },
    ],
    items: [
      testNewItem({ id: 'd3', title: 'Newest', firstSeenAt: '2026-12-06T09:30:00.123456+00:00' }),
      testNewItem({ id: 'd2', title: 'Middle', followIds: ['follow-1', 'follow-2'] }),
      testNewItem({ id: 'd1', title: 'Oldest', followIds: ['follow-2'] }),
    ],
    nextCursor: null,
    countsFrom: null,
    ...overrides,
  };
}

const watch = testFollow({
  id: 'follow-3',
  kind: 'development',
  targetId: 'ctg-nct0000009',
  label: 'A watched study',
});

function changed(overrides: Partial<NewChange> = {}): NewChange {
  return {
    ...testNewItem({ id: 'ctg-nct0000009', title: 'A watched study' }),
    latestAt: '2026-12-06T10:00:00.5+00:00',
    followIds: ['follow-3'],
    changes: [
      {
        field: 'status',
        before: 'RECRUITING',
        after: 'ACTIVE_NOT_RECRUITING',
        detectedAt: '2026-12-06T10:00:00.5+00:00',
      },
      {
        field: 'enrollment',
        before: '100',
        after: '1200',
        detectedAt: '2026-12-06T09:00:00+00:00',
      },
    ],
    ...overrides,
  };
}

async function open(
  follows: Follow[] = [heart, moderna],
  options: { team?: string; canSaveViews?: boolean } = {}
) {
  const auth = new StubAuthProvider().signIn();
  const followService = provideTestFollows({ follows, ...options });
  const stub = (followService as { useValue: Partial<FollowService> }).useValue;
  const cleared: string[] = [];
  stub.refreshCount = () => cleared.push('refreshed');
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ auth }),
      provideRouter([{ path: 'w/:slug/new', component: NewPage }]),
      followService,
      // Its panel has its own tests.
      {
        provide: BriefingsApi,
        useValue: { briefing: () => of({ nextAt: null, comment: null }) },
      },
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl('/w/acme/new', NewPage);
  const http = TestBed.inject(HttpTestingController);
  http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  return { harness, http, element, detect, cleared, followService, auth };
}

describe('New', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('lists arrivals without acknowledging them on open', async () => {
    const { http, element, detect, cleared } = await open();
    expect(element.textContent).toContain('Loading what’s new');
    const page = http.expectOne((r) => r.url === '/api/workspaces/acme/new');
    expect(page.request.params.get('limit')).toBe('50');
    page.flush(result());
    await detect();

    http.expectNone('/api/workspaces/acme/new/seen');
    expect(cleared).toEqual([]);

    expect(element.querySelector('h2')?.textContent).toContain('3 new developments');
    expect(element.querySelector('.intro')?.textContent).toContain('Arrived since Dec');
    const items = [...element.querySelectorAll<HTMLAnchorElement>('[data-testid="new-item"]')];
    expect(items.map((a) => a.querySelector('strong')?.textContent)).toEqual([
      'Newest',
      'Middle',
      'Oldest',
    ]);
    expect(items[0].getAttribute('href')).toBe('/w/acme/d/d3');
    expect([...items[1].querySelectorAll('.tag')].map((t) => t.textContent)).toEqual([
      'Heart',
      'Moderna',
    ]);

    // A follow's count narrows the list to its news.
    const groups = [...element.querySelectorAll<HTMLButtonElement>('.groups button')];
    expect(groups.map((g) => g.textContent?.replace(/\s+/g, '').trim())).toEqual([
      'All3',
      'Heart2',
      'Moderna1',
    ]);
    groups[2].click();
    await detect();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(2);
    expect(groups[2].getAttribute('aria-pressed')).toBe('true');
    expect(element.querySelector('.more [role="status"]')?.textContent).toContain(
      'Showing 2 of the 3 loaded'
    );
    groups[0].click();
    await detect();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(3);
  });

  it('lists changed records without marking them reviewed', async () => {
    const { http, element, detect } = await open([heart, moderna, watch]);
    const many = Array.from({ length: 6 }, (_, i) =>
      changed(i === 0 ? {} : { id: `ctg-nct000001${i}`, latestAt: '2026-12-05T10:00:00+00:00' })
    );
    http.expectOne((r) => r.url === '/api/workspaces/acme/new').flush(result({ changes: many }));
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');

    const section = element.querySelector('[data-testid="new-changes"]')!;
    expect(section.querySelector('h2')?.textContent).toContain('6 records changed');
    const cards = [...section.querySelectorAll<HTMLAnchorElement>('[data-testid="new-change"]')];
    expect(cards).toHaveLength(5);
    expect(cards[0].getAttribute('href')).toBe('/w/acme/d/ctg-nct0000009');
    expect(
      [...cards[0].querySelectorAll('.change-lines > span')].map((l) =>
        l.textContent?.replace(/\s+/g, ' ').trim()
      )
    ).toEqual(['Status Recruiting → Active not recruiting', 'Enrollment 100 → 1,200']);
    expect([...cards[0].querySelectorAll('.tag')].map((t) => t.textContent)).toEqual(['Watching']);
    element.querySelector<HTMLButtonElement>('[data-testid="all-changes"]')!.click();
    await detect();
    expect(section.querySelectorAll('[data-testid="new-change"]')).toHaveLength(6);
    expect(element.querySelector('[data-testid="all-changes"]')).toBeNull();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(3);
    expect(element.textContent).toContain('Watching');
  });

  it('reviews one arrival, keeping other cards and a separate change to the same record', async () => {
    const { http, element, detect, cleared } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ changes: [changed({ id: 'd3' })] }));
    await detect();
    element.querySelector<HTMLButtonElement>('[data-testid="review-item"]')!.click();
    const one = http.expectOne('/api/workspaces/acme/new/review');
    expect(one.request.body).toEqual({
      id: 'd3',
      kind: 'arrival',
      upTo: '2026-12-06T09:30:00.123456+00:00',
    });
    one.flush({ id: 'd3' });
    await detect();
    expect(cleared).toEqual(['refreshed']);
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(2);
    expect(element.querySelectorAll('[data-testid="new-change"]')).toHaveLength(1);
    expect(element.querySelector('.results-heading h2')?.textContent).toContain(
      '2 new developments'
    );
    element.querySelector<HTMLButtonElement>('[data-testid="review-change"]')!.click();
    const change = http.expectOne('/api/workspaces/acme/new/review');
    expect(change.request.body).toEqual({
      id: 'd3',
      kind: 'change',
      upTo: '2026-12-06T10:00:00.5+00:00',
    });
    change.flush(null, { status: 500, statusText: 'Unavailable' });
    await detect();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('could not be saved');
    expect(element.querySelectorAll('[data-testid="new-change"]')).toHaveLength(1);
  });

  it('pages changed records independently and marks all only to the snapshot that was loaded', async () => {
    const { http, element, detect, cleared } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ changes: [changed()], nextChangesCursor: 'c1', nextCursor: 'n3' }));
    await detect();
    element.querySelector<HTMLButtonElement>('[data-testid="more-changes"]')!.click();
    http
      .expectOne((r) => r.params.get('cursor') === 'c1')
      .flush(result({ items: [], changes: [changed({ id: 'older' })] }));
    await detect();
    expect(element.querySelectorAll('[data-testid="new-change"]')).toHaveLength(2);
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(3);
    expect(element.querySelector('[data-testid="load-more"]')).not.toBeNull();
    element.querySelector<HTMLButtonElement>('[data-testid="review-all"]')!.click();
    const all = http.expectOne('/api/workspaces/acme/new/seen');
    expect(all.request.body).toEqual({ upTo: '2026-12-06T10:00:00.536718+00:00' });
    all.flush({ seenUpTo: result().snapshotAt });
    await detect();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ total: 0, items: [], groups: [] }));
    await detect();
    expect(cleared).toEqual(['refreshed']);
    expect(element.textContent).toContain('You’re up to date');
  });

  it('drops a pending review when a different person opens the same workspace', async () => {
    const { http, element, detect, auth, cleared } = await open();
    http.expectOne((r) => r.url === '/api/workspaces/acme/new').flush(result());
    await detect();
    element.querySelector<HTMLButtonElement>('[data-testid="review-item"]')!.click();
    const pending = http.expectOne('/api/workspaces/acme/new/review');
    auth.signIn({ sub: 'user-2' });
    openWorkspace(testTeam());
    await detect();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(0);
    http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
    http.expectOne((r) => r.url === '/api/workspaces/acme/new').flush(result());
    await detect();
    pending.flush({ id: 'd3' });
    await detect();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(3);
    expect(cleared).toEqual([]);
  });

  it('says nothing new arrived when only changes did', async () => {
    const { http, element, detect } = await open([watch]);
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ total: 0, groups: [], items: [], changes: [changed()] }));
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');
    await detect();
    expect(element.querySelectorAll('[data-testid="new-change"]')).toHaveLength(1);
    expect(element.textContent).toContain('No new developments match your follows in this window.');
    expect(element.textContent).not.toContain('You’re up to date');
  });

  it('pages on from the same window', async () => {
    const { http, element, detect } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ total: 4, nextCursor: 'next' }));
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');
    element.querySelector<HTMLButtonElement>('[data-testid="load-more"]')!.click();
    const more = http.expectOne(
      (r) => r.url === '/api/workspaces/acme/new' && r.params.get('cursor') === 'next'
    );
    more.flush(
      result({ total: 4, groups: null, items: [testNewItem({ id: 'd0', title: 'Older' })] })
    );
    await detect();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(4);
    expect(element.querySelector('[data-testid="load-more"]')).toBeNull();
  });

  it('says when there is nothing new, and asks for a first follow when there are none', async () => {
    const upToDate = await open();
    upToDate.http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(
        result({ seenUpTo: null, since: '2026-11-30T00:00:00Z', total: 0, groups: [], items: [] })
      );
    await upToDate.detect();
    expect(upToDate.cleared).toEqual([]);
    expect(upToDate.element.textContent).toContain('You’re up to date');
    expect(upToDate.element.querySelector('.intro')?.textContent).toContain('last 7 days');
    TestBed.resetTestingModule();

    const none = await open([]);
    none.http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ total: 0, groups: [], items: [] }));
    await none.detect();
    expect(none.element.textContent).toContain('Follow something to see what’s new');
    expect(none.element.querySelector('[data-testid="following"]')?.textContent).toContain(
      'Nothing yet'
    );
  });

  it('says when the window was cut to a year', async () => {
    const { http, element, detect } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ seenUpTo: '2025-01-01T00:00:00Z', since: '2025-12-07T12:00:00Z' }));
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');
    expect(element.querySelector('.intro')?.textContent).toContain('last year');
    expect(element.querySelector('[data-testid="counts-from"]')).toBeNull();
  });

  it('marks counts that cover only the newest part of a long window', async () => {
    const { http, element, detect } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ countsFrom: '2026-10-15T12:00:00Z', nextCursor: 'next' }));
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');
    expect(element.querySelector('.results-heading h2')?.textContent).toContain('3+');
    expect(element.querySelector('.results-heading h2')?.textContent).toContain('new developments');
    expect(element.querySelector('[data-testid="counts-from"]')?.textContent).toContain(
      'since Oct 15'
    );
    const groups = [...element.querySelectorAll('.groups button')].map((b) =>
      b.textContent?.replace(/\s+/g, ' ').trim()
    );
    expect(groups).toEqual(['All3+', 'Heart2+', 'Moderna1+']);
    expect(element.querySelector('.more [role="status"]')?.textContent).toContain(
      'Showing 3 of 3+'
    );
  });

  it('looks further back when nothing matched in the newest part of a long window', async () => {
    const { http, element, detect, cleared } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(
        result({
          total: 0,
          groups: [],
          items: [],
          countsFrom: '2026-10-15T12:00:00Z',
          nextCursor: 'older',
        })
      );
    await detect();
    expect(cleared).toEqual([]);
    expect(element.textContent).toContain('Nothing new since Oct 15');
    expect(element.textContent).not.toContain('You’re up to date');
    const further = element.querySelector<HTMLButtonElement>('[data-testid="load-more"]')!;
    expect(further.textContent).toContain('Look further back');
    further.click();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new' && r.params.get('cursor') === 'older')
      .flush(
        result({
          total: 0,
          groups: null,
          items: [testNewItem({ id: 'd0', title: 'Older' })],
          countsFrom: '2026-10-15T12:00:00Z',
        })
      );
    await detect();
    expect(element.querySelectorAll('[data-testid="new-item"]')).toHaveLength(1);
    expect(element.querySelector('[data-testid="load-more"]')).toBeNull();
  });

  it('lists every follow with a link to what it is about and unfollow', async () => {
    const { http, element, detect, followService } = await open();
    http.expectOne((r) => r.url === '/api/workspaces/acme/new').flush(result());
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');
    const following = element.querySelector('[data-testid="following"]')!;
    const links = [...following.querySelectorAll<HTMLAnchorElement>('li a')];
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Heart', 'Moderna']);
    expect(links[0].getAttribute('href')).toBe('/w/acme/explore?structure=heart');
    expect(links[1].getAttribute('href')).toBe('/w/acme/s/organization-0123456789abcdef');
    following.querySelector<HTMLButtonElement>('button[aria-label="Unfollow Moderna"]')!.click();
    await detect();
    expect(followService.toggled).toEqual(['subject:organization-0123456789abcdef']);
    expect(following.querySelectorAll('li')).toHaveLength(1);
  });

  it.each([true, false])('shows the team’s list, to change for a Member: %s', async (member) => {
    const shared = { ...moderna, team: true };
    const { http, element, detect } = await open([heart, shared], {
      team: 'Acme',
      canSaveViews: member,
    });
    http.expectOne((r) => r.url === '/api/workspaces/acme/new').flush(result());
    await detect();
    const list = (id: string) => element.querySelector(`[data-testid="${id}"]`)!;
    expect(list('following').querySelectorAll('li a')).toHaveLength(1);
    const team = list('team-following');
    expect(team.querySelector('h2')?.textContent?.trim()).toBe('Acme follows1');
    expect(team.querySelector('li a')?.textContent).toBe('Moderna');
    expect(team.querySelectorAll('[aria-label="Unfollow Moderna for the team"]')).toHaveLength(
      member ? 1 : 0
    );
    expect(team.querySelector('a.link')?.getAttribute('href')).toBe(
      member ? '/w/acme/today?choose=team' : undefined
    );
  });

  it('offers Get alerts beside the follows, loading nothing for it until opened', async () => {
    const { http, element, detect } = await open();
    http.expectOne((r) => r.url === '/api/workspaces/acme/new').flush(result());
    await detect();
    http.expectNone('/api/workspaces/acme/new/seen');
    const alerts = element.querySelector('[data-testid="alerts"]')!;
    expect(alerts.querySelector('h2')?.textContent).toBe('Get alerts');
    alerts.querySelector<HTMLButtonElement>('[data-testid="alerts-toggle"]')!.click();
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([]);
    await detect();
    expect(alerts.textContent).toContain('You have no feeds in this workspace yet.');
  });

  it('offers to try again when New could not be loaded', async () => {
    const { http, element, detect } = await open();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(null, { status: 429, statusText: 'Too Many Requests' });
    await detect();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('could not be loaded');
    element.querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    await detect();
    http
      .expectOne((r) => r.url === '/api/workspaces/acme/new')
      .flush(result({ total: 0, groups: [], items: [] }));
    await detect();
    expect(element.textContent).toContain('You’re up to date');
  });
});

import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import type { AlertFeed } from '@/core/follows/alerts.types';
import { FollowService } from '@/core/follows/follow.service';
import { provideTestFollows, testSavedView } from '@/core/follows/follows.testing';
import type { SavedView } from '@/core/follows/follows.types';
import { testTaxonomy } from '@/core/intelligence/explore.testing';
import { SavedViewsPage } from './views.page';
import { ConfirmService } from '@jagveerllc/platform/ui';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

const theirs = testSavedView({
  id: 'view-2',
  name: 'Agriculture watch',
  query: {
    ...testSavedView().query,
    lens: 'globe',
    structure: null,
    q: null,
    domains: ['agriculture'],
    since: '90d',
  },
  createdBy: { id: 'user-2', name: 'Carol' },
  canEdit: false,
});

/** The button whose text (its accessible name: visible words plus sr-only ones) is `name`. */
function named(root: ParentNode, name: string): HTMLButtonElement {
  const button = [...root.querySelectorAll<HTMLButtonElement>('button')].find(
    (b) => b.textContent?.replace(/\s+/g, ' ').trim() === name
  );
  if (!button) throw new Error(`No button named "${name}"`);
  return button;
}

function feed(overrides: Partial<AlertFeed> = {}): AlertFeed {
  return {
    id: 'feed-1',
    kind: 'view',
    viewId: 'view-2',
    name: 'Agriculture watch',
    prefix: 'biostox_feed_Ab12',
    createdAt: '2026-12-01T10:00:00Z',
    lastReadAt: null,
    ...overrides,
  };
}

async function open(views: SavedView[], canSaveViews = true, feeds: AlertFeed[] | null = []) {
  const auth = new StubAuthProvider().signIn();
  const follows = provideTestFollows({ canSaveViews });
  const forgotten: string[] = [];
  (follows as { useValue: Partial<FollowService> }).useValue.forgetView = (id: string) =>
    forgotten.push(id);
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ auth }),
      provideRouter([{ path: 'w/:slug/views', component: SavedViewsPage }]),
      follows,
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl('/w/acme/views', SavedViewsPage);
  const http = TestBed.inject(HttpTestingController);
  http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
  http.expectOne('/api/workspaces/acme/views').flush(views);
  if (feeds) http.expectOne('/api/workspaces/acme/feeds').flush(feeds);
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  await detect();
  return {
    harness,
    http,
    element: harness.routeNativeElement as HTMLElement,
    detect,
    forgotten,
    auth,
  };
}

describe('Saved views', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('opens each view in Explore with its query, describes it, and offers Follow on each', async () => {
    const { element } = await open([testSavedView(), theirs]);
    const rows = [...element.querySelectorAll('[data-testid="saved-view"]')];
    expect(rows).toHaveLength(2);
    const link = rows[0].querySelector<HTMLAnchorElement>('a')!;
    expect(link.textContent?.trim()).toBe('Heart trials');
    expect(link.getAttribute('href')).toBe(
      '/w/acme/explore?structure=heart&q=gene%20therapy&domains=biopharma'
    );
    expect(rows[0].textContent).toContain('Body · Heart · “gene therapy” · Biopharma · All time');
    expect(rows[0].textContent).toContain('Saved by Bob');
    expect(rows[1].querySelector('a')?.getAttribute('href')).toBe(
      '/w/acme/explore?lens=globe&domains=agriculture&since=90d'
    );
    expect(
      rows.map((r) => r.querySelector('[data-testid="follow-button"]')?.getAttribute('aria-label'))
    ).toEqual(['Follow Heart trials', 'Follow Agriculture watch']);
    // Rename and delete only where the caller may.
    expect(rows[0].querySelector('button[aria-label="Rename Heart trials"]')).not.toBeNull();
    expect(rows[1].querySelector('button[aria-label="Rename Agriculture watch"]')).toBeNull();
    expect(rows[1].querySelector('button[aria-label="Delete Agriculture watch"]')).toBeNull();
    expect(element.querySelector('[data-testid="viewer-note"]')).toBeNull();
  });

  it('tells Viewers how views are made, and says when there are none', async () => {
    const { element } = await open([], false);
    expect(element.querySelector('[data-testid="viewer-note"]')).not.toBeNull();
    expect(element.querySelector('[data-testid="no-views"]')?.textContent).toContain(
      'When a member saves'
    );
  });

  it('renames a view in a dialog, keeping its query', async () => {
    const { http, element, detect } = await open([testSavedView(), theirs]);
    element.querySelector<HTMLButtonElement>('button[aria-label="Rename Heart trials"]')!.click();
    await detect();
    const dialog = element.ownerDocument.querySelector('[data-testid="save-view-dialog"]')!;
    expect(dialog.querySelector('h2')?.textContent).toContain('Rename view');
    const input = dialog.querySelector<HTMLInputElement>('#view-name')!;
    await detect();
    expect(input.value).toBe('Heart trials');
    input.value = 'Cardiology';
    input.dispatchEvent(new Event('input'));
    await detect();
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const put = http.expectOne({ method: 'PUT', url: '/api/workspaces/acme/views/view-1' });
    expect(put.request.body).toEqual({ name: 'Cardiology' });
    put.flush(testSavedView({ name: 'Cardiology' }));
    await detect();
    expect(element.ownerDocument.querySelector('[data-testid="save-view-dialog"]')).toBeNull();
    expect(
      [...element.querySelectorAll('[data-testid="saved-view"] a')].map((a) =>
        a.textContent?.trim()
      )
    ).toEqual(['Agriculture watch', 'Cardiology']);
  });

  it('discards the previous person’s pending confirmation and private feed result', async () => {
    const { http, element, auth, detect } = await open([testSavedView()]);
    named(element, 'Get feed of Heart trials').click();
    const oldFeed = http.expectOne('/api/workspaces/acme/feeds');
    element.querySelector<HTMLButtonElement>('button[aria-label="Delete Heart trials"]')!.click();
    await detect();
    auth.signIn({ sub: 'user-2' });
    openWorkspace(testTeam());
    await detect();
    http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
    http.expectOne('/api/workspaces/acme/views').flush([testSavedView()]);
    http.expectOne('/api/workspaces/acme/feeds').flush([]);
    TestBed.inject(ConfirmService).answer('confirm');
    oldFeed.flush({ feed: feed(), path: '/api/feeds/old-address' });
    await detect();
    http.expectNone('/api/workspaces/acme/views/view-1');
    expect(element.querySelector('[data-testid="feed-created"]')).toBeNull();
    expect(element.querySelector('[data-testid="alert-feed"]')).toBeNull();
  });

  it('deletes a view after confirming, with everyone’s follows of it', async () => {
    const { http, element, detect, forgotten } = await open([testSavedView(), theirs]);
    const confirm = TestBed.inject(ConfirmService);
    element.querySelector<HTMLButtonElement>('button[aria-label="Delete Heart trials"]')!.click();
    await detect();
    expect(confirm.pending()?.message).toContain('everyone’s follows and feeds of it');
    confirm.answer('confirm');
    await detect();
    http
      .expectOne({ method: 'DELETE', url: '/api/workspaces/acme/views/view-1' })
      .flush({ id: 'view-1' });
    await detect();
    expect(forgotten).toEqual(['view-1']);
    expect(element.querySelectorAll('[data-testid="saved-view"]')).toHaveLength(1);
  });

  it('keeps newly made view feeds when a delayed list contains only some of them', async () => {
    const { http, element, detect } = await open([testSavedView(), theirs], false, null);
    const pending = http.expectOne({ method: 'GET', url: '/api/workspaces/acme/feeds' });
    const heart = feed({ id: 'feed-2', viewId: 'view-1', name: 'Heart trials' });
    for (const item of [feed(), heart]) {
      named(element, `Get feed of ${item.name}`).click();
      http
        .expectOne({ method: 'POST', url: '/api/workspaces/acme/feeds' })
        .flush({ feed: item, path: `/api/feeds/${item.id}` });
      await detect();
    }
    pending.flush([feed()]);
    await detect();
    const rows = [...element.querySelectorAll('[data-testid="alert-feed"]')];
    expect(rows.map((row) => row.textContent)).toEqual([
      expect.stringContaining('Heart trials'),
      expect.stringContaining('Agriculture watch'),
    ]);
  });

  it('does not restore a deleted view’s feed when a stale list arrives', async () => {
    const { http, element, detect } = await open([testSavedView(), theirs], true, null);
    const pending = http.expectOne({ method: 'GET', url: '/api/workspaces/acme/feeds' });
    element.querySelector<HTMLButtonElement>('button[aria-label="Delete Heart trials"]')!.click();
    TestBed.inject(ConfirmService).answer('confirm');
    await detect();
    http.expectOne('/api/workspaces/acme/views/view-1').flush({ id: 'view-1' });
    pending.flush([feed({ viewId: 'view-1', name: 'Heart trials' })]);
    await detect();

    expect(element.querySelector('[data-testid="view-feeds"]')).toBeNull();
  });

  it('makes a private feed of a view, shows its address once, and revokes the caller’s view feeds', async () => {
    const newFeed = feed({ id: 'feed-0', kind: 'new', viewId: null, name: 'New' });
    const { http, element, detect } = await open([testSavedView(), theirs], false, [
      feed(),
      newFeed,
    ]);
    // Viewers too: a feed is the caller's own.
    const list = element.querySelector('[data-testid="view-feeds"]')!;
    expect(list.querySelectorAll('[data-testid="alert-feed"]')).toHaveLength(1);
    expect(list.textContent).toContain('Agriculture watch');
    expect(list.textContent).toContain('biostox_feed_Ab12…');
    expect(list.textContent).toContain('not read yet');

    named(element, 'Get feed of Heart trials').click();
    const post = http.expectOne({ method: 'POST', url: '/api/workspaces/acme/feeds' });
    expect(post.request.body).toEqual({ kind: 'view', viewId: 'view-1' });
    post.flush({
      secret: 'biostox_feed_secret',
      path: '/api/feeds/biostox_feed_secret',
      feed: feed({
        id: 'feed-2',
        viewId: 'view-1',
        name: 'Heart trials',
        prefix: 'biostox_feed_Cd34',
      }),
    });
    await detect();
    const created = element.querySelector('[data-testid="feed-created"]')!;
    expect(created.querySelector<HTMLInputElement>('[data-testid="feed-value"]')?.value).toBe(
      `${location.origin}/api/feeds/biostox_feed_secret`
    );
    expect(created.textContent).toContain('won’t be shown again');
    expect(list.querySelectorAll('[data-testid="alert-feed"]')).toHaveLength(2);
    created.querySelector<HTMLButtonElement>('button:not([data-testid])')!.click();
    await detect();
    expect(element.querySelector('[data-testid="feed-created"]')).toBeNull();

    const confirm = TestBed.inject(ConfirmService);
    named(list, 'Revoke the feed of Agriculture watch (biostox_feed_Ab12…)').click();
    await detect();
    expect(confirm.pending()?.message).toContain('stops working at once');
    confirm.answer('confirm');
    await detect();
    http
      .expectOne({ method: 'DELETE', url: '/api/workspaces/acme/feeds/feed-1' })
      .flush({ id: 'feed-1' });
    await detect();
    expect(
      [...element.querySelectorAll('[data-testid="view-feeds"] [data-testid="alert-feed"]')].map(
        (row) => row.textContent
      )
    ).toEqual([expect.stringContaining('Heart trials')]);
  });
});

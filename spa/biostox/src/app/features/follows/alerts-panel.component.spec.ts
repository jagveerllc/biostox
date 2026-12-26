import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { AlertFeed } from '@/core/follows/alerts.types';
import { AlertsPanelComponent } from './alerts-panel.component';
import { ConfirmService } from '@jagveerllc/platform/ui';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

function feed(overrides: Partial<AlertFeed> = {}): AlertFeed {
  return {
    id: 'feed-1',
    kind: 'new',
    viewId: null,
    name: 'New',
    prefix: 'biostox_feed_Ab12',
    createdAt: '2026-12-01T10:00:00Z',
    lastReadAt: '2026-12-09T10:00:00Z',
    ...overrides,
  };
}

async function open(kind: 'new' | 'calendar' = 'new') {
  const auth = new StubAuthProvider().signIn();
  TestBed.configureTestingModule({
    providers: [provideBiostox({ auth })],
  });
  const fixture = TestBed.createComponent(AlertsPanelComponent);
  fixture.componentRef.setInput('slug', 'acme');
  fixture.componentRef.setInput('kind', kind);
  const http = TestBed.inject(HttpTestingController);
  const element = fixture.nativeElement as HTMLElement;
  const detect = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  await detect();
  return { fixture, http, element, detect, auth };
}

/** The button whose text (its accessible name: visible words plus sr-only ones) is `name`. */
function named(root: ParentNode, name: string): HTMLButtonElement {
  const button = [...root.querySelectorAll<HTMLButtonElement>('button')].find(
    (b) => b.textContent?.replace(/\s+/g, ' ').trim() === name
  );
  if (!button) throw new Error(`No button named "${name}"`);
  return button;
}

const button = (element: HTMLElement, testId: string) =>
  element.querySelector<HTMLButtonElement>(`[data-testid="${testId}"]`)!;

describe('Get alerts', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('loads nothing until opened, then shows the feeds', async () => {
    const { http, element, detect } = await open();
    expect(element.textContent).toContain('Get alerts');
    expect(element.textContent).toContain('Follow New in a feed reader');
    const email = element.querySelector<HTMLAnchorElement>('[data-testid="alerts-email"]')!;
    expect(new URL(email.href).pathname).toBe('/email');
    const toggle = button(element, 'alerts-toggle');
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(element.querySelector('#alerts-body')).toBeNull();

    toggle.click();
    await detect();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    http
      .expectOne('/api/workspaces/acme/feeds')
      .flush([feed(), feed({ id: 'feed-2', kind: 'view', viewId: 'v1', name: 'Heart trials' })]);
    await detect();

    const feeds = [...element.querySelectorAll('[data-testid="alert-feed"]')];
    expect(feeds.map((f) => f.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
      expect.stringContaining('New biostox_feed_Ab12…'),
      expect.stringContaining('Saved view · Heart trials'),
    ]);
  });

  it('makes an address for a calendar app and lists only those, on Calendar', async () => {
    const { http, element, detect } = await open('calendar');
    expect(element.querySelector('[data-testid="alerts-email"]')).toBeNull();
    button(element, 'alerts-toggle').click();
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([feed()]);
    await detect();
    expect(element.querySelector('[data-testid="alert-feed"]')).toBeNull();
    named(element, 'Make a calendar address').click();
    const request = http.expectOne('/api/workspaces/acme/feeds');
    expect(request.request.body).toEqual({ kind: 'calendar', viewId: null });
    request.flush({
      secret: 'biostox_feed_x',
      path: '/api/feeds/biostox_feed_x.ics',
      feed: feed({ id: 'feed-3', kind: 'calendar', name: 'Calendar' }),
    });
    await detect();
    expect(
      element.querySelector<HTMLInputElement>('[data-testid="feed-created"] input')?.value
    ).toContain('biostox_feed_x.ics');
    expect(element.querySelectorAll('[data-testid="alert-feed"]').length).toBe(1);
  });

  it('ignores a previous account’s late private feed in the same workspace', async () => {
    const { http, element, detect, auth } = await open();
    button(element, 'alerts-toggle').click();
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([]);
    await detect();
    button(element, 'feed-create').click();
    const oldFeed = http.expectOne('/api/workspaces/acme/feeds');
    auth.signIn({ sub: 'user-2' });
    openWorkspace(testTeam());
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([]);
    await detect();
    expect(button(element, 'feed-create').disabled).toBe(false);
    oldFeed.flush({ path: '/api/feeds/old-address', feed: feed() });
    await detect();
    expect(element.querySelector('[data-testid="feed-created"]')).toBeNull();
    expect(element.querySelector('[data-testid="alert-feed"]')).toBeNull();
  });

  it('keeps a newly created feed revocable when an older list arrives late', async () => {
    const { http, element, detect, auth } = await open();
    button(element, 'alerts-toggle').click();
    await detect();
    const pending = http.expectOne({ method: 'GET', url: '/api/workspaces/acme/feeds' });
    button(element, 'feed-create').click();
    http
      .expectOne({ method: 'POST', url: '/api/workspaces/acme/feeds' })
      .flush({ path: '/api/feeds/created', feed: feed() });
    await detect();
    pending.flush([]);
    await detect();

    expect(element.textContent).not.toContain('You have no feeds in this workspace yet.');
    expect(button(element, 'alert-feed-revoke')).toBeTruthy();
    expect(element.querySelectorAll('[data-testid="alert-feed"]')).toHaveLength(1);

    auth.signIn({ sub: 'user-2' });
    openWorkspace(testTeam());
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([]);
    await detect();
    expect(element.querySelector('[data-testid="feed-created"]')).toBeNull();
    expect(element.querySelector('[data-testid="alert-feed"]')).toBeNull();
  });

  it('hides the private address immediately after revoking that feed', async () => {
    const { http, element, detect } = await open();
    button(element, 'alerts-toggle').click();
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([]);
    await detect();
    button(element, 'feed-create').click();
    http
      .expectOne('/api/workspaces/acme/feeds')
      .flush({ path: '/api/feeds/created', feed: feed() });
    await detect();
    expect(element.querySelector('[data-testid="feed-value"]')).toBeTruthy();
    button(element, 'alert-feed-revoke').click();
    TestBed.inject(ConfirmService).answer('confirm');
    await detect();
    http.expectOne('/api/workspaces/acme/feeds/feed-1').flush({ id: 'feed-1' });
    await detect();
    expect(element.querySelector('[data-testid="feed-value"]')).toBeNull();
  });

  it('makes a feed of New, shows its address once, and revokes a feed', async () => {
    const { http, element, detect } = await open();
    button(element, 'alerts-toggle').click();
    await detect();
    http.expectOne('/api/workspaces/acme/feeds').flush([feed()]);
    await detect();

    button(element, 'feed-create').click();
    const post = http.expectOne({ method: 'POST', url: '/api/workspaces/acme/feeds' });
    expect(post.request.body).toEqual({ kind: 'new', viewId: null });
    post.flush({
      secret: 'biostox_feed_secret',
      path: '/api/feeds/biostox_feed_secret',
      feed: feed({ id: 'feed-2', prefix: 'biostox_feed_Cd34', lastReadAt: null }),
    });
    await detect();
    expect(element.querySelector<HTMLInputElement>('[data-testid="feed-value"]')?.value).toBe(
      `${location.origin}/api/feeds/biostox_feed_secret`
    );
    expect(element.querySelector('[data-testid="feed-create"]')).toBeNull();
    expect(element.querySelectorAll('[data-testid="alert-feed"]')).toHaveLength(2);
    element
      .querySelector<HTMLButtonElement>('[data-testid="feed-created"] button:not([data-testid])')!
      .click();
    await detect();
    expect(element.querySelector('[data-testid="feed-created"]')).toBeNull();
    expect(button(element, 'feed-create')).not.toBeNull();

    const confirm = TestBed.inject(ConfirmService);
    named(element, 'Revoke the feed of New (biostox_feed_Ab12…)').click();
    await detect();
    confirm.answer('confirm');
    await detect();
    http
      .expectOne({ method: 'DELETE', url: '/api/workspaces/acme/feeds/feed-1' })
      .flush({ id: 'feed-1' });
    await detect();
    expect(element.querySelectorAll('[data-testid="alert-feed"]')).toHaveLength(1);
    expect(element.querySelector('[data-testid="alert-feed"]')?.textContent).toContain(
      'biostox_feed_Cd34'
    );
  });
});

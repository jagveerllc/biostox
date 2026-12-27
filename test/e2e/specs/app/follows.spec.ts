// Follows, New, notes and saved views. A follow made on a record's page brings the records
// that arrived for it to New, with a count in the navigation; the count changes only after an explicit review. The records
// are real arrivals: the worker's first pass over the stub sources delivered an AstraZeneca study (test/stub-sources),
// inside New's first-visit window. A saved view belongs to the team: a Member saves it from Explore, a Viewer opens
// and follows it but can't save or change one, and outside the team it doesn't exist, nor for a Viewer whom Accounts
// took out of the team. Each run uses a team of its
// own, so its markers and views start empty. A feed of New or of a saved view is a private address a reader polls
// without signing in, until it is revoked or its view is deleted. Briefings go to a channel that the team's Owner connects.
// Notes on a record are the team's too: Members write and assign, a Viewer reads.
import { expect, test, type Locator, type Page } from '@playwright/test';
import { sql, webServerLog } from '../../lib/db.ts';
import { ensurePerson, newTeam, removeMember, type Team } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP, FIRST_RESULTS_MS, OUT, RUN, STUB_SOURCES } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

type Follow = { id: string; kind: string; targetId: string; label: string; team: boolean };
type SavedView = { id: string; name: string; query: Record<string, unknown>; canEdit: boolean };

const demo = new Api('demo');
const cai = new Api('cai');
const outsider = new Api('bea');
const AZN = 'AZN · AstraZeneca PLC';
/** The stub sources' AstraZeneca study (test/stub-sources/fixtures/ctgov-e2e.json). */
const STUDY = { id: 'ctg-nct09990001', title: 'E2E Stub Study of AZD0000 in Chronic Heart Failure' };
let accountsTeam: Team;
let team = '';
let outsiderPersonal = '';
let page: Page;
let restoreBackfill = false;

/** The element's box lies within the container's (and so within the viewport for `body`). */
async function expectInside(element: Locator, container: Locator): Promise<void> {
  const [inner, outer] = [await element.boundingBox(), await container.boundingBox()];
  expect(inner && outer).toBeTruthy();
  const width = Math.min(outer!.width, container.page().viewportSize()?.width ?? outer!.width);
  expect(inner!.x).toBeGreaterThanOrEqual(outer!.x - 0.5);
  expect(inner!.x + inner!.width).toBeLessThanOrEqual(outer!.x + width + 0.5);
}

const nav = (p: Page, name: string | RegExp) => p.getByRole('navigation', { name: 'Main' }).filter({ visible: true }).getByRole('link', { name });
const badge = (p: Page) => p.getByTestId('nav-today').locator('.badge');

test.beforeAll(async () => {
  accountsTeam = await newTeam('Follows', { demo: 'member', cai: 'viewer' });
  team = accountsTeam.slug;
  outsiderPersonal = await ensurePerson('bea');
});

test.afterAll(() => {
  if (restoreBackfill) sql(`UPDATE "Developments" SET "IsBackfill" = true WHERE "Id" = '${STUDY.id}'`);
});

test('following a company on a record’s page brings its arrivals to New, and opening New keeps them unread', async ({ browser }) => {
  ({ page } = await signIn(browser, 'demo', { path: `/w/${team}/d/${STUDY.id}` }));
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expect(badge(page)).toHaveCount(0);

  // The initial sweep imports history silently. Model the stub study arriving on a later poll.
  restoreBackfill = sql(`UPDATE "Developments" SET "IsBackfill" = false WHERE "Id" = '${STUDY.id}' AND "IsBackfill"`).includes('UPDATE 1');

  const follow = record.getByRole('button', { name: `Follow ${AZN}` });
  await expect(follow).toHaveAttribute('aria-pressed', 'false');
  await follow.click();
  await expect(follow).toHaveAttribute('aria-pressed', 'true');
  const follows = await demo.get<Follow[]>(`/workspaces/${team}/follows`);
  expect(follows.map((f) => [f.kind, f.targetId, f.label])).toEqual([['company', 'AZN', AZN]]);
  // Personal: Cai, in the same team, follows nothing.
  expect(await cai.get<Follow[]>(`/workspaces/${team}/follows`)).toEqual([]);

  // The stub sources delivered the company's study this week; the badge counts it on the next navigation.
  const { count } = await demo.get<{ count: number }>(`/workspaces/${team}/new/count`);
  expect(count).toBeGreaterThan(0);
  const arrived = (await demo.get<{ total: number }>(`/workspaces/${team}/new`)).total;
  expect(count).toBeGreaterThanOrEqual(Math.min(arrived, 100));
  await nav(page, 'Catalogs').click();
  await expect(badge(page)).toHaveText(count > 99 ? '99+' : String(count));
  await page.screenshot({ path: OUT + 'follows-badge.png', clip: { x: 0, y: 0, width: 1280, height: 64 } });

  await nav(page, /^Today/).click();
  await page.getByTestId('review-new').click();
  await expect(page).toHaveURL(`${APP}/w/${team}/new`);
  const items = page.getByTestId('new-item');
  await expect(items.first()).toBeVisible();
  await expect(items).toHaveCount(Math.min(arrived, 50));
  await expect(page.getByTestId('new-group')).toHaveText([new RegExp(`${AZN}\\s*${arrived}$`)]);
  await expect(items.first().locator('.tag')).toHaveText(AZN);
  await expect(items.filter({ hasText: STUDY.title })).toHaveCount(1);
  await page.screenshot({ path: OUT + 'follows-new.png', fullPage: true });

  // Opening New leaves the badge untouched. Mark all covers the loaded snapshot.
  await expect(badge(page)).toHaveText(count > 99 ? '99+' : String(count));
  expect((await demo.get<{ count: number }>(`/workspaces/${team}/new/count`)).count).toBe(count);
  await page.getByTestId('review-all').click();
  await expect.poll(async () => (await demo.get<{ count: number }>(`/workspaces/${team}/new/count`)).count).toBe(0);
  await nav(page, 'Explore').click();
  await expect(badge(page)).toHaveCount(0);
  await page.goto(`${APP}/w/${team}/new`);
  await expect(page.getByTestId('new-page')).toContainText('You’re up to date');

  // A record opens from New on its own page.
  const following = page.getByTestId('following');
  await expect(following.getByRole('link', { name: AZN })).toHaveAttribute('href', `/w/${team}/c/AZN`);
  await following.getByRole('button', { name: `Unfollow ${AZN}` }).click();
  await expect(following).toContainText('Nothing yet');
  expect(await demo.get<Follow[]>(`/workspaces/${team}/follows`)).toEqual([]);
});

test('what a Member puts on the team’s list reaches a Viewer’s Today and New, who can’t change it', async ({ browser }) => {
  await page.getByRole('link', { name: 'Add to the team’s list' }).click();
  await expect(page.getByTestId('follow-for-team')).toHaveAttribute('aria-pressed', 'true');
  await page.getByTestId('follow-names').fill('AstraZeneca, heart');
  await page.getByTestId('follow-names-submit').click();
  await expect(page.getByTestId('follow-result')).toContainText(`The team follows ${AZN}, Heart.`);
  await page.screenshot({ path: OUT + 'follows-team-setup.png', fullPage: true });
  await page.getByTestId('follow-setup-done').click();
  await expect(page).toHaveURL(`${APP}/w/${team}/today`);

  const { page: viewer, context } = await signIn(browser, 'cai', { path: `/w/${team}/today` });
  await expect(viewer.getByRole('heading', { name: 'From your follows and your team’s' })).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await viewer.getByTestId('review-new').click();
  await expect(viewer.getByTestId('new-item').filter({ hasText: STUDY.title })).toHaveCount(1);
  await expect(viewer.getByTestId('following')).toContainText('Nothing yet');
  const shared = viewer.getByTestId('team-following');
  await expect(shared.getByRole('listitem')).toHaveCount(2);
  await expect(shared.getByRole('button')).toHaveCount(0);
  await viewer.screenshot({ path: OUT + 'follows-team.png', fullPage: true });
  await context.close();

  const follows = await cai.get<Follow[]>(`/workspaces/${team}/follows`);
  expect(follows.map((f) => [f.targetId, f.team])).toEqual(expect.arrayContaining([['AZN', true], ['heart', true]]));
  expect((await cai.call('DELETE', `/workspaces/${team}/follows/${follows[0].id}`)).status).toBe(403);
  for (const follow of follows) await demo.ok('DELETE', `/workspaces/${team}/follows/${follow.id}`);
});

/** Reads a feed address as a feed reader would: no cookie, no token. */
async function readFeed(address: string, headers: Record<string, string> = {}) {
  const res = await fetch(address, { headers, redirect: 'manual' });
  return { status: res.status, type: res.headers.get('content-type') ?? '', etag: res.headers.get('etag'), text: await res.text() };
}

/** Makes a feed with the button, and returns the address the panel shows this once. */
async function makeFeed(p: Page, button: Locator): Promise<string> {
  await button.click();
  const created = p.getByTestId('feed-created');
  await expect(created).toContainText('won’t be shown again');
  const address = await created.getByTestId('feed-value').inputValue();
  expect(address).toMatch(new RegExp(`^${APP}/api/feeds/biostox_feed_[A-Za-z0-9_-]{43}$`));
  return address;
}

test('a private feed of New lists what arrived for a follow in the last 30 days, for a reader without sign-in, until it is revoked', async () => {
  const follow = await demo.post<Follow>(`/workspaces/${team}/follows`, { kind: 'company', targetId: 'AZN' });
  await page.goto(`${APP}/w/${team}/new`);
  const alerts = page.getByTestId('alerts');
  await expect(alerts.getByRole('heading', { name: 'Get alerts' })).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expect(alerts).toContainText('Follow New in a feed reader');
  await alerts.getByRole('button', { name: 'Set up alerts' }).click();
  await expect(alerts).toContainText('You have no feeds in this workspace yet.');
  const address = await makeFeed(page, alerts.getByRole('button', { name: 'Make a feed of New' }));
  await page.screenshot({ path: OUT + 'follows-feed.png', fullPage: true });

  const feed = await readFeed(address);
  expect(feed.status).toBe(200);
  expect(feed.type).toContain('application/atom+xml');
  expect(feed.text).toContain('<feed xmlns="http://www.w3.org/2005/Atom"');
  expect(feed.text).toContain(STUDY.title);
  expect(feed.text).toContain(`${APP}/w/${team}/d/${STUDY.id}`);
  expect((await readFeed(address, { 'If-None-Match': feed.etag! })).status).toBe(304);

  // The address is a secret, however it is written: the web server logs other requests, never this one.
  expect((await readFeed(address.replace('/api/feeds/', '/api/Feeds/'))).status).toBe(200);
  expect((await fetch(`${APP}/log-probe-${RUN}?code=hidden`)).status).toBe(200);
  const log = webServerLog();
  expect(log).toContain(`GET /log-probe-${RUN}?... HTTP/1.1`);
  expect(log).not.toContain(address.split('/').at(-1)!);

  await alerts.getByRole('button', { name: 'Done' }).click();
  await expect(alerts.getByRole('button', { name: 'Make a feed of New' })).toBeVisible();
  // The list shows when each feed was last read.
  await page.reload();
  await alerts.getByRole('button', { name: 'Set up alerts' }).click();
  const row = alerts.getByTestId('alert-feed');
  await expect(row).toHaveCount(1);
  await expect(row).toContainText('read today');
  await row.getByRole('button', { name: /^Revoke the feed of New/ }).click();
  await page.getByRole('alertdialog', { name: 'Revoke this feed?' }).getByRole('button', { name: 'Revoke' }).click();
  await expect(row).toHaveCount(0);
  expect((await readFeed(address)).status).toBe(404);

  expect((await demo.call('DELETE', `/workspaces/${team}/follows/${follow.id}`)).status).toBe(200);
});

test('a Member saves an Explore view for the team; a Viewer opens and follows it but can’t save or change one', async ({ browser }) => {
  const name = `CRISPR network ${RUN}`;
  await page.goto(`${APP}/w/${team}/explore?lens=network&q=CRISPR`);
  await expect(page.getByTestId('discovery-result').first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await page.getByTestId('save-view').click();
  const dialog = page.getByRole('dialog', { name: 'Save & share' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByLabel('Name')).toBeFocused();
  await expect(dialog).toContainText('Network · “CRISPR” · All time');
  // The dialog wraps its text, so the close button stays inside it, on a laptop and on a phone.
  await expectInside(dialog.getByRole('button', { name: 'Close' }), dialog);
  await expectInside(dialog.getByText('can open it from Saved views and follow it.'), dialog);
  await page.setViewportSize({ width: 390, height: 844 });
  await expectInside(dialog.getByRole('button', { name: 'Close' }), dialog);
  await expectInside(dialog, page.locator('body'));
  await page.screenshot({ path: OUT + 'follows-save-view-phone.png' });
  await page.setViewportSize({ width: 1280, height: 900 });
  await dialog.getByLabel('Name').fill(name);
  await dialog.getByRole('button', { name: 'Save & share' }).click();
  await expect(dialog).toBeHidden();
  const views = await demo.get<SavedView[]>(`/workspaces/${team}/views`);
  const view = views.find((v) => v.name === name)!;
  expect(view.query).toMatchObject({ lens: 'network', q: 'CRISPR', since: 'all', structure: null, subject: null });

  // The same name again is refused in the dialog.
  await page.getByTestId('save-view').click();
  await dialog.getByLabel('Name').fill(name.toUpperCase());
  await dialog.getByRole('button', { name: 'Save & share' }).click();
  await expect(dialog.getByRole('alert').filter({ hasText: 'already has that name' })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();

  // Cai, a Viewer, sees the view, opens it in Explore and follows it, but has nothing to change.
  const { page: viewer, context } = await signIn(browser, 'cai', { path: `/w/${team}/views` });
  const row = viewer.getByTestId('saved-view').filter({ hasText: name });
  await expect(row).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expect(viewer.getByTestId('viewer-note')).toBeVisible();
  await expect(row.getByRole('button', { name: `Rename ${name}` })).toHaveCount(0);
  await expect(row.getByRole('button', { name: `Delete ${name}` })).toHaveCount(0);
  await row.getByRole('button', { name: `Follow ${name}` }).click();
  await expect(row.getByRole('button', { name: `Following ${name}` })).toHaveAttribute('aria-pressed', 'true');
  await viewer.screenshot({ path: OUT + 'follows-views.png' });
  await row.getByRole('link', { name }).click();
  await expect.poll(() => new URL(viewer.url()).searchParams.toString()).toBe('lens=network&q=CRISPR');
  await expect(viewer.locator('#discovery-search')).toHaveValue('CRISPR');
  await expect(viewer.getByTestId('discovery-result').first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expect(viewer.getByTestId('save-view')).toHaveCount(0);
  expect((await cai.call('POST', `/workspaces/${team}/views`, { name: 'Mine' })).status).toBe(403);
  expect((await cai.call('PUT', `/workspaces/${team}/views/${view.id}`, { name: 'Mine' })).status).toBe(403);
  expect((await cai.get<Follow[]>(`/workspaces/${team}/follows`)).map((f) => [f.kind, f.targetId])).toEqual([['view', view.id]]);

  // Outside the team, none of it exists.
  for (const path of [`/workspaces/${team}/views`, `/workspaces/${team}/follows`, `/workspaces/${team}/new`]) {
    expect((await outsider.call('GET', path)).status).toBe(404);
  }
  expect((await outsider.call('DELETE', `/workspaces/${team}/views/${view.id}`)).status).toBe(404);
  expect((await demo.call('DELETE', `/workspaces/${outsiderPersonal}/views/${view.id}`)).status).toBe(404);

  // Demo makes a feed of the view, then deletes the view; Cai's follow of it and the feed go with it.
  await page.goto(`${APP}/w/${team}/views`);
  const address = await makeFeed(page, page.getByRole('button', { name: `Get feed of ${name}` }));
  await expect(page.getByTestId('view-feeds')).toContainText(name);
  const feed = await readFeed(address);
  expect(feed.status).toBe(200);
  expect(feed.text).toContain(`<title type="text">${name} · `);
  await page.getByTestId('saved-view').filter({ hasText: name }).getByRole('button', { name: `Delete ${name}` }).click();
  await page.getByRole('alertdialog', { name: 'Delete saved view?' }).getByRole('button', { name: 'Delete view' }).click();
  await expect(page.getByTestId('saved-view').filter({ hasText: name })).toHaveCount(0);
  expect(await cai.get<Follow[]>(`/workspaces/${team}/follows`)).toEqual([]);
  await expect(page.getByTestId('view-feeds')).toHaveCount(0);
  expect((await readFeed(address)).status).toBe(404);
  await context.close();
});

test('a Member tags, assigns and notes something on a record; it is on their Today and in Notes, which a Viewer only reads and an Owner takes along', async ({ browser }) => {
  await page.goto(`${APP}/w/${team}/d/${STUDY.id}`);
  const notes = page.getByRole('region', { name: 'Your team’s notes' });
  await notes.getByLabel('Assigned to').selectOption({ label: 'Demo' });
  await notes.getByLabel('Add a tag').fill('Priority');
  await notes.getByRole('button', { name: 'Add', exact: true }).click();
  await expect(notes.getByRole('link', { name: 'priority' })).toBeVisible();
  await notes.getByRole('textbox', { name: 'Add a note' }).fill('Ask about the second dose.\n<b>Before Friday</b>');
  await notes.getByRole('button', { name: 'Save note' }).click();
  const note = notes.getByRole('article', { name: 'Note by Demo' });
  await expect(note).toContainText('<b>Before Friday</b>');
  await note.getByRole('button', { name: 'Change' }).click();
  await note.getByRole('textbox', { name: 'Your note' }).fill('Ask about the third dose.');
  await note.getByRole('button', { name: 'Save' }).click();
  await expect(note).toContainText('Ask about the third dose.');
  await expect(note).toContainText('changed');
  await page.screenshot({ path: OUT + 'follows-notes.png', fullPage: true });

  await page.goto(`${APP}/w/${team}/today`);
  const mine = page.getByTestId('assigned-to-you');
  await expect(mine).toContainText(STUDY.title, { timeout: FIRST_RESULTS_MS });
  await mine.getByRole('link', { name: 'Open in Notes' }).click();
  await expect(page.getByTestId('noted-record')).toContainText('assigned to Demo · priority · 1 note');

  // Cai, a Viewer, finds it by its tag and reads it, and can change nothing.
  const { page: viewer, context } = await signIn(browser, 'cai', { path: `/w/${team}/notes` });
  await viewer.getByRole('button', { name: 'priority 1' }).click();
  await expect.poll(() => new URL(viewer.url()).search).toBe('?tag=priority');
  await viewer.getByRole('link', { name: STUDY.title }).click();
  const read = viewer.getByRole('region', { name: 'Your team’s notes' });
  await expect(read).toContainText('Assigned to Demo');
  await expect(read).toContainText('Ask about the third dose.');
  await expect(read.getByRole('button')).toHaveCount(0);
  await expect(read.getByRole('textbox')).toHaveCount(0);
  const path = `/workspaces/${team}/notes/${STUDY.id}`;
  expect((await cai.call('POST', path, { text: 'Mine' })).status).toBe(403);
  expect((await outsider.call('GET', path)).status).toBe(404);
  await context.close();

  const { page: owner, context: owners } = await signIn(browser, 'olga', { path: `/w/${team}/settings/export` });
  const [file] = await Promise.all([owner.waitForEvent('download'), owner.getByRole('button', { name: 'Download ZIP' }).click()]);
  expect(file.suggestedFilename()).toMatch(new RegExp(`^${team}-\\d{4}-\\d\\d-\\d\\d\\.zip$`));
  await owner.screenshot({ path: OUT + 'follows-settings.png' });
  await owners.close();
});

test('an Owner has briefings posted to a server, and a Member comments on the next one', async ({ browser }) => {
  const posts = async () =>
    ((await (await fetch(`${STUB_SOURCES}/_calls`)).json()) as { path: string }[]).filter(
      (c) => c.path === '/hooks/briefings'
    ).length;
  const before = await posts();
  const { page: owner, context } = await signIn(browser, 'olga', { path: `/w/${team}/new` });
  await owner.getByTestId('briefing-setup').click();
  await expect(owner).toHaveURL(`${APP}/w/${team}/settings/briefings`);
  const card = owner.getByTestId('channel-card');
  await card.getByTestId('channel-format').selectOption('signed');
  await card.getByTestId('channel-address').fill('http://stub-sources:8080/hooks/briefings');
  await card.getByTestId('channel-save').click();
  await expect(card).toContainText('Posting to stub-sources/…ings');
  await card.getByTestId('channel-test').click();
  await expect(card.getByTestId('channel-last-posted')).toContainText('Last post');
  expect(await posts()).toBe(before + 1);
  await owner.screenshot({ path: OUT + 'follows-briefings.png', fullPage: true });

  await page.goto(`${APP}/w/${team}/new`);
  const briefing = page.getByTestId('briefing');
  await expect(briefing.getByTestId('briefing-next')).toBeVisible();
  await expect(briefing.getByTestId('briefing-setup')).toHaveCount(0);
  await briefing.getByTestId('briefing-comment').fill('Read the first one.');
  await briefing.getByTestId('briefing-save').click();
  await expect(briefing).toContainText('By ');
  expect(await demo.get(`/workspaces/${team}/briefing`)).toMatchObject({ comment: { text: 'Read the first one.' } });
  expect((await demo.call('GET', `/workspaces/${team}/channel`)).status).toBe(403);

  await card.getByTestId('channel-remove').click();
  await owner.getByRole('alertdialog').getByRole('button', { name: 'Disconnect' }).click();
  await expect(card.getByTestId('channel-remove')).toHaveCount(0);
  expect(await demo.get(`/workspaces/${team}/briefing`)).toMatchObject({ nextAt: null });
  await context.close();
});

test('when Accounts takes the Viewer out of the team, its views, follows, New and Explore are gone for them', async () => {
  const view = await demo.post<SavedView>(`/workspaces/${team}/views`, { name: `Kept ${RUN}`, query: { lens: 'body' } });
  await removeMember(accountsTeam, 'cai');
  expect((await cai.workspaces()).map((w) => w.slug)).not.toContain(team);
  for (const path of ['views', 'follows', 'new', 'notes', 'explore/sources'])
    expect((await cai.call('GET', `/workspaces/${team}/${path}`)).status, path).toBe(404);
  // The team keeps its views for the people still in it.
  expect((await demo.get<SavedView[]>(`/workspaces/${team}/views`)).map((v) => v.id)).toContain(view.id);
});

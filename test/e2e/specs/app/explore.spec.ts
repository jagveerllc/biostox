// Explore: signing in lands on it; lens, time window, search, structure,
// domains and place live in the URL, so Back and Forward restore them and a pasted link opens the same view and
// record; a record has its own page; the freshness line opens the Sources drawer; Explore is read through the
// workspace, so a Viewer reads a team's and an account outside it gets 404.
import { expect, test, type Page } from '@playwright/test';
import { ensurePerson, newTeam, removeMember, setRole } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP, FIRST_RESULTS_MS, OUT } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

const LENSES = ['Markets', 'Globe', 'Network', 'Body', 'Cell', 'Ecosystem', 'Production', 'Industry', 'Consumer', 'Laboratory'];

const demo = new Api('demo');
let slug = '';
let page: Page;

/** A lens tab: its accessible name is the label and the lens's result count ("Network, 437 results"). */
const lensTab = (p: Page, label: string) =>
  p.locator('#discovery-views').getByRole('button', { name: new RegExp(`^${label}, \\d+ results?$`) });
const param = (p: Page, name: string) => new URL(p.url()).searchParams.get(name);
const timeWindow = (p: Page, label: string) => p.getByTestId('time-window').getByRole('button', { name: label, exact: true });
const resultsHeading = (p: Page) => p.locator('.results-heading h2');
const countIn = async (p: Page) => Number(((await resultsHeading(p).textContent()) ?? '').replace(/[^\d]/g, ''));
/** Whether the list holds the lens's own records or every match. */
const listed = (p: Page, name: RegExp) => p.getByRole('group', { name: 'Results listed' }).getByRole('button', { name });

async function expectLens(p: Page, label: string, value: string | null): Promise<void> {
  await expect.poll(() => param(p, 'lens')).toBe(value);
  await expect(lensTab(p, label)).toHaveAttribute('aria-pressed', 'true');
}

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
});

test('Explore opens with the bundled collection and every lens', async ({ browser }) => {
  ({ page } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` }));
  await expect(page.getByTestId('atlas-discovery')).toBeVisible();
  await expect(page.getByTestId('discovery-result').first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
  for (const label of LENSES) await expect(lensTab(page, label)).toBeVisible();
  await expectLens(page, 'Body', null);
  await expect(page.getByTestId('model-lens')).toBeAttached();
  // All time by default, left out of the URL.
  await expect(timeWindow(page, 'All time')).toHaveAttribute('aria-pressed', 'true');
  expect(param(page, 'since')).toBeNull();
  await expect(page).toHaveTitle('Explore · Biostox');
  await page.screenshot({ path: OUT + 'explore-landing.png' });

  const all = await demo.explore(slug, { since: 'all' });
  expect(all.status).toBe(200);
  expect(all.json.total).toBeGreaterThanOrEqual(437);
  expect(all.json.facets?.lenses['network']).toBe(all.json.total);
  // The list follows the lens, one click from every match.
  await expect.poll(() => countIn(page)).toBe(all.json.facets?.lenses['body']);
  await expect(listed(page, /^Body /)).toHaveAttribute('aria-pressed', 'true');
  await listed(page, /^All results /).click();
  await expect.poll(() => param(page, 'list')).toBe('all');
  await expect.poll(() => countIn(page)).toBe(all.json.total);
  const recent = await demo.explore(slug, { since: '90d' });
  expect(recent.json.total).toBeLessThanOrEqual(all.json.total);
});

test('switching lens writes the URL, and Back and Forward restore it', async () => {
  await lensTab(page, 'Network').click();
  await expectLens(page, 'Network', 'network');
  await lensTab(page, 'Markets').click();
  await expectLens(page, 'Markets', 'markets');
  // Production is the bioprocess lens inside the app; the URL says production.
  await lensTab(page, 'Production').click();
  await expectLens(page, 'Production', 'production');

  await page.goBack();
  await expectLens(page, 'Markets', 'markets');
  await page.goBack();
  await expectLens(page, 'Network', 'network');
  await page.goBack();
  await expectLens(page, 'Body', null);
  await page.goForward();
  await expectLens(page, 'Network', 'network');
  await lensTab(page, 'Globe').click();
  await expectLens(page, 'Globe', 'globe');
  await expect(page.getByTestId('atlas-globe')).toBeAttached();
});

test('the time window is in the URL, narrows the results, and Back restores all time', async () => {
  await lensTab(page, 'Body').click();
  await expectLens(page, 'Body', null);
  await expect(page.getByTestId('discovery-result').first()).toBeVisible();
  const all = await countIn(page);
  expect(all).toBeGreaterThanOrEqual(437);
  const recent = (await demo.explore(slug, { since: '90d' })).json.total;
  await timeWindow(page, '90 days').click();
  await expect.poll(() => param(page, 'since')).toBe('90d');
  await expect(timeWindow(page, '90 days')).toHaveAttribute('aria-pressed', 'true');
  await expect.poll(() => countIn(page)).toBe(recent);
  await page.goBack();
  await expect.poll(() => param(page, 'since')).toBeNull();
  await expect(timeWindow(page, 'All time')).toHaveAttribute('aria-pressed', 'true');
  await expect.poll(() => countIn(page)).toBe(all);

  // An older link's 90-day window still opens as it was.
  await page.goto(`${APP}/w/${slug}/explore?since=90d&list=all`);
  await expect(timeWindow(page, '90 days')).toHaveAttribute('aria-pressed', 'true', { timeout: FIRST_RESULTS_MS });
  await expect.poll(() => countIn(page)).toBe(recent);
  expect(param(page, 'since')).toBe('90d');
});

test('empty results offer a way out that clears the filters and the window', async () => {
  await page.goto(`${APP}/w/${slug}/explore?q=zzqxv-no-such-thing&since=30d`);
  const empty = page.getByTestId('no-results');
  await expect(empty).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expect(empty.getByRole('heading')).toHaveText('No matches in this window');
  await empty.getByRole('button', { name: 'Clear the filters and show all time →' }).click();
  await expect.poll(() => new URL(page.url()).search).toBe('');
  await expect(timeWindow(page, 'All time')).toHaveAttribute('aria-pressed', 'true');
  await expect.poll(() => countIn(page)).toBeGreaterThan(0);
  await expect(page.locator('#discovery-search')).toHaveValue('');
});

test('a brand finds the records that name the drug, unless it is in quotes', async () => {
  const tab = await page.context().newPage();
  await tab.goto(`${APP}/w/${slug}/explore?q=keytruda`);
  await expect(tab.getByText('Also finds records that use another name of Pembrolizumab.')).toBeVisible({ timeout: FIRST_RESULTS_MS });
  const { json: all } = await demo.explore(slug, { q: 'keytruda' });
  const { json: quoted } = await demo.explore(slug, { q: '"keytruda"' });
  expect(all.total).toBeGreaterThan(quoted.total);
  await tab.goto(`${APP}/w/${slug}/explore?q=${encodeURIComponent('"keytruda"')}`);
  await expect(tab.locator('.results-heading')).toBeVisible();
  await expect(tab.getByText('Also finds records')).toHaveCount(0);
  await tab.close();
});

test('Ctrl+K finds a company, a drug by its brand and a Catalogs entry, and opens what is chosen', async () => {
  const tab = await page.context().newPage();
  await tab.goto(`${APP}/w/${slug}/calendar`);
  await expect(tab.getByRole('heading', { level: 1 })).toBeVisible();
  const box = tab.getByTestId('palette-input');
  const option = (name: string | RegExp) => tab.getByTestId('command-palette').getByRole('option', { name });

  await tab.keyboard.press('Control+k');
  await box.fill('keytruda');
  await expect(option(/^Pembrolizumab/)).toBeVisible();
  await tab.screenshot({ path: `${OUT}search-box.png` });
  await option(/^Pembrolizumab/).click();
  await expect(box).toBeHidden();
  await expect(tab).toHaveURL(new RegExp(`/w/${slug}/s/intervention-[0-9a-f]{16}$`));
  await expect(tab.getByRole('heading', { level: 1 })).toHaveText('Pembrolizumab');

  await tab.keyboard.press('Control+k');
  await box.fill('alphafold');
  await tab.getByTestId('command-palette').getByRole('group', { name: 'Catalogs' }).getByRole('option').first().click();
  await expect(tab).toHaveURL(new RegExp(`/w/${slug}/catalogs\\?item=`));
  await expect(tab.locator('app-catalog-item-detail')).toBeVisible();

  await tab.keyboard.press('Control+k');
  await box.fill('azn');
  await expect(option(/^AstraZeneca/)).toHaveAttribute('aria-selected', 'true');
  await box.press('Enter');
  await expect(tab).toHaveURL(new RegExp(`/w/${slug}/c/AZN$`));
  await tab.close();
});

test('results page in fifty at a time', async () => {
  await listed(page, /^All results /).click();
  await expect.poll(() => countIn(page)).toBeGreaterThanOrEqual(437);
  await expect(page.getByTestId('discovery-result')).toHaveCount(50);
  await page.getByTestId('load-more').click();
  await expect(page.getByTestId('discovery-result')).toHaveCount(100);
  await expect(page.locator('.more [role="status"]')).toContainText('Showing 100 of');
});

test('a pasted link opens the same lens, search, time window and record in a new tab', async () => {
  await lensTab(page, 'Network').click();
  await expectLens(page, 'Network', 'network');
  await page.locator('#discovery-search').fill('CRISPR');
  await expect.poll(() => param(page, 'q')).toBe('CRISPR');
  expect(param(page, 'since')).toBeNull();

  const first = page.getByTestId('discovery-result').first();
  const title = ((await first.locator('strong').textContent()) ?? '').trim();
  expect(title).not.toBe('');
  await first.click();
  const evidence = page.getByTestId('discovery-evidence');
  await expect(evidence.getByRole('heading', { level: 2 })).toHaveText(title);
  await expect(evidence.getByTestId('record-note')).toHaveCount(1);
  await expect.poll(() => param(page, 'item')).not.toBeNull();
  const link = page.url();

  const tab = await page.context().newPage();
  await tab.goto(link);
  await expect(tab.getByTestId('discovery-evidence')).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expectLens(tab, 'Network', 'network');
  await expect(tab.locator('#discovery-search')).toHaveValue('CRISPR');
  await expect(timeWindow(tab, 'All time')).toHaveAttribute('aria-pressed', 'true');
  await expect(tab.getByTestId('discovery-evidence').getByRole('heading', { level: 2 })).toHaveText(title);
  await tab.screenshot({ path: OUT + 'explore-pasted-link.png' });
  await tab.close();
});

test('a record has its own page, with its facts, the qualifier once and links back into Explore', async () => {
  const evidence = page.getByTestId('discovery-evidence');
  const title = ((await evidence.getByRole('heading', { level: 2 }).textContent()) ?? '').trim();
  const id = param(page, 'item')!;
  await evidence.getByRole('link', { name: 'Open page →' }).click();
  await expect(page).toHaveURL(`${APP}/w/${slug}/d/${id}`);
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toHaveText(title);
  await expect(page).toHaveTitle(`${title} · Biostox`);
  await expect(record.getByTestId('record-note')).toHaveCount(1);
  await expect(record.getByTestId('source-details').getByText('Source details')).toBeVisible();
  await expect(record.getByRole('link', { name: 'Read the original source ↗' })).toHaveAttribute('href', /^https:\/\//);
  await page.screenshot({ path: OUT + 'development-page.png', fullPage: true });

  // A subject the record names opens its own page.
  const subject = record.locator('.chips a').first();
  if (await subject.count()) {
    await subject.click();
    await expect(page).toHaveURL(new RegExp(`/w/${slug}/s/`));
    await expect(page.getByTestId('subject-page').getByRole('heading', { level: 1 })).toBeVisible();
    await page.goBack();
  }
  await record.getByRole('link', { name: 'Open in Explore →' }).click();
  await expect.poll(() => param(page, 'item')).toBe(id);
  await expect(page.getByTestId('discovery-evidence').getByRole('heading', { level: 2 })).toHaveText(title, {
    timeout: FIRST_RESULTS_MS,
  });

  await page.goto(`${APP}/w/${slug}/d/no-such-record`);
  await expect(page.getByTestId('development-page')).toContainText('This development isn’t available');
  expect((await demo.call('GET', `/workspaces/${slug}/explore/developments/no-such-record`)).status).toBe(404);
});

test('the freshness line opens the Sources drawer, which says how each source is doing', async () => {
  await page.goto(`${APP}/w/${slug}/explore`);
  const freshness = page.getByTestId('freshness');
  await expect(freshness).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await freshness.click();
  const drawer = page.getByRole('dialog', { name: 'Sources' });
  await expect(drawer).toBeVisible();
  const sources = drawer.getByTestId('source');
  await expect(sources.first()).toBeVisible();
  await expect(drawer).toContainText('ClinicalTrials.gov');
  const states = await sources.locator('.status').allTextContents();
  for (const state of states) expect(state).toMatch(/Updated|Waiting|Turned off|failed|Bundled/);
  await page.screenshot({ path: OUT + 'explore-sources.png' });

  // Tab and Shift+Tab stay in the drawer, with a source's terms closed and open.
  const inside = () => drawer.evaluate((el) => el.contains(document.activeElement));
  const stops = (await drawer.locator('button, a[href]').count()) + 3;
  for (let i = 0; i < stops; i++) {
    await page.keyboard.press('Tab');
    expect(await inside(), `Tab ${i + 1}`).toBe(true);
  }
  const terms = sources.first().getByRole('button', { name: 'Terms' });
  await terms.click();
  await expect(terms).toHaveAttribute('aria-expanded', 'true');
  for (const key of ['Tab', 'Shift+Tab']) {
    for (let i = 0; i < stops + 1; i++) {
      await page.keyboard.press(key);
      expect(await inside(), `${key} ${i + 1} with terms open`).toBe(true);
    }
  }
  await page.keyboard.press('Escape');
  await expect(drawer).toBeHidden();
  await expect(freshness).toBeFocused();
});

test('a structure, a domain and a place narrow the results, live in the URL, and Back undoes each', async () => {
  await page.goto(`${APP}/w/${slug}/explore?since=all&list=all`);
  await expect(page.getByTestId('discovery-result').first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
  const all = (await demo.explore(slug, { since: 'all' })).json.total;
  await expect.poll(() => countIn(page)).toBe(all);

  // A structure from the Body lens's guide (the 3D model selects the same way).
  await page.locator('[data-reference-feature="heart"]').click();
  await expect.poll(() => param(page, 'structure')).toBe('heart');
  const heart = (await demo.explore(slug, { structure: 'heart', since: 'all' })).json.total;
  expect(heart).toBeGreaterThan(0);
  expect(heart).toBeLessThan(all);
  await expect.poll(() => countIn(page)).toBe(heart);
  await expect(page.locator('.query-bar strong').first()).toHaveText('Heart');

  // An organ that only one of the bodies has brings that body up.
  const bodies = page.getByRole('group', { name: 'Reference body' });
  await expect(bodies.getByRole('button', { name: 'Female' })).toHaveAttribute('aria-pressed', 'true');
  await page.locator('[data-reference-feature="prostate"]').click();
  await expect(page.locator('.query-bar strong').first()).toHaveText('Prostate');
  await expect(bodies.getByRole('button', { name: 'Male', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await page.goBack();
  await expect(page.locator('.query-bar strong').first()).toHaveText('Heart');

  // A domain chip, on top of it; the chips' counts ignore the domain filter itself.
  await page.getByRole('button', { name: /^More filters/ }).click();
  const domains = page.getByRole('group', { name: 'Filter by biotech domain' });
  await domains.getByRole('button', { name: /^Biopharma/ }).click();
  await expect.poll(() => param(page, 'domains')).toBe('biopharma');
  const heartBiopharma = (await demo.explore(slug, { structure: 'heart', domains: ['biopharma'], since: 'all' })).json.total;
  expect(heartBiopharma).toBeLessThanOrEqual(heart);
  await expect.poll(() => countIn(page)).toBe(heartBiopharma);

  // Studies by phase: only the ones that say phase 2, and a chip that removes the filter again.
  await page.getByRole('group', { name: 'Phase', exact: true }).getByRole('button', { name: /^Phase 2/ }).click();
  await expect.poll(() => param(page, 'study')).toBe('Phase2');
  const phase2 = (await demo.explore(slug, { structure: 'heart', domains: ['biopharma'], study: ['Phase2'], since: 'all' })).json.total;
  expect(phase2).toBeGreaterThan(0);
  expect(phase2).toBeLessThan(heartBiopharma);
  await expect.poll(() => countIn(page)).toBe(phase2);
  await page.screenshot({ path: OUT + 'explore-filters.png' });
  await page.goBack();
  await expect.poll(() => countIn(page)).toBe(heartBiopharma);

  await page.goBack();
  await expect.poll(() => param(page, 'domains')).toBeNull();
  await expect.poll(() => countIn(page)).toBe(heart);
  await page.goBack();
  await expect.poll(() => param(page, 'structure')).toBeNull();
  await expect.poll(() => countIn(page)).toBe(all);

  // A place on the Globe (the stub sources' study sites in Boston), from a pasted link; clearing it shows them all.
  const boston = '42.3584,-71.0598';
  const located = (await demo.explore(slug, { place: boston, since: 'all' })).json.total;
  expect(located).toBeGreaterThan(0);
  await page.goto(`${APP}/w/${slug}/explore?lens=globe&place=${boston}&since=all&list=all`);
  // Boston shares its marker with other cities. A pasted link should name the exact selected place.
  await expect(page.locator('.query-bar strong')).toHaveText('Boston, Massachusetts, United States', { timeout: FIRST_RESULTS_MS });
  await expect.poll(() => countIn(page)).toBe(located);
  await expect(page.getByTestId('discovery-result').filter({ hasText: 'E2E Stub Study of AZD0000' })).toHaveCount(1);
  await page.getByRole('button', { name: 'Show all locations' }).click();
  await expect.poll(() => param(page, 'place')).toBeNull();
  await expect.poll(() => countIn(page)).toBe(all);
});

test('a journey made from views of Explore: its link opens for someone else, in their own workspace, after they sign in', async ({
  browser,
}) => {
  await page.goto(`${APP}/w/${slug}/explore?lens=ecosystem&structure=soil`);
  await expectLens(page, 'Ecosystem', 'ecosystem');
  await page.getByRole('button', { name: 'Journeys' }).click();
  await page.getByRole('button', { name: 'Make your own' }).click();
  const editor = page.getByTestId('journey-editor');
  const add = editor.getByRole('button', { name: 'Add this view as a stop' });
  await editor.getByLabel('Name').fill('Soil and medicine, for the 10b');
  await add.click();
  await editor.getByLabel('Title of stop 1').fill('In the soil');
  await editor.getByLabel('What to look for').fill('Who pays for this research?\nOpen one award.');
  await lensTab(page, 'Globe').click();
  await expectLens(page, 'Globe', 'globe');
  await add.click();
  await editor.getByLabel('Title of stop 2').fill('On the map');
  await page.screenshot({ path: OUT + 'explore-journey-editor.png' });
  const link = await editor.getByRole('textbox', { name: 'Link to your journey' }).inputValue();
  // A reload keeps it, in this tab.
  await page.reload();
  await page.getByRole('button', { name: 'Journeys' }).click();
  await page.getByRole('button', { name: 'Continue your journey' }).click();
  await expect(editor.getByLabel('Title of stop 1')).toHaveValue('In the soil');

  await ensurePerson('bea');
  const { page: reader, context } = await signIn(browser, 'bea', { path: link.slice(APP.length) });
  await expect(reader.getByRole('heading', { name: 'Soil and medicine, for the 10b' })).toBeVisible({ timeout: 30_000 });
  expect(new URL(reader.url()).pathname).not.toContain(slug);
  await reader.getByRole('button', { name: 'Start →' }).click();
  await expect(reader.getByRole('heading', { name: 'In the soil' })).toBeVisible();
  await expect(reader.getByText('Who pays for this research?')).toBeVisible();
  await expectLens(reader, 'Ecosystem', 'ecosystem');
  await expect.poll(() => param(reader, 'structure')).toBe('soil');
  await reader.getByRole('button', { name: 'Next stop →' }).click();
  await expectLens(reader, 'Globe', 'globe');
  await reader.screenshot({ path: OUT + 'explore-journey.png' });
  await reader.getByRole('button', { name: 'Return to my view' }).click();
  await expectLens(reader, 'Body', null);
  await context.close();
});

test('a Viewer reads a team’s Explore; outside the workspace it is not found', async () => {
  const bea = new Api('bea');
  await ensurePerson('bea');
  const team = await newTeam('Explore', { demo: 'member' });
  expect((await demo.explore(team.slug)).status).toBe(200);
  // Before Accounts lists the team for bea, its Explore and Catalogs don't exist for her.
  expect((await bea.explore(team.slug)).status).toBe(404);
  expect((await bea.call('GET', `/workspaces/${team.slug}/explore/sources`)).status).toBe(404);
  expect((await bea.catalogs(team.slug)).status).toBe(404);
  // Nor does demo's personal workspace, ever.
  expect((await bea.explore(slug)).status).toBe(404);

  await setRole(team, 'bea', 'viewer');
  const asViewer = await bea.explore(team.slug, { since: 'all' });
  expect(asViewer.status).toBe(200);
  expect(asViewer.json.total).toBeGreaterThanOrEqual(437);
  expect((await bea.catalogs(team.slug)).status).toBe(200);

  // Accounts takes her out of the team.
  await removeMember(team, 'bea');
  expect((await bea.explore(team.slug)).status).toBe(404);
});

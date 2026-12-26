// Catalogs: the directory opens from the navigation, lists its six catalogs and their entries, and
// filters a catalog by tag; the catalog, tags and open entry live in the URL, so Back undoes a filter. Anyone can
// suggest a tool; only curators see Curation (the demo user isn't one; Cora is, by compose.e2e.yaml). A curator
// approves a suggestion into Catalogs, where search finds it, rejects another with a note, and hides and shows an
// entry. Suggestions carry the run's suffix, so a run can repeat on the same stack.
import { expect, test, type Page } from '@playwright/test';
import { CURATOR, ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP, OUT, RUN } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

const CATALOGS = ['ml-models', 'open-source-software', 'commercial-software', 'instruments', 'companies', 'datasets'];

const demo = new Api('demo');
const cora = new Api(CURATOR);
/** Suggests the tool to reject: someone new each run, so demo's ten-a-day allowance lasts (demo sends one a run). */
const suggester = new Api(`sug${RUN}`);
/** This run's suggestions: one to approve (sent from the dialog), one to reject. */
const APPROVE = { name: `E2E Example Tool ${RUN}`, url: `https://tool-${RUN}.example.org/` };
const REJECT = { name: `E2E Rejected Tool ${RUN}`, url: `https://rejected-${RUN}.example.org/` };
let slug = '';
let curatorSlug = '';
let suggesterSlug = '';
let page: Page;
let structurePrediction: string[] = [];
let inCatalog = 0;

const params = (p: Page) => new URL(p.url()).searchParams;
const cards = (p: Page) => p.locator('article.item-card');

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
  curatorSlug = await ensurePerson(CURATOR);
  suggesterSlug = await ensurePerson(`sug${RUN}`);
  const directory = await demo.catalogs(slug);
  expect(directory.status).toBe(200);
  expect(directory.json.catalogs!.map((c) => c.id)).toEqual(CATALOGS);
  expect(directory.json.entries).toBeGreaterThanOrEqual(143);
  const tagged = await demo.catalogs(slug, 'catalog=ml-models&tags=structure-prediction');
  structurePrediction = tagged.json.items.map((i) => i.id);
  expect(tagged.json.nextCursor).toBeNull();
  expect(structurePrediction.length).toBeGreaterThan(1);
  // ML Models fits on one page, so every entry in it is shown at once.
  const models = await demo.catalogs(slug, 'catalog=ml-models');
  expect(models.json.nextCursor).toBeNull();
  inCatalog = models.json.total;
});

test('Catalogs opens from the navigation and lists the directory', async ({ browser }) => {
  ({ page } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` }));
  await page.getByRole('link', { name: 'Catalogs', exact: true }).filter({ visible: true }).click();
  await expect(page).toHaveURL(`${APP}/w/${slug}/catalogs`);
  for (const id of CATALOGS) await expect(page.locator(`button.catalog-card[data-catalog="${id}"]`)).toBeVisible();
  await expect(cards(page).first()).toBeVisible();
  await page.screenshot({ path: OUT + 'catalogs.png' });
});

test('a catalog filters by tag, and Back removes the filter', async () => {
  await page.locator('button.catalog-card[data-catalog="ml-models"]').click();
  await expect.poll(() => params(page).get('catalog')).toBe('ml-models');
  await expect(page.locator('button.catalog-card[data-catalog="ml-models"]')).toHaveAttribute('aria-pressed', 'true');
  await expect(cards(page)).toHaveCount(inCatalog);
  // Tags show the API's labels (tags.json: "Single-cell", where the slug alone would read "Single cell").
  await expect(page.locator('label.tag-option').filter({ has: page.locator('input[data-tag="single-cell"]') })).toContainText(
    'Single-cell'
  );

  await page.locator('input[data-tag="structure-prediction"]').check();
  await expect.poll(() => params(page).getAll('tag')).toEqual(['structure-prediction']);
  await expect(cards(page)).toHaveCount(structurePrediction.length);
  expect(structurePrediction.length).toBeLessThan(inCatalog);
  for (const id of structurePrediction) await expect(page.locator(`article.item-card[data-item="${id}"]`)).toBeVisible();
  await page.screenshot({ path: OUT + 'catalogs-tag.png' });

  // A pasted link keeps the catalog and tag.
  const tab = await page.context().newPage();
  await tab.goto(page.url());
  await expect(tab.locator('article.item-card')).toHaveCount(structurePrediction.length);
  await expect(tab.locator('input[data-tag="structure-prediction"]')).toBeChecked();
  await tab.close();

  await page.goBack();
  await expect.poll(() => params(page).getAll('tag')).toEqual([]);
  await expect(page.locator('input[data-tag="structure-prediction"]')).not.toBeChecked();
  await expect(cards(page)).toHaveCount(inCatalog);
});

test('Suggest a tool sends a suggestion for curators; Curation stays hidden from others', async () => {
  await page.getByRole('button', { name: 'Suggest a tool' }).first().click();
  const dialog = page.getByRole('dialog', { name: 'Suggest a tool' });
  await dialog.getByLabel('Name').fill(APPROVE.name);
  await dialog.getByLabel('Website').fill(APPROVE.url);
  await dialog.getByLabel('Catalog').selectOption('datasets');
  await dialog.getByLabel('What it does').fill('Reference data for an end-to-end test.');
  const sent = page.waitForResponse((r) => r.url().endsWith('/catalogs/suggestions') && r.request().method() === 'POST');
  await dialog.getByRole('button', { name: 'Send suggestion' }).click();
  expect((await sent).status()).toBe(200);
  await expect(dialog).toBeHidden();

  await page.getByTestId('user-menu').click();
  await expect(page.getByTestId('user-menu-curation')).toHaveCount(0);
  expect((await demo.call('GET', '/curation/suggestions')).status).toBe(404);
  expect((await demo.get<{ catalogCurator: boolean }>('/me')).catalogCurator).toBe(false);
});

test('a curator approves a suggestion into Catalogs, where search finds it, and rejects another with a note', async ({ browser }) => {
  await suggester.post(`/workspaces/${suggesterSlug}/catalogs/suggestions`, {
    name: REJECT.name,
    url: REJECT.url,
    catalogId: 'datasets',
    description: 'Not a tool: an end-to-end test suggestion to reject.',
  });
  expect((await cora.get<{ catalogCurator: boolean }>('/me')).catalogCurator).toBe(true);

  const { page: curator, context } = await signIn(browser, CURATOR, { path: '/' });
  await curator.getByTestId('user-menu').filter({ visible: true }).first().click();
  await curator.getByTestId('user-menu-curation').filter({ visible: true }).click();
  await expect(curator).toHaveURL(`${APP}/curation`);
  const suggestion = (name: string) => curator.locator('article[data-suggestion]').filter({ hasText: name });
  await expect(suggestion(APPROVE.name)).toBeVisible();
  // Suggested addresses are links for the curator to follow, never fetched by the server.
  await expect(suggestion(APPROVE.name).getByRole('link', { name: APPROVE.url })).toHaveAttribute('rel', 'noopener noreferrer nofollow ugc');

  await suggestion(APPROVE.name).getByRole('button', { name: 'Review' }).click();
  await suggestion(APPROVE.name).getByLabel('Tags').fill('reference data, e2e');
  await suggestion(APPROVE.name).getByLabel('Organization (optional)').fill('Example Org');
  await suggestion(APPROVE.name).getByRole('button', { name: 'Approve' }).click();
  await expect(suggestion(APPROVE.name)).toHaveCount(0);

  await suggestion(REJECT.name).getByRole('button', { name: 'Review' }).click();
  await suggestion(REJECT.name).getByLabel('Note if rejected (optional)').fill('Not a tool.');
  await suggestion(REJECT.name).getByRole('button', { name: 'Reject' }).click();
  await expect(suggestion(REJECT.name)).toHaveCount(0);
  await curator.getByRole('tab', { name: 'Rejected' }).click();
  await expect(suggestion(REJECT.name)).toContainText('Note: Not a tool.');
  await curator.getByRole('tab', { name: 'Approved' }).click();
  await expect(suggestion(APPROVE.name)).toContainText('Listed as');
  await curator.screenshot({ path: OUT + 'catalogs-curation.png' });

  // Everyone's Catalogs now lists it, and search finds it by name; the rejected one is nowhere.
  const approved = (await demo.catalogs(slug, `q=${encodeURIComponent(APPROVE.name)}`)).json.items;
  expect(approved.map((i) => i.name)).toEqual([APPROVE.name]);
  expect(approved[0]!.memberships).toEqual([{ catalogId: 'datasets', tags: ['reference-data', 'e2e'], tagLabels: ['Reference data', 'E2e'] }]);
  expect((await demo.catalogs(slug, `q=${encodeURIComponent(REJECT.name)}`)).json.items).toEqual([]);
  await page.goto(`${APP}/w/${slug}/catalogs`);
  await page.locator('#catalog-search').fill(APPROVE.name);
  await page.locator('#catalog-search').press('Enter');
  await expect.poll(() => params(page).get('q')).toBe(APPROVE.name);
  await expect(cards(page)).toHaveCount(1);
  await expect(cards(page).first()).toHaveAttribute('data-item', approved[0]!.id);
  await cards(page).first().getByRole('button', { name: `View details for ${APPROVE.name}` }).click();
  await expect(page.getByRole('region', { name: APPROVE.name })).toContainText('Suggested by a user and approved by a curator.');

  // The curator hides it from Catalogs, then shows it again from Curation.
  await curator.goto(`${APP}/w/${curatorSlug}/catalogs?item=${approved[0]!.id}`);
  await curator.getByRole('region', { name: APPROVE.name }).getByRole('button', { name: 'Hide from Catalogs' }).click();
  await expect.poll(async () => (await demo.catalogs(slug, `q=${encodeURIComponent(APPROVE.name)}`)).json.items.length).toBe(0);
  await curator.goto(`${APP}/curation`);
  await curator.getByRole('tab', { name: 'Hidden entries' }).click();
  const hidden = curator.locator(`article[data-hidden-item="${approved[0]!.id}"]`);
  await hidden.getByRole('button', { name: 'Show again' }).click();
  await expect(hidden).toHaveCount(0);
  await expect.poll(async () => (await demo.catalogs(slug, `q=${encodeURIComponent(APPROVE.name)}`)).json.items.length).toBe(1);
  await context.close();
});

// Accessibility: axe on every page of the app, at desktop and phone widths, with the open states that
// matter (Explore's filters, an open record, Ask with its Model menu, a Catalogs entry, the Suggest a tool dialog, New's
// Get alerts, the search box, the user menu), the sign-in page, and Curation as a curator. Serious and critical violations fail (softly,
// so every page is reported); every violation is attached to the report as JSON. Besides the WCAG and best-practice tags, axe's
// label-content-name-mismatch rule runs: a control's accessible name starts with its visible text (WCAG 2.5.3).
// At phone width no page may scroll sideways: the mobile picker and panels fit the viewport.
import { expect, test, type Page, type TestInfo } from '@playwright/test';
import { CURATOR, ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { audit } from '../../lib/axe.ts';
import { APP, FIRST_RESULTS_MS } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

const WIDTHS = [
  { name: 'desktop', viewport: { width: 1280, height: 900 } },
  { name: 'phone', viewport: { width: 390, height: 844 } },
] as const;
const LENSES = ['markets', 'globe', 'network', 'cell', 'ecosystem', 'production', 'industry', 'consumer', 'laboratory'];

const demo = new Api('demo');
let slug = '';
let item = '';
let program = '';
let subject = '';
let drug = '';

/** At phone width, the document must not be wider than the screen. */
async function expectNoSidewaysScroll(page: Page, label: string): Promise<void> {
  const { scroll, client } = await page.evaluate(() => ({
    scroll: document.documentElement.scrollWidth,
    client: document.documentElement.clientWidth,
  }));
  expect.soft(scroll, `${label} scrolls sideways`).toBeLessThanOrEqual(client);
}

async function check(page: Page, label: string, info: TestInfo, phone: boolean): Promise<void> {
  await audit(page, label, info);
  if (phone) await expectNoSidewaysScroll(page, label);
}

/** Opens a path, waits for its heading (and for Explore, its first results or the open record), then checks it. */
async function visit(page: Page, path: string, info: TestInfo, phone: boolean): Promise<void> {
  await page.goto(APP + path);
  await expect(page.locator('h1').first()).toBeAttached({ timeout: 30_000 });
  // Explore shows its results, or with an open record, the record instead.
  if (path.includes('/explore'))
    await expect(
      page.getByTestId(path.includes('item=') ? 'discovery-evidence' : 'discovery-result').first()
    ).toBeAttached({ timeout: FIRST_RESULTS_MS });
  await check(page, path, info, phone);
}

test.beforeAll(async () => {
  await ensurePerson(CURATOR);
  slug = await ensurePerson('demo');
  item = (await demo.explore(slug, { since: 'all' })).json.items[0]!.id;
  expect((await demo.call('POST', `/workspaces/${slug}/notes/${item}/tags`, { tag: 'priority' })).status).toBe(200);
  expect((await demo.call('POST', `/workspaces/${slug}/notes/${item}`, { text: 'Ask about the second dose.' })).status).toBe(201);
  program = (await demo.get<{ id: string }[]>(`/workspaces/${slug}/programs`))[0]!.id;
  subject = (await demo.subjects(slug, { q: 'AZD0000' })).items[0]!.id;
  drug = (await demo.subjects(slug, { q: 'EYDENZELT', kind: 'Intervention' })).items[0]!.id;
});

for (const { name, viewport } of WIDTHS) {
  const phone = name === 'phone';

  test(`every page passes axe at ${name} width${phone ? ', without scrolling sideways' : ''}`, async ({
    browser,
  }, info) => {
    test.setTimeout(600_000);
    const { context, page } = await signIn(browser, 'demo', { context: { viewport } });
    const w = `/w/${slug}`;
    for (const path of [
      `${w}/explore`,
      ...LENSES.map((lens) => `${w}/explore?lens=${lens}`),
      `${w}/explore?item=${item}`,
      `${w}/d/${item}`,
      `${w}/c/AZN`,
      `${w}/s/${subject}`,
      `${w}/s/${drug}`,
      `${w}/d/ctg-nct04184622`,
      `${w}/compare?records=ctg-nct04184622,ctg-nct03574597,ctg-nct02578680`,
      `${w}/funding?q=immunological`,
      `${w}/quarter`,
      `${w}/nearby?place=29.7633,-95.3633&within=250`,
      `${w}/calendar`,
      `${w}/calendar?list=stopped`,
      `${w}/calendar?list=fda`,
      `${w}/today`,
      `${w}/programs`,
      `${w}/programs/${program}`,
      `${w}/new`,
      `${w}/views`,
      `${w}/notes`,
      `${w}/settings`,
      `${w}/settings/briefings`,
      `${w}/settings/export`,
      `${w}/catalogs`,
      '/settings',
      '/settings/api-keys',
      '/connect',
    ])
      await visit(page, path, info, phone);

    // Explore's domains and kinds, open.
    await visit(page, `${w}/explore`, info, phone);
    if (phone) {
      await page.getByRole('button', { name: /choose a view/i }).click();
      await check(page, 'Explore with the view picker open', info, phone);
      await page.getByRole('button', { name: 'Filters', exact: true }).click();
    } else {
      await page.getByRole('button', { name: /^More filters/ }).click();
    }
    await expect(page.locator('.domain-filters').first()).toBeVisible();
    await check(page, 'Explore with its filters open', info, phone);

    // The journey of a link, and one being made from it.
    const journey = JSON.stringify({ title: 'In class', stops: [['The heart', 'Who pays?', 'structure=heart'], ['On the map', '', 'lens=globe']] });
    await page.goto(`${APP}/explore#journey=${Buffer.from(journey).toString('base64url')}`);
    await expect(page.getByRole('heading', { name: 'In class' })).toBeVisible();
    await check(page, 'Explore with a shared journey', info, phone);
    await page.getByRole('button', { name: 'Make your own from it' }).click();
    await expect(page.getByLabel('What to look for')).toBeVisible();
    await check(page, 'Explore with a journey being made', info, phone);

    // Ask on a development's page, with its Model menu (the stack offers two models).
    await page.goto(`${APP}${w}/d/${item}`);
    await page.getByTestId('ask-open').first().click();
    const ask = page.getByTestId('ask-panel');
    await expect(ask.getByLabel('Model')).toBeVisible();
    await check(page, 'Ask with its Model menu', info, phone);
    await page.keyboard.press('Escape');
    await expect(ask).toBeHidden();

    // A Catalogs entry and the Suggest a tool dialog.
    await visit(page, `${w}/catalogs`, info, phone);
    await page.getByRole('button', { name: /^View details for / }).first().click();
    await expect(page.locator('app-catalog-item-detail')).toBeVisible();
    await check(page, 'a Catalogs entry', info, phone);
    await page.getByRole('button', { name: 'Suggest a tool' }).first().click();
    const dialog = page.getByRole('dialog', { name: 'Suggest a tool' });
    await expect(dialog).toBeVisible();
    await check(page, 'the Suggest a tool dialog', info, phone);
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();

    // New's Get alerts, open.
    await visit(page, `${w}/new`, info, phone);
    await page.getByRole('button', { name: 'Set up alerts' }).click();
    await expect(page.getByRole('button', { name: 'Make a feed of New' })).toBeVisible();
    await check(page, 'New with Get alerts open', info, phone);

    // The search box, with results.
    await page.getByTestId('open-palette').first().click();
    await page.getByTestId('palette-input').fill('study');
    await expect(page.getByTestId('palette-option').first()).toBeVisible();
    await expect(page.getByTestId('command-palette').getByRole('group', { name: 'Records' })).toBeVisible();
    await check(page, 'the search box with results', info, phone);
    await page.keyboard.press('Escape');

    // The user menu, open.
    await page.getByTestId('user-menu').first().click();
    await expect(page.getByRole('menu').first()).toBeVisible();
    await check(page, 'the user menu', info, phone);
    await context.close();
  });
}

test('Curation and the sign-in page pass axe', async ({ browser }, info) => {
  test.setTimeout(300_000);
  const { context, page } = await signIn(browser, CURATOR, { path: '/curation' });
  await visit(page, '/curation', info, false);
  await visit(page, '/curation/names', info, false);
  await context.close();

  const anonymous = await browser.newContext({ viewport: { width: 1280, height: 900 } });
  const signedOut = await anonymous.newPage();
  await signedOut.goto(`${APP}/signin`);
  await expect(signedOut.getByTestId('sign-in').first()).toBeVisible();
  await check(signedOut, '/signin', info, false);
  await anonymous.close();
});

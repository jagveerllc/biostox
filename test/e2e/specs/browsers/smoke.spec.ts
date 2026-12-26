// Firefox and WebKit (`npm run test:browsers`). The full scenarios run in Chromium; this
// checks what leans on the browser: sign-in through Accounts, Explore's results and URL state, a record's page, the
// Sources drawer (a modal dialog: focus moves in, Escape closes it and focus returns) and Catalogs.
import { expect, test } from '@playwright/test';
import { ensurePerson } from '../../lib/accounts.ts';
import { APP, FIRST_RESULTS_MS } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

let slug = '';

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
});

test('Explore: signed in, results, and a lens switch that Back undoes', async ({ browser }) => {
  const { page } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` });
  await expect(page.getByTestId('discovery-result').first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
  const network = page.locator('#discovery-views').getByRole('button', { name: /^Network, \d+ results?$/ });
  await network.click();
  await expect(network).toHaveAttribute('aria-pressed', 'true');
  await expect.poll(() => new URL(page.url()).searchParams.get('lens')).toBe('network');
  await page.goBack();
  await expect.poll(() => new URL(page.url()).searchParams.get('lens')).toBeNull();
  await expect(network).toHaveAttribute('aria-pressed', 'false');
});

test('Catalogs lists the directory', async ({ browser }) => {
  const { page } = await signIn(browser, 'demo', { path: `/w/${slug}/catalogs` });
  await expect(page.locator('button.catalog-card')).toHaveCount(6);
  await expect(page.locator('article.item-card').first()).toBeVisible();
});

test('a record’s own page, and the Sources drawer opening and closing from the keyboard', async ({ browser }) => {
  const { page } = await signIn(browser, 'demo', { path: `/w/${slug}/d/ctg-nct09990001` });
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toHaveText('E2E Stub Study of AZD0000 in Chronic Heart Failure', {
    timeout: FIRST_RESULTS_MS,
  });
  await expect(record.getByRole('region', { name: 'Record facts' })).toContainText('Phase 2');

  await page.goto(`${APP}/w/${slug}/explore`);
  const freshness = page.getByTestId('freshness');
  await expect(freshness).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await freshness.focus();
  await page.keyboard.press('Enter');
  const drawer = page.getByRole('dialog', { name: 'Sources' });
  await expect(drawer.getByTestId('source').first()).toBeVisible();
  await expect(drawer).toContainText('ClinicalTrials.gov');
  await page.keyboard.press('Escape');
  await expect(drawer).toBeHidden();
  await expect(freshness).toBeFocused();
});

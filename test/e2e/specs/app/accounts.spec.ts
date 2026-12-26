// What the app does with the teams, roles and plans in Accounts, and with signing out. The shared packages test the rest
// of the frame.
import { expect, test, type Page } from '@playwright/test';
import { changePlan, ensurePerson, newTeam, type Team } from '../../lib/accounts.ts';
import { Api, type Problem } from '../../lib/api.ts';
import { APP, FIRST_RESULTS_MS, OUT } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

const demo = new Api('demo');
let team: Team;
let without: Team;
let page: Page;

test.beforeAll(async () => {
  team = await newTeam('Acme Bio', { demo: 'viewer' });
  without = await newTeam('Another App', { demo: 'member' });
  await changePlan(without, { included: false });
});

test('a Viewer opens a team from the workspace menu, on Today', async ({ browser }) => {
  expect((await demo.workspaces()).find((w) => w.slug === team.slug)).toMatchObject({
    name: team.name,
    kind: 'Team',
    role: 'Viewer',
    entitlements: { included: true },
  });
  ({ page } = await signIn(browser, 'demo', { path: '/connect' }));
  await page.getByTestId('workspace-switcher').click();
  await page.getByTestId(`switch-${team.slug}`).click();
  await expect(page).toHaveURL(new RegExp(`/w/${team.slug}/today$`));
  await page.getByRole('navigation', { name: 'Main' }).filter({ visible: true }).getByRole('link', { name: 'Explore' }).click();
  await expect(page.getByTestId('discovery-result').first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await page.screenshot({ path: OUT + 'accounts-team-explore.png' });
});

test('a workspace whose plan leaves Biostox out says so, and its API answers 403 product-not-included', async () => {
  await page.goto(`${APP}/w/${without.slug}/explore`);
  await expect(page.getByTestId('not-included')).toContainText("doesn't include Biostox");
  const refused = await demo.call<Problem>('GET', `/workspaces/${without.slug}/explore/sources`);
  expect(refused.status).toBe(403);
  expect(refused.json.type).toBe('product-not-included');
  expect((await demo.catalogs(without.slug)).status).toBe(403);
});

test('signing out in one tab signs out the others', async () => {
  const slug = await ensurePerson('demo');
  await page.goto(`${APP}/w/${slug}/catalogs`);
  const other = await page.context().newPage();
  await other.goto(`${APP}/connect`);
  await other.getByTestId('user-menu').click();
  await other.getByTestId('sign-out').click();
  await expect(other).toHaveURL(/\/signin/);
  await page.goto(`${APP}/w/${slug}/catalogs`);
  await expect(page).toHaveURL(/\/signin/);
  await page.context().close();
});

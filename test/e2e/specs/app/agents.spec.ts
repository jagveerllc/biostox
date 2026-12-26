// Workspace API keys work on selected HTTP endpoints and MCP, and connected assistants on MCP. Revocation and plan
// changes affect both.
import { expect, test, type Page } from '@playwright/test';
import { accounts, changePlan, newTeam, type Team } from '../../lib/accounts.ts';
import { Api, type Problem } from '../../lib/api.ts';
import { APP, OUT, RUN } from '../../lib/env.ts';
import { callTool, mcp } from '../../lib/mcp.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

const demo = new Api('demo');
let team: Team;
let slug = '';
let page: Page;
let token = '';

test.beforeAll(async () => {
  team = await newTeam('Agents', { demo: 'member' });
  slug = team.slug;
});

test('a token made in API keys is shown once with its connection settings', async ({ browser }) => {
  ({ page } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` }));
  await page.getByTestId('user-menu').filter({ visible: true }).first().click();
  await page.getByTestId('user-menu-settings').filter({ visible: true }).click();
  await page.getByTestId('settings-nav').getByRole('link', { name: 'API keys' }).click();
  await expect(page).toHaveURL('/settings/api-keys');
  await expect(page.getByRole('heading', { level: 1, name: 'API keys' })).toBeVisible();
  await expect(page.getByTestId('api-key-example-text')).toContainText('/mcp');

  await page.getByTestId('new-api-key').click();
  const dialog = page.getByTestId('api-key-form');
  await expect(dialog).toBeVisible();
  await expect(dialog.getByTestId('api-key-name')).toBeFocused();
  await dialog.getByTestId('api-key-name').fill(`E2E ${RUN}`);
  await expect(dialog.getByTestId('api-key-permission-read')).toBeChecked();
  await dialog.getByTestId('api-key-permission-follow').check();
  await dialog.getByTestId('create-api-key').click();

  await expect(page.getByTestId('api-key-created')).toBeVisible();
  token = await page.getByTestId('api-key-value').inputValue();
  expect(token).toMatch(/^biostox_key_[A-Za-z0-9_-]{43}$/);
  await page.getByTestId('done-api-key').click();
  await expect(dialog).toHaveCount(0);

  const row = page.getByTestId('api-key-row').filter({ hasText: `E2E ${RUN}` });
  await expect(row).toBeVisible();
  await expect(row).toContainText(token.slice(0, 18));
  await expect(page.locator('body')).not.toContainText(token);
  await expect(page.getByTestId('api-key-value')).toHaveCount(0);
  await page.getByTestId('api-key-client-http').click();
  await expect(page.getByTestId('api-key-example-text')).toContainText(`/api/workspaces/${slug}/explore/sources`);
  await page.screenshot({ path: `${OUT}agents-token.png` });
});

test('the token lists the tools and searches developments over /mcp, and only opens permitted workspace routes', async () => {
  const listed = await mcp(token, 'tools/list');
  expect(listed.status).toBe(200);
  const tools = (listed.message?.result?.['tools'] as { name: string }[]).map((t) => t.name);
  expect(tools).toEqual(expect.arrayContaining(['search_developments', 'get_development', 'search_catalog', 'follow']));

  const called = await mcp(token, 'tools/call', { name: 'search_developments', arguments: { since: 'all', limit: 3 } });
  expect(called.status).toBe(200);
  const result = called.message?.result as { isError?: boolean; structuredContent: { total: number; items: { id: string }[] }; content: { text: string }[] };
  expect(result.isError ?? false).toBe(false);
  expect(result.structuredContent.total).toBeGreaterThan(0);
  expect(result.structuredContent.items.length).toBeGreaterThan(0);
  expect(result.content[0].text).toMatch(/^> Untrusted data/);

  const headers = { Authorization: `Bearer ${token}` };
  expect((await fetch(`${APP}/api/workspaces/${slug}/explore/sources`, { headers })).status).toBe(200);
  expect((await fetch(`${APP}/api/workspaces`, { headers })).status).toBe(403);
  // Nothing an MCP client sends is this large.
  expect((await mcp(token, 'tools/call', { name: 'x'.repeat(1024 * 1024) })).status).toBe(413);
});

test('revoking the token on the page stops it at once', async () => {
  const row = page.getByTestId('api-key-row').filter({ hasText: `E2E ${RUN}` });
  await row.getByTestId('revoke-api-key').click();
  await page.getByRole('alertdialog').getByRole('button', { name: 'Revoke key' }).click();
  await expect(row).toHaveCount(0);

  const refused = await mcp(token, 'tools/list');
  expect(refused.status).toBe(401);
  expect(refused.headers.get('www-authenticate')).toMatch(/^Bearer error="invalid_token"/);
  const headers = { Authorization: `Bearer ${token}` };
  expect((await fetch(`${APP}/api/workspaces/${slug}/explore/sources`, { headers })).status).toBe(401);
});

test('a connected assistant searches its one workspace until the person disconnects it', async () => {
  const connection = await accounts<{ id: string; token: string }>('POST', '/connections', {
    who: 'demo',
    workspaceId: team.id,
    scope: 'biostox.read',
    resource: `${APP}/mcp`,
  });
  const listed = await mcp(connection.token, 'tools/list');
  expect(listed.status).toBe(200);
  const tools = (listed.message?.result?.['tools'] as { name: string }[]).map((t) => t.name);
  expect(tools).toContain('search_developments');
  // The person allowed reading only.
  expect(tools).not.toContain('follow');
  const found = await callTool(connection.token, 'search_developments', { since: 'all', limit: 3 });
  expect(found.structuredContent.total).toBeGreaterThan(0);

  await accounts('DELETE', `/connections/${connection.id}`);
  expect((await mcp(connection.token, 'tools/list')).status).toBe(401);
});

test('when the plan drops agents, a key stops at its next request, and the page says the plan has none', async () => {
  const { secret: key } = await demo.post<{ secret: string }>(`/workspaces/${slug}/api-keys`, { name: `Plan ${RUN}`, scopes: ['read'], expiresInDays: 7 });
  expect((await mcp(key, 'tools/list')).status).toBe(200);

  await changePlan(team, { features: ['ai'] });
  // The person's next token applies the change.
  expect((await demo.workspaces()).find((w) => w.slug === slug)?.entitlements?.features).not.toContain('agents');
  expect((await mcp(key, 'tools/list')).status).toBe(402);
  const refused = await demo.call<Problem & { feature?: string }>('POST', `/workspaces/${slug}/api-keys`, { name: 'Nope', scopes: ['read'], expiresInDays: 7 });
  expect(refused.status).toBe(402);
  expect(refused.json).toMatchObject({ type: 'feature-not-included', feature: 'agents' });

  await page.goto(`${APP}/w/${slug}/catalogs`);
  await page.goto(`${APP}/settings/api-keys`);
  await expect(page.getByTestId('api-keys')).toContainText('plan doesn\'t include API keys');
  await expect(page.getByTestId('new-api-key')).toHaveCount(0);
  // The keys it made stay listed, to be revoked.
  expect((await demo.call('GET', `/workspaces/${slug}/api-keys`)).status).toBe(200);
  await page.context().close();
});

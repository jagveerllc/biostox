// Today and Programs. Today is a private briefing and the first page of a workspace; someone who follows nothing yet
// pastes a list there. A deep link still opens what it names. Programs lists the reviewed collection, filters it and opens one program's evidence timeline.
import { expect, test } from '@playwright/test';
import { ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

type Program = { id: string; name: string; category: string; evidenceCount: number };

const demo = new Api('demo');
let slug = '';
let programs: Program[] = [];

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
  programs = await demo.get<Program[]>(`/workspaces/${slug}/programs`);
});

test('Today opens first and takes a list of what to follow, and deep links still open what they name', async ({ browser }) => {
  for (const follow of await demo.get<{ id: string }[]>(`/workspaces/${slug}/follows`)) await demo.ok('DELETE', `/workspaces/${slug}/follows/${follow.id}`);
  const { context, page } = await signIn(browser, 'demo', { path: `/w/${slug}` });
  await expect(page).toHaveURL(new RegExp(`/w/${slug}/today$`));
  await expect(page.getByRole('heading', { level: 1, name: 'Today' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Choose what to follow' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'From your follows' })).toBeHidden();
  await expect(page.getByRole('heading', { name: 'Research activity' })).toBeVisible();

  await page.getByLabel('Companies, drugs, conditions or trial numbers').fill('AZN, heart\nRegeneron Pharma');
  await page.getByTestId('follow-names-submit').click();
  const result = page.getByTestId('follow-result');
  await expect(result).toContainText('AZN');
  await expect(result).toContainText('Heart');
  await result.getByRole('button', { name: /^Follow REGN/ }).click();
  await expect(result.getByRole('button', { name: /REGN/ })).toHaveAttribute('aria-pressed', 'true');
  const follows = await demo.get<{ targetId: string }[]>(`/workspaces/${slug}/follows`);
  expect(follows.map((f) => f.targetId).sort()).toEqual(['AZN', 'REGN', 'heart']);
  await page.getByTestId('follow-setup-done').click();
  await expect(page.getByRole('heading', { name: 'Choose what to follow' })).toBeHidden();
  await expect(page.getByRole('heading', { name: 'From your follows' })).toBeVisible();

  await page.goto(`${APP}/w/${slug}/explore?lens=globe`);
  await expect(page).toHaveURL(new RegExp(`/w/${slug}/explore\\?lens=globe`));
  // Leave the workspace as it was for the other specs.
  for (const follow of await demo.get<{ id: string }[]>(`/workspaces/${slug}/follows`)) await demo.ok('DELETE', `/workspaces/${slug}/follows/${follow.id}`);
  await context.close();
});

test('Programs lists the reviewed collection, filters it and opens a timeline', async ({ browser }) => {
  expect(programs.length).toBeGreaterThan(0);
  const first = programs[0]!;
  const { context, page } = await signIn(browser, 'demo', { path: `/w/${slug}/programs` });
  await expect(page.getByRole('heading', { level: 1, name: 'Programs' })).toBeVisible();
  const count = page.getByRole('status').filter({ hasText: ' of ' });
  await expect(count).toHaveText(`${programs.length} of ${programs.length}`);

  await page.getByRole('searchbox', { name: 'Search programs' }).fill(first.name);
  await expect(page.locator('.directory li a').first()).toContainText(first.name);
  await page.getByRole('searchbox', { name: 'Search programs' }).fill('no program has this name');
  await expect(page.getByText('No programs match this selection.')).toBeVisible();
  await page.getByRole('button', { name: 'Clear filters' }).click();
  await expect(count).toHaveText(`${programs.length} of ${programs.length}`);

  await page.locator('.directory li a').filter({ hasText: first.name }).first().click();
  await expect(page).toHaveURL(new RegExp(`/w/${slug}/programs/${first.id}$`));
  await expect(page.getByRole('heading', { level: 1, name: first.name })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Evidence timeline' })).toBeVisible();
  await context.close();
});

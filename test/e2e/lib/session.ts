// Browser sessions: one context per person, signed in on Accounts' own page, so the access token lists the person's
// workspaces as they are now.
import { expect, type Browser, type BrowserContext, type BrowserContextOptions, type Page } from '@playwright/test';
import { ACCOUNTS, APP } from './env.ts';

export type Session = { context: BrowserContext; page: Page };

/** Signs in from the app's sign-in page. */
export async function signInOnForm(page: Page, username: string): Promise<void> {
  await page.getByTestId('sign-in').filter({ visible: true }).first().click();
  await page.waitForURL((url) => url.href.startsWith(ACCOUNTS));
  await page.getByLabel('Username').fill(username);
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
}

/** A new browser context signed in as `username`, on the app's home page (or `path`). */
export async function signIn(
  browser: Browser,
  username: string,
  options: { path?: string; context?: BrowserContextOptions } = {}
): Promise<Session> {
  const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, ...options.context });
  const page = await context.newPage();
  await page.goto(APP + (options.path ?? '/'));
  await signInOnForm(page, username);
  await page.waitForURL((url) => url.href.startsWith(APP) && !url.pathname.startsWith('/auth/'), { timeout: 30_000 });
  await expect(page.getByTestId('user-menu').first()).toBeAttached({ timeout: 30_000 });
  return { context, page };
}

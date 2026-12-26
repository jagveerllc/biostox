// Playwright's test with a page already signed in as demo, for the suites about what a page looks like.
import { expect, test as base } from '@playwright/test';
import { signInOnForm } from './session.ts';

export const test = base.extend({
  page: async ({ page }, use) => {
    // This page, because it loads no 3D view.
    await page.goto('/connect');
    await signInOnForm(page, 'demo');
    await expect(page.getByTestId('user-menu').first()).toBeAttached({ timeout: 30_000 });
    await use(page);
  },
});
export { expect };

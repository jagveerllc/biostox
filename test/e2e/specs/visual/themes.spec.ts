// Every kind of page is readable in the light and the dark theme: axe on each (contrast above all). CI runs it
// with the lenses' screenshots; specs/app/a11y.spec.ts covers the open states.
import type { Page } from '@playwright/test';
import { CURATOR, ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { audit } from '../../lib/axe.ts';
import { APP } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';
import { expect, test } from '../../lib/signed-in.ts';

for (const theme of ['light', 'dark']) {
  test(`every page is readable in the ${theme} theme`, async ({ browser, page }, info) => {
    test.skip(info.project.name === 'visual-mobile', 'the desktop run ends with the phone layout');
    const demo = new Api('demo');
    const slug = await ensurePerson('demo');
    const base = `/w/${slug}`;
    const { items } = (await demo.explore(slug, { limit: 1 })).json;
    const [subject] = (await demo.subjects(slug, { q: 'AZD0000' })).items;
    const [program] = await demo.get<{ id: string }[]>(`/workspaces/${slug}/programs`);
    await page.addInitScript((value) => localStorage.setItem('theme.biostox', value), theme);
    const check = async (page: Page, path: string) => {
      await page.goto(APP + path);
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme);
      await expect(page.locator('h1').first()).toBeAttached();
      await audit(page, `${theme} ${path}`, info);
    };

    for (const path of [
      '/explore',
      '/explore?lens=markets',
      '/explore?lens=network',
      `/explore?lens=globe&item=${items[0]!.id}`,
      `/d/${items[0]!.id}`,
      '/c/PFE',
      `/s/${subject!.id}`,
      '/today',
      '/new',
      '/calendar',
      '/programs',
      `/programs/${program!.id}`,
      '/compare?records=ctg-nct04184622,ctg-nct03574597,ctg-nct02578680',
      '/funding?q=immunological',
      '/quarter',
      '/nearby?place=29.7633,-95.3633&within=250',
      '/views',
      '/notes',
      '/settings',
      '/settings/briefings',
      '/settings/export',
      '/catalogs',
    ])
      await check(page, base + path);
    await check(page, '/settings');
    await check(page, '/settings/api-keys');
    await check(page, '/connect');

    await ensurePerson(CURATOR);
    const curator = await signIn(browser, CURATOR, { path: '/connect' });
    await curator.page.addInitScript((value) => localStorage.setItem('theme.biostox', value), theme);
    await check(curator.page, '/curation');
    await check(curator.page, '/curation/names');
    await curator.context.close();

    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(`${base}/explore?lens=markets`);
    await expect(page.locator('h1').first()).toBeAttached();
    await audit(page, `${theme} phone`, info);
  });
}

import type { Page } from '@playwright/test';
import { expect, test } from '../../lib/signed-in.ts';

async function withoutWebGL(page: Page) {
  await page.addInitScript(() => {
    const getContext = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, type: string, options?: unknown) {
      return type.startsWith('webgl') ? null : getContext.call(this, type, options);
    } as typeof getContext;
  });
}

test('workspace notices leave the Explore dock tappable in both orientations', async ({ page }, info) => {
  test.skip(!info.project.use.isMobile, 'Phone layout');
  for (const [width, height] of [[320, 640], [390, 844], [844, 390]]) {
    await page.setViewportSize({ width, height });
    await page.goto('/w/removed-team/explore');
    const notice = page.locator('.toast').filter({ hasText: 'That workspace was not found' });
    // The page of an unknown workspace is Today, with the notice. Going on to Explore keeps it, and the focus holds it
    // open even if the model takes time to render on a CI worker.
    await expect(notice).toBeVisible();
    await page.getByTestId('app-menu').tap();
    await page.getByRole('navigation').getByRole('link', { name: 'Explore', exact: true }).tap();
    await notice.getByRole('button', { name: 'Dismiss' }).focus();
    const results = page.locator('.mobile-results');
    await expect(results).toBeInViewport();
    const zoom = page.getByRole('button', { name: 'Zoom in', exact: true });
    await expect(zoom).toBeVisible();
    await expect(notice).toBeVisible();
    const bounds = (await notice.boundingBox())!;
    expect(bounds.y + bounds.height).toBeLessThan((await results.boundingBox())!.y);
    if (height > width) {
      expect(bounds.y + bounds.height).toBeLessThan((await zoom.boundingBox())!.y);
    } else {
      const edge = await page.locator('.model-lens canvas').evaluate((canvas) => {
        const { left, right } = canvas.getBoundingClientRect();
        return [left + 12, right - 12].map((x) => document.elementFromPoint(x, innerHeight / 2) === canvas.parentElement);
      });
      expect(edge).toEqual([true, true]);
    }
    await results.tap();
    await expect(page.locator('#discovery-results')).toBeFocused();
  }
});

test('mobile navigation closes when opening the switcher or rotating', async ({ page }, info) => {
  test.skip(!info.project.use.isMobile, 'Phone layout');
  await withoutWebGL(page);
  await page.goto('/explore');
  const menu = page.getByTestId('app-menu');
  const switcher = page.getByTestId('workspace-switcher');
  await menu.tap();
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  await switcher.tap();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await expect(switcher).toHaveAttribute('aria-expanded', 'true');
  await page.setViewportSize({ width: 844, height: 390 });
  await expect(switcher).toHaveAttribute('aria-expanded', 'false');
  await menu.tap();
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
});

test('Body and Cell keep working as labelled diagrams without 3D', async ({ page }) => {
  await withoutWebGL(page);
  await page.goto('/explore');
  const diagram = page.locator('.scene-labels.diagram');
  await expect.poll(() => diagram.locator('img').evaluate((image) => image instanceof HTMLImageElement ? image.naturalWidth : 0)).toBeGreaterThan(0);
  await expect(diagram.getByRole('button')).toHaveCount(14);
  await diagram.getByRole('button', { name: 'Heart' }).click();
  await expect(page).toHaveURL(/structure=heart/);
  await expect(diagram.getByRole('button', { name: 'Heart' })).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('group', { name: 'Reference body' }).getByRole('button', { name: 'Male', exact: true }).click();
  await expect(diagram.getByRole('button')).toHaveCount(13);
  await expect(diagram.getByRole('button', { name: 'Prostate' })).toBeVisible();
  await page.goto('/explore?lens=cell&structure=cell-genome');
  await expect(page).toHaveURL(/\/w\/[^/]+\/explore\?lens=cell&structure=cell-genome$/);
  await expect.poll(() => diagram.locator('img').evaluate((image) => image instanceof HTMLImageElement ? image.naturalWidth : 0)).toBeGreaterThan(0);
  await expect(diagram.getByRole('button')).toHaveCount(5);
  await expect(diagram.getByRole('button', { name: /Nucleus/ })).toHaveAttribute('aria-pressed', 'true');
  await diagram.getByRole('button', { name: 'Mitochondria' }).click();
  await expect(page).toHaveURL(/structure=cell-energy/);
  await expect(page.locator('.view-controls')).toBeHidden();
  await expect(page.locator('.mobile-dock [data-toggle=controls]')).toBeHidden();
});

test('a study opens and returns to the originating card at the same offset', async ({ page }, info) => {
  const phone = info.project.use.isMobile;
  await page.goto('/explore?lens=globe&q=cancer');
  if (phone) {
    await page.locator('.mobile-results').tap();
    // The panel takes focus and scrolls to its start after rendering.
    await expect(page.locator('#discovery-results')).toBeFocused();
  }
  const card = page.locator('.result-open').nth(4);
  await card.evaluate((el) => el.scrollIntoView({ block: 'center' }));
  await expect(card).toBeInViewport({ ratio: 1 });
  const y = (await card.boundingBox())!.y;
  const title = await card.innerText();
  await card.click();
  await expect(page.locator('.evidence-detail h2')).toHaveText(title);
  await page.locator('.detail-actions .back').click();
  await expect(card).toBeFocused();
  await expect.poll(async () => Math.abs((await card.boundingBox())!.y - y)).toBeLessThan(2);
  await card.click();
  await expect(page.locator('.evidence-detail h2')).toHaveText(title);
  await page.goBack();
  await expect(card).toBeFocused();
  await expect.poll(async () => Math.abs((await card.boundingBox())!.y - y)).toBeLessThan(2);
  await page.goForward();
  await expect(page.locator('.evidence-detail h2')).toHaveText(title);
  await page.goBack();
  await expect(card).toBeFocused();
  await expect.poll(async () => Math.abs((await card.boundingBox())!.y - y)).toBeLessThan(2);
});

test('a long title leaves room for the visual and dismissal at 320px', async ({ page }, info) => {
  test.skip(!info.project.use.isMobile, 'Phone layout');
  await page.setViewportSize({ width: 320, height: 640 });
  await page.goto('/explore?structure=brain');
  await page.locator('.mobile-results').tap();
  const study = page.locator('.result-open').filter({ hasText: /.{60,}/ }).first();
  const title = await study.innerText();
  await study.tap();
  await expect(page.locator('.evidence-detail h2')).toHaveText(title);
  await page.locator('.mobile-jump').tap();
  await page.locator('.mobile-lenses').tap();
  await page.getByRole('button', { name: /^Cell,/ }).tap();
  const banner = page.locator('.item-continuity');
  await expect(banner.getByRole('button', { name: 'Close selected record' })).toBeInViewport();
  await expect(banner.locator('strong')).toHaveText(title);
  expect((await banner.boundingBox())!.height).toBeLessThan(145);
  await expect(page.locator('.model-lens .bx-stage')).toBeInViewport({ ratio: 0.8 });
  await banner.getByRole('button', { name: 'Close selected record' }).tap();
  await expect(banner).toBeHidden();
});

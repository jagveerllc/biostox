import type { Locator } from '@playwright/test';
import { expect, test } from '../../lib/signed-in.ts';

const lenses = [
  'body', 'cell', 'ecosystem', 'production', 'industry', 'consumer', 'laboratory',
  'globe', 'network', 'markets',
] as const;

// A sized WebGL canvas can still be entirely blank. Inspect a composited frame
// on a black backing, with labels, gradients and controls excluded. Reading the
// WebGL buffer between frames instead would require preserveDrawingBuffer.
async function paintedFraction(canvas: Locator): Promise<number> {
  const frame = await canvas.screenshot({
    style: `
      .scene-host canvas, .globe-canvas canvas { background: black !important; }
      .bx-stage > :not(.scene-host), .globe-frame > :not(.globe-canvas) { visibility: hidden !important; }
    `,
  });
  return canvas.page().evaluate(async (png) => {
    const bytes = Uint8Array.from(atob(png), (char) => char.charCodeAt(0));
    const image = await createImageBitmap(new Blob([bytes], { type: 'image/png' }));
    const sample = new OffscreenCanvas(160, 120);
    const ctx = sample.getContext('2d')!;
    ctx.drawImage(image, 0, 0, sample.width, sample.height);
    image.close();
    const pixels = ctx.getImageData(0, 0, sample.width, sample.height).data;
    let painted = 0;
    for (let i = 0; i < pixels.length; i += 4) {
      if (Math.max(pixels[i], pixels[i + 1], pixels[i + 2]) > 32) painted++;
    }
    return painted / (sample.width * sample.height);
  }, frame.toString('base64'));
}

test('the bundled collection renders in all ten lenses', async ({ page }, info) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  await page.goto('/explore?lens=body');
  for (const lens of lenses) {
    await test.step(lens, async () => {
      const picker = page.locator('#discovery-views');
      const toggle = page.getByRole('button', { name: /choose a view/i });
      const phone = info.project.use.isMobile;
      if (lens !== 'body') {
        if (phone) await toggle.click();
        await picker.getByRole('button', { name: new RegExp('^' + lens + ',', 'i') }).click();
      }
      await expect(picker.locator('[aria-pressed=true]')).toHaveAttribute('aria-label', new RegExp('^' + lens + ',', 'i'));
      if (phone) {
        await expect(picker).toBeHidden();
        await expect(toggle).toHaveAccessibleName(new RegExp('^' + lens + ',', 'i'));
        await expect(page.locator('#discovery-results')).toBeHidden();
        await expect(page.locator('.mobile-results')).toBeInViewport();
      }
      const stage = page.locator('.visual-stage');
      if (lens === 'markets' || lens === 'network') {
        const cards = stage.locator(lens === 'markets' ? '.market-card' : '.subject-card');
        await expect(cards.first()).toBeVisible();
        await expect(cards.first()).toContainText(/\w{3}/);
      } else {
        const canvas = stage.locator(lens === 'globe' ? '.globe-canvas canvas' : '.scene-host canvas');
        await expect(canvas).toBeVisible();
        if (lens === 'globe') {
          await expect(stage.locator('#globe-site option').nth(1)).toBeAttached();
        }
        await expect.poll(() => paintedFraction(canvas), {
          message: 'Expected rendered geometry in ' + lens,
        }).toBeGreaterThan(lens === 'body' ? 0.005 : 0.035);
      }
      await expect(stage.getByText('3D view unavailable')).toHaveCount(0);
      expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(1);
      if (phone) await page.evaluate(() => window.scrollTo(0, 0));
      else await stage.evaluate((element) => {
        element.style.scrollMarginTop = '66px';
        element.scrollIntoView({ block: 'start' });
      });
      await page.screenshot({ path: info.outputPath(info.project.name + '-' + lens + '.png') });
    });
  }
  expect(errors).toEqual([]);
});

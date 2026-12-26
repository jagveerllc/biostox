// One accessibility check for every suite: axe with the WCAG 2.2 AA and best-practice rules.
import { AxeBuilder } from '@axe-core/playwright';
import { expect, type Page, type TestInfo } from '@playwright/test';

const TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'];
const BLOCKING = ['serious', 'critical'];

/** Runs axe on the page as it is now; serious or critical violations fail the test softly. */
export async function audit(page: Page, label: string, info: TestInfo): Promise<void> {
  // Let loading states finish (a lens's model, a list), then transitions and fades (bounded: a spinner never ends).
  await page
    .waitForFunction(() => !document.querySelector('[aria-busy="true"], .bx-spinner'), undefined, { timeout: 30_000 })
    .catch(() => undefined);
  await page.evaluate(() =>
    Promise.race([
      Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined))),
      new Promise((resolve) => setTimeout(resolve, 1_500)),
    ])
  );
  const { violations } = await new AxeBuilder({ page })
    .options({ rules: { 'label-content-name-mismatch': { enabled: true } } })
    .withTags(TAGS)
    .analyze();
  if (violations.length)
    await info.attach(`axe ${label}`, {
      body: JSON.stringify(
        violations.map((v) => ({ id: v.id, impact: v.impact, help: v.help, nodes: v.nodes.map((n) => n.target) })),
        null,
        2
      ),
      contentType: 'application/json',
    });
  const blocking = violations
    .filter((v) => BLOCKING.includes(v.impact ?? ''))
    .map((v) => `${v.impact} ${v.id}: ${v.help} at ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`);
  expect.soft(blocking, label).toEqual([]);
}

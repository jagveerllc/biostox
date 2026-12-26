import { readFile } from 'node:fs/promises';
import { expect, test, type Page } from '@playwright/test';

const widget = new URL('../../../../backend/Biostox.Api/Mcp/Research.html', import.meta.url);
/** The server fills `__APP_ORIGIN__` with `App:PublicUrl`; record links outside it get no button. */
const appOrigin = 'https://bio.example.com';

async function render(page: Page, toolOutput: unknown) {
  await page.evaluate(output => {
    window.dispatchEvent(new CustomEvent('openai:set_globals', { detail: { globals: { toolOutput: output } } }));
  }, toolOutput);
}

test('research cards distinguish reporting periods and preserve subject names and study links', async ({ page }) => {
  await page.setContent((await readFile(widget, 'utf8')).replace('__APP_ORIGIN__', appOrigin));
  const end = '2026-09-30';
  await render(page, {
    companies: ['AX', 'BY'].map((symbol, index) => ({
      symbol, studyCount: 2, upcomingCount: 1,
      latest: [
        { metric: 'research', value: 1000000, currency: 'USD', start: index ? '2026-07-01' : '2026-01-01', end },
        { metric: 'cash', value: 100, currency: 'USD', start: null, end },
      ],
    })),
    mixedPeriods: true,
  });
  await expect(page.getByText('Reporting periods differ.', { exact: false })).toBeVisible();
  await expect(page.getByText('2026-07-01 – 2026-09-30', { exact: false })).toBeVisible();
  await expect(page.getByText('2026-01-01 – 2026-09-30', { exact: false })).toBeVisible();
  await expect(page.getByText('As of 2026-09-30', { exact: false })).toHaveCount(2);
  await render(page, {
    summary: { activity: 2 }, lens: 'network',
    values: [{ key: 'organization-0123456789abcdef', activity: 2, companies: 1, label: 'Sample university' }],
  });
  await expect(page.getByText('Sample university')).toBeVisible();
  await render(page, {
    from: '2026-12-15', until: '2027-03-14',
    items: [{ id: 'ctg-nct00000001', title: 'Sample study', stage: 'PHASE1', due: '2027-01-01',
      appUrl: `${appOrigin}/w/example/d/ctg-nct00000001` }],
  });
  await expect(page.getByRole('button', { name: 'View record' })).toBeVisible();
});

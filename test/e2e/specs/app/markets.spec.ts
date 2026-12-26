// The Markets lens with market data, from the stub Finnhub and Polygon (stub-markets.mjs): the worker caches each
// company's quote and six months of closes; the lens shows the price, the change, the provider and time, and a chart
// that 1M/3M/6M slice and the arrow keys inspect. Browsing never reaches a provider: only the worker does.
import { expect, test } from '@playwright/test';
import { ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP, FIRST_RESULTS_MS, OUT, STUB_MARKETS } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

type Quote = { price: number; change: number; currency: string | null; provider: string; asOf: string };
type MarketDetail = { quote: Quote | null; bars: { date: string; close: number }[] | null; barsProvider: string | null };

const demo = new Api('demo');
let slug = '';

/** The stub's made-up price for a symbol (stub-markets.mjs). */
const priceOf = (symbol: string) => 100 + ([...symbol].reduce((sum, c) => sum + c.charCodeAt(0), 0) % 200);
const providerCalls = async () => ((await (await fetch(`${STUB_MARKETS}/_calls`)).json()) as unknown[]).length;
const usd = (value: number) => `$${value.toFixed(2)}`;

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
});

test('the API serves the cached quote and closes, attributed to their providers', async () => {
  const before = await providerCalls();
  const month = await demo.get<MarketDetail>(`/workspaces/${slug}/markets/ABBV?range=1M`);
  expect(month.quote).toMatchObject({ price: priceOf('ABBV'), change: 1.25, currency: 'USD', provider: 'Finnhub' });
  expect(month.barsProvider).toBe('Polygon');
  expect(month.bars!.length).toBeGreaterThan(15);
  expect(month.bars!.length).toBeLessThan(25);
  expect(month.bars!.at(-1)!.close).toBe(priceOf('ABBV') - 1.25);
  expect((await demo.call('GET', `/workspaces/${slug}/markets/ABBV?range=2Y`)).status).toBe(400);
  expect((await demo.call('GET', `/workspaces/${slug}/markets/ZZZZZ`)).status).toBe(404);
  expect(await providerCalls()).toBe(before);
});

test('Markets shows prices, the change and a chart, with the provider and time', async ({ browser }) => {
  const before = await providerCalls();
  const { page } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` });
  await page.goto(`${APP}/w/${slug}/explore?lens=markets&since=all`);

  const abbvie = page.locator('.market-card[data-symbol="ABBV"]');
  await expect(abbvie.locator('.quote-price')).toContainText(usd(priceOf('ABBV')), { timeout: FIRST_RESULTS_MS });
  await expect(abbvie.locator('.day-change')).toContainText('+1.25');
  await expect(abbvie.locator('.card-source')).toContainText('Prices from Finnhub, as of');
  await expect(abbvie.locator('.card-source')).toContainText('Chart: daily closes from Polygon');
  await expect(abbvie.locator('svg path.price-line')).toBeVisible();
  await expect(page.locator('.market-note')).not.toContainText("isn't configured");
  await page.screenshot({ path: OUT + 'markets-priced.png' });

  // 1M slices the chart; the arrow keys on the focused card step through the closes.
  await page.getByRole('button', { name: '1M price history' }).click();
  await expect(abbvie.locator('.chart-caption')).toContainText('/ 1M');
  await abbvie.locator('.company-button').focus();
  await page.keyboard.press('ArrowLeft');
  await expect(abbvie.locator('.chart-caption')).toContainText(usd(priceOf('ABBV') - 1.25));
  await page.keyboard.press('ArrowLeft');
  await expect(abbvie.locator('.chart-caption')).toContainText(usd(priceOf('ABBV') - 1.75));

  // Selecting the card filters Explore to the company and keeps its price beside it.
  await abbvie.locator('.company-button').click();
  await expect.poll(() => new URL(page.url()).searchParams.get('company')).toBe('ABBV');
  await expect(page.locator('.selected-price')).toContainText(usd(priceOf('ABBV')));

  expect(await providerCalls(), 'browsing reads the cache; only the worker calls providers').toBe(before);
});

test('a company’s page shows its price, the day’s change and six months of closes', async ({ browser }) => {
  const before = await providerCalls();
  const { page } = await signIn(browser, 'demo', { path: `/w/${slug}/c/ABBV` });
  const company = page.getByTestId('company-page');
  const quote = company.getByTestId('company-quote');
  await expect(quote).toContainText(usd(priceOf('ABBV')), { timeout: FIRST_RESULTS_MS });
  await expect(quote).toContainText('USD');
  await expect(quote).toContainText('1D');
  await expect(quote).toContainText('Finnhub ·');
  await expect(company.getByRole('region', { name: 'Six months of closes' }).locator('svg path.price-line')).toBeVisible();
  await expect(company).toContainText('Daily closes · Polygon');
  await expect(company).not.toContainText('isn’t configured');
  await page.screenshot({ path: OUT + 'company-priced.png', fullPage: true });
  expect(await providerCalls(), 'the page reads the cache; only the worker calls providers').toBe(before);
});

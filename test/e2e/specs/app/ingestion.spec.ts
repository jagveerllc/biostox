// Live ingestion from the stub sources (test/stub-sources): the worker's first pass on
// a new stack fetched ClinicalTrials.gov, NIH RePORTER, NSF, openFDA, bioRxiv, medRxiv, SEC EDGAR, the Federal
// Register, PubMed, bio.tools and the feeds from the stub, and one feed that always answers 503 failed without holding up the others. Explore's freshness line and Sources drawer say so (a first
// run's backfill isn't "new"); the records are searchable, inside the last 90 days, with their own facts, places and
// companies; bio.tools' tools are in Catalogs. The global setup (lib/global-setup.ts) waits for that pass.
import { expect, test, type Page } from '@playwright/test';
import { CURATOR, ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP, FIRST_RESULTS_MS, OUT, STUB_SOURCES } from '../../lib/env.ts';
import type { SourceStatus } from '../../lib/global-setup.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

type Source = SourceStatus & { area: 'explore' | 'catalogs'; itemCount: number; newLast24h: number; publisher: string; code: string | null };
type Development = {
  id: string;
  title: string;
  publisher: string;
  url: string;
  facts: Record<string, unknown>;
  places: { label: string }[];
  companies: { symbol: string }[];
  associations: { structureId: string }[];
};

/** The study the stub adds to the recorded ones (test/stub-sources/fixtures/ctgov-e2e.json). */
const STUDY = { id: 'ctg-nct09990001', title: 'E2E Stub Study of AZD0000 in Chronic Heart Failure' };
/** Recorded responses the stub serves (backend/Biostox.Tests/Ingestion/Recorded). */
const NIH_AWARD = { id: 'nih-10780774', title: 'Immunological Tools for Hypersensitivity Pneumonitis in Machinists' };
const FDA_TITLE = 'FDA Approval Delivers a New Treatment Option for Adults with Rare Brain Cancer';
// The FDA feed's links are plain http on www.fda.gov; the adapter upgrades them only when the feed itself is on that
// host, which the stub isn't, so the NSF news item (https links) stands in for a feed item's source link.
const LIVE = ['ctgov', 'nih', 'nsf', 'openfda', 'biorxiv', 'medrxiv', 'sec', 'fda-meetings', 'feed:fda-press-releases', 'feed:nsf-news'];
/** Recorded openFDA and bioRxiv responses the stub serves. */
const DEVICE = { id: 'fda-p200048', title: 'IsoPSA Assay (Multi-analyte test system with algorithmic analysis for detection of prostate cancer), PMA P200048' };
const DRUG = { id: 'fda-bla761435-1', title: 'Jyelei (aflibercept-cyyn), BLA 761435' };
/** The approval of Eydenzelt, the drug that the stub has a label for. */
const LABELLED = 'fda-bla761377-2';
/** The article the stub's PubMed lists under a bundled study (test/stub-sources/fixtures/pubmed-e2e.xml); its review is left out. */
const ARTICLE = {
  study: 'ctg-nct07911553',
  pmid: '99990001',
  title: 'E2E stub article: first results of surovatamig with R-CHOP.',
  journal: 'E2E journal of stub results',
};
const PREPRINT = { id: 'biorxiv-2026-12-01-770458', title: 'Fetal-like Cell-Surface Signatures in Glioblastoma-Associated Myeloid Lineages Reveal Novel Candidate Targets for Precision Therapeutics' };
/**
 * Novo Nordisk's newest recorded EDGAR filing (sec-novo-nordisk.json): a foreign issuer's 6-K, which has no items.
 * Novo is the 20th company with a CIK, so the worker's first run of 50 pages reaches it (AbbVie, 292nd, waits).
 */
const FILING = {
  id: 'sec-0001171843-26-007931',
  title: 'Novo Nordisk A/S 6-K: Report of a foreign private issuer',
  url: 'https://www.sec.gov/Archives/edgar/data/353278/000117184326007931/f6k_120726.htm',
};
const FAILING = 'feed:e2e-unavailable';

const demo = new Api('demo');
let slug = '';
let page: Page;

const facts = (p: Page) => p.getByRole('region', { name: 'Record facts' });
const fact = (p: Page, label: string) => facts(p).locator('div').filter({ has: p.getByRole('term').getByText(label, { exact: true }) }).getByRole('definition');

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
});

test('the worker fetched every stub source; the failing feed holds up no other', async () => {
  const calls = (await (await fetch(`${STUB_SOURCES}/_calls`)).json()) as { source: string; method: string; path: string }[];
  for (const source of ['ctgov', 'nih', 'nsf', 'openfda', 'biorxiv', 'sec', 'federal-register', 'pubmed', 'biotools', 'feeds']) expect(calls.map((c) => c.source)).toContain(source);
  expect(calls.some((c) => c.path.startsWith('/biorxiv/details/medrxiv/'))).toBe(true);
  expect(calls.filter((c) => c.source === 'nih').every((c) => c.method === 'POST' && c.path === '/nih/projects/search')).toBe(true);

  const sources = await demo.get<Source[]>(`/workspaces/${slug}/explore/sources`);
  for (const key of LIVE) {
    const source = sources.find((s) => s.key === key)!;
    expect(source, key).toMatchObject({ enabled: true, lastError: null });
    expect(source.lastSuccessAt, key).not.toBeNull();
    expect(source.itemCount, key).toBeGreaterThan(0);
  }
  // Everything the stack holds came from each source's first run: its backfill, not news.
  for (const key of [...LIVE, 'curated']) expect(sources.find((s) => s.key === key)!.newLast24h, key).toBe(0);
  expect(sources.find((s) => s.key === 'curated')!.itemCount).toBe(437);
  expect(sources.filter((s) => s.area === 'catalogs').map((s) => s.key)).toEqual(['biotools']);
  const biotools = sources.find((s) => s.key === 'biotools')!;
  expect(biotools).toMatchObject({ enabled: true, lastError: null, label: 'bio.tools' });
  expect(biotools.itemCount).toBeGreaterThan(0);
  // PubMed adds articles to stored studies: its count is theirs, and its first sweep is no news either.
  const pubmed = sources.find((s) => s.key === 'pubmed')!;
  expect(pubmed).toMatchObject({ enabled: true, lastError: null, label: 'PubMed', area: 'explore', itemCount: 1, newLast24h: 0 });
  expect(pubmed.lastSuccessAt).not.toBeNull();
  const failing = sources.find((s) => s.key === FAILING)!;
  expect(failing).toMatchObject({ enabled: true, lastSuccessAt: null, itemCount: 0 });
  // A short message and its code apart: never the URL it fetched or a stack trace.
  expect(failing).toMatchObject({ lastError: 'Unavailable feed (e2e) answered HTTP 503.', code: 'http-503' });

  const explore = await demo.explore(slug);
  expect(explore.json.freshness).toMatchObject({ sources: LIVE.length + 2, failing: 1 });
  expect(explore.json.freshness.updatedAt).not.toBeNull();
});

test('the freshness line and the Sources drawer show each source’s state, counts and error', async ({ browser }) => {
  ({ page } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` }));
  const freshness = page.getByTestId('freshness');
  await expect(freshness).toHaveText(new RegExp(`^Updated .+ · ${LIVE.length + 2} sources · 1 failing`), { timeout: FIRST_RESULTS_MS });
  await freshness.click();
  const drawer = page.getByRole('dialog', { name: 'Sources' });
  const source = (label: string) => drawer.getByTestId('source').filter({ has: page.getByRole('heading', { name: label, exact: true }) });

  for (const label of ['ClinicalTrials.gov', 'NIH RePORTER', 'NSF Awards', 'FDA approvals', 'bioRxiv', 'medRxiv', 'SEC filings', 'FDA advisory meetings', 'FDA press releases', 'NSF news']) {
    await expect(source(label).locator('.state'), label).toHaveText('Up to date');
    await expect(source(label).locator('.status'), label).toContainText('Updated');
    await expect(source(label).locator('.counts'), label).toHaveText(/[\d,]+ developments? · [\d,]+ new in the last 24 h/);
  }
  await expect(source('ClinicalTrials.gov').locator('.counts')).toContainText(' 0 new in the last 24 h');
  await expect(source('PubMed').locator('.state')).toHaveText('Up to date');
  await expect(source('PubMed').locator('.counts')).toHaveText(/^\s*1 article on a study · 0 new in the last 24 h/);
  const unavailable = source('Unavailable feed (e2e)');
  await expect(unavailable).toHaveAttribute('data-health', 'failing');
  await expect(unavailable.locator('.state')).toHaveText('Failing');
  await expect(unavailable.locator('.status')).toContainText('Other sources keep updating.');
  // The message in words, with its code apart.
  await expect(unavailable.locator('.error')).toContainText('Unavailable feed (e2e) answered HTTP 503.');
  await expect(unavailable.locator('.error')).not.toContainText('http-503:');
  await expect(unavailable.locator('.error code')).toHaveText('http-503');
  await expect(source('Bundled collection').locator('.state')).toHaveText('Bundled');
  await expect(drawer).not.toContainText('stub-sources');
  await page.screenshot({ path: OUT + 'ingestion-sources.png' });
  await page.keyboard.press('Escape');
  await expect(drawer).toBeHidden();
});

test('an ingested study is in Explore’s last 90 days, with its facts, places and company', async () => {
  const recent = await demo.explore(slug, { q: 'AZD0000', since: '90d' });
  expect(recent.json.total).toBe(1);
  expect(recent.json.items[0]).toMatchObject({ id: STUDY.id, kind: 'ClinicalStudy', title: STUDY.title });
  const study = await demo.get<Development>(`/workspaces/${slug}/explore/developments/${STUDY.id}`);
  expect(study).toMatchObject({ publisher: 'ClinicalTrials.gov', url: 'https://clinicaltrials.gov/study/NCT09990001' });
  expect(study.associations.map((a) => a.structureId)).toContain('heart');

  await page.locator('#discovery-search').fill('AZD0000');
  await expect.poll(() => new URL(page.url()).searchParams.get('q')).toBe('AZD0000');
  const result = page.getByTestId('discovery-result');
  await expect(result).toHaveCount(1, { timeout: FIRST_RESULTS_MS });
  await expect(result).toContainText(STUDY.title);
  await result.click();
  await page.getByTestId('discovery-evidence').getByRole('link', { name: 'Open page →' }).click();
  await expect(page).toHaveURL(`${APP}/w/${slug}/d/${STUDY.id}`);

  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toHaveText(STUDY.title);
  await expect(fact(page, 'NCT number')).toHaveText('NCT09990001');
  await expect(fact(page, 'Phase')).toHaveText('Phase 2');
  await expect(fact(page, 'Status')).toHaveText('Not yet recruiting');
  await expect(fact(page, 'Sponsor')).toHaveText('AstraZeneca');
  await expect(record.getByRole('link', { name: 'Boston, Massachusetts, United States' })).toBeVisible();
  await expect(record.getByRole('link', { name: 'AZN · AstraZeneca PLC' })).toBeVisible();
  await expect(record.getByRole('link', { name: 'Read the original source ↗' })).toHaveAttribute('href', study.url);
  await page.screenshot({ path: OUT + 'ingestion-study.png', fullPage: true });

  // Its structure opens the Body lens narrowed to the heart, where the study is listed.
  await record.getByRole('link', { name: /^Heart/ }).first().click();
  await expect.poll(() => new URL(page.url()).searchParams.get('structure')).toBe('heart');
  await expect(page.getByTestId('discovery-result').filter({ hasText: STUDY.title }).first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
});

test('awards and announcements arrive with their own facts and publishers', async () => {
  const award = await demo.get<Development>(`/workspaces/${slug}/explore/developments/${NIH_AWARD.id}`);
  expect(award).toMatchObject({ title: NIH_AWARD.title, publisher: 'NIH RePORTER' });
  await page.goto(`${APP}/w/${slug}/d/${NIH_AWARD.id}`);
  await expect(page.getByTestId('development-page').getByRole('heading', { level: 1 })).toHaveText(NIH_AWARD.title, {
    timeout: FIRST_RESULTS_MS,
  });
  await expect(fact(page, 'Institute')).toHaveText('National Institute for Occupational Safety and Health');
  await expect(fact(page, 'Amount')).toHaveText('$639,074');
  await expect(page.getByRole('link', { name: 'Cincinnati, OH, United States' })).toBeVisible();

  const fda = await demo.explore(slug, { q: 'tirabrutinib', since: 'all' });
  expect(fda.json.items).toMatchObject([{ kind: 'News', title: FDA_TITLE }]);
  const news = await demo.explore(slug, { q: 'AccelPhD', since: 'all' });
  expect(news.json.items).toHaveLength(1);
  await page.goto(`${APP}/w/${slug}/d/${news.json.items[0]!.id}`);
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toContainText('NSF launches Accelerated Bachelor', { timeout: FIRST_RESULTS_MS });
  await expect(record.locator('.publisher')).toHaveText('U.S. National Science Foundation');
  // Dates read as dates; the feed's id and the source's locators wait under Source details.
  await expect(facts(page)).not.toContainText(/\d{4}-\d{2}-\d{2}T/);
  await expect(facts(page)).not.toContainText('nsf-news');
  await expect(record.locator('.eyebrow time')).toHaveAttribute('title', /^[A-Z][a-z]+ \d{1,2}, \d{4}$/);
  const details = record.getByTestId('source-details');
  await expect(details.locator('dl')).toBeHidden();
  await details.getByText('Source details').click();
  await expect(details.locator('dl')).toBeVisible();
  await expect(record.getByRole('link', { name: 'Read the original source ↗' })).toHaveAttribute(
    'href',
    'https://www.nsf.gov/news/nsf-launches-accelerated-bachelors-phd-program-fast-track'
  );
});

test('approvals and preprints are record kinds of their own, with their own facts and caveats', async () => {
  const approvals = await demo.explore(slug, { kinds: ['Approval'], since: 'all', limit: 50 });
  expect(approvals.json.items.map((i) => i.id)).toEqual(expect.arrayContaining([DEVICE.id, DRUG.id]));
  expect(approvals.json.items.every((i) => i.kind === 'Approval')).toBe(true);
  expect(approvals.json.facets!.kinds.Approval).toBe(approvals.json.total);
  expect(approvals.json.facets!.kinds.Preprint).toBeGreaterThan(0);
  const both = await demo.explore(slug, { kinds: ['Approval', 'Preprint'], since: 'all' });
  expect(both.json.total).toBe(approvals.json.total + approvals.json.facets!.kinds.Preprint!);
  // A preprint whose title and category name no biotech domain is left out.
  expect((await demo.explore(slug, { q: 'Nanopore Sensing', since: 'all' })).json.total).toBe(0);

  await page.goto(`${APP}/w/${slug}/d/${DEVICE.id}`);
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toHaveText(DEVICE.title, { timeout: FIRST_RESULTS_MS });
  await expect(fact(page, 'PMA number')).toHaveText('P200048');
  await expect(fact(page, 'Review panel')).toHaveText('Immunology');
  await expect(record).toContainText('The labeling approved with it says what it was for');
  await expect(record.getByRole('link', { name: 'Cleveland, OH, United States' })).toBeVisible();
  await expect(record.getByRole('link', { name: 'Read the original source ↗' })).toHaveAttribute(
    'href',
    'https://www.accessdata.fda.gov/scripts/cdrh/cfdocs/cfpma/pma.cfm?id=P200048'
  );

  // A drug's current label says what it is for, on the approval and on the drug's page. A search finds its words.
  await page.goto(`${APP}/w/${slug}/d/${LABELLED}`);
  await expect(page.getByTestId('record-label').getByRole('listitem').first()).toHaveText(
    'Neovascular (Wet) Age-Related Macular Degeneration (AMD)',
    { timeout: FIRST_RESULTS_MS }
  );
  await record.getByRole('link', { name: /^AFLIBERCEPT-BOAV/i }).first().click();
  const labels = page.getByTestId('subject-labels');
  await expect(labels.getByRole('listitem')).toHaveText(['Neovascular (Wet) Age-Related Macular Degeneration (AMD)', 'Diabetic Macular Edema (DME)']);
  await expect(labels.getByRole('link', { name: 'Label at DailyMed ↗' })).toHaveAttribute('href', /^https:\/\/dailymed\.nlm\.nih\.gov\/.*setid=/);
  // Each of the application's approvals the label belongs to, by its date.
  await expect(labels.getByRole('link', { name: /\(BLA 761377\)$/ })).toHaveCount(2);
  await expect(labels.locator(`a[href="/w/${slug}/d/${LABELLED}"]`)).toBeVisible();
  const found = await demo.explore(slug, { q: '"macular edema"', kinds: ['Approval'], since: 'all' });
  expect(found.json.items.map((i) => i.id)).toContain(LABELLED);
  expect(found.json.total).toBe(2);

  await page.goto(`${APP}/w/${slug}/d/${PREPRINT.id}`);
  await expect(record.getByRole('heading', { level: 1 })).toHaveText(PREPRINT.title, { timeout: FIRST_RESULTS_MS });
  await expect(fact(page, 'Category')).toHaveText('cancer biology');
  await expect(fact(page, 'Licence')).toHaveText('No reuse without permission');
  await expect(record).toContainText('A preprint has not been peer reviewed');
  await expect(record.getByRole('link', { name: /^Brain/ }).first()).toBeVisible();
  await page.screenshot({ path: OUT + 'ingestion-preprint.png', fullPage: true });

  // Explore's kind chips filter the results and keep the choice in the URL.
  await page.goto(`${APP}/w/${slug}/explore`);
  await page.getByRole('button', { name: /^More filters/ }).click();
  await page.getByRole('group', { name: 'Filter by record kind' }).getByRole('button', { name: /^Preprints/ }).click();
  await expect.poll(() => new URL(page.url()).searchParams.get('kinds')).toBe('Preprint');
  await expect(page.getByTestId('discovery-result').filter({ hasText: PREPRINT.title }).first()).toBeVisible({ timeout: FIRST_RESULTS_MS });
});

test('SEC filings are a record kind of their own, linked to their company by its CIK', async () => {
  // The worker asks EDGAR for each company with a CIK in CIK order (the stub answers Novo Nordisk and AbbVie and 404s
  // the others), and searches its full text for decision dates.
  const calls = (await (await fetch(`${STUB_SOURCES}/_calls`)).json()) as { source: string; path: string }[];
  const sec = calls.filter((c) => c.source === 'sec');
  expect(sec.map((c) => c.path)).toContain('/sec/submissions/CIK0000353278.json');
  expect(sec.every((c) => /^\/sec\/(?:(?:submissions|api\/xbrl\/companyfacts)\/CIK\d{10}\.json|search-index\?.+|archive\/.+)$/.test(c.path))).toBe(true);

  const filings = await demo.explore(slug, { kinds: ['Filing'], since: 'all', limit: 50 });
  expect(filings.json.items.map((i) => i.id)).toEqual(expect.arrayContaining([FILING.id]));
  expect(filings.json.items.every((i) => i.kind === 'Filing')).toBe(true);
  expect(filings.json.facets!.kinds.Filing).toBe(filings.json.total);
  const filing = await demo.get<Development>(`/workspaces/${slug}/explore/developments/${FILING.id}`);
  expect(filing).toMatchObject({ title: FILING.title, publisher: 'U.S. Securities and Exchange Commission', url: FILING.url });
  expect(filing.facts).toMatchObject({ form: '6-K', cik: '0000353278', filer: 'NOVO NORDISK A S' });
  expect(filing.facts).not.toHaveProperty('items');
  expect(filing.companies.map((c) => c.symbol)).toEqual(['NVO']);
  expect(filing.places).toEqual([]);
  // Every 6-K Novo filed in the last 90 days, each linked to the company by its CIK.
  const company = await demo.explore(slug, { kinds: ['Filing'], company: 'NVO', since: 'all', limit: 50 });
  expect(company.json.items.map((i) => i.id)).toEqual(expect.arrayContaining([FILING.id]));
  expect(company.json.total).toBeGreaterThan(10);
  expect(company.json.items.every((i) => i.title.startsWith('Novo Nordisk A/S 6-K'))).toBe(true);

  await page.goto(`${APP}/w/${slug}/d/${FILING.id}`);
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toHaveText(FILING.title, { timeout: FIRST_RESULTS_MS });
  await expect(fact(page, 'Form')).toHaveText('6-K');
  await expect(fact(page, 'Items')).toHaveCount(0);
  await expect(fact(page, 'Accession number')).toHaveText('0001171843-26-007931');
  await expect(record).toContainText('A filing is the company’s own report to the SEC');
  await expect(record.getByRole('link', { name: 'Read the original source ↗' })).toHaveAttribute('href', FILING.url);
  await page.screenshot({ path: OUT + 'ingestion-filing.png', fullPage: true });
});

test('PubMed’s articles are a study’s “Results published”, linked to PubMed; reviews are left out', async () => {
  // One search for the stored studies' NCT numbers, naming the tool and the operator's contact, then a fetch by PMID.
  const calls = (await (await fetch(`${STUB_SOURCES}/_calls`)).json()) as { source: string; path: string }[];
  const pubmed = calls.filter((c) => c.source === 'pubmed').map((c) => decodeURIComponent(c.path));
  expect(pubmed.some((p) => p.startsWith('/pubmed/esearch.fcgi?') && p.includes(`NCT07911553[si]`) && p.endsWith('&tool=biostox&email=e2e@example.org'))).toBe(true);
  expect(pubmed).toContain('/pubmed/efetch.fcgi?db=pubmed&retmode=xml&id=99990001,99990002&tool=biostox&email=e2e@example.org');

  const study = await demo.get<Development & { publications: { pmid: string; title: string; journal: string; publishedOn: string; doi: string }[] }>(
    `/workspaces/${slug}/explore/developments/${ARTICLE.study}`
  );
  expect(study.publications).toEqual([
    expect.objectContaining({ pmid: ARTICLE.pmid, title: ARTICLE.title, journal: ARTICLE.journal, publishedOn: '2026-11-20', doi: '10.99999/e2e.99990001' }),
  ]);

  await page.goto(`${APP}/w/${slug}/d/${ARTICLE.study}`);
  const section = page.getByTestId('record-publications');
  await expect(section.getByRole('heading', { name: 'Results published' })).toBeVisible({ timeout: FIRST_RESULTS_MS });
  const link = section.getByRole('link', { name: `${ARTICLE.title} ↗` });
  await expect(link).toHaveAttribute('href', `https://pubmed.ncbi.nlm.nih.gov/${ARTICLE.pmid}/`);
  await expect(section.locator('small')).toHaveText(`${ARTICLE.journal} · Nov 20, 2026 · PMID ${ARTICLE.pmid}`);
  await expect(section).toContainText('Courtesy of the U.S. National Library of Medicine');
  await expect(section).not.toContainText('review');
  await section.scrollIntoViewIfNeeded();
  await page.screenshot({ path: OUT + 'ingestion-results-published.png', fullPage: true });
});

test('Calendar and the company’s page list the FDA’s decision from a filing, and its committee’s meeting', async () => {
  await page.goto(`${APP}/w/${slug}/calendar?list=fda`);
  const [meeting, decision] = [page.getByTestId('readout').nth(0), page.getByTestId('readout').nth(1)];
  await expect(meeting).toContainText('FDA committee meeting', { timeout: FIRST_RESULTS_MS });
  await expect(meeting).toContainText('E2E Drugs Advisory Committee');
  await expect(decision).toContainText('FDA decision, target date');
  await page.screenshot({ path: OUT + 'calendar-fda.png', fullPage: true });
  await decision.getByRole('link', { name: 'ABBV', exact: true }).click();
  await page.getByTestId('company-upcoming').getByRole('link', { name: /^FDA decision for AbbVie/ }).click();
  await expect(page.getByTestId('development-page')).toContainText('set a PDUFA target action date of');
  await expect(fact(page, 'What is due')).toHaveText('Decision');
  await page.screenshot({ path: OUT + 'fda-decision.png', fullPage: true });
});

test('bio.tools’ tools are in Catalogs: found by search, with the registry as their source', async () => {
  const found = await demo.catalogs(slug, 'q=PRODIGY');
  expect(found.json.items.map((i) => i.id)).toContain('biotools-prodigy');

  await page.goto(`${APP}/w/${slug}/catalogs`);
  await page.locator('#catalog-search').fill('PRODIGY');
  await page.locator('#catalog-search').press('Enter');
  await expect.poll(() => new URL(page.url()).searchParams.get('q')).toBe('PRODIGY');
  const card = page.locator('article.item-card[data-item="biotools-prodigy"]');
  await expect(card).toBeVisible();
  await card.getByRole('button', { name: 'View details for PRODIGY' }).click();
  await expect.poll(() => new URL(page.url()).searchParams.get('item')).toBe('biotools-prodigy');
  const detail = page.getByRole('region', { name: 'PRODIGY' });
  await expect(detail.getByRole('link', { name: /PRODIGY in the bio\.tools registry/ })).toHaveAttribute('href', 'https://bio.tools/prodigy');
  await expect(detail.getByRole('button', { name: 'Hide from Catalogs' })).toHaveCount(0);
  await page.screenshot({ path: OUT + 'ingestion-biotools.png' });
  await page.context().close();
});

test('a curator refuses a match of two names that the model suggested, and nothing was joined', async ({ browser }) => {
  // The stub model says that the first name it is asked about means dexamethasone.
  const cora = new Api(CURATOR);
  await ensurePerson(CURATOR);
  const list = async (status: string) =>
    (await cora.get<{ items: { id: string; name: string; means: string; records: number }[] }>(`/curation/names?status=${status}`)).items;
  await expect.poll(async () => (await list('pending')).length, { timeout: 60_000 }).toBeGreaterThan(0);
  const suggestion = (await list('pending'))[0]!;
  expect(suggestion.means).toBe('Dexamethasone');
  expect(suggestion.records).toBeGreaterThanOrEqual(3);

  const { page: curator, context } = await signIn(browser, CURATOR, { path: '/curation' });
  await curator.getByRole('navigation', { name: 'Curation' }).getByRole('link', { name: 'Names' }).click();
  await expect(curator).toHaveURL(`${APP}/curation/names`);
  const card = curator.locator(`[data-name-suggestion="${suggestion.id}"]`);
  await expect(card.getByRole('heading')).toHaveText(`${suggestion.name} means Dexamethasone`);
  await curator.screenshot({ path: OUT + 'curation-names.png' });
  await card.getByRole('button', { name: 'Not the same' }).click();
  await expect(card).toHaveCount(0);
  await curator.getByRole('tab', { name: 'Not the same' }).click();
  await expect(card.getByRole('button', { name: 'Same' })).toBeVisible();
  expect((await list('rejected')).map((s) => s.id)).toContain(suggestion.id);
  await context.close();
});

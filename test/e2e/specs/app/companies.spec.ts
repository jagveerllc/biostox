// Company pages, the page of a drug, CSV export and watching a record. The stub sources' AstraZeneca study
// (test/stub-sources/fixtures/ctgov-e2e.json) links to AZN, is active and has a primary completion date within a
// year, so AZN's page lists it among its studies and as due to complete. Explore's Download CSV saves what the
// filters match. Watch on the study's page follows that one record: a change to its tracked facts (written here as
// the writer would record one) shows in New and in the record's History, and Calendar lists the study for AZN and
// among what the person follows. Each run uses a team of its own.
import { readFile } from 'node:fs/promises';
import { expect, test, type Page } from '@playwright/test';
import { ensurePerson, newTeam } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { sql } from '../../lib/db.ts';
import { APP, FIRST_RESULTS_MS, OUT } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

type PipelineStudy = {
  id: string;
  stage: string;
  status: string | null;
  statusGroup: string;
  primaryCompletionDate: string | null;
};
type Pipeline = {
  kinds: { kind: string; count: number }[];
  studyCount: number;
  studies: PipelineStudy[];
  upcoming: PipelineStudy[];
};

const demo = new Api('demo');
const outsider = new Api('bea');
const AZN = 'AZN · AstraZeneca PLC';
const STUDY = {
  id: 'ctg-nct09990001',
  title: 'E2E Stub Study of AZD0000 in Chronic Heart Failure',
};
/** Two obesity trials with posted results (Ingestion/Recorded/ctgov-results.json): tirzepatide's and semaglutide's. */
const WITH_RESULTS = ['ctg-nct04184622', 'ctg-nct03574597'];
/** A bundled study of 4D-150 that recruits in Houston. */
const RECRUITING = 'ctg-nct07867080';
let team = '';
let page: Page;

test.beforeAll(async () => {
  team = (await newTeam('Companies', { demo: 'member' })).slug;
  await ensurePerson('bea');
});

test.afterAll(() => {
  sql(`DELETE FROM "DevelopmentChanges" WHERE "DevelopmentId" = '${STUDY.id}'`);
});

test('a record’s company opens its page: records by kind, studies by stage and what is due within a year', async ({
  browser,
}) => {
  ({ page } = await signIn(browser, 'demo', {
    path: `/w/${team}/d/${STUDY.id}`,
  }));
  const record = page.getByTestId('development-page');
  await expect(record.getByRole('heading', { level: 1 })).toHaveText(STUDY.title, { timeout: FIRST_RESULTS_MS });
  // The ingested study now carries its primary completion date, as the registry gives it.
  await expect(record.locator('section.facts').getByText('Primary completion', { exact: true })).toBeVisible();

  await record.getByRole('link', { name: AZN }).click();
  await expect(page).toHaveURL(`${APP}/w/${team}/c/AZN`);
  const company = page.getByTestId('company-page');
  await expect(company.getByRole('heading', { level: 1 })).toHaveText('AstraZeneca PLC');
  await expect(page).toHaveTitle('AZN · AstraZeneca PLC · Biostox');

  const pipeline = await demo.get<Pipeline>(`/workspaces/${team}/markets/AZN/pipeline`);
  const ours = pipeline.studies.find((s) => s.id === STUDY.id);
  expect(ours).toMatchObject({
    stage: 'PHASE2',
    status: 'NOT_YET_RECRUITING',
    statusGroup: 'active',
  });
  expect(pipeline.upcoming.map((s) => s.id)).toContain(STUDY.id);
  expect(pipeline.studyCount).toBe(pipeline.kinds.find((k) => k.kind === 'ClinicalStudy')?.count ?? 0);

  // Records by kind open Explore on the company and the kind.
  const kind = company.getByRole('link', {
    name: new RegExp(`^${pipeline.studyCount} clinical stud(y|ies)$`, 'i'),
  });
  await expect(kind).toHaveAttribute('href', `/w/${team}/explore?lens=markets&company=AZN&kinds=ClinicalStudy`);
  await expect(company.getByTestId('company-upcoming').getByRole('link', { name: STUDY.title })).toBeVisible();
  const stage = company.getByTestId('company-pipeline');
  await expect(stage.getByRole('heading', { level: 3, name: /^Phase 2 \d+$/ })).toBeVisible();
  await expect(stage.getByRole('link', { name: STUDY.title })).toBeVisible();
  await page.screenshot({ path: OUT + 'company-page.png', fullPage: true });

  await stage.getByRole('link', { name: STUDY.title }).first().click();
  await expect(page).toHaveURL(`${APP}/w/${team}/d/${STUDY.id}`);

  // An unknown symbol, and someone outside the team, find nothing.
  await page.goto(`${APP}/w/${team}/c/ZZZZ`);
  // The toast stack keeps an empty alert region too: match the page's own by its text.
  await expect(page.getByRole('alert').filter({ hasText: 'This company isn’t available' })).toBeVisible();
  expect((await outsider.call('GET', `/workspaces/${team}/markets/AZN/pipeline`)).status).toBe(404);
});

test('a drug has a page with what it is tested for by phase, and each count opens its studies', async () => {
  await page.goto(`${APP}/w/${team}/c/AZN`);
  const testing = page.getByTestId('landscape');
  await testing.getByRole('link', { name: 'AZD0000', exact: true }).click({ timeout: FIRST_RESULTS_MS });
  await expect(page).toHaveURL(new RegExp(`/w/${team}/s/intervention-[0-9a-f]{16}$`));
  await expect(page).toHaveTitle('AZD0000 · Biostox');
  const drug = page.getByTestId('subject-page');
  const address = page.url();
  await expect(drug.getByRole('heading', { level: 1 })).toHaveText('AZD0000');
  await expect(drug.getByTestId('subject-due').getByRole('link', { name: STUDY.title })).toBeVisible();

  // Conditions by phase, then organizations; the address keeps the choice.
  const table = drug.getByTestId('landscape').getByRole('table');
  const row = table.getByRole('row').filter({ hasText: 'Chronic Heart Failure' });
  await expect(row.getByRole('cell')).toHaveText(['0', /^1/, '0', '0', /^1/]);
  await page.screenshot({ path: OUT + 'subject-page.png', fullPage: true });
  await drug.getByRole('link', { name: 'Organizations', exact: true }).click();
  await expect(page).toHaveURL(`${address}?by=organizations`);
  await expect(table.getByRole('rowheader', { name: 'AstraZeneca' })).toBeVisible();

  const download = page.waitForEvent('download');
  await drug.getByRole('button', { name: 'Download CSV' }).click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(new RegExp(`^biostox-${team}-landscape-\\d{4}-\\d{2}-\\d{2}\\.csv$`));
  const [header, ...rows] = parseCsv((await readFile((await file.path())!, 'utf8')).replace(/^\uFEFF/, ''));
  expect(header.slice(0, 4)).toEqual(['id', 'name', 'kind', 'studies']);
  expect(rows.map((r) => [r[1], r[3], r[header.indexOf('phase_2')]])).toEqual([['AstraZeneca', '1', '1']]);

  // A count opens the studies that name both, and either name can go again.
  await table.getByRole('link', { name: '1 Phase 2 studies of AZD0000 and AstraZeneca' }).click();
  await expect(page).toHaveURL(/\/explore\?.*with=organization-/);
  await expect(page.getByTestId('discovery-result')).toHaveCount(1, { timeout: FIRST_RESULTS_MS });
  await expect(page.locator('.results-heading')).toContainText('AZD0000 and AstraZeneca');
  await page.getByRole('button', { name: 'Clear the second subject' }).filter({ visible: true }).click();
  await expect(page).not.toHaveURL(/with=/);

  await page.goto(`${APP}/w/${team}/s/intervention-0000000000000000`);
  await expect(page.getByRole('alert').filter({ hasText: 'This page isn’t available' })).toBeVisible();
});

test('a study shows the results its sponsor posted, and two chosen on their condition’s page stand side by side', async () => {
  await page.goto(`${APP}/w/${team}/d/${WITH_RESULTS[0]}`);
  const results = page.getByTestId('record-results');
  const weight = results.getByTestId('trial-outcome').first();
  await expect(weight).toContainText('Percent Change From Baseline in Body Weight', { timeout: FIRST_RESULTS_MS });
  await expect(weight.getByRole('definition')).toHaveText(['-2.4 (0.40)', '-16.0 (0.39)', '-21.4 (0.39)', '-22.5 (0.39)']);
  await expect(results.getByRole('link', { name: /ClinicalTrials\.gov/ })).toHaveAttribute('href', /NCT04184622/);
  await page.screenshot({ path: OUT + 'study-results.png', fullPage: true });

  await page.getByTestId('development-page').getByRole('link', { name: /^Obesity/ }).first().click();
  await expect(page.getByTestId('subject-page').getByRole('heading', { level: 1 })).toHaveText('Obesity');
  const choice = page.getByTestId('subject-results');
  for (const id of WITH_RESULTS) await choice.locator(`#compare-${id}`).check();
  await page.screenshot({ path: OUT + 'subject-results.png', fullPage: true });
  await choice.getByRole('link', { name: 'Compare 2 trials' }).click();

  const compare = page.getByTestId('compare-page');
  const names = compare.getByRole('columnheader').filter({ has: page.getByRole('link', { name: /^Remove / }) });
  await expect(names).toHaveCount(2);
  const row = (label: string) => compare.getByRole('row').filter({ has: page.getByRole('rowheader', { name: label, exact: true }) });
  await expect(row('Phase').getByRole('cell')).toHaveText(['Phase 3', 'Phase 3']);
  await expect(row('Primary outcomes, as posted').getByRole('term').filter({ hasText: 'Semaglutide' })).toBeVisible();

  // The address holds the trials: one is added by its number, and one removed.
  await compare.getByLabel('Add a trial by its NCT number').fill('NCT02578680');
  await compare.getByRole('button', { name: 'Add' }).click();
  await expect(names).toHaveCount(3);
  await page.screenshot({ path: OUT + 'compare.png', fullPage: true });
  await compare.getByRole('link', { name: 'Remove NCT03574597' }).click();
  await expect(names).toHaveCount(2);
  await expect(page).toHaveURL(/records=ctg-nct04184622(,|%2C)ctg-nct02578680$/);
});

test('who gets the funding for a topic: from the search box to one organization’s awards', async () => {
  await page.goto(`${APP}/w/${team}/calendar`);
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await page.keyboard.press('Control+k');
  await page.getByTestId('palette-input').fill('immunological');
  await page.getByRole('option', { name: 'Who gets research funding for “immunological”' }).click();
  await expect(page).toHaveURL(`${APP}/w/${team}/funding?q=immunological`);
  const row = page.getByRole('row').filter({ hasText: 'UNIVERSITY OF CINCINNATI' });
  await expect(row).toContainText('Cincinnati, OH', { timeout: FIRST_RESULTS_MS });

  await row.getByRole('link', { name: '1 awards to UNIVERSITY OF CINCINNATI' }).click();
  await expect(page).toHaveURL(/\/explore\?lens=network&q=immunological&kinds=ResearchAward&subject=organization-/);
  await expect(page.locator('#discovery-results')).toContainText('Immunological Tools for Hypersensitivity Pneumonitis in Machinists');
  await page.getByRole('link', { name: 'Who gets the funding →' }).click();
  await expect(page.getByText('Only what you had narrowed Explore to.')).toBeVisible();

  await page.getByRole('row').getByRole('link', { name: 'UNIVERSITY OF CINCINNATI', exact: true }).click();
  await expect(page.getByTestId('subject-page').getByRole('heading', { name: 'Research awards' })).toBeVisible();
  await expect(page.getByTestId('subject-funding')).toContainText('from NIH');
});

test('what changed in a quarter: from a condition’s page to the studies behind a number, and onto the clipboard', async () => {
  await page.goto(`${APP}/w/${team}/d/${WITH_RESULTS[0]}`);
  await page.getByTestId('development-page').getByRole('link', { name: /^Obesity/ }).first().click();
  await page.getByTestId('subject-page').getByRole('link', { name: 'What changed this quarter →' }).click();
  const review = page.getByTestId('quarter-page');
  await expect(review.getByText('Only records that name Obesity.')).toBeVisible({ timeout: FIRST_RESULTS_MS });
  await expect(review.getByRole('group', { name: 'Quarter' }).getByRole('link')).toHaveCount(4);

  // An older quarter, as a link holds it: this one has the study's registration.
  await page.goto(`${page.url()}&since=2019q4`);
  await expect(review.getByRole('heading', { level: 1 })).toHaveText('What changed in Q4 2019');
  await expect(review.getByText('Oct 1, 2019 to Dec 31, 2019, against Jul 1, 2019 to Sep 30, 2019.')).toBeVisible();
  await expect(review.getByTestId('quarter-Phase3').getByRole('listitem')).toContainText(['Tirzepatide']);
  await page.screenshot({ path: OUT + 'quarter.png', fullPage: true });

  await page.context().grantPermissions(['clipboard-read', 'clipboard-write'], { origin: APP });
  await review.getByRole('button', { name: 'Copy for a slide' }).click();
  await expect(review.getByText('Copied, with the table and the links.')).toBeVisible();
  const copied = (type: string) =>
    page.evaluate(async (t) => (await (await navigator.clipboard.read())[0].getType(t)).text(), type);
  expect(await copied('text/html')).toContain('<table>');
  expect(await copied('text/html')).toContain(`href="${APP}/w/${team}/d/${WITH_RESULTS[0]}"`);
  // The text has the table's rows and cells, without what only a screen reader reads.
  expect(await copied('text/plain')).toMatch(/^Phase 3\t1\t/m);
  expect(await copied('text/plain')).not.toContain('in Explore');

  await review.getByRole('link', { name: '1 Phase 3 in Explore' }).click();
  await expect(page).toHaveURL(/\/explore\?.*study=Phase3.*since=2019q4/);
  await expect(page.getByTestId('discovery-result')).toHaveCount(1, { timeout: FIRST_RESULTS_MS });
});

test('trials recruiting near a city: from a treatment’s page, with the city’s name, to the registry’s page', async () => {
  await page.goto(`${APP}/w/${team}/d/${RECRUITING}`);
  await page.getByTestId('development-page').getByRole('link', { name: /^4D-150/ }).first().click();
  await page.getByTestId('subject-page').getByRole('link', { name: 'Trials recruiting near a place →' }).click();
  const nearby = page.getByTestId('nearby-page');
  await nearby.getByRole('searchbox', { name: 'City' }).fill('houston');
  await nearby.getByRole('button', { name: 'Find' }).click();
  await nearby.getByRole('button', { name: 'Houston, Texas, United States' }).click();
  await expect(nearby.getByText('1 trial recruits within 50 km (31 mi) of Houston, Texas, United States')).toBeVisible({
    timeout: FIRST_RESULTS_MS,
  });
  await expect(nearby.getByRole('link', { name: /^Contacts and who can join/ })).toHaveAttribute(
    'href',
    /clinicaltrials\.gov\/study\/NCT07867080/
  );

  // Every trial, and farther: the address holds it all, for a teammate.
  await nearby.getByRole('link', { name: 'Show every trial →' }).click();
  await nearby.getByRole('link', { name: '250 km' }).click();
  await expect(page).toHaveURL(/\/nearby\?.*place=29\.7633,-95\.3633.*within=250/);
  await expect(nearby.locator('ol > li').nth(4)).toBeVisible();
  await page.screenshot({ path: OUT + 'nearby.png', fullPage: true });
});

test('Download CSV saves what Explore’s filters match', async () => {
  const { total } = (await demo.explore(team, { company: 'AZN', since: 'all' })).json;
  expect(total).toBeGreaterThan(0);
  await page.goto(`${APP}/w/${team}/explore?lens=markets&company=AZN`);
  const button = page.getByTestId('download');
  await expect(button).toBeVisible({ timeout: FIRST_RESULTS_MS });

  const download = page.waitForEvent('download');
  await button.click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(new RegExp(`^biostox-${team}-\\d{4}-\\d{2}-\\d{2}\\.csv$`));
  const [header, ...rows] = parseCsv((await readFile((await file.path())!, 'utf8')).replace(/^\uFEFF/, ''));
  expect(header.slice(0, 4)).toEqual(['id', 'kind', 'date', 'title']);
  expect(rows).toHaveLength(total);
  const row = rows.find((r) => r[0] === STUDY.id);
  expect(row?.[header.indexOf('title')]).toBe(STUDY.title);
  expect(row?.[header.indexOf('biostox_url')]).toBe(`${APP}/w/${team}/d/${STUDY.id}`);
  expect(row?.[header.indexOf('companies')]).toContain('AZN');
});

test('watching a record brings a change to its facts to New and to its History', async () => {
  await page.goto(`${APP}/w/${team}/d/${STUDY.id}`);
  const record = page.getByTestId('development-page');
  const watch = record.getByRole('button', { name: `Watch ${STUDY.title}` });
  await expect(watch).toHaveAttribute('aria-pressed', 'false', {
    timeout: FIRST_RESULTS_MS,
  });
  await watch.click();
  await expect(record.getByRole('button', { name: `Watching ${STUDY.title}` })).toHaveAttribute('aria-pressed', 'true');
  const follows = await demo.get<{ kind: string; targetId: string }[]>(`/workspaces/${team}/follows`);
  expect(follows.map((f) => [f.kind, f.targetId])).toEqual([['development', STUDY.id]]);

  // A newer registration of the study changed its status (the store's writer records it the same way).
  sql(
    `INSERT INTO "DevelopmentChanges" ("DevelopmentId", "DetectedAt", "Field", "Before", "After") ` +
      `VALUES ('${STUDY.id}', now(), 'status', 'NOT_YET_RECRUITING', 'RECRUITING')`
  );
  await page.goto(`${APP}/w/${team}/new`);
  const changed = page.getByTestId('new-changes').getByTestId('new-change').filter({ hasText: STUDY.title });
  await expect(changed).toBeVisible();
  await expect(changed).toContainText('Status');
  await expect(changed).toContainText('Not yet recruiting');
  await expect(changed).toContainText('Recruiting');
  await page.screenshot({ path: OUT + 'new-changes.png', fullPage: true });

  await page.goto(`${APP}/w/${team}/d/${STUDY.id}`);
  await expect(page.getByTestId('record-history')).toContainText('Not yet recruiting');
});

test('Calendar lists the study for its company and among what the person watches', async () => {
  await page.goto(`${APP}/w/${team}/c/AZN`);
  await page
    .getByTestId('company-upcoming')
    .getByRole('link', { name: 'Calendar for AZN →' })
    .click({ timeout: FIRST_RESULTS_MS });
  await expect(page).toHaveURL(`${APP}/w/${team}/calendar?company=AZN&within=365`);
  await expect(page).toHaveTitle('Calendar · Biostox');
  const calendar = page.getByTestId('calendar-page');
  await expect(calendar.getByTestId('calendar-filters')).toContainText('Filtered: AZN');
  const ours = calendar.getByTestId('readout').filter({ hasText: STUDY.title });
  await expect(ours).toBeVisible();
  await expect(ours).toContainText('Primary completion, estimated');
  await expect(ours.getByRole('link', { name: 'AZN', exact: true })).toHaveAttribute('href', `/w/${team}/c/AZN`);

  // What the person follows: they watch the study (the test above), so it stays without the company filter.
  await calendar.getByRole('link', { name: 'What I follow' }).click();
  await expect(page).toHaveURL(`${APP}/w/${team}/calendar?company=AZN&within=365&following=1`);
  await calendar.getByRole('link', { name: 'Clear filters' }).click();
  await expect(page).toHaveURL(`${APP}/w/${team}/calendar?within=365&following=1`);
  const watched = calendar.getByTestId('readout').filter({ hasText: STUDY.title });
  await expect(watched).toBeVisible();
  await expect(watched.locator('.tag')).toHaveText(['Watching']);

  // The same dates in a calendar app, from a private address.
  const subscribe = calendar.getByRole('region', { name: 'In your calendar app' });
  await subscribe.getByRole('button', { name: 'Set up' }).click();
  await subscribe.getByRole('button', { name: 'Make a calendar address' }).click();
  const address = await subscribe.getByTestId('feed-created').getByRole('textbox').inputValue();
  expect(address).toMatch(/\/api\/feeds\/biostox_feed_\S+\.ics$/);
  const events = await fetch(address);
  expect(events.headers.get('content-type')).toBe('text/calendar; charset=utf-8');
  expect((await events.text()).replaceAll('\r\n ', '')).toContain(`SUMMARY:Due: ${STUDY.title}`);
  await page.screenshot({ path: OUT + 'calendar.png', fullPage: true });

  const followed = await demo.post<{ followCount: number; items: { study: { id: string } }[] }>(
    `/workspaces/${team}/explore/readouts`,
    { following: true, days: 365 }
  );
  expect(followed.followCount).toBe(1);
  expect(followed.items.map((i) => i.study.id)).toEqual([STUDY.id]);
  expect((await outsider.call('POST', `/workspaces/${team}/explore/readouts`, {})).status).toBe(404);
});

/** RFC 4180 rows: quoted cells may hold commas, quotes (doubled) and line breaks. */
function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [];
  let cell = '';
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    const ch = text[i];
    if (quoted && ch === '"' && text[i + 1] === '"') {
      cell += '"';
      i++;
    } else if (ch === '"') {
      quoted = !quoted;
    } else if (!quoted && ch === ',') {
      row.push(cell);
      cell = '';
    } else if (!quoted && ch === '\r' && text[i + 1] === '\n') {
      row.push(cell);
      rows.push(row);
      row = [];
      cell = '';
      i++;
    } else {
      cell += ch;
    }
  }
  if (cell || row.length) {
    row.push(cell);
    rows.push(row);
  }
  return rows;
}

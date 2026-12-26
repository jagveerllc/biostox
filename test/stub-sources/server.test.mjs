// @ts-check
// The stub sources' own checks: `node --test` here (no dependencies).
import assert from 'node:assert/strict';
import http from 'node:http';
import { after, before, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { SHIFT_FROM, createStub, shiftDates, shiftDays } from './server.mjs';

const here = fileURLToPath(new URL('.', import.meta.url));
const DAY_MS = 86_400_000;
/** Ten days after the shift's start: every served date moves ten days on. */
const now = () => SHIFT_FROM + 10 * DAY_MS + 3_600_000;
const server = http.createServer(
  createStub({ recordedDir: `${here}../../backend/Biostox.Tests/Ingestion/Recorded`, fixturesDir: `${here}fixtures`, now })
);
let base = '';

before(async () => {
  await new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve(undefined)));
  const address = server.address();
  base = `http://127.0.0.1:${typeof address === 'object' && address ? address.port : 0}`;
});
after(() => server.close());

const get = async (/** @type {string} */ path, /** @type {RequestInit} */ init = {}) => {
  const res = await fetch(base + path, init);
  return { status: res.status, headers: res.headers, text: await res.text() };
};

test('dates move by whole days in every format the sources use', () => {
  assert.equal(shiftDays(SHIFT_FROM - 1), -1);
  assert.equal(shiftDays(SHIFT_FROM + DAY_MS * 2.5), 2);
  assert.equal(shiftDates('2026-12-30 and 2026-09-09T00:00:00', 3), '2027-01-02 and 2026-09-12T00:00:00');
  assert.equal(shiftDates('11/30/2026', 1), '12/01/2026');
  assert.equal(shiftDates('<pubDate>Thu, 03 Dec 2026 11:11:03 EST</pubDate>', 4), '<pubDate>Mon, 07 Dec 2026 11:11:03 EST</pubDate>');
  assert.equal(shiftDates('1R01OH012668-01 NCT07968233', 30), '1R01OH012668-01 NCT07968233');
  assert.equal(shiftDates('2026-12-01', 0), '2026-12-01');
  assert.equal(shiftDates('"submission_status_date": "20261230"', 2), '"submission_status_date": "20270101"');
  assert.equal(shiftDates('"application_number": "20261230"', 2), '"application_number": "20261230"');
});

test('ClinicalTrials.gov: the recorded studies and the e2e study, in one page, dated from today', async () => {
  const res = await get('/ctgov/studies?format=json&pageSize=200');
  assert.equal(res.status, 200);
  const body = JSON.parse(res.text);
  assert.equal(body.nextPageToken, undefined);
  const ids = body.studies.map((/** @type {any} */ s) => s.protocolSection.identificationModule.nctId);
  assert.ok(ids.length > 1);
  assert.equal(ids.at(-1), 'NCT09990001');
  assert.ok(body.studies.some((/** @type {any} */ s) => s.hasResults && s.resultsSection));
  const e2e = body.studies.at(-1).protocolSection;
  assert.equal(e2e.sponsorCollaboratorsModule.leadSponsor.name, 'AstraZeneca');
  assert.equal(e2e.statusModule.studyFirstPostDateStruct.date, '2026-12-15');
});

test('NIH RePORTER and NSF page by offset within the dates asked for, and their totals are what they serve', async () => {
  const nih = JSON.parse((await get('/nih/projects/search', { method: 'POST', body: JSON.stringify({ offset: 0 }) })).text);
  assert.equal(nih.meta.total, nih.results.length);
  assert.ok(nih.results.length > 0);
  const past = JSON.parse((await get('/nih/projects/search', { method: 'POST', body: JSON.stringify({ offset: nih.meta.total }) })).text);
  assert.deepEqual(past.results, []);
  assert.equal((await get('/nih/projects/search', { method: 'POST', body: 'not json' })).status, 400);

  const nsf = JSON.parse((await get('/nsf/awards.json?keyword=RNA&offset=0')).text).response;
  assert.equal(nsf.metadata.totalCount, nsf.award.length);
  assert.deepEqual(JSON.parse((await get(`/nsf/awards.json?offset=${nsf.award.length}`)).text).response.award, []);

  const years = { award_notice_date: { from_date: '2023-01-01', to_date: '2023-12-31' } };
  const old = await get('/nih/projects/search', { method: 'POST', body: JSON.stringify({ offset: 0, criteria: years }) });
  assert.equal(JSON.parse(old.text).meta.total, 0, 'only the awards of the days asked for');
  assert.equal(JSON.parse((await get('/nsf/awards.json?dateStart=01/01/2023&dateEnd=12/31/2023')).text).response.metadata.totalCount, 0);
  assert.equal(JSON.parse((await get('/nsf/awards.json?dateStart=01/01/2023&dateEnd=12/31/2099')).text).response.metadata.totalCount, nsf.award.length);
});

test('bio.tools serves one page and no next one; the feeds answer RSS; one feed is always unavailable', async () => {
  const first = JSON.parse((await get('/biotools/t?format=json&page=1&per_page=100')).text);
  assert.equal(first.next, null);
  assert.ok(first.list.length > 0);
  assert.deepEqual(JSON.parse((await get('/biotools/t?page=2')).text).list, []);

  const feed = await get('/feeds/fda-press-releases.xml');
  assert.match(feed.headers.get('content-type') ?? '', /rss/);
  assert.match(feed.text, /<pubDate>Sun, 13 Dec 2026 11:11:03 EST<\/pubDate>/);
  assert.equal((await get('/feeds/nsf-news.xml')).status, 200);
  const down = await get('/feeds/unavailable.xml');
  assert.equal(down.status, 503);
  assert.equal(down.headers.get('retry-after'), '60');
  assert.equal((await get('/elsewhere')).status, 404);
});

test('openFDA and the bioRxiv API page by offset, and answer past the end as the real ones do', async () => {
  const drugs = JSON.parse((await get('/openfda/drug/drugsfda.json?search=x&skip=0')).text);
  assert.equal(drugs.meta.results.total, drugs.results.length);
  assert.equal(drugs.results[0].submissions[0].submission_status_date, '20261213');
  const past = await get(`/openfda/drug/drugsfda.json?skip=${drugs.results.length}`);
  assert.equal(past.status, 404);
  assert.equal(JSON.parse(past.text).error.code, 'NOT_FOUND');
  const devices = JSON.parse((await get('/openfda/device/pma.json?skip=1')).text);
  assert.equal(devices.results.length, devices.meta.results.total - 1);
  const label = JSON.parse((await get(`/openfda/drug/label.json?search=(${drugs.results[0].application_number})`)).text);
  assert.deepEqual(label.results[0].openfda.application_number, [drugs.results[0].application_number]);
  assert.equal((await get('/openfda/drug/label.json?search=(NDA000001)')).status, 404);

  const preprints = JSON.parse((await get('/biorxiv/details/medrxiv/2026-11-01/2026-12-01/0/json')).text);
  assert.equal(preprints.messages[0].status, 'ok');
  assert.equal(Number(preprints.messages[0].total), preprints.collection.length);
  assert.equal(preprints.collection[0].date, '2026-12-16');
  const done = JSON.parse((await get(`/biorxiv/details/biorxiv/2026-11-01/2026-12-01/${preprints.collection.length + 10}/json`)).text);
  assert.deepEqual(done, { messages: [{ status: 'no posts found' }], collection: [] });
});

test('PubMed finds the fixture articles by the NCT numbers a search names, and fetches them by PMID', async () => {
  const search = JSON.parse(
    (await get('/pubmed/esearch.fcgi?db=pubmed&retmode=json&retmax=1000&retstart=0&term=' + encodeURIComponent('NCT00000001[si] OR NCT07911553[si]')))
      .text
  );
  assert.deepEqual(search.esearchresult, { count: '2', retmax: '2', retstart: '0', idlist: ['99990001', '99990002'] });
  const none = JSON.parse((await get('/pubmed/esearch.fcgi?term=NCT00000001%5Bsi%5D')).text);
  assert.equal(none.esearchresult.count, '0');
  const fetched = await get('/pubmed/efetch.fcgi?db=pubmed&retmode=xml&id=99990001');
  assert.equal(fetched.status, 200);
  assert.match(fetched.text, /^<\?xml[\s\S]*<PMID Version="1">99990001<\/PMID>/);
  assert.doesNotMatch(fetched.text, /99990002/);
});

test('SEC EDGAR answers the recorded companies by CIK, 404 for any other and 403 to an undeclared client', async () => {
  const agent = { headers: { 'User-Agent': 'Example Labs admin@example.org' } };
  const facts = await get('/sec/api/xbrl/companyfacts/CIK0001551152.json', agent);
  assert.equal(JSON.parse(facts.text).facts['us-gaap'].CashAndCashEquivalentsAtCarryingValue.units.USD[0].val, 123456);
  const abbvie = await get('/sec/submissions/CIK0001551152.json', agent);
  assert.equal(abbvie.status, 200);
  const body = JSON.parse(abbvie.text);
  assert.equal(body.cik, '0001551152');
  assert.equal(body.filings.recent.accessionNumber.length, body.filings.recent.filingDate.length);
  assert.equal(body.filings.recent.form.filter((/** @type {string} */ f) => f === '8-K').length, 6);
  assert.ok(body.filings.recent.filingDate.every((/** @type {string} */ d) => d >= '2026-08-24'), 'dated from today');
  assert.equal(body.filings.recent.filingDate[0], '2026-11-28');
  assert.equal(JSON.parse((await get('/sec/submissions/CIK0000353278.json', agent)).text).name, 'NOVO NORDISK A S');
  assert.equal((await get('/sec/submissions/CIK0000000001.json', agent)).status, 404);
  assert.equal((await get('/sec/submissions/CIK0001551152.json', { headers: { 'User-Agent': 'curl/8' } })).status, 403);
});

test('EDGAR’s search and the Federal Register give the two dates of the FDA’s, in days from now', async () => {
  const agent = { headers: { 'User-Agent': 'Example Labs admin@example.org' } };
  const week = async (/** @type {string} */ from, /** @type {string} */ to) =>
    JSON.parse((await get(`/sec/search-index?q=PDUFA&startdt=${from}&enddt=${to}`, agent)).text).hits;
  const day = (/** @type {number} */ days) => new Date(now() + days * 86_400_000).toISOString().slice(0, 10);
  assert.equal((await week(day(-20), day(-14))).total.value, 0);
  const found = await week(day(-6), day(0));
  assert.equal(found.hits[0]._source.file_date, day(-2));
  const [accession, file] = found.hits[0]._id.split(':');
  const release = await get(`/sec/archive/1551152/${accession.replaceAll('-', '')}/${file}`, agent);
  assert.match(release.text, /PDUFA target action date of [A-Z][a-z]+ \d{1,2}, \d{4}\./);
  assert.equal((await get('/sec/search-index', { headers: { 'User-Agent': 'curl/8' } })).status, 403);
  const notices = JSON.parse((await get('/federal-register/documents.json')).text);
  assert.match(notices.results[0].dates, /^The meeting will be held on [A-Z][a-z]+ \d{1,2}, \d{4},/);
});

test('/_calls lists the source requests, oldest first', async () => {
  const calls = JSON.parse((await get('/_calls')).text);
  assert.ok(calls.length >= 10);
  assert.deepEqual(calls[0], { source: 'ctgov', method: 'GET', path: '/ctgov/studies?format=json&pageSize=200', at: new Date(now()).toISOString() });
  assert.ok(!calls.some((/** @type {{ path: string }} */ c) => c.path === '/_calls' || c.path === '/health'));
});

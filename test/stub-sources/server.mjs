// @ts-check
// The end-to-end stub sources, for tests only: never shipped, no dependencies. It answers the worker's
// ingestion requests at the Ingestion:Sources:<Source>:BaseUrl and Ingestion:Feeds:<id>:Url the e2e stack points at it
// (test/e2e/compose.e2e.yaml), from the adapters' recorded responses (backend/Biostox.Tests/Ingestion/Recorded, read
// only) plus the study and the PubMed articles in fixtures/ that the scenarios follow. Dates in the development sources move forward with
// the calendar: the recordings are from 2026-12-07, and every date in them is served shifted by the whole days since
// 2026-12-08, so the newest records are always about a day old.
//
//   GET  /ctgov/studies?...            ClinicalTrials.gov v2: ctgov-page.json's studies, ctgov-results.json's with posted
//                                      results and fixtures/ctgov-e2e.json's, in one page (no nextPageToken)
//   POST /nih/projects/search          NIH RePORTER v2: nih-page.json's awards of the dates asked for, from the request's
//                                      offset, meta.total how many those are
//   GET  /nsf/awards.json?offset=...   NSF Awards v1: nsf-page.json's awards of the dates asked for, from the offset,
//                                      totalCount how many those are
//   GET  /biotools/t?page=N            bio.tools: biotools-page.json's tools on page 1 (no next page), none after
//   GET  /openfda/drug/drugsfda.json?skip=N, /openfda/device/pma.json?skip=N
//                                      openFDA: openfda-drugs.json's and openfda-devices.json's results from the skip,
//                                      meta.results.total the number served; past the end, openFDA's 404 NOT_FOUND
//   GET  /openfda/drug/label.json      openFDA's labels: a made-up one for the first recorded approval, Eydenzelt
//   GET  /biorxiv/details/{biorxiv|medrxiv}/{from}/{to}/{cursor}/json
//                                      the bioRxiv API: <server>-page.json's preprints from the cursor, total the number
//                                      served; past the end, "no posts found"
//   GET  /sec/api/xbrl/companyfacts/CIK##########.json (synthetic cash value for ABBV)
//   GET  /sec/submissions/CIK##########.json
//                                      SEC EDGAR's submissions API: sec-abbvie.json (CIK 0001551152) and
//                                      sec-novo-nordisk.json (0000353278); any other CIK 404, as EDGAR answers for one it
//                                      doesn't know, and 403 to a User-Agent without a contact address, as EDGAR does
//   GET  /sec/search-index?startdt=...&enddt=...
//                                      EDGAR's full-text search: one press release of AbbVie's, filed two days ago, in the
//                                      week that has that day; 403 to an undeclared client, like the document
//   GET  /sec/archive/1551152/...      the release: the FDA is to decide on an application 60 days from now
//   GET  /federal-register/documents.json
//                                      the Federal Register: one notice of an advisory committee meeting 30 days from now
//   GET  /pubmed/esearch.fcgi?term=...&retstart=N
//                                      PubMed's E-utilities search: the PMIDs of fixtures/pubmed-e2e.xml's articles whose
//                                      ClinicalTrials.gov data bank lists an NCT number the term names (NCT07911553, a
//                                      bundled study: a results article and a review), from retstart
//   GET  /pubmed/efetch.fcgi?id=...    the PubmedArticleSet of those of the fixture's articles the ids name
//   GET  /feeds/fda-press-releases.xml, /feeds/nsf-news.xml    the recorded RSS feeds
//   GET  /feeds/unavailable.xml        503 with Retry-After: 60, so the stack always has one failing source
//   POST /hooks/briefings              204: somebody's own server that briefings are posted to
//
// Test controls:
//   GET  /_calls                       every source request so far, oldest first: { source, method, path, at }
//   GET  /health                       200 {"status":"ok"}
//
// Environment: STUB_HOST (127.0.0.1), PORT (8080), RECORDED_DIR and FIXTURES_DIR (the repository's, next to this file).
import { readFileSync } from 'node:fs';
import http from 'node:http';
import { fileURLToPath, pathToFileURL } from 'node:url';

const DAY_MS = 86_400_000;
/** The day the served dates are shifted from: the recordings' day plus one, so their newest records stay in the past. */
export const SHIFT_FROM = Date.UTC(2026, 11, 8);
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MAX_BODY = 1024 * 1024;
/** The companies whose EDGAR submissions are recorded, by CIK. */
const SEC_FILERS = new Map([
  ['0001551152', 'sec-abbvie.json'],
  ['0000353278', 'sec-novo-nordisk.json'],
]);
/** A label as openFDA serves one, for an approval that openfda-drugs.json records. Its text is made up. */
const LABEL = {
  set_id: '00000000-0000-4000-8000-000000761377',
  effective_time: '20261203',
  indications_and_usage: [
    '1 INDICATIONS AND USAGE EYDENZELT is a vascular endothelial growth factor (VEGF) inhibitor indicated for the treatment of patients with: Neovascular (Wet) Age-Related Macular Degeneration (AMD) ( 1.1 ) Diabetic Macular Edema (DME) ( 1.2 ) 1.1 Neovascular (Wet) Age-Related Macular Degeneration (AMD) 1.2 Diabetic Macular Edema (DME)',
  ],
  openfda: { application_number: ['BLA761377'], brand_name: ['EYDENZELT'] },
};
/** What EDGAR's fair access policy asks automated clients to declare: a contact address in the User-Agent. */
const SEC_CONTACT = /[^\s@]+@[^\s@]+\.[^\s@]+/;

const LONG_MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
/** The document that the e2e's FDA decision date comes from. */
const DECISION = { accession: '0001551152-26-009999', file: 'e2e-ex991.htm' };

/** The day `days` from `now`, as sources write it: 2026-12-04, or "December 4, 2026". @param {number} now @param {number} days */
const isoDay = (now, days) => new Date(now + days * DAY_MS).toISOString().slice(0, 10);
const longDay = (/** @type {number} */ now, /** @type {number} */ days) => {
  const t = new Date(now + days * DAY_MS);
  return `${LONG_MONTHS[t.getUTCMonth()]} ${t.getUTCDate()}, ${t.getUTCFullYear()}`;
};

/** Whole days from SHIFT_FROM to `now` (negative before it). */
export const shiftDays = (now = Date.now()) => Math.floor((now - SHIFT_FROM) / DAY_MS);

/** @param {number} year @param {number} month 1-12 @param {number} day @param {number} days */
const moved = (year, month, day, days) => new Date(Date.UTC(year, month - 1, day) + days * DAY_MS);
const two = (/** @type {number} */ n) => String(n).padStart(2, '0');

/**
 * Every date in `text` moved by `days`: ISO (2026-12-04, also before a time), NSF's 12/04/2026, RSS's
 * "Thu, 03 Dec 2026" (with its weekday recomputed) and openFDA's 20261203 in a JSON `…_date` field.
 * @param {string} text @param {number} days
 */
export function shiftDates(text, days) {
  if (days === 0) return text;
  return text
    .replace(/(?<!\d)(\d{4})-(\d{2})-(\d{2})(?!\d)/g, (_, y, m, d) => {
      const t = moved(+y, +m, +d, days);
      return `${t.getUTCFullYear()}-${two(t.getUTCMonth() + 1)}-${two(t.getUTCDate())}`;
    })
    .replace(/(?<!\d)(\d{2})\/(\d{2})\/(\d{4})(?!\d)/g, (_, m, d, y) => {
      const t = moved(+y, +m, +d, days);
      return `${two(t.getUTCMonth() + 1)}/${two(t.getUTCDate())}/${t.getUTCFullYear()}`;
    })
    .replace(/(_date": ")(\d{4})(\d{2})(\d{2})(?=")/g, (_, key, y, m, d) => {
      const t = moved(+y, +m, +d, days);
      return `${key}${t.getUTCFullYear()}${two(t.getUTCMonth() + 1)}${two(t.getUTCDate())}`;
    })
    .replace(/\b(?:Sun|Mon|Tue|Wed|Thu|Fri|Sat), (\d{1,2}) (Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) (\d{4})\b/g, (_, d, mon, y) => {
      const t = moved(+y, MONTHS.indexOf(mon) + 1, +d, days);
      return `${WEEKDAYS[t.getUTCDay()]}, ${two(t.getUTCDate())} ${MONTHS[t.getUTCMonth()]} ${t.getUTCFullYear()}`;
    });
}

/**
 * The articles of a PubmedArticleSet, each with its PMID, the NCT numbers its ClinicalTrials.gov data bank lists and
 * its own XML (the fixture is ours, so a regular expression reads it).
 * @param {string} xml
 */
export function pubmedArticles(xml) {
  return [...xml.matchAll(/<PubmedArticle>[\s\S]*?<\/PubmedArticle>/g)].map(([article]) => ({
    pmid: /<PMID[^>]*>(\d+)<\/PMID>/.exec(article)?.[1] ?? '',
    trials: [...article.matchAll(/<AccessionNumber>(NCT\d{8})<\/AccessionNumber>/g)].map((m) => m[1]),
    xml: article,
  }));
}

/**
 * The stub's request handler over the recordings in `recordedDir` and the fixtures in `fixturesDir`.
 * @param {{ recordedDir: string, fixturesDir: string, now?: () => number }} options
 */
export function createStub({ recordedDir, fixturesDir, now = Date.now }) {
  /** @type {{ source: string, method: string, path: string, at: string }[]} */
  const calls = [];
  const read = (/** @type {string} */ dir, /** @type {string} */ name) => readFileSync(`${dir}/${name}`, 'utf8');
  /** A recording or fixture with its dates moved to today's calendar. */
  const shifted = (/** @type {string} */ dir, /** @type {string} */ name) => shiftDates(read(dir, name), shiftDays(now()));
  const json = (/** @type {string} */ dir, /** @type {string} */ name) => JSON.parse(shifted(dir, name));

  /** @param {http.ServerResponse} res @param {number} status @param {string} body @param {string} type */
  const send = (res, status, body, type, headers = {}) => {
    res.writeHead(status, { 'Content-Type': type, ...headers });
    res.end(body);
  };
  /** @param {http.ServerResponse} res @param {number} status @param {unknown} body */
  const sendJson = (res, status, body) => send(res, status, JSON.stringify(body), 'application/json');
  /** The offset a request asks for: a non-negative integer, else 0. */
  const offsetOf = (/** @type {unknown} */ value) => {
    const n = Number(value);
    return Number.isInteger(n) && n > 0 ? n : 0;
  };

  /** @param {http.IncomingMessage} req @param {http.ServerResponse} res @param {string} body */
  function handle(req, res, body) {
    const url = new URL(req.url ?? '/', 'http://stub');
    const path = url.pathname;
    if (path === '/health') return sendJson(res, 200, { status: 'ok' });
    if (path === '/_calls') return sendJson(res, 200, calls);

    const source = path.split('/')[1] ?? '';
    calls.push({ source, method: req.method ?? 'GET', path: path + url.search, at: new Date(now()).toISOString() });

    if (req.method === 'GET' && path === '/ctgov/studies') {
      const recorded = ['ctgov-page.json', 'ctgov-results.json'].flatMap((name) => json(recordedDir, name).studies);
      const studies = [...recorded, ...json(fixturesDir, 'ctgov-e2e.json').studies];
      return sendJson(res, 200, { studies });
    }
    if (req.method === 'POST' && path === '/nih/projects/search') {
      let asked;
      try {
        asked = JSON.parse(body);
      } catch {
        return sendJson(res, 400, { message: 'The request body is not JSON.' });
      }
      const offset = offsetOf(asked.offset);
      const { from_date: from = '', to_date: to = '9999' } = asked.criteria?.award_notice_date ?? {};
      const page = json(recordedDir, 'nih-page.json');
      const found = page.results.filter((/** @type {any} */ { award_notice_date: date }) => date.slice(0, 10) >= from && date.slice(0, 10) <= to);
      return sendJson(res, 200, { meta: { ...page.meta, total: found.length, offset, limit: 500 }, results: found.slice(offset) });
    }
    if (req.method === 'GET' && path === '/nsf/awards.json') {
      const page = json(recordedDir, 'nsf-page.json');
      const offset = offsetOf(url.searchParams.get('offset'));
      // MM/DD/YYYY as a date that sorts.
      const day = (/** @type {string} */ us) => us.replace(/^(\d{2})\/(\d{2})\/(\d{4})$/, '$3-$1-$2');
      const [from, to] = [day(url.searchParams.get('dateStart') ?? ''), day(url.searchParams.get('dateEnd') ?? '12/31/9999')];
      const awards = page.response.award.filter((/** @type {any} */ { date }) => day(date) >= from && day(date) <= to);
      return sendJson(res, 200, {
        response: { award: awards.slice(offset), metadata: { offset, rpp: 25, totalCount: awards.length } },
      });
    }
    if (req.method === 'GET' && path === '/biotools/t') {
      const page = JSON.parse(read(recordedDir, 'biotools-page.json'));
      const first = (url.searchParams.get('page') ?? '1') === '1';
      return sendJson(res, 200, { count: page.list.length, next: null, previous: null, list: first ? page.list : [] });
    }
    const openfda = /^\/openfda\/(drug\/drugsfda|device\/pma)\.json$/.exec(path);
    if (req.method === 'GET' && openfda) {
      const page = json(recordedDir, openfda[1] === 'drug/drugsfda' ? 'openfda-drugs.json' : 'openfda-devices.json');
      const skip = offsetOf(url.searchParams.get('skip'));
      const results = page.results.slice(skip);
      if (!results.length) return sendJson(res, 404, { error: { code: 'NOT_FOUND', message: 'No matches found!' } });
      return sendJson(res, 200, { meta: { ...page.meta, results: { skip, limit: 100, total: page.results.length } }, results });
    }
    if (req.method === 'GET' && path === '/openfda/drug/label.json') {
      if (!url.searchParams.get('search')?.includes(LABEL.openfda.application_number[0]))
        return sendJson(res, 404, { error: { code: 'NOT_FOUND', message: 'No matches found!' } });
      return sendJson(res, 200, { meta: { results: { skip: 0, limit: 40, total: 1 } }, results: [LABEL] });
    }
    const preprints = /^\/biorxiv\/details\/(biorxiv|medrxiv)\/[^/]+\/[^/]+\/(\d+)\/json$/.exec(path);
    if (req.method === 'GET' && preprints) {
      const page = json(recordedDir, `${preprints[1]}-page.json`);
      const cursor = offsetOf(preprints[2]);
      const collection = page.collection.slice(cursor);
      if (!collection.length) return sendJson(res, 200, { messages: [{ status: 'no posts found' }], collection: [] });
      const total = page.collection.length;
      return sendJson(res, 200, {
        messages: [{ status: 'ok', cursor, count: collection.length, total: String(total) }],
        collection,
      });
    }
    const sec = /^\/sec\/(?:submissions|api\/xbrl\/companyfacts)\/CIK(\d{10})\.json$/.exec(path);
    if (req.method === 'GET' && sec) {
      if (!SEC_CONTACT.test(req.headers['user-agent'] ?? ''))
        return send(res, 403, 'Your request has been identified as part of an undeclared automated tool.', 'text/html');
      if (path.includes('/companyfacts/')) {
        if (sec[1] !== '0001551152') return sendJson(res, 404, {});
        const cash = { val: 123456, filed: '2025-11-05', end: '2025-09-30', accn: '0001551152-25-000099', form: '10-Q' };
        return sendJson(res, 200, {
          cik: 1551152,
          facts: { 'us-gaap': { CashAndCashEquivalentsAtCarryingValue: { units: { USD: [cash] } } } },
        });
      }
      const file = SEC_FILERS.get(sec[1]);
      if (!file) return send(res, 404, '<Error><Code>NoSuchKey</Code></Error>', 'application/xml');
      return sendJson(res, 200, json(recordedDir, file));
    }
    if (req.method === 'GET' && (path === '/sec/search-index' || path.startsWith('/sec/archive/'))) {
      if (!SEC_CONTACT.test(req.headers['user-agent'] ?? '')) return send(res, 403, 'Undeclared automated tool.', 'text/html');
      if (path === '/sec/search-index') {
        const filed = isoDay(now(), -2);
        const asked = (url.searchParams.get('startdt') ?? '') <= filed && filed <= (url.searchParams.get('enddt') ?? '');
        const hit = {
          _id: `${DECISION.accession}:${DECISION.file}`,
          _source: { ciks: ['0001551152'], file_date: filed, form: '8-K', file_type: 'EX-99.1', adsh: DECISION.accession },
        };
        return sendJson(res, 200, { hits: { total: { value: asked ? 1 : 0, relation: 'eq' }, hits: asked ? [hit] : [] } });
      }
      if (path !== `/sec/archive/1551152/${DECISION.accession.replaceAll('-', '')}/${DECISION.file}`) return send(res, 404, 'Not found', 'text/html');
      const sentence = `The U.S. FDA accepted the application and set a PDUFA target action date of ${longDay(now(), 60)}.`;
      return send(res, 200, `<html><body><p>AbbVie reports E2E news. ${sentence} A call follows.</p></body></html>`, 'text/html');
    }
    if (req.method === 'GET' && path === '/federal-register/documents.json') {
      const notice = {
        document_number: '2026-99999',
        title:
          'E2E Drugs Advisory Committee; Notice of Meeting; Establishment of a Public Docket; Request for Comments-New Drug Application 999999 for E2E-101 Tablets',
        abstract: 'The Food and Drug Administration (FDA) announces a forthcoming public advisory committee meeting.',
        dates: `The meeting will be held on ${longDay(now(), 30)}, from 9 a.m. to 4 p.m. Eastern Time.`,
        publication_date: isoDay(now(), -3),
        html_url: 'https://www.federalregister.gov/documents/2026/12/01/2026-99999/e2e',
        docket_ids: ['Docket No. FDA-2026-N-99999'],
      };
      return sendJson(res, 200, { count: 1, total_pages: 1, results: [notice] });
    }
    if (req.method === 'GET' && (path === '/pubmed/esearch.fcgi' || path === '/pubmed/efetch.fcgi')) {
      const articles = pubmedArticles(read(fixturesDir, 'pubmed-e2e.xml'));
      if (path === '/pubmed/esearch.fcgi') {
        const asked = new Set((url.searchParams.get('term') ?? '').toUpperCase().match(/NCT\d{8}/g) ?? []);
        const found = articles.filter((a) => a.trials.some((t) => asked.has(t))).map((a) => a.pmid);
        const start = offsetOf(url.searchParams.get('retstart'));
        const idlist = found.slice(start, start + 1000);
        return sendJson(res, 200, {
          header: { type: 'esearch', version: '0.3' },
          esearchresult: { count: String(found.length), retmax: String(idlist.length), retstart: String(start), idlist },
        });
      }
      const ids = new Set((url.searchParams.get('id') ?? '').split(','));
      const xml = articles.filter((a) => ids.has(a.pmid)).map((a) => a.xml).join('\n');
      return send(res, 200, `<?xml version="1.0" ?>\n<PubmedArticleSet>\n${xml}\n</PubmedArticleSet>\n`, 'text/xml; charset=UTF-8');
    }
    if (req.method === 'GET' && path === '/feeds/fda-press-releases.xml')
      return send(res, 200, shifted(recordedDir, 'fda-press-releases.xml'), 'application/rss+xml; charset=utf-8');
    if (req.method === 'GET' && path === '/feeds/nsf-news.xml')
      return send(res, 200, shifted(recordedDir, 'nsf-news.xml'), 'application/rss+xml; charset=utf-8');
    if (req.method === 'GET' && path === '/feeds/unavailable.xml')
      return send(res, 503, 'Unavailable', 'text/plain', { 'Retry-After': '60' });
    if (req.method === 'POST' && path === '/hooks/briefings') return send(res, 204, '', 'text/plain');
    return sendJson(res, 404, { message: 'Not found' });
  }

  /** @param {http.IncomingMessage} req @param {http.ServerResponse} res */
  return (req, res) => {
    /** @type {Buffer[]} */
    const chunks = [];
    let size = 0;
    req.on('data', (/** @type {Buffer} */ chunk) => {
      size += chunk.length;
      if (size <= MAX_BODY) chunks.push(chunk);
    });
    req.on('end', () => {
      if (size > MAX_BODY) return sendJson(res, 413, { message: 'Too large' });
      try {
        handle(req, res, Buffer.concat(chunks).toString('utf8'));
      } catch (error) {
        sendJson(res, 500, { message: String(error) });
      }
    });
  };
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const here = fileURLToPath(new URL('.', import.meta.url));
  const recordedDir = process.env.RECORDED_DIR ?? `${here}../../backend/Biostox.Tests/Ingestion/Recorded`;
  const fixturesDir = process.env.FIXTURES_DIR ?? `${here}fixtures`;
  const host = process.env.STUB_HOST ?? '127.0.0.1';
  const port = Number(process.env.PORT ?? 8080);
  http.createServer(createStub({ recordedDir, fixturesDir })).listen(port, host, () => {
    console.log(`stub sources on http://${host}:${port} (dates shifted ${shiftDays()} days)`);
  });
}

# End-to-end tests

Scenarios that drive the real stack (nginx, the API, the worker and PostgreSQL) in headless browsers with
`@playwright/test`. Everything outside Biostox is a stand-in, so a run needs no account and reaches no public service:

- **Accounts** is `@jagveer/platform/test-accounts`, which signs people in and answers the service API. The scenarios
  make people, teams, roles and plans in it (`lib/accounts.ts`).
- **Sources, market data and AI** are `test/stub-sources`, `stub-markets.mjs` and `test/stub-model`. The worker
  ingests from the stubs at startup exactly as it would from the real services.

CI runs the `app` and visual projects on every push to `main` (`cloudbuild/ci.yaml`).

## Run it

From the repository root, with Docker and Node.js 22.22.3+ (22.x) or 24.15+ (24.x). Every name and port is the suite's default; pick others if
they're taken.

```bash
# 1. The tools, once: the shared packages (Accounts' stand-in is one of them), the test packages and Chromium.
python3 -I cloudbuild/packages.py && export NPMRC="$HOME/.npmrc"
(cd spa/biostox && npm ci)
(cd test/e2e && npm ci && npx playwright install chromium)

# 2. The stack, built from this checkout.
export HTTP_PORT=18140 POSTGRES_PORT=18141 ACCOUNTS_PORT=18142 STUB_MARKETS_PORT=18144 STUB_MODEL_PORT=18145 STUB_SOURCES_PORT=18146
export COMPOSE_PROJECT_NAME=biostox-e2e COMPOSE_FILE=compose.yaml:test/e2e/compose.e2e.yaml
docker compose up -d --build --wait --wait-timeout 600

# 3. The scenarios, then what the pages look like.
(cd test/e2e && npm test)
(cd test/e2e && npm run test:visual)

# 4. Optional: sign-in, Explore and Catalogs in Firefox and WebKit.
(cd test/e2e && npx playwright install firefox webkit && npm run test:browsers)

# 5. Remove the stack, including its database.
docker compose down -v
```

`npm test -- -g "a pasted link"` runs one scenario, `npx playwright show-report` opens the last report. Repeat step 3
as often as you like: each run names its teams, keys and suggestions with its own suffix (`E2E_RUN`). Recreate the
stack once it's a week old (New's first window) or after ten runs in a day (the limit on suggested tools).

Before the first scenario `lib/global-setup.ts` waits until every source has been tried, bio.tools' entries are in
Catalogs, prices are cached and the bundled records are reclassified, so no scenario counts records while they are
still arriving. On a new stack that takes about half a minute. `lib/db.ts` finds the stack's PostgreSQL from the port
of `APP`.

The images are named `biostox-e2e-*:local`, so a test stack never overwrites the ones a development stack uses. Set
`E2E_IMAGE_PREFIX` as well to keep two test stacks on one machine apart.

### Environment

| Variable | Default | |
|---|---|---|
| `APP` | `http://localhost:18140` | the app (the frontend's nginx) |
| `ACCOUNTS` | `http://localhost:18142` | the stand-in for Accounts |
| `STUB_MARKETS` | `http://localhost:18144` | the stub Finnhub and Polygon |
| `STUB_MODEL` | `http://localhost:18145` | the stub model |
| `STUB_SOURCES` | `http://localhost:18146` | the stub sources |
| `E2E_OUT` | `test-results/screenshots/` | screenshots |
| `E2E_RUN` | a random suffix | names what this run creates |
| `E2E_FIRST_RESULTS_MS` | `60000` | how long Explore may take to show results after a page load (the Body lens builds its anatomy model first, slowly with software WebGL) |
| `E2E_INGESTION_MS` | `240000` | how long the setup waits for the first ingestion pass |
| `CHROME` | Playwright's Chromium | a Chrome executable to use instead |

Set `APP`, `ACCOUNTS` and the `STUB*` addresses to match when you change the ports. Every stub lists the requests it got at
`/_calls`.

## What's here

| Path | |
|---|---|
| `compose.e2e.yaml` | the stack, on top of `compose.yaml`; its header says what each part is for |
| `lib/` | people and their workspaces (`accounts.ts`), sign-in, the API and MCP clients, axe, SQL in the stack's database |
| `specs/app/` | the scenarios, one file per area. `a11y` runs axe on every page at desktop and phone width; add a new page or dialog to it |
| `specs/visual/` | the ten lenses, navigation on a phone, and every page in both themes, on a desktop and a phone |
| `specs/browsers/` | the smoke test for Firefox and WebKit |

A scenario makes the people it needs (`ensurePerson`). `cora` is the catalog curator, whose subject `compose.e2e.yaml` names
in `Catalogs:Curators`. A browser learns of a change to someone's workspaces when it next gets a token, so sign it in again
after one.

## The stub sources

`test/stub-sources/server.mjs` (no dependencies; its own checks: `cd test/stub-sources && npm test`) serves the
adapters' recorded responses from `backend/Biostox.Tests/Ingestion/Recorded` (mounted read only; re-record them with
`scripts/discovery/record-source-fixtures.py`) and one study of its own, `fixtures/ctgov-e2e.json`: "E2E Stub Study
of AZD0000 in Chronic Heart Failure" (`ctg-nct09990001`), sponsored by AstraZeneca so it links to the company `AZN`,
with sites in Boston and Gothenburg. Every date in a development source is served moved forward by the days since
2026-12-08, so the newest records are always about a day old (and inside a 30-day window).

| Request | Answer |
|---|---|
| `GET /ctgov/studies` | the recorded studies and the e2e study, in one page |
| `POST /nih/projects/search` | the recorded awards from the request's `offset`; `meta.total` is the number served |
| `GET /nsf/awards.json` | the recorded awards from `offset` (the classifier keeps one of them, already in the bundled collection) |
| `GET /biotools/t?page=1` | the recorded bio.tools page (eight tools map to Catalogs); no next page |
| `GET /sec/submissions/CIK##########.json` | the recorded EDGAR submissions of AbbVie (`0001551152`) and Novo Nordisk (`0000353278`); 404 for any other CIK and 403 to a User-Agent without a contact address, as EDGAR answers |
| `GET /sec/search-index`, `/sec/archive/…` | EDGAR's full-text search, which finds one press release of AbbVie's from two days ago, and the release: the FDA is to decide 60 days from now |
| `GET /federal-register/documents.json` | one notice of an FDA advisory committee meeting, 30 days from now |
| `GET /pubmed/esearch.fcgi?term=…` | the PMIDs of `fixtures/pubmed-e2e.xml`'s articles whose ClinicalTrials.gov data bank lists an NCT number the term names: a results article and a review (which Biostox leaves out) on the bundled study `ctg-nct07911553` |
| `GET /pubmed/efetch.fcgi?id=…` | those of the fixture's articles the ids name, as PubMed XML |
| `GET /feeds/fda-press-releases.xml`, `/feeds/nsf-news.xml` | the recorded RSS feeds |
| `GET /feeds/unavailable.xml` | 503 with `Retry-After: 60`: the stack's one failing source, "Unavailable feed (e2e)" |
| `GET /_calls` | every source request so far (`source`, `method`, `path`, `at`) |

The worker may reach the stubs because `compose.e2e.yaml` names them in `Outbound:AllowedHosts`.

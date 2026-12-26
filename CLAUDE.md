# CLAUDE.md

Guidance for coding agents working in this repository.

Biostox is an explorer for the biotechnology industry. **Explore** shows one result set of studies, awards, approvals,
preprints, filings, news and announcements through ten lenses; Programs, Calendar, Today, New, company pages and
**Catalogs** are built on the same records, which a worker keeps current from public sources. It runs next to
**Accounts**, which holds people, workspaces, roles, plans, usage and email. AGPL-3.0-only.

| Before changing | Read |
|---|---|
| what the product does today | [docs/explore.md](docs/explore.md), [docs/status.md](docs/status.md) |
| a source, how records are classified or placed | [docs/sources.md](docs/sources.md) |
| Catalogs, suggestions, curation | [docs/catalogs.md](docs/catalogs.md) |
| roles, follows, New, feeds, plans, usage | [docs/workspaces.md](docs/workspaces.md) |
| a route or a problem type | [docs/api.md](docs/api.md) |
| Ask, MCP tools, API keys, assistant connections | [docs/agents.md](docs/agents.md) |
| a setting | [docs/configuration.md](docs/configuration.md); the ones every app has are in `docs/shared-settings.md`, a copy |
| end-to-end scenarios | [test/e2e/README.md](test/e2e/README.md) |

## Layout

```text
backend/            .NET 10 (Biostox.slnx): Biostox.Api (minimal APIs), Application (MediatR handlers with their
                    validators), Domain, Infrastructure (EF Core, source adapters, AI and market data clients), Tests
spa/biostox/        Angular 22 (standalone components, signals, Tailwind 4, Three.js lenses)
catalog/            Bundled data, embedded in the backend: discovery/, browse/ (Catalogs), research/ (issuers), gazetteer/
scripts/            The builders of catalog/ and of the anatomy meshes; compose-smoke.sh
test/               e2e/ (Playwright, with the shared packages' stand-in for Accounts), stub-sources/, stub-model/
deploy/product.json The features, limits and meters that a plan catalog may use for Biostox
docker/, charts/biostox/, cloudbuild/    images, the Helm chart (ci/ has its checks), CI and releases
```

## Commands

From the repository root. `python3 -I cloudbuild/packages.py` first: it logs npm in to the private registry of the
shared packages for an hour and fills `backend/vendor/`.

```bash
./test.sh                                      # every unit test suite
docker compose up -d --wait postgres           # localhost:5432, for database-backed tests
BIOSTOX_TEST_POSTGRES="Host=localhost;Port=5432;Username=biostox;Password=biostox" dotnet test backend/Biostox.slnx
(cd spa/biostox && npm ci && npm run lint && npm run typecheck && npm test -- --watch=false && npm run build)
backend/scripts/add-migration.sh <Name>        # then backend/scripts/check-migrations.sh
charts/biostox/ci/template-assertions.sh       # after any chart change, with helm lint (CONTRIBUTING.md)
make -C ../accounts/dev up DEV_APP=biostox     # develop on the host (CONTRIBUTING.md, "Development setup")
```

## How it fits together

- One backend image is the API (`App:Role=api`) or the worker (`worker`: ingestion, market data, erasures). One
  PostgreSQL database, two DbContexts (Workspaces, Intelligence), migrated by the API or a Helm Job.
- **Explore's store** is the Intelligence context. Filters and counts are SQL over the `FacetKeys` and `CellKeys`
  columns, never in memory. Everything that lists records (saved views, Calendar, New, feeds, MCP) reuses its WHERE
  builder. The structure taxonomy is code (`ExploreTaxonomy`).
- **Ingestion:** `IngestionWorker` runs one adapter per source with a lease on its `SourceStates` row, and writes each
  page and its cursor in one transaction through `IDevelopmentWriter`. A cursor never passes an incomplete page, and an
  older revision never replaces a newer one. `DevelopmentRules` classifies records: raise
  `ExploreTaxonomy.ClassificationRevision` with a rule change and the worker reclassifies what is stored.
- **`FirstSeenAt` follows commit order** (stamped under the writer's lock); New's markers and feeds depend on it.
- **One tool registry** (`IToolRegistry`) serves `/mcp` and Ask. A tool sends the same MediatR request as the REST
  route, so access, product and limits apply unchanged.
- Workspace routes are `/api/workspaces/{slug}/...`; every handler starts with `WorkspaceAccess.RequireAsync`,
  which also checks the plan and the role. A workspace the caller can't read is not found.
- The web app has no build-time settings: it loads `GET /api/config` first. Explore's state lives in the address
  (`features/explore/explore-url.ts`), loaded by `core/intelligence/explore.state.ts`.

## Rules

- **Accounts is required.** Don't add a way to run without it, or anything it owns: teams, members, invitations, plans,
  billing, email, profiles, reports.
- **Shared code** is in the shared packages' repository: design, Angular and .NET packages, and the originals of the build
  scripts, lint rules and image digests that are copied here (a copy says so: never edit it). What two apps need is built
  there. Its `CLAUDE.md` and `docs/standards.md` say what belongs there and how to upgrade.
  `python3 -I cloudbuild/packages.py` gets the packages this checkout locks, for an hour.
- **No hosted values here**: project IDs, domains, prices, plan IDs, secrets. `.env` and
  `config/appsettings.extra.json` are never committed. Only the README's links to the running app, TRADEMARKS.md, NOTICE
  and `Links:Source` name the company or its addresses.
- **Everything optional is off by default** (only live ingestion is on) and never needed at startup; a provider chosen
  without its required settings stops startup, and the chart's schema refuses the same values.
- **A new setting** needs a typed options class validated on start, a safe default, a line in `docs/configuration.md`,
  the chart (`values.yaml`, `values.schema.json`, `_helpers.tpl`) and, for a secret, the chart Secret.
- **Backend:** commands and queries are `sealed record`s with their handler and validator in the same file; DTOs are
  `sealed record`s in the endpoint file; entities have private setters. Enums are strings. Errors that clients branch on
  are `ProblemException`s with a stable `type`, listed in `docs/api.md`; the rest are `RuleException`s. A route is closed to
  API keys unless it says `AllowKeys("<permission>")`.
- **Source URLs are fetched only through `OutboundHttp`** (`SourceClient` for adapters), and suggested websites never.
  Keep only the fields `docs/sources.md` describes.
- **Untrusted text:** everything from a source, a person or a tool. `UntrustedText` cleans it before it is stored, one
  bad record is skipped rather than the page, a prompt marks it as data, and nothing renders it as HTML.
- **Bundled data is generated:** change the inputs and rerun the builder in `scripts/`, never edit `collection.json`.
  Every record keeps its source link. An import never overwrites a stored record.
- **Tools:** a tool's `Clients` say who may use it (Ask, API keys, connections). A snapshot pins every tool's title,
  clients and schemas: a change to it needs a review, then regenerate it with `BIOSTOX_UPDATE_TOOL_SCHEMAS=1`. API keys
  and connections never return licensed prices.
- **Web app:** `@if`/`@for`, `AuthService` rather than a provider SDK, `WorkspaceService` for `canEdit` and
  `hasFeature`. No fixed colours: use the design package's tokens, `.dark-area` for 3D views and `--data-1` to
  `--data-6` for kinds. The error interceptor shows API errors, so an `error:` handler only resets its own state.
- **Accessibility:** axe runs on every page. Add a new page to `test/e2e/specs/app/a11y.spec.ts` (two widths, and its
  dialogs and open states) and to `test/e2e/specs/visual/themes.spec.ts` (light and dark).
- **CSP** is strict (`script-src 'self'`); new origins go through the `CSP_*` variables.
- **Docs:** each page of `docs/` starts with `title` and a quoted `description`, has no `# Title` or raw HTML, and is
  imported by the product site. No planning notes there. A change people notice gets a line in CHANGELOG.md.
- **CI** is `cloudbuild/ci.yaml`: a new check runs under `cb_check` and is named in the last step's `cb_verify_ci`.
  `cloudbuild/images.txt` lists what is published.

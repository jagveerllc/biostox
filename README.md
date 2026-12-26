# Biostox

[![License: AGPL-3.0-only](https://img.shields.io/badge/license-AGPL--3.0--only-blue.svg)](LICENSE)

Biostox is an explorer for the **biotechnology industry**: what is being
studied, funded and announced across biopharma, diagnostics, synthetic
biology, industrial biotechnology, food, agriculture, the environment and
research tools, and where it sits in the body, the cell, the ecosystem, the
factory and the market.

- **Explore**: one result set seen through ten lenses. Body (3D anatomy),
  Cell, Ecosystem, Production, Industry, Consumer and Laboratory place each
  record on the structure it is about; Globe shows where studies run and
  awardees are; Network links the organizations, interventions and
  publishers they name; Markets shows the publicly listed companies involved,
  with a treemap, comparison of up to five companies, optional SEC
  financials and price charts when a provider supplies daily closes
- Five **Journeys** guide you through the same records, from DNA and
  sequencing to clinical studies, funding, manufacturing and everyday
  products. Teachers can make their own and share them as a link. Try **Immersive** for a larger model or pick a metric to
  compare activity, awards, growth and listed companies across lenses
- **Who gets the funding** adds up NIH and NSF awards for any topic by
  organization, with the place and the amounts of each agency
- **What changed this quarter** compares studies, results, approvals and awards
  for any topic with the quarter before, ready to copy into a slide
- **Trials recruiting near a place** lists the studies that take participants
  within a distance of a city, with who can join and the registry's page
- **Programs** gathers the sources for each of 20 reviewed programs in a
  timeline. Compare a study registration, an article and an approval
  without assuming that one implies the next
- **Today** opens with what is new in what you follow. Paste a list of
  companies, drugs, conditions or trial numbers to start. **New**
  keeps arrivals and changes for review. **Calendar** lists the studies
  that are due, overdue, waiting for results or stopped, and the FDA's decisions and
  meetings ahead. Save a view privately in your personal workspace or
  share it explicitly in a team ([explore and follow](docs/explore.md))
- Every record links to its source, shows the text that placed it in each
  lens, and says what that kind of record does and doesn't establish
- Bookmark or send a teammate an Explore link with the lens, record
  filters, search and open record. Layout and replay position stay local
- The worker checks ClinicalTrials.gov, NIH RePORTER, NSF, openFDA,
  bioRxiv, medRxiv and news feeds without API keys or AI. It revisits
  known studies, adds older active ones gradually and links PubMed articles
  to registrations. See [sources](docs/sources.md) for coverage and limits
- A bundled collection of 437 clinical study registrations, NIH and NSF
  awards, and agency and company announcements, so a new install isn't empty
  and works offline
- **Catalogs** combines 143 bundled entries with tools from bio.tools.
  Browse models, software, instruments, companies and datasets, check
  licences, or suggest a tool for [curator review](docs/catalogs.md)
- Get a [summary by email](docs/workspaces.md#email-summaries) every day or
  every week, or create a private [Atom feed](docs/workspaces.md#feeds) for
  New or a saved view
- Connect [ChatGPT, Claude, Gemini, Codex or Claude Code](docs/connect.md). Trace
  program evidence, compare companies and export research. Separately allow
  personal follow and review actions or saving views
- **[API keys](docs/agents.md#api-keys)** for scripts and MCP clients. Open
  **Settings → API keys**, choose one workspace and optionally allow
  changes to your follows
- **Ask**: with an AI provider, ask from Explore, a record or a company.
  Follow a numbered citation back to its source record or explore it
  with the original filters. Ask uses a subset of the read tools available to agents ([agents](docs/agents.md#ask-the-in-app-assistant))
- Optional AI: labelled summaries and topic links for ingested records,
  within a daily token budget
- A personal [workspace](docs/workspaces.md) for everyone, and teams with
  Owner, Admin, Member and Viewer roles, managed in Accounts
- A choice of AI providers (Gemini, Vertex AI, Anthropic or any OpenAI-compatible
  API, including local models)

Start with the [first-visit guide](docs/getting-started.md), check
[coverage and limits](docs/status.md), or browse the [documentation](docs/README.md).
Biostox links records by topic. It offers no medical or investment advice.

## Quick start

Biostox runs with **Accounts**, which holds people, teams, plans and usage.
Accounts' development stack starts the two together, already connected, on one
machine. With its checkout next to this one:

```bash
make -C ../accounts/dev up
make -C ../accounts/dev seed   # people, a team and plans to sign in with
```

It prints every address and login. After you sign in, Explore opens on the Body
lens with every record. Try **Heart**, switch to **Globe**, then open a result
to see its sources. The worker checks public sources in the background: open
**Sources** in Explore to see progress.

To run Biostox against an Accounts you already have, copy `.env.example` to
`.env`, fill in its **Accounts** section and set `APP_SIGNING_SECRET` to a private, random
value of at least 32 characters. Generate it once with `openssl rand -hex 32`. Then run
`docker compose up -d --build --wait`. The images build with shared packages
from a private registry until those are published: with access to it, run
`python3 -I cloudbuild/packages.py` and `export NPMRC="$HOME/.npmrc"` first.
Set `POSTGRES_PASSWORD` before the first start: it only applies when the
database volume is created. For a first run with only the bundled data, set
`Ingestion__Enabled=false`.

## Install on Kubernetes

Build the two images from one checkout, push them under one tag to a registry
your cluster can read, and install `charts/biostox` with your Accounts
settings. [docs/self-hosting.md](docs/self-hosting.md) has the values file to
start from, and covers the database, Ingress or Gateway API, secrets, backups
and upgrades.

## Configuration

Everything is configured at runtime through environment variables, Helm values
or an optional JSON file; nothing is baked into the images. Accounts is
required. The main optional switches:

| Setting | Options | Default |
|---|---|---|
| Live sources (`Ingestion:*`) | Studies, awards, approvals, preprints, publications, news and bio.tools | on (AI enrichment off) |
| SEC data (`Ingestion:Sources:Sec:UserAgent`) | Filings and company financials, with operator name and contact email | off |
| [Connected assistants](docs/agents.md), `/mcp` and API keys (`Features:connectors`, `Features:mcp`, `Features:apiKeys`) | on or off for the whole server | on |
| AI (`Ai:Provider`) | `none`, `gemini`, `vertex`, `openai`, `anthropic` | `none` (Ask and AI enrichment can't run) |
| Catalog curators (`Catalogs:Curators`) | The people who review suggested tools | none |
| Market data (`Finnhub:ApiKey`, `Polygon:ApiKey`) | Quotes (Finnhub) and daily closes (Polygon or eligible Finnhub plans) | off |
| Database | bundled PostgreSQL or any PostgreSQL 16+ | bundled |
| Links (`Links:*`) | documentation, support, terms, privacy and more | none |

[Shared settings](docs/shared-settings.md) has what every app reads the same way, such as Accounts, the name and look and
the links. [Configuration](docs/configuration.md) has the rest. With Compose, write any setting in `.env`
(`Ai__Provider=gemini`). Compose also mounts the ignored `./config` directory read-only into the backend services
(override with `BIOSTOX_CONFIG_DIRECTORY`) for settings that are easier as JSON, such as extra ingestion feeds.

## Development

Use the .NET 10 SDK, Node.js 22.22.3+ and Docker with Compose v2.
[CONTRIBUTING.md](CONTRIBUTING.md#development-setup) runs the API, the worker
and the web app on your machine with hot reload, next to Accounts in
containers.

Run the unit tests with `./test.sh`. The end-to-end
suite runs against a compose stack: see [test/e2e/README.md](test/e2e/README.md).
CI runs on Google Cloud Build from `cloudbuild/`, on every push to `main`
([Continuous integration](CONTRIBUTING.md#continuous-integration)).
The repository layout:

```text
backend/           .NET 10 API and worker (Clean Architecture: Api, Application, Domain, Infrastructure, Tests)
spa/biostox/       Angular 22 web app
catalog/           Discovery records, Catalogs, issuer and program references, gazetteer and sources
scripts/           Offline builders for the collection, the directory and the anatomy meshes
test/              End-to-end tests against a compose stack
docker/            Dockerfiles and the frontend's nginx configuration
charts/biostox/    Helm chart
cloudbuild/        CI and release builds (Google Cloud Build)
docs/              User guides, source notes, agent setup and operator references
```

Contributions are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## Security

Please report vulnerabilities privately as described in
[SECURITY.md](SECURITY.md).

## License

Copyright (C) 2026 The Biostox Authors.
SPDX-License-Identifier: `AGPL-3.0-only`

Biostox is licensed under the [GNU Affero General Public License, version 3
only](LICENSE) (not "or any later version"); see [NOTICE](NOTICE).
If you run a modified version as a network service, the AGPL requires you to
offer its source code to the service's users.

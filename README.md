# Biostox

[![License: AGPL-3.0-only](https://img.shields.io/badge/license-AGPL--3.0--only-blue.svg)](LICENSE)

Biostox shows what is being studied, funded and announced in **biotechnology**, and where: in the body, the cell, a production
line, on the globe or in the market. Each record comes from a public source and links back to it.

**[Open Biostox](https://app.biostox.ai) · [Website](https://biostox.ai) · [Getting started](docs/getting-started.md) · [Run it yourself](#run-it-on-your-computer)**

![Biostox's globe, with clinical studies and research awards counted by place and a list of the records beside it.](.github/screenshot.webp)

## What it does

- **Explore** one set of records through ten lenses, from a 3D body and a cell to a globe, a network and the companies on
  the market ([explore](docs/explore.md)).
- **Check it**: a record shows the passage that placed it there, its history and what this kind of source can't tell you.
- **Follow** companies, drugs, conditions or trials. **Today** has what is new in them, and an email or an Atom feed can too.
- **Look ahead** with a calendar of studies that are due and the FDA's decisions and meetings.
- **Ask bigger questions**: who gets the funding for a topic, what changed this quarter, which trials take people near a
  place.
- **Catalogs** of models, software, instruments, companies and datasets ([catalogs](docs/catalogs.md)).
- **Open sources, no keys**: ClinicalTrials.gov, NIH, NSF, openFDA, bioRxiv, medRxiv, PubMed and news. A new install starts
  with 437 records and works offline ([sources](docs/sources.md)).
- **AI if you want it**: Ask answers with numbered citations, and ChatGPT, Claude or Gemini can search over MCP
  ([connect](docs/connect.md)).

Biostox links records by topic. It gives no medical or investment advice.

## How it fits together

```mermaid
flowchart LR
  people([People]) --> web[Web app<br>Angular, Three.js]
  tools([Assistants, scripts]) -- MCP, HTTP --> api
  web --> api[API<br>.NET]
  sources([Public sources]) --> worker[Worker<br>.NET]
  worker --> db[(PostgreSQL)]
  api --> db
  api -. optional .-> ai([AI model])
  api --> accounts[Accounts<br>sign-in, teams, plans]
```

## Run it on your computer

You need Docker with Compose v2, Make and Node.js 22.22.3+ (22.x) or 24.15+ (24.x). Biostox runs next to
[Accounts](https://github.com/jagveerllc/accounts), which signs people in and keeps their teams and plans, so its
repository starts both:

```bash
git clone https://github.com/jagveerllc/accounts.git
git clone https://github.com/jagveerllc/biostox.git
make -C accounts/dev up APPS=biostox    # builds everything from source, so the first time takes a while
make -C accounts/dev seed            # people, a team and plans
```

Open <http://localhost:17620> and sign in as `alice@example.com` with the password `dev-password-alice`.
Open **Explore**, choose **Heart** on the body, switch to **Globe**, then open a result and its source. AI answers come from a
stand-in here. Set `GEMINI_API_KEY` before `make up` for real ones.

`make -C accounts/dev down` stops it and keeps the data.

## Read on

- [All guides](docs/README.md), and [what is covered and what isn't](docs/status.md).
- [Self-hosting](docs/self-hosting.md) with Helm, [Biostox settings](docs/configuration.md) and [shared settings](docs/shared-settings.md).
- [Changelog](CHANGELOG.md): what changed in each release. [Upgrades](docs/self-hosting.md#upgrades-and-migrations) says how to take one.
- [Contributing](CONTRIBUTING.md): the development setup, the tests and how to send a change.
- [Security](SECURITY.md): how to report a vulnerability in private. Fixes go into the latest release.

## License

Biostox is free software under the [GNU Affero General Public License, version 3 only](LICENSE) ([NOTICE](NOTICE)). You may run
it, change it and charge for it. If people use your changed version over a network, offer them its source code: the
**Source code** link in the footer is there for that ([setting](docs/shared-settings.md)). The parts it shares with other apps
are in [packages](https://github.com/jagveerllc/packages), under the same license.

The name and the logo aren't covered by the license. [TRADEMARKS.md](TRADEMARKS.md) says how you may use them.

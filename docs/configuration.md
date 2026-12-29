---
title: Configuration
description: "Every Biostox setting, its default and its Helm value."
---

[Shared settings](shared-settings.md) has what every app reads the same way: the app's address, Accounts, the name and look,
links, menus, proxies and request limits. This page has the rest. A setting is an environment variable with `__` in place of
`:`, for example `Ai__Provider`, and an entry of a list has a number: `Catalogs__Curators__0`. Compose passes everything in
`.env` to the API and the worker. With Helm, set the value in the third column. The API and worker share most settings.

Everything here but `App:SigningSecret` is optional, and all but the live sources is off by default. Something that is off never stops the
server. A wrong value does, and so does a provider without its key: the message names the setting.

`config/appsettings.extra.json` next to the API is read last, as JSON (`{"Ingestion": {"Feeds": {...}}}`), so what it sets
wins. The chart writes `config.extraAppSettings`, feeds and issuers there. Lists from two places are merged entry by entry:
keep a whole list in one place.

[Google Analytics](shared-settings.md#google-analytics) is optional and off by default. Set `Analytics:*` only
on the API. The [self-hosting guide](self-hosting.md#google-analytics) lists the events.

- [The app](#the-app)
- [Ingestion](#ingestion)
- [Catalogs](#catalogs)
- [Agents and MCP](#agents-and-mcp)
- [Ask (the assistant)](#ask-the-assistant)
- [AI](#ai)
- [Market data](#market-data)
- [Database](#database)
- [Worker](#worker)
- [Helm Secret keys](#helm-secret-keys)

## The app

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `App:Role` | `api` | set by the chart | `api`, `worker` (the live sources and other background work) or `all` for both in one process |
| `App:SigningSecret` | required | Secret key `signing-secret` | A random text of 32 characters or more, the same for all servers: `openssl rand -hex 32`. It encrypts the addresses that [briefings](workspaces.md#briefings) are posted to. To replace it, move the one from before to [`App:PreviousSigningSecrets`](shared-settings.md#server) |
| `Features:assistant` | `true` | `config.features.assistant` | `false` turns [Ask](#ask-the-assistant) off for everyone, even with AI on |
| `Commerce:Resources:assistant` | none | `config.commerce.resources.assistant` | Sells Ask on its own: a question then needs this purchase in Accounts |
| `ASPNETCORE_ENVIRONMENT` | `Production` | `config.environment` | `Development` adds Swagger |
| `Logging:LogLevel:Default` | `Information` | `config.extraAppSettings.Logging` | Standard ASP.NET Core logging |

The pages of the menu, for [`Navigation:Order` and `Hidden`](shared-settings.md#links-and-menus), are `today`, `explore`, `calendar`,
`programs` and `catalogs`. `Navigation:LandingPage` takes one of these, `new` or `views`. Without it, Biostox opens on Today.

## Ingestion

The worker keeps Explore fresh from public sources that need no key. [Sources](sources.md) says what each one provides, how
often and how far back it is read, and its terms. A source that fails shows its error in Explore's Sources drawer, waits (5
minutes, doubling to 6 hours, or what its `Retry-After` says) and never stops another one. Requests to one server stay at
least 1.1 seconds apart.

In the table, `<Source>` is `ClinicalTrials`, `NihReporter`, `Nsf`, `OpenFda`, `BioRxiv`, `MedRxiv`, `Sec`, `FdaMeetings`,
`PubMed` or `BioTools`. Helm values are under `config.ingestion`, with the source in lower camel case (`sources.nihReporter`).

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Ingestion:Enabled` | `true` | `enabled` | `false` pauses every source. Stored records stay |
| `Ingestion:Sources:<Source>:Enabled` | `true` | `sources.<source>.enabled` | |
| `Ingestion:Sources:Sec:UserAgent` | none | `sources.sec.userAgent` | **The SEC source is off without it.** Your name and a contact email, as the SEC asks of automated clients: `Example Labs admin@example.org`. It also turns on [company figures](sources.md#company-financials-exclusivity-and-patents). Sent only to the SEC |
| `Ingestion:Sources:PubMed:Email` | none | `sources.pubMed.email` | A contact address for PubMed, so that it can write to you before it blocks you |
| `Ingestion:Feeds:<id>` | `fda-press-releases`, `nsf-news` | `feeds.<id>` | An RSS or Atom feed ([below](#feeds)) |
| `Ingestion:Ai:Enabled` | `false` | `ai.enabled` | [AI enrichment](#ai-enrichment) of new records. Needs `Ai:Provider` |
| `Ingestion:Ai:SuggestNames` | `false` | `ai.suggestNames` | AI [suggests which names mean the same drug or condition](sources.md#suggested-matches), for the [curators](#catalogs) to decide. Needs `Ai:Provider` |
| `Ingestion:Ai:MaxTokensPerDay` | `200000` | `ai.maxTokensPerDay` | 1000 to 100000000 tokens per UTC day, for the whole server |

### Feeds

A feed has an ID of 1 to 55 lowercase letters, digits or hyphens. A new one needs `Url` and `Publisher`, and can have a
`Label`, `Terms` (shown in the Sources drawer) and `Enabled`. Settings for a default feed's ID change that feed. Feeds are
read every hour. One in your own network also has to be in [`Outbound:AllowedHosts`](shared-settings.md#server).

```json
{
  "Ingestion": {
    "Feeds": {
      "example-news": {
        "Url": "https://news.example.org/feed.xml",
        "Publisher": "Example Agency",
        "Terms": "The publisher's reuse terms."
      },
      "nsf-news": { "Enabled": false }
    }
  }
}
```

Check a feed's reuse terms before adding it: Biostox stores each item's title,
link, date and the feed's own summary (at most 500 characters) and shows them to
every workspace.

### AI enrichment

Enrichment sends each new or changed record once, newest first, as
untrusted data, and asks for a short summary and extra topic links, each
quoting a passage of the record verbatim; output that fails those checks
changes nothing. Accepted links are labelled with their basis (`ai`) and the
record carries the provider, model and prompt version. It runs after the
sources on each poll, a few records at a time, stops for the day at
`MaxTokensPerDay`, and pauses for 15 minutes when the provider fails (a
failed or timed-out call counts against the day's tokens at its estimate,
since the provider may have billed it). Its tokens are the installation's cost: they are not metered to any workspace.
Suggestions of names share the day's tokens and the pause, and don't need enrichment. A thousand names take about 250,000 tokens.
Ingestion itself never needs AI.

## Catalogs

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Catalogs:Curators` | none | `config.catalogs.curators` | The subjects (`sub`) in Accounts of the people who [review suggested tools](catalogs.md#suggest-a-tool-and-curation) and [names](sources.md#suggested-matches) and can hide entries, for the whole server. At most 100 |
| `Administration:Enabled` | `false` | `config.administration.enabled` | Delegate all catalog and name review to Administration |
| `Administration:Subjects` | empty | `config.administration.subjects` | Up to 100 distinct Accounts subjects allowed to curate through Administration |
| `Administration:SigningKey` | absent | `config.administration.existingSecret` | The chart reads `administration-signing-key` from this Secret on API pods only |

### Delegating curation

[Administration](https://github.com/jagveerllc/administration) is a separate service for the people who run an installation. Biostox works
without it. Delegation moves tool review, name matching and catalog visibility controls there together. Members still submit
suggestions in Biostox. The same database retains prior decisions and the existing importer preserves hidden entries.

1. Apply database migrations and have each curator sign in once to Biostox so their local account exists. Obtain their
   exact Accounts subject from the same issuer used by Administration.
2. Give Administration a private HTTPS route to the API. Keep `/internal/` out of public proxies. Allow network traffic
   only between the operator backend and provider. Generate a separate 32 to 64 byte random key per instance. Store
   the same Base64 text in each service’s secret store. Do not put keys in Helm values.
3. Export the release’s manifest for the exact instance ID. Substitute the ID in both commands. Review the labels,
   actions and fields before recording the file’s SHA-256 digest in the Administration registration.

   ```sh
   dotnet Biostox.Api.dll --administration-manifest biostox > manifest.json
   dotnet Administration.Api.dll inspect biostox manifest.json
   ```

4. Register scope-limited permissions. Include the matching read permission with every write.

   | Resource | Read | Changes |
   | --- | --- | --- |
   | Suggested tools | `suggestions.read` | `suggestions.approve`, `suggestions.reject` |
   | Catalog entries | `catalog.read` | `catalog.hide`, `catalog.restore` |
   | Proposed name matches | `matches.read` | `matches.approve`, `matches.reject` |

5. Set the following in the Biostox chart using your own subjects and Secret name. To avoid overlap, clear
   `Catalogs:Curators` on every replica before enabling delegation. Restart all replicas after changes to grants or keys.

   ```yaml
   config:
     administration:
       enabled: true
       existingSecret: biostox-curation
       subjects: [your-curator-subject]
   ```

In delegated mode clients receive `catalogCurator: false`. No local curation routes are registered, including during an
Administration outage. Verify a read, a change and a denied change before enabling additional curators. To roll back,
review the local curator list, disable delegation, and restart all API replicas. Keep the receipt table for replays.

## Agents and MCP

`Features:apiKeys`, `Features:mcp`, `Features:connectors` and the limits are [shared settings](shared-settings.md#features).
[Set up your assistant](connect.md#turn-it-on-for-an-installation) says how to turn connections on in Accounts.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Tools:MaxResultBytes` | `131072` | `config.tools.maxResultBytes` | 65536 to 4194304: the most one tool result may hold, in bytes. Longer lists are cut and say so. Ask uses the same tools |

## Ask (the assistant)

[Ask](agents.md#ask-the-in-app-assistant) needs an [AI provider](#ai) and a plan with `ai`. Helm values are under
`config.assistant`.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Assistant:RequestsPerHour` | `30` | `requestsPerHour` | 1 to 10000 questions a person may ask in an hour, one at a time |
| `Assistant:MaxModelCallsPerWorkspacePerDay` | `500` | `maxModelCallsPerWorkspacePerDay` | Model calls of a workspace per UTC day. `0` is no limit |

When a workspace's [operator grant](workspaces.md#usage) includes unlimited `usage`, the hourly and daily limits above do
not apply. The one-question-at-a-time rule, queue size and limits on each answer still apply.

A question is at most 2,000 characters. Its answer takes at most 6 tool steps, 8 model calls (repairs of
unusable replies included) and 40,000 prompt tokens over all the calls. A model call may write 32,768 tokens, its thinking
included, and a turn ends within 90 seconds of the question. One API process answers 4 questions at once, and three times as
many can wait. A question and its answer are kept for 30 days, and a conversation until 30 days after its last question. A turn
still running two minutes after its question (its API process stopped) is marked
failed, at startup and every minute.

## AI

[Ask](#ask-the-assistant) and [enrichment](#ai-enrichment) need a provider: `gemini`, `vertex`, `openai` or `anthropic`. The
provider, its key and its models are [shared settings](shared-settings.md#ai). Without one the app doesn't show Ask, and a question
to the API answers 404 `feature-disabled`.

Ask takes several short steps for each question, so long thinking gains nothing: with `Ai:ThinkingLevel=low`, Gemini Helium
answered the same questions about twice as fast, for less than half the tokens, and more often completely.

### Offering more than one model

`Ai:Model` is the default: Ask uses it unless the person asking picks another one of `Ai:Models`, and enrichment always uses it.
Without `Ai:Models` there is nothing to pick. A name that you leave out is made from the ID: `gemini-4-neon` shows as "Gemini 4
Neon". Next to a model with a `UsageMultiplier` of 2 the menu says "(2x usage)".

To charge each model at what it costs you, pick a price for one `ai_token`, such as the default model's price for an input token.
Each weight is the model's own price for that kind of token divided by it: output that costs five times as much gets
`OutputMultiplier: 5`, and cached input that costs a twentieth gets `CachedInputMultiplier: 0.05`. Thinking counts as output.

```yaml
config:
  ai:
    provider: vertex
    projectId: my-project
    model: gemini-3.5-flash-lite
    models:
      - { id: gemini-3.5-flash-lite, name: Flash Lite, outputMultiplier: 4 }
      - { id: gemini-4-neon, usageMultiplier: 2, outputMultiplier: 8, cachedInputMultiplier: 0.5 }
```

With Compose, write `Ai__Models__0__Id=gemini-4-neon`, `Ai__Models__0__UsageMultiplier=2` and so on in `.env`.

### Using a local model with Ollama

1. Install [Ollama](https://ollama.com) on the host and pull a model, such as `ollama pull llama3.2`.
2. With Compose, set in `.env`:

   ```dotenv
   Ai__Provider=openai
   Ai__BaseUrl=http://host.docker.internal:11434/v1
   Ai__Model=llama3.2
   ```

   `host.docker.internal` is the host, seen from the containers. On Linux, make Ollama listen beyond the host itself with
   `OLLAMA_HOST=0.0.0.0`.
3. In Kubernetes, run Ollama as a Service and use its address, such as `http://ollama.ollama.svc.cluster.local:11434/v1`, for
   `config.ai.baseUrl`. With `networkPolicy.enabled`, add an `extraEgress` rule for its pods.

Small local models write noticeably weaker answers than hosted ones.

## Market data

The Markets lens shows the public companies linked to developments. With market
data it also shows each company's price and a chart of daily closes. There are
three providers, called only by the worker (never by the API or the browser).
What people see depends on which you use, and so does who may see it:

| Provider | What Biostox shows | Who may see it |
|---|---|---|
| [IEX](https://www.iex.io/legal/hist-data-terms), free and without a key | A daily price, one day old, and a chart that grows from the day you turn it on. With the [SEC source](#ingestion) on, the chart starts with older closing prices from the SEC | Anyone. Biostox shows the credit that IEX asks for |
| [Finnhub](https://finnhub.io), with a key | The current price and the change since the previous close. Charts too, if the plan includes daily candles | Only you, on a [personal plan](https://finnhub.io/terms-of-service), the free one included. Others need Finnhub's written approval |
| [Polygon](https://polygon.io), now called Massive, with a key | Six months of daily closes. Without Finnhub, the last close is the price | Only you, on an [individual plan](https://massive.com/legal/market-data-terms-of-service), paid ones included. Others need a business plan |

For Biostox on your own, use the keys you have: Finnhub and Polygon together
show the most. When other people sign in to your installation, use IEX, or a
plan whose terms let you show prices to them.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Iex:Enabled` | `false` | `config.marketData.iex.enabled` | Daily prices from IEX's files. Unused while Polygon has a key |
| `Finnhub:ApiKey`, `Polygon:ApiKey` | | Secret keys `finnhub-api-key`, `polygon-api-key` | |
| `Finnhub:RequestsPerMinute` | `60` | `config.marketData.finnhub.requestsPerMinute` | What the worker sends at most, spaced evenly. The default is the free plan's limit. `0` turns the spacing off |
| `Polygon:RequestsPerMinute` | `5` | `config.marketData.polygon.requestsPerMinute` | The same for Polygon |
| `Markets:Issuers` | none | `config.markets.issuers` | Public companies to add to the bundled directory, or bundled ones to replace (same symbol). Each has a `Symbol` as the providers know it, an `Exchange`, a `Name`, an `IdentitySourceUrl` (where you checked it) and `Aliases` (at least one) |

The worker keeps the prices in the database, and the API reads only those.
Without a provider there are no prices, and a missing key never stops startup.
When you take a provider away, the worker deletes its prices at its next start.
Run one worker replica: each process paces its own requests.

**IEX.** The IEX exchange gives away a file with everything that happened on it
each day. It is out the next morning and stays for five trading days.

- The price is the day's last trade on IEX, one of the U.S. exchanges. It can
  differ from the official close, and a company that didn't trade there that
  day gets no price for it.
- A file has 4 to 10 GB. The worker reads it as it arrives and stores only the
  prices, which takes a few minutes of one CPU and a good connection. The first
  start reads five files. A file that fails three times is left out.
- Older prices come from the SEC's
  [files of failed deliveries](https://www.sec.gov/data-research/sec-markets-data/fails-deliver-data),
  once `Ingestion:Sources:Sec:UserAgent` says who you are. They have the
  closing price of a company only for some days, and end two to six weeks ago.
- Neither is adjusted for stock splits. When a price is four times the one
  before it or more, Biostox takes that for a reverse split and drops the
  older prices.

**Finnhub and Polygon.** With a key, the worker asks for the companies that a
record names or someone follows:

- a **quote** about every 15 minutes, from Finnhub. While the U.S. market is
  closed the last quote stays, and nothing is asked;
- **daily closes** for the last six months once a day, from Polygon. Without
  Polygon they come from IEX if that is on, or else from Finnhub.

A key goes only to its provider, over https, and no redirect takes it anywhere else.
Requests go one at a time, so the worker stays within `RequestsPerMinute`: 700
companies at 50 a minute take 14 minutes, and a lower limit makes quotes come
less often.
When a provider answers that it had too many requests, the worker waits as long
as it says, at most 30 seconds, and asks again, three times in all. Two
installations with the same key share its limit: give each its part in
`RequestsPerMinute`.
A request that fails or returns nothing changes nothing: the last good price
stays, with its date.

**Adding companies.** The bundled directory lists the 28 identities reviewed
with the collection and the pharmaceutical, biotech, diagnostics and research
companies SEC EDGAR lists on U.S. exchanges ([sources](sources.md#market-data)).
Verify any company you add the same way (symbol, exchange and legal name from
an authoritative listing) before you list it: Biostox shows it as a verified
listing. An entry for a bundled symbol replaces its identity and aliases, and
the bundled directory's aliases are no longer added to it. Its aliases are the exact
organization names (case, spacing and trailing punctuation ignored) that
link a development's lead sponsor, collaborator, awardee, or an approval's
sponsor or applicant to it. The
process that migrates the database (`Database:Migrate` `startup` or `only`)
applies the list on every start, after the bundled identities, and links the
stored developments that name an alias. Correcting a configured alias
also removes stale name matches and updates search. Reviewed and CIK links
stay intact. Removing the whole entry leaves the stored company and its links.

```json
{
  "Markets": {
    "Issuers": [
      {
        "Symbol": "VRTX",
        "Exchange": "Nasdaq",
        "Name": "Vertex Pharmaceuticals Incorporated",
        "IdentitySourceUrl": "https://www.sec.gov/files/company_tickers_exchange.json",
        "Aliases": ["Vertex Pharmaceuticals Incorporated"]
      }
    ]
  }
}
```

Terms change: read your provider's before you show its prices to anyone else.

## Database

[Shared settings](shared-settings.md#database) has the settings. Biostox keeps users, workspaces, usage records and the
intelligence tables (records, subjects, companies, catalogs, follows and saved views) in one database. Whoever updates it also
loads the bundled records, companies and catalogs, and the worker never does. Several servers may start at once. The database is
made if it doesn't exist, and the user then needs the `CREATEDB` privilege. `/health/ready` checks it.

The chart's `database.migrate` maps onto this:

| `database.migrate` | Behaviour |
|---|---|
| `auto` (default) | `startup` with the bundled PostgreSQL, `job` with an external database |
| `job` | A pre-install/pre-upgrade hook Job runs `Database:Migrate=only`; API pods use `skip`. The Job runs as `database.migrationJob.serviceAccount.name` (default `{release}-biostox-migrate`) |
| `startup` | API pods migrate when they start |
| `skip` | Nothing runs migrations; you do |

## Worker

The worker serves `/health/live` and `/health/ready` on port 8080 and starts after the API has migrated the database. It runs:

| Work | When |
| --- | --- |
| The [live sources](#ingestion) | `Ingestion:Enabled` (the default) |
| [Market data](#market-data) | `Iex:Enabled`, or a Finnhub or Polygon key |
| Company figures from the SEC | `Ingestion:Sources:Sec:UserAgent` |
| Charges to deliver, deleted accounts and deleted Teams | Always |

Run one worker (`worker.replicaCount: 1`, the default). A second one can't run a source twice, but it would repeat the
requests for prices and company figures.

## Helm Secret keys

The chart reads every secret from one Secret: `secrets.existingSecret`, or one it creates from the `secrets.*` values. With
your own, every key that your settings need has to be there, or the pods don't start (`CreateContainerConfigError`).

| Key | Value when the chart creates the Secret | Needed |
| --- | --- | --- |
| `accounts-client-secret` | `secrets.accountsClientSecret` | Always |
| `signing-secret` | `secrets.signingSecret` | Always: `App:SigningSecret` |
| `previous-signing-secret-0` to `-2` | `secrets.previousSigningSecrets` | No: `App:PreviousSigningSecrets` |
| `database-password` | `secrets.databasePassword` (generated once for the bundled PostgreSQL) | Unless `externalDatabase.existingSecret` has it |
| `ai-api-key` | `secrets.aiApiKey` | With `config.ai.provider: gemini` or `anthropic` |
| `finnhub-api-key`, `polygon-api-key` | `secrets.finnhubApiKey`, `secrets.polygonApiKey` | No |

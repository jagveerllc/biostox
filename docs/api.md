---
title: API
description: "Biostox's HTTP API: signing in, the routes for records, companies, follows and Catalogs, and the problems it answers with."
---

The web app uses this API, and so can your scripts, with an [API key](agents.md#api-keys):

```sh
curl --fail -H "Authorization: Bearer $BIOSTOX_API_KEY" https://biostox.example.com/api/workspaces/acme/explore/sources
```

- Every route here is under `/api/workspaces/{slug}` and answers people who can open that workspace. To anyone else the
  workspace doesn't exist (404). The **Key** column says which permission a key needs. A key can't use a route without one.
- Requests and answers are JSON. A request with a member that the route doesn't know is refused.
- A list has its `items`, and `nextCursor` while there is more: send it as `cursor` for the next page. `limit` is how many you want, 50
  unless you say and at most 100, or what the route says.
- The CSV files of Explore are for people. Each of them can download 20 a minute, two at a time, and more answer 429 `rate-limited`.

## Explore

The filters are the ones in Explore's address: `structure`, `q`, `domains`, `kinds`, `study`, `company`, `subject`, `with`,
`place` and `since`. `with` is a second subject that a record has to name too. `GET /explore/taxonomy` lists their values. A record matches any of the `domains` and any of the `kinds`.
`study` takes up to 20 values of phase, status, posted results, sponsor, treatment and disease area (`Phase2`, `Recruiting`,
`ResultsPosted`, `Company`, `Drug`, `Oncology`): a study matches any value of a group, in every group named.
`since` is `30d`, `90d`, `1y`, `all` or a calendar quarter such as `2026q3`.

| Route | Key | |
| --- | --- | --- |
| `GET /explore/taxonomy` | `read` | The lenses, structures, domains, record kinds and study filters |
| `GET /explore/sources` | `read` | Each source's last sync, counts and terms |
| `POST /explore/query` `{…filters, lens, sort, cursor, limit}` | `read` | A page of records, newest first, or the best match first with `q` (`sort`: `best` or `newest`). `lens` lists only the records that lens can place. Words that are a [known name](sources.md#names-of-drugs-and-conditions) of a drug or condition also find its other names, unless they are in quotes; `searchedNames` says for what. When nothing matches and the text is no name, `closestNames` has up to three that it nearly is, each with `id` and `label`. `subjectLabel` and `withLabel` name the filters' subjects. The first page also has the counts of every lens, structure, domain, kind, study filter and company |
| `GET /explore/developments/{id}` | `read` | A record's page: facts (a study's `results` has each arm's posted values for its primary outcomes), evidence, structures and why, subjects (`label` as the source writes it, `means` when Biostox lists it under another name), places, companies, related records and the newest 50 `changes` |
| `POST /explore/subjects` `{…filters, search, kind, cursor, limit}` | `read` | The organizations, interventions and other subjects that the records name, most frequent first, with up to four other names (`alsoCalled`). With `subject`, the subjects that share its records, and `subjectId`: the subject's ID, which differs from `subject` when that was another name's |
| `GET /explore/subjects/{id}` | `read` | A subject's page: its name, up to four others, how many records of each kind name it (`kinds`), and the listed company (`symbol`) or reviewed program (`programId`) that it is. An approved drug has up to 20 `labels` (`url`, `date`, `products`, `indications` line by line and the `approvals` it belongs to) and `expiries`: the patents and exclusivities still to expire (`items`) and the FDA `lists` they are in, or null |
| `POST /explore/landscape` `{…filters, rows, limit}` | `read` | Who studies what, and how far along: the filtered clinical studies by `rows` (`Organization`, `Intervention` or `Condition`) and phase, the most studied first (25, at most 200). A row has its `studies`, its `phases` (`Phase1` to `Phase4`) and `noPhase`. A study in two phases counts in both, and the filters' own subjects have no row |
| `POST /explore/landscape/export` `{…filters, rows}` | | The same as CSV, at most 5,000 rows |
| `POST /explore/funding` `{…filters, sort, limit}` | `read` | Who is funded for a topic: the filtered research awards by organization (25, at most 200), first those with the most awards or, with `sort` `Nih` or `Nsf`, the most dollars of that agency. A row has its `place`, `awards`, `latest`, and `nih` and `nsf`, each with its `awards`, how many of them have an amount (`reported`) and the sum `usd`, null without any. NIH's dollars are for one year and NSF's are estimates for the whole award: never add them up. `awards`, `nih`, `nsf`, `from` and `through` outside the rows count each award once |
| `POST /explore/funding/export` `{…filters, sort}` | | The same as CSV, at most 5,000 rows |
| `POST /explore/quarter` `{…filters}` | `read` | What changed in the calendar quarter that `since` names (`2026q3`; without it, the running one) against the quarter before. `counts` has each kind of record, the phases of new studies, and the studies that reached their main completion date (`Completed`), posted results (`Results`) or `Stopped`, each with `now` and `before`, which is null when it isn't known. `lists` has the newest ten of each, `newcomers` the organizations and treatments whose first study here was posted in the quarter, and `dollars` and `dollarsBefore` each agency's sum. A `running` quarter is compared with as many days of the one before. `kinds` doesn't apply |
| `POST /explore/quarter/export` `{…filters}` | | The lists as CSV, at most 1,000 records each |
| `POST /explore/nearby` `{…filters, within?, limit?}` | `read` | The clinical studies that recruit within `within` kilometers (50 by default, 1 to 500) of the filters' `place`, which is required: the nearest first, up to `limit` (25 by default, at most 100), with the `total`. Each has its nearest open location, the distance to it in `kilometers`, how many `places` it has within the distance, its phases, sponsor, ages and sex, and its registry page. Studies by invitation and locations the registry says are closed aren't listed |
| `GET /explore/nearby/places?q=` | `read` | Up to eight places with a study location whose name begins with `q`, the ones with the most first: `key` for `place`, and `label` |
| `POST /explore/places` `{…filters}` | `read` | Clusters on the globe, in cells of 0.1° |
| `GET /explore/places/{cellKey}` | `read` | The places in one cell |
| `POST /explore/metrics` `{lens, …filters}` | `read` | Groups with their activity, issuers, funding and growth, and up to 12 periods by event date. At most 1,000 groups in Network, 5,000 elsewhere |
| `POST /explore/readouts` `{…filters, list, following, days, cursor, limit}` | `read` | `list: "Upcoming"` (the default): active studies that are due to complete within `days` (90, at most 366), soonest first, each with its `sponsor`. `FdaDates` has the FDA's decisions and advisory committee meetings ahead: an item has `fdaDate` in place of `study`, and `study` doesn't filter them. `Overdue`, `AwaitingResults` and `Stopped` look back over the last `days`, newest first. `following: true` keeps those that match your follows. Without `since` and `kinds`. `total` is how many the list has |
| `POST /explore/export` `{lens, …filters}` | | The records as CSV, newest first, at most 5,000. `X-Biostox-Export-Rows` and `X-Biostox-Export-Total` say how many there are. A cell that a spreadsheet would read as a formula starts with an apostrophe |

## Programs, companies and Catalogs

| Route | Key | |
| --- | --- | --- |
| `GET /programs`, `/programs/{id}` | `read` | Reviewed programs, and the evidence of one in order |
| `GET /markets` | | The public companies, each with how many records name it and its last quote |
| `GET /markets/{symbol}?range=1M\|3M\|6M` | | One company, its quote and its daily closes (`bars`), the oldest first. Null without market data |
| `GET /markets/{symbol}/pipeline` | | How many records it has of each kind, its newest 300 studies by stage, each with its `sponsor`, up to 20 that complete within a year, and the newest 20 changes |
| `GET /markets/{symbol}/fundamentals` | | Its SEC figures with period and filing, the latest 200 linked records by date and its [approvals, exclusivity and patents](sources.md#company-financials-exclusivity-and-patents) |
| `GET /catalogs?catalog=&q=&tags=&cursor=&limit=` | `read` | A page of [Catalogs](catalogs.md) entries. The first page has the counts of catalogs and tags |
| `GET /catalogs/items/{id}` | `read` | One entry |
| `POST /catalogs/suggestions` `{name, url, catalogId, description}` | | Suggest a tool |

In [delegated mode](configuration.md#delegating-curation) the nine local curation routes are absent.
The private provider serves the v1 manifest at `/internal/administration/v1/manifest`. Its resource lists take
`q`, `cursor` and `view`, the ID of one of the tabs in the manifest. The provider checks the exact instance, signed capability, manifest digest and actor.
Edits also require the signed request ID, exact body digest and current revision, and a reason to reject or hide. A stale change
answers 409. Retry uncertain outcomes with the original request ID and body.

In local mode curators review [suggested tools](catalogs.md#access) and [names](sources.md#suggested-matches) under `/api/curation`, which is
the same for all workspaces and answers 404 to everyone else. `GET /api/curation/names?status=pending|approved|rejected&cursor=&limit=`
lists the matches, the newest first, and `POST /api/curation/names/{id}/approve` and `/reject` decide about one, also again.

## Follows, New, notes and saved views

| Route | Key | |
| --- | --- | --- |
| `GET /follows` | `read` | What you follow and, with `team: true`, what is on your team's list, the newest first |
| `POST /follows` `{kind, targetId, team}` | `follow` | `kind` is `structure`, `subject`, `company`, `domain`, `program`, `view`, or `development` to watch one record. With `team: true` it goes on the list that the team shares, which needs a Member. Following something twice changes nothing. API keys can change personal follows only |
| `POST /follows/list` `{names, team}` | `follow` | Follows up to 100 names at once: trial numbers, tickers, and names of companies, structures, domains, programs and subjects. Answers `followed`, and `unmatched` with the closest `suggestions` for each name that matched nothing. API keys can change personal follows only. [Following a list](workspaces.md#follows-new-and-saved-views) |
| `DELETE /follows/{id}` | `follow` | One of yours, or as a Member or above one of the team's. API keys can remove only your own follows |
| `GET /new?cursor=&limit=` | `read` | Records and changes to review. The first page has `groups` per follow, up to 50 `changes` and `snapshotAt`. Page the two lists with `nextCursor` and `nextChangesCursor` |
| `GET /new/count` | `read` | The number in the menu, up to 100 |
| `POST /new/review` `{id, kind, upTo}` | | Mark one reviewed: an `arrival` with its `firstSeenAt`, a `change` with its `latestAt` |
| `POST /new/seen` `{upTo}` | | Mark everything up to `snapshotAt` reviewed |
| `GET /views` | `read` | The saved views by name, each with its `query` and whether you may change it |
| `POST /views` `{name, query}` | | Save a view. `query` has `lens` and the filters |
| `PUT /views/{id}` `{name, query?}`, `DELETE /views/{id}` | | Rename or change one, or delete it with everyone's follows of it |
| `GET /feeds`, `POST /feeds` `{kind, viewId}`, `DELETE /feeds/{id}` | | Your [private feeds](workspaces.md#feeds). `kind` is `new`, `view` or `calendar`. The address is in the first answer only |
| `GET /notes?assignee=&tag=&cursor=&limit=` | | The records with a [note, a tag or a person](workspaces.md#notes-on-records), the one that changed last first. `assignee` is a person's ID or `me`. Also the `tags` with how many records have each, and the `assignees` |
| `GET /notes/{recordId}` | | One record's: `assignee`, `tags`, `notes` and, as a Member, the `people` it can be assigned to |
| `PUT /notes/{recordId}/assignee` `{assigneeId}` | | As a Member, say who looks after it; `null` is nobody. This and the next rows answer like `GET /notes/{recordId}` |
| `POST /notes/{recordId}/tags` `{tag}`, `DELETE /notes/{recordId}/tags?tag=` | | As a Member, add a tag or remove one |
| `POST /notes/{recordId}` `{text}` | | As a Member, add a note |
| `PUT /notes/{recordId}/{noteId}` `{text}`, `DELETE /notes/{recordId}/{noteId}` | | Change your own note, or remove it. Admins remove anyone's |
| `GET /export` | | As an Admin, what the workspace keeps, as a ZIP of [CSV files](workspaces.md#take-your-work-along). At most 5 a minute. A ZIP over 128 MiB returns 413 |
| `GET /briefing` | | When the next [briefing](workspaces.md#briefings) is posted (`nextAt`, null when none are), and its `comment` |
| `PUT /briefing/comment` `{text}` | | As a Member, put a comment of up to 500 characters at its top. An empty one takes it away |
| `GET`, `PUT`, `DELETE /channel`, `POST /channel/test`, `POST /channel/secret` | | As an Admin, where briefings are posted: `format` (`slack`, `teams` or `signed`), `address`, `events` (`briefing.weekdays`, `briefing.mondays`) and `enabled`. The address is never in an answer |

`GET /api/feeds/{secret}` is the feed itself, for anyone who has its address: Atom, or iCalendar for a `calendar`, whose
address ends in `.ics`.

## API keys

| Route | |
| --- | --- |
| `GET /api-keys` | Your keys, or everyone's for Owners and Admins. `{items}`, each with the first 18 characters of its key |
| `POST /api-keys` `{name, scopes, expiresInDays}` | `read`, and `follow` if you want it, for 1 to 365 days (90). Answers `{secret, key}`: the key itself is in `secret`, in this answer only |
| `DELETE /api-keys/{id}` | Revoke one, at once. 204 |

## Problems

A refusal is a problem as in RFC 9457 (`application/problem+json`): `type` and `code` are the name that a program can
branch on, `detail` is a sentence for people, and `links` has the page of Accounts that helps. When fields are wrong,
`errors` has the messages for each. Names that belong to Biostox:

| Status | `type` | When | Also has |
| --- | --- | --- | --- |
| 400 | `explore-filter` | A filter or a saved view has a value that doesn't exist | `filter` |
| 400 | `follow-target` | What to follow doesn't exist | `kind` |
| 400 | `feed-target` | The saved view of a feed isn't in this workspace | |
| 400 | `catalog-filter` | An unknown catalog, or tags without a catalog | `filter` |
| 409 | `follow-limit` | You, or the team, follow 1,000 things in this workspace | `max` |
| 409 | `feed-limit` | You have 20 feeds in this workspace | `max` |
| 409 | `view-limit` | The workspace has 500 saved views | `max` |
| 409 | `view-name-taken` | Another saved view has the name | |
| 409 | `catalog-item-exists` | Catalogs already lists the tool | `itemId` |
| 409 | `suggestion-reviewed` | Someone already decided about the suggestion | |
| 409 | `too-many-api-keys` | You have 20 active keys in this workspace | |
| 422 | `scope-not-allowed` | A key can't have this permission | |
| 429 | `suggestion-limit` | You suggested 10 tools in 24 hours | `limit` |

Every app also answers with these:

| Status | `type` | When |
| --- | --- | --- |
| 400 | `invalid-request` | The request isn't valid |
| 401 | `unauthorized` | The key or the sign-in isn't valid |
| 402 | `feature-not-included`, `limit-reached`, `usage-limit`, `purchase-required` | The plan doesn't have it, a limit is reached, or the usage is spent |
| 403 | `forbidden` | Your role doesn't allow it |
| 403 | `insufficient-scope` | The key has no permission for it |
| 403 | `product-not-included` | The workspace's plan doesn't include Biostox |
| 403 | `account-deleted`, `account-not-ready` | The account was deleted, or is seconds old: try again |
| 404 | `not-found` | It doesn't exist, or you can't see it |
| 404 | `feature-disabled` | The operator turned this off, or the server has no AI provider |
| 413 | `too-large` | The request is larger than 1 MiB |
| 429 | `rate-limited` | Too many requests. `Retry-After` says how long to wait |
| 503 | `accounts-unavailable`, `usage-unavailable` | Accounts doesn't answer. Try again |

---
title: Status
description: "What Biostox does today, its limits, and how fast Explore and New answer."
---

This page describes the current source tree, including features awaiting
release. Updated December 2026.

Before you read much into a search that finds little, look at the
[limits](#limits-today). A match says what a record is about, not that a
treatment works.

## Works today

- **Explore** (`/w/{slug}/explore`): one result set across ten lenses: Markets, Globe, Network, Body, Cell,
  Ecosystem, Production, Industry, Consumer and Laboratory. Pick a structure
  (Heart, Mitochondria, Soil, Sequencing, ...), search, filter by domain,
  record kind (clinical studies, research awards, approvals, preprints, SEC
  filings, news, announcements) or company, see all time (the default) or narrow to the last 30 days, 90 days
  or a year, and open a record to see its facts, source, evidence and why it
  appears where it does. Results arrive 50 at a time.
- **Journeys** guide you through five topics in Explore, including clinical
  research and everyday biotech. Anyone can make one of their own from
  views of Explore, with a text for each, and share it as a link. Subjects, places and open records carry
  over between lenses. Try Immersive for more room, Clusters or Density
  in Globe, and a map of related subjects in Network.
- **Lens metrics** show activity, linked companies, funding and growth.
  Replay groups the current records into up to 12 periods by event date.
  The results list keeps the full filter window. Some records have no
  amount or location. NIH amounts and NSF estimates are separate.
- **Funding** (`/w/{slug}/funding`) lists who gets NIH and NSF awards for a
  topic, with the place and the amounts. Pages of drugs, conditions and
  organizations have it too.
- **Quarter in review** (`/w/{slug}/quarter`) compares what happened for a topic
  in a calendar quarter with the quarter before, to copy into a slide or save
  as CSV.
- **Trials near a place** (`/w/{slug}/nearby`) lists the studies that recruit
  within a distance of a city, with who can join and the registry's page.
- **Today** (`/w/{slug}/today`) opens first: what is new in what you follow,
  the next 90 days of expected study completions, workspace views and
  research trends. It takes a pasted list of names, tickers and trial
  numbers to follow.
- **Programs** (`/w/{slug}/programs`) links registrations, publications,
  approvals and other evidence for a reviewed set of 20 programs.
  Timelines show what the sources document and may have gaps.
- **Record pages** (`/w/{slug}/d/{id}`): a record's facts, the text that
  placed it in each lens, its subjects, places on a small map, companies,
  related records (those sharing the most subjects) and source link; the same
  content opens beside Explore's results.
- **Subjects that say nothing about a record** (placebo and sham, saline,
  vehicle, standard or usual care, no intervention, procedures that every
  cancer-network study lists such as biospecimen collection and
  questionnaires, and healthy volunteers) are kept and shown on their
  records, but Network lists them after every other subject and they never
  make two records related; nor does a feed's publisher, which names every
  item of its feed. The list is `SubjectStoplist` in the backend.
- **Freshness**: a line under Explore's title says when its sources last
  updated and opens a Sources panel with each source's last update, counts,
  schedule, terms and, in plain words, whether it is failing.
- **Study filters**: phase, status, sponsor, treatment and disease area, read
  from the registry's own fields. Disease areas come from the MeSH terms the
  registry gives a study's conditions, so a study without them has none.
- **Shareable views.** The lens, structure, search, domains, record kinds, study
  filters, company, subject, place, time window and open record are in the URL.
  Back and Forward work, and a pasted link opens the same view.
- **Live sources**: the worker adds ClinicalTrials.gov studies every six
  hours, new NIH and NSF awards, FDA approvals (new drugs and biologics, and
  diagnostic devices, from openFDA) and bioRxiv and medRxiv preprints daily,
  and FDA and NSF news hourly, with no keys and no AI ([sources](sources.md)).
  Once the operator names itself to the SEC, the listed companies' current,
  quarterly and annual reports from EDGAR every six hours, each linked to its
  company by CIK with its 8-K items in words, and the dates by which the FDA is to
  decide on their applications, each with the sentence that states it. The FDA's
  advisory committee meetings come from the Federal Register. Approvals, preprints and filings
  are record kinds of their own: an approval's page says that the labeling,
  not the record, states what is approved, and shows what a drug's current label
  says it is for, a preprint's that it has not been
  peer reviewed, and a filing's that it is the company's own report. A
  study's page shows the results its sponsor posted for the primary outcomes,
  two to four studies can be put side by side, and the page also lists the journal articles PubMed indexes under its NCT
  number ("Results published", checked daily), and an article new to a
  watched or followed study shows in New. Each record is classified by
  versioned rules that show what they matched, and placed from the source's
  own coordinates or the awardee's city.
- **Follows and New** (`/w/{slug}/new`) track matching arrivals and
  changes to records you follow or watch. Review entries individually
  or mark the whole snapshot reviewed. Your follows and review history
  are personal to you in each workspace, and a team also shares one list
  of follows
  ([workspaces](workspaces.md#follows-new-and-saved-views)).
- **Alerts outside the app**: a [summary by email](workspaces.md#email-summaries)
  every day or every week, a private Atom feed of New or of a saved view for any
  feed reader, and a private calendar of what is due for any calendar app
  ([feeds](workspaces.md#feeds)). [Briefings](workspaces.md#briefings) post what is
  new for a whole team to Slack, Microsoft Teams or a server of its own.
- **Saved views** (`/w/{slug}/views`) are private in a personal workspace.
  In a team, Members and above use **Save & share** to publish the query
  within that team. Viewers can open and follow it.
- **Notes on records** ([notes](workspaces.md#notes-on-records)): who in the team looks
  after a record, tags and notes, with a page that lists them by person and by tag.
- **The bundled collection**: 437 records from ClinicalTrials.gov, NIH
  RePORTER, NSF, FDA, DOE, EPA and nine company announcements, captured in
  November 2026, with sourced map points and public-company links. It is
  imported into the database on first start, so a new install isn't empty
  and works offline; live records with the same id update it. Its records are
  dated up to November 2026, so Explore opens on all time: a narrower window
  would leave them out as they age. Explore's counts, filters and paging are
  computed by the server.
- **Markets**: the public companies the records name, each with its
  records. A treemap shows the leading listings and Compare puts two
  to five companies side by side. **Following** filters companies using
  your personal follows in this workspace. Prices depend on the provider an
  operator chose: a day-old price from the IEX exchange, which anyone may see,
  or, with an own key, quotes from Finnhub every 15 minutes while the U.S.
  market is open and six months of daily closes from Polygon
  ([market data](configuration.md#market-data)). Charts cover one, three or six
  months.
  Operators can add verified companies
  ([configuration](configuration.md#market-data)).
- **Company pages** (`/w/{slug}/c/{symbol}`) show the listing, available prices,
  record counts by kind, studies due to complete within a year and the
  latest changes. Studies are grouped by stage with status, enrollment
  and results. Record pages and the Markets lens link to company pages,
  which also show recent events, available SEC financials and selected
  FDA milestones.
  A listed expiry date does not predict a product launch.
- **Subject pages** (`/w/{slug}/s/{id}`): for every drug, condition and
  organization that the records name, its other names, its records by kind,
  its clinical studies counted by phase and by organization, treatment or
  condition (also as CSV), what is due next and its newest records. Company
  pages show the same table for the company's studies.
- **Calendar** (`/w/{slug}/calendar`): active clinical studies due to reach
  primary completion within 30 days, 90 days or a year, soonest first, and those
  of the last 30 days, 90 days or year that are overdue, wait for results or
  stopped. **FDA dates** lists the decisions that companies say the FDA owes them
  by a target date, and advisory committee meetings. If a study's primary date is missing, the study completion date is used.
  Studies are grouped by month and narrowed by Explore's filters or to what you
  follow and watch. Company pages and New link to it; agents and Ask use
  `upcoming_readouts`.
- **Catalogs** (`/w/{slug}/catalogs`): 143 models, software, instruments,
  companies and datasets in six catalogs (the 107-entry reviewed directory
  and 36 tools from Bio.Dev), with licence notes and sources, plus the
  bio.tools registry's open-source software and databases, refreshed weekly
  without AI; searched and paged by the server. **Suggest a tool** sends a tool to the instance's
  curators, who approve or reject it and can hide entries
  ([catalogs](catalogs.md)).
- **Assistants**: **Connect an assistant** in the settings connects ChatGPT, Claude, Gemini, Codex or Claude Code to one
  workspace, and **API keys** makes a key for a script. [Compare access and tools](agents.md).
- **Ask** uses a subset of the read tools on Explore and on the pages of records, companies and subjects.
  With an AI provider enabled, answers include numbered
  citations that open the cited records or a filtered visualization.
  Questions are editable before sending. Quotes are checked against the
  records, and each answer's AI tokens count against the person asking
  ([agents](agents.md#ask-the-in-app-assistant)). Members and above can ask.
- **Optional AI**: with an AI provider, Ask answers questions, and ingested
  records can get an AI summary and extra topic links, labelled as such,
  within a daily token budget. Everything else works without AI.
- **Workspaces**: a personal workspace for everyone and teams with Owner,
  Admin, Member and Viewer roles, managed in Accounts
  ([workspaces](workspaces.md)).
- **Self-hosting**: docker compose and a Helm chart, next to Accounts,
  everything configured at runtime ([self-hosting](self-hosting.md)).

## Limits today

- ClinicalTrials.gov coverage starts with recent registrations (90 days
  by default). The worker then loads companies' active Phase 2 and 3
  studies of any age and other active studies of the last five years, which
  takes a few hours, and refreshes known studies separately. See
  [sources](sources.md).
  NIH coverage is new (type 1) awards, and both agencies' go back three
  years. Approvals are original
  approvals only (no supplements, generics or 510(k) clearances), and device
  approvals only those of the in vitro diagnostic panels. Preprints whose
  title and category name no biotech domain are left out. SEC filings are
  those of the companies in the issuer list that have a CIK, filed within the
  window (90 days by default). Filings show index entries. Reported
  financial data comes from a separate SEC cache when configured.
- Replay uses today's records and cannot recreate earlier database
  snapshots. Metric responses include up to 1,000 groups in Network
  and 5,000 elsewhere. Above that limit the app reports partial coverage.
- Markets has no prices without a market data provider, and no intraday chart.
  Prices from IEX are its last trades, not official closes, and aren't adjusted
  for stock splits.
- Lens placements come from whole words in titles (and a study's registered
  conditions, keywords and interventions) and from reviewed passages. They are
  topic matches, not claims about mechanism or efficacy.
- Ask answers from public records and your own follows, New list and the
  workspace's saved views; it never fetches web pages and never changes
  anything.

## Performance

Measured with 250,000 generated developments on a 16-core laptop running
PostgreSQL 17 in Docker (the backend's load tests with
`BIOSTOX_EXPLORE_LOAD=250000`; each figure is the median of three runs after
a warm-up, in December 2026, Explore's rows with load averages around 7):

| Request | Time |
|---|---|
| Explore's first page with its counts, default all time (250,000 records) | 193 ms |
| The same for the last 90 days (20,598 records) | 32 ms |
| A later page filtered by structure, domain and search | 17 ms |
| Globe places, all time / 90 days | 230 ms / 62 ms |
| Network subjects, all time / 90 days | 341 ms / 247 ms |
| New's badge, 1,000 follows, any window | 21–134 ms |
| New's first page with its counts per follow, 1,000 follows, 7 days / 30 days / a year | 126–169 ms / 265–357 ms / 497–769 ms |

New's rows were measured again in December 2026 on a 4-core machine, after
New started looking back a year. One read of New (a page, its counts or the
badge) examines at most the newest 20,000 records of its window, so a year
back costs about what two months do (20,000 records is about 55 days of
this store); before that bound a year back took 1.3–2.6 seconds. When the
window holds more, the counts cover its newest 20,000 records and say so
(`3,120+`), and paging goes on past them.

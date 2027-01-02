# Changelog

What changed in each release, for the people who use Biostox, for agents and for self-hosters. A release's section
here is its release notes.

## 0.37.3 (2027-01-02)

- Text fields and lists have an edge that is easy to see on both themes, with at least 3:1 against what is around them (WCAG 1.4.11). So do the searches and lists of Explore, Programs and Catalogs.
- The web app serves the licenses of its npm dependencies at `/3rdpartylicenses.txt`. Whoever passes on its image passes them on too.
- The shared packages are 0.1.11.

## 0.37.2 (2026-12-30)

- What you type into a note while an earlier save is still on its way is kept, also when another tab has a newer draft of the same note.
- Two people who add a note to two new records at the same moment can't take a workspace over its number of records with notes.
- The shared packages are 0.1.10.

## 0.37.1 (2026-12-30)

- The account menu has one link to Accounts, **Account**. Billing and usage are in the menu of the page it opens.
- What offers a larger plan leads to the page in Accounts where plans are compared. This needs Accounts 0.43.0: update it first.
- The shared packages are 0.1.9.

## 0.37.0 (2026-12-30)

- In [Administration](docs/configuration.md#delegating-curation), the overview counts the suggested tools and name matches that wait for a decision,
  and a match is approved with one click. Only rejecting and hiding ask for a reason. This needs Administration 0.3.0: update it first, then pin
  the new manifest.

## 0.36.0 (2026-12-29)

- In [Administration](docs/configuration.md#delegating-curation), what waits for a decision and what was decided are under a tab each, as are the
  entries in the catalogs and the hidden ones. **Hide** is apart from the other actions. This needs Administration 0.2.0: update it first, then
  pin the new manifest.
- The footer's links end with Terms, Privacy, Support, Preferences and the source code. Preferences was called Analytics preferences. The shared
  packages are 0.1.8.

## 0.35.0 (2026-12-29)

- Use the shared 0.1.7 backend, worker and browser packages together. The
  [optional Support integration](docs/self-hosting.md#reports) for bug reports is off by default.
- [Delegate curation to Administration](docs/configuration.md#delegating-curation) to review suggested tools, catalog visibility
  and proposed name matches in one private console. Apply migrations before enabling it. Local curation remains the default.

## 0.34.0 (2026-12-29)

- **An installation with a website of its own can count a few actions with Google Analytics**, for people who accepted it there. It is off
  by default, and then nothing goes to Google. The actions are a search in Explore, a saved view and a private feed. The app never loads a
  script of Google's, and API keys and assistants never count ([the settings](docs/shared-settings.md#google-analytics)).
- Search engines leave the app's pages out, and links to them have a clearer description. There are icons in 48 and 96 pixels too.
- The shared packages are 0.1.6.

## 0.33.0 (2026-12-28)

- **Ask has no hourly or daily cap in a workspace without limits.** These are the workspaces of the people whom Accounts 0.34.0 names in
  `Operator:Unlimited`. Everybody else keeps 30 questions an hour and the workspace's model calls a day.
- Profile pictures load faster: the server keeps them in memory for ten minutes.

## 0.32.4 (2026-12-27)

- One company filing or drug label that can't be read in time no longer keeps the FDA dates and approvals of the others from
  being updated.
- When the SEC asks for a pause, the companies' figures wait a day at most.
- Explore's CSV downloads are limited to 20 a minute for each person, two at a time.
- With the keyboard, **Cancel** and **Send report** can be reached in the bug report.
- An address such as `/..//example.com` in an answer of Ask is text, no link.
- For self-hosters: the chart's comment on the Ingress leads to what a proxy in front has to allow for Ask.

## 0.32.3 (2026-12-27)

- **Connecting Gemini starts on its new page**, Customize → Connectors. The Connect page and the guide have the steps, and the
  button opens that page.

## 0.32.2 (2026-12-27)

- For self-hosters:
  - The worker reads IEX's price files from public addresses and over https only, keeps no more of a file than the prices of the
    companies in the directory, and stops at one that is far too long. The same goes for the SEC's archives.
  - The web server's log leaves out a private feed's address in whatever case it is written.

## 0.32.1 (2026-12-27)

- The keys for Finnhub and Polygon go only to those two, also when an answer leads to another site.
- A price with an impossible time, or without a number, no longer keeps the other companies from getting theirs.
- Ask no longer stops with an error when the model's provider counts far more tokens than the text has.
- Studies near a place still open when no study runs at that place any more.
- A question to Ask, and marking New as seen, answer 400 to a field that they don't have, as the other requests do.
- For self-hosters:
  - The web server's log has no queries and no referrers any more, and nothing at all of private feeds. `/health/`
    isn't public: probes and monitors ask the API's own port.
  - Compose publishes PostgreSQL on this computer only, also when `BIND_ADDRESS` opens the app to others.
  - The chart's network policies keep pods away from the metadata servers of more clouds, also over IPv6. Without an
    Ingress or HTTPRoute, only the web app and the release itself reach the API: name anything else in
    `networkPolicy.ingressFrom`.
  - `frontend.csp.imgSrc` in the chart lists other sites whose pictures the app may show.
  - The settings page says what a chart makes up by itself, and what that means for Argo CD.
  - Only a token that says it is an access token signs anyone in (`typ` is `Bearer` or `at+jwt`), as Keycloak's do.

## 0.32.0 (2026-12-26)

- **Prices that you may show to other people.** With `Iex:Enabled` (`config.marketData.iex.enabled`), Markets and the company pages show each
  company's last price on the IEX exchange, a day old, with a chart. It is free and needs no key; the worker downloads 4 to 10 GB each trading
  day. With the SEC source on, the charts start with older closing prices from the SEC
  ([Market data](docs/configuration.md#market-data)).
- A company's page shows the last close when there is no current price.
- For self-hosters: Finnhub's personal plans and Polygon's individual plans are for your own use only, and the guides now say so. When you
  take a provider's key away, the worker deletes its prices.
- **Source code** in the footer leads to the source of exactly the release that runs. If you host Biostox with changed code, set
  `Links:source` to yours ([settings](docs/shared-settings.md)).
- [TRADEMARKS.md](TRADEMARKS.md) says how the names and logos may be used.
- Anyone can build this release from its source. What the apps share comes from npmjs.com and nuget.org, so a build needs no login.

## 0.31.1 (2026-12-26)

- The notice says who the authors are.
- Catalogs has one company less.

## 0.31.0 (2026-12-26)

- Looking up a drug, a condition or a company by name is faster.
- A bug report says which page it is about, and leaves private links, keys and what an object holds out of the browser's log.
- For self-hosters: pictures load from the app itself only. If an identity provider hosts profile pictures elsewhere, add its HTTPS origins to
  `CSP_IMG_SRC`. Shared packages 0.1.0-rc.37. Update Accounts to 0.30.0 first.

## 0.30.0 (2026-12-26)

- **You can follow 1,000 things in a workspace**, five times as many as before. A team's list holds 1,000 too.
- **Report a bug** in the account menu writes to the people who run the instance, with a screenshot and the browser's logs unless you
  leave them out. It appears once Accounts 0.29.0 has an address for the reports (`config.bugReports.email`).

## 0.29.2 (2026-12-25)

- For assistants: `/mcp` says which icon Biostox has, so an assistant that shows one has the right one. An instance with its own name or
  `Branding:Favicon` shows those.

## 0.29.1 (2026-12-25)

- Ask and assistants find drugs and conditions that have other names, such as cystic fibrosis or semaglutide. Looking one up by its name ended in
  an error.

## 0.29.0 (2026-12-25)

- **Biostox goes on the home screen of your phone**, where it opens full screen under its own icon. Choose "Add to home screen" in the menu with
  your name or in the settings: an Android phone asks you to confirm, and on an iPhone or iPad Biostox shows which buttons to press
  ([how it works](docs/getting-started.md#on-your-phone)). Biostox suggests it once, on your second day.
- An assistant works from the moment you connect it, also when you have never opened Biostox. It used to answer that you had
  to sign in here first.
- "Powered by Jagveer" in the footer is a link.
- For self-hosters: the manifest has icons for the home screen. An instance with its own `Branding:Favicon` has that one there, so choose a
  picture of 512 pixels or an SVG. Shared packages 0.1.0-rc.31.

## 0.28.0 (2026-12-25)

- The Apps menu, which led to the other apps, is gone from the bar. Your account has one, under **Account** in the menu with your name.
- **Connect an assistant** has the steps for Gemini.
- For self-hosters: update Accounts first. The setting `Navigation:ShowAppSwitcher` (`config.navigation.showAppSwitcher`) is gone, and
  the app doesn't start with it. `CSP_CONNECT_SRC` no longer needs the address of Accounts, only that of its sign-in.
  Shared packages 0.1.0-rc.29.

## 0.27.0 (2026-12-24)

- **Settings are in one place, the same as in every app.** "Settings" in the account menu has your pages and the workspace's: theme, dates,
  shortcuts and the AI model under General, then API keys, Connect an assistant, Briefings and Export. What you choose is kept with your
  account, so it is the same in every browser. For self-hosters: update Accounts first.
- API keys with the `follow` scope can change only your personal follows. Use New in Biostox to change the team list.
- A team briefing now posts once when more than one worker handles it. Workspace ZIP downloads have a 128 MiB limit.
- The research panel has clearer chart colors and keyboard focus in the filter.

## 0.26.0 (2026-12-23)

- For API clients: every list is read the same way. `limit` says how many you want (it was `take` in some routes) and `cursor` goes on
  from the `nextCursor` of the page before. Conversations with Ask, readouts, notes, Catalogs and the queues of Curation take both. A
  `cursor` that no page gave is a plain 400, no longer `catalog-filter`. `GET /notes` has no `total`.
- Notes and readouts no longer repeat a record, or leave one out, when another one changes while you go from page to page.
- For self-hosters: the update removes the table of the old API keys, `AgentTokens`, that 0.25.0 stopped using. Update to 0.25.0 first.
  After this update, 0.25.0 is the oldest version you can go back to.

## 0.25.0 (2026-12-23)

- **Make your API keys again**: the old ones no longer work. A new key is deleted when its person leaves the workspace.
- For API clients: `POST /api-keys` answers `{secret, key}` and `GET /api-keys` `{items}`, `DELETE` answers 204, and a twenty-first key
  is refused with 409 `too-many-api-keys`. What the server has turned off, Ask without an AI provider among it, answers 404
  `feature-disabled` (it was 503 `ai-disabled`).
- **Ask can use Anthropic's models.** When a model declines to answer a question, Ask says so at once.
- **A page you opened before signing up is there afterwards**, also with Google and after you chose a plan.
- **A new handle breaks no link**: the addresses of a workspace from before lead to the same page at the new one.
- **When a paid plan ends**, briefings and feeds go on with what comes after it. They used to stop until somebody opened the app.
- An assistant that is connected before its person ever opened Biostox gets an answer that says what to do (403
  `connection-needs-sign-in`, it was 401).
- When your session ends while a page is open, a message says so and what you were writing stays. Signing out asks before unsaved
  work is lost.
- For self-hosters: the measurement of campaigns is gone, with `Xygnal:*`, `config.xygnal` and the Secret key `xygnal-secret`. The
  chart refuses them. `Ai:Location` is `global` unless you set a region (it was `us-central1`), and `Ai:Model` is required with
  `openai`. The update adds three small tables, and the next release removes the old keys' table, `AgentTokens`. The guides ask for
  PostgreSQL 16 or newer, as for the other apps.
- For Helm: the chart is built from the same parts as the other apps' charts. An update needs no reinstall. `externalDatabase.sslMode`
  is `Require` unless you set it, for example to `Disable` for a proxy sidecar. Gone are `secrets.databaseConnectionString` with the key
  `database-connection-string` (use `externalDatabase.*`), `serviceAccount.automountServiceAccountToken` and
  `database.migrationJob.serviceAccount.annotations`: no pod has a token of the cluster, and the migration needs the database alone. An
  update of the API or the web app adds a new pod before it stops an old one.

## 0.24.0 (2026-12-23)

- **Ask names its sources** for trials near a place, for what happened in a quarter and for what changed in the studies you follow.
  It used to leave them out. A source that is the record you have open closes the panel, so that you see the record.
- **Company pages in Ask and for assistants have the FDA's dates**: `get_company` lists the decisions and advisory committee
  meetings due within a year (`fdaDates`). Every tool reads `null` for an optional argument as left out.
- **Prices are on time again**: a company whose price was refused is asked for again at once, and nights and weekends ask for
  nothing. Installations that share a Finnhub or Polygon key should give each its part of the limit
  ([Market data](docs/configuration.md#market-data)).
- **Markets opens faster**: it shows 24 companies, the rest with Show more, and loads prices only for the ones shown.
- **Two people can change a record's tags and assignee at the same time** without undoing each other. For API clients,
  `PUT /notes/{recordId}` is now `PUT /notes/{recordId}/assignee`, `POST /notes/{recordId}/tags` and
  `DELETE /notes/{recordId}/tags`. A half-written note stays on your device when you leave the page.
- **Take a workspace's work along**: Settings in the account menu gives Owners and Admins a ZIP with the notes, tags, saved
  views and follows, as files for a spreadsheet ([Take your work along](docs/workspaces.md#take-your-work-along)).
- Names such as "hand, foot and mouth disease" are shown as they are written, and the drug TS-1 is no longer called
  titanium silicide.
- A quarter's count of stopped studies stays the same later, also when a suspended study is terminated in the next quarter.
- What a newly approved drug is for shows up to two weeks earlier.
- When the list of what you follow can't be loaded, a page asks once and has a button to try again. It used to ask without end.
- Fixed: Find again on the city search, Curation's "Nothing pending" while more waits, the text copy of a quarter, and pages
  that scrolled sideways on a narrow screen.
- Dates, numbers and amounts are written the way your region does everywhere. Some charts and lists always had the American way.
- Biostox can be installed as an app from the browser.
- A stopping pod keeps answering for 60 seconds (it was 20), because Google's load balancer can send it requests for that long.
  The bundled PostgreSQL is pinned by digest.
- **The search box shows what it found** also when a part of it can't be loaded, and says that something is missing. It used
  to say that nothing matches.
- **Logs are one JSON object per line**, with the `severity` that log services read. An error is one that a person has to look at: a
  worker's step that fails is a warning first, and an error once it has failed for ten minutes.
- **Security**: a feed, a filing, an FDA notice or a name made to be slow to read no longer holds up the worker.
- `App:SigningSecret` can be replaced without setting up briefings again: the one from before goes to
  `App:PreviousSigningSecrets`, in the chart `secrets.previousSigningSecrets`.
- **Fewer settings for self-hosters**: how often and how far back each source is read, how many run at once, and what one question
  to Ask may use are fixed now. Remove `Ingestion:Concurrency`, `Ingestion:MaxRunMinutes`, a feed's `IntervalMinutes`, what
  you set for one source other than `Enabled`, `Sec:UserAgent` and `PubMed:Email`, and `Assistant:MaxSteps`, `MaxModelCalls`,
  `MaxPromptTokens` and `MaxConcurrentRuns`. The chart refuses the values that are gone.

## 0.23.1 (2026-12-23)

- **No blank page while a new version goes live**: a page that asks for a file of the version before loads itself again. When that
  doesn't help, it says so and has a button to try again.
- The guides start with one task, [from a record to its source](docs/getting-started.md#check-why-a-record-is-there). What you
  can do with records has a guide of its own, [Explore and follow](docs/explore.md).
- Today says that recent records may be missing when a source couldn't be read.

## 0.23.0 (2026-12-22)

- A search for a kind of treatment or a common target **finds every way it is written**: "CAR-T" also finds "CAR T" and
  "chimeric antigen receptor", and the same goes for antibody-drug conjugates, GLP-1, PD-1, PD-L1, HER2, SGLT2 and more.
  Codes such as CD19 and IL-23 find both spellings. ([Narrow the results](docs/explore.md#narrow-the-results))
- **More FDA labels**: drugs whose label the FDA lists without an application number, such as Wegovy and Ozempic, now have
  theirs too, and long labels such as Keytruda's are complete. Labels are read again every week. After the update, the
  worker reads the missing ones within a week.
- Calendar and company pages **name the sponsor** of each study.
- Ask reads a drug's label before it says what the drug is approved for, and reads more of a long list. For assistants,
  `get_development` gives the label's uses in full, and `upcoming_readouts` names the sponsor in its text. For API
  clients, a study in `POST /explore/readouts` and in a company's pipeline has `sponsor`.

## 0.22.0 (2026-12-22)

- The **Body** view has eight more regions: eyes, breast, bowel, bladder, uterus and ovaries, prostate, blood, and bones
  and joints. It shows **a woman's or a man's body**, both from the Human Reference Atlas; choosing an organ that only one
  of them has brings that body up. ([What each view shows](docs/explore.md#explore)) After the update, the worker
  places the stored records on the new regions in the background. For API clients and assistants, `structure` accepts the
  new ids `eyes`, `breast`, `bowel`, `bladder`, `uterus`, `prostate`, `blood` and `bones`.
- A misspelled search **asks what you meant**: when nothing matches in Explore or in the search box (Ctrl+K), Biostox offers
  the names closest to what you typed. The search box also finds the pages that the top bar has no place for, such as
  Funding, Notes and Compare trials. For API clients, `POST /explore/query` has `closestNames`.
- For assistants: the link to Explore in the answers of `export_research` and of `explore_metrics` by domain lists every
  record that was counted, not only those on the body.

## 0.21.0 (2026-12-22)

- An approved drug's page says **what its FDA label says it is for**, and lists the **patents and exclusivities** still to
  expire, from the FDA's Orange and Purple Books. An approval's own page has the label too, and a search finds approvals by
  the label's words. ([Pages](docs/explore.md#pages-of-drugs-conditions-and-organizations)) For API clients and
  assistants, approvals have the facts `indications`, `labelUrl` and `labelDate`, and `GET /explore/subjects/{id}` has
  `labels` and `expiries`. After the update, the worker reads the labels of earlier approvals in about ten minutes.
- **Briefings**: what is new in the list a team follows together is posted to a channel in Slack or Microsoft Teams, every
  weekday or every Monday. Monday's has what is due in the next two weeks too. A Member can put a comment at the top of the
  next one. Owners and Admins set it up from New, also in a Personal workspace.
  ([Briefings](docs/workspaces.md#briefings))
- A study's page shows the **results its sponsor posted**: each arm's value for the primary outcomes, and how the arms
  compared. **Compare** puts two to four trials side by side, chosen on a drug's or a condition's page or by NCT number, and
  Explore can list only the studies with posted results. ([Compare trials](docs/explore.md#compare-trials)) For API
  clients and assistants, studies have the fact `results`, and `study` takes `ResultsPosted`. After the update, the worker
  loads about 22,000 older Phase 2 and 3 studies of companies that have results, which takes a few hours.
- A record's page has room for **your team's notes**: who looks after it, tags, and text that everyone in the workspace
  reads and nobody outside does. **Notes** in the account menu lists these records by person and by tag, and what is assigned
  to you is on Today. ([Notes on records](docs/workspaces.md#notes-on-records))
- **Who gets the funding** adds up the NIH and NSF awards for a topic by the university, hospital or company that got them: how
  many, how much from each agency, and where. It is on the pages of drugs, conditions and organizations, and has a page of its
  own that opens from Explore, from the journey Follow the funding and from Ctrl+K.
  ([Who gets the funding](docs/explore.md#who-gets-the-funding)) For API clients and assistants:
  `POST /explore/funding` and the tool `research_funding`. After the update, the worker loads the awards of the last three
  years, about 42,000, within a few hours.
- **What changed this quarter** compares a calendar quarter with the one before for any topic: new studies by phase, studies
  that finished, posted results or stopped, approvals, awards, and who has a first study. It opens from Today, Explore, the
  pages of drugs, conditions, organizations and companies, and Ctrl+K, and copies into a slide with its links.
  ([What changed this quarter](docs/explore.md#what-changed-this-quarter)) For API clients and assistants:
  `POST /explore/quarter`, the tool `quarter_review`, and `since` takes a quarter such as `2026q3` everywhere.
- **Trials recruiting near a place** lists the studies that take participants within 25 to 250 km of a city, the nearest
  first, with who can join and a link to the registry's contacts. It opens from the pages of conditions and treatments and from
  Ctrl+K. ([Trials recruiting near a place](docs/explore.md#trials-recruiting-near-a-place)) For API clients and
  assistants: `POST /explore/nearby`, `GET /explore/nearby/places` and the tool `trials_near`. After the update, the worker
  needs a day or two to read which locations of each study have closed.
- **Make your own journey**: choose views of Explore as stops, write what to look for at each, and share the journey as a
  link, for a class or a team. Anyone with an account can open it in their own workspace. The link holds the whole journey, and
  Biostox keeps no copy. ([Make your own journey](docs/explore.md#make-your-own-journey))
- For self-hosters: the app needs `App:SigningSecret`, a random text of 32 characters or more, or it doesn't start. In Compose
  it is `APP_SIGNING_SECRET`, with Helm `secrets.signingSecret` or the key `signing-secret` of your own Secret. It encrypts the
  addresses that briefings are posted to. ([The app](docs/configuration.md#the-app))

## 0.20.0 (2026-12-22)

- Explore knows that Keytruda, pembrolizumab and MK-3475 are one drug, and that NSCLC is non-small cell lung cancer. A search
  for one name finds the records of all, and Network, Follow and assistants treat them as one. About 6,900 drugs and conditions
  have 28,000 names from the National Library of Medicine, and FDA approvals and studies add more. Put a name in quotes to
  find only that. ([Names](docs/sources.md#names-of-drugs-and-conditions)) For API clients and assistants, the new fields are
  `searchedNames`, `alsoCalled`, `subjectId` and `means`.
- **Calendar** lists **FDA dates**: the day by which the FDA is to decide on a company's application, with the sentence of
  the SEC filing that states it, and the FDA's advisory committee meetings. They are records too: follow a company or a drug
  and its dates show on Today, in New when they move and in your calendar app.
  ([FDA dates](docs/sources.md#live-sources)) For API clients and assistants, `list: "FdaDates"` on
  `POST /explore/readouts` and `upcoming_readouts`, and the record kind `FdaDate`.
- Every drug, condition and organization has a **page**: its names, what is due next, its newest records, and a table of who
  tests what in which phase. Each number opens its studies, and the table downloads as CSV. Company pages have the table too.
  ([Pages](docs/explore.md#pages-of-drugs-conditions-and-organizations)) For API clients and assistants,
  `GET /explore/subjects/{id}`, `POST /explore/landscape`, the tool `landscape`, and the filter `with`: a second subject that a
  record has to name too.
- A team can follow things together. What is new in **the team's list** shows in Today, New, Calendar and email summaries for
  every member, beside what they follow themselves. Members and above paste names or pick some.
  ([The team's list](docs/workspaces.md#follows-new-and-saved-views)) For API clients, `team` on `/follows` and
  `/follows/list`; the tool `list_follows` says which are the team's.
- **Ctrl+K** (⌘K on a Mac) opens a search box on every page. It finds companies, drugs and conditions by any of their names,
  programs, tools in Catalogs, saved views, records, pages and workspaces. ([Go straight to something](docs/explore.md#go-straight-to-something))
- **Ask** writes tables and lists, shows the sentence that each source was quoted for, and has a button to try a question
  again. Its list of earlier conversations goes back as far as they are kept. For API clients, an answer's citations are now
  numbered from 1 without gaps, and `GET /assistant/threads` answers `{ items, nextCursor }`.
- For self-hosters: decision dates come with the SEC source, once `Ingestion:Sources:Sec:UserAgent` names you. The meetings are
  on, from the Federal Register (`Ingestion:Sources:FdaMeetings:*`). A closed network has to allow `efts.sec.gov`,
  `www.sec.gov` and `www.federalregister.gov`.
- For self-hosters: with `Ingestion:Ai:SuggestNames` an AI model suggests more names that mean the same. Curators decide about
  each on a new page of Curation. ([Suggested matches](docs/sources.md#suggested-matches))
- For self-hosters: the database has one starting migration for each part instead of 27 in all. An existing database must
  have run 0.18.0 or later, and is told once, before the update, or the migration Job stops at the first table and the old
  version keeps running: add the row for `Initial` to `__EFMigrationsHistory_IntelligenceDbContext` and to
  `__EFMigrationsHistory_WorkspacesDbContext`.

## 0.19.0 (2026-12-22)

- Biostox opens on **Today**, which starts with what is new in what you follow and which of those studies are due.
  Someone who follows nothing yet chooses there: paste a list of companies, drugs, conditions, tickers or trial numbers, or
  pick from what the records are about most. ([Today](docs/explore.md#today-follow-watch-and-new))
- The menu has five pages: Today, Explore, Calendar, Programs and Catalogs. The number of new records is beside Today, which
  leads to New. Saved views is in the account menu. **Make Today my home** is gone; a self-hosted Biostox chooses the first
  page for everyone with `Navigation:LandingPage`.
- **Calendar** replaces Readouts. Besides the studies that are coming up it lists those that are overdue, wait for results or
  stopped, with the sponsor's reason. ([Calendar](docs/explore.md#programs-and-calendar)) For API clients and
  assistants, `POST /explore/readouts` and the tool `upcoming_readouts` take a `list`.
- Calendar has a private address for Google Calendar, Outlook or Apple Calendar, with the studies you follow or watch that
  are due within a year. ([Feeds](docs/workspaces.md#feeds))
- `POST /follows/list` follows a list of names at once. ([API](docs/api.md))
- Biostox sends a summary of what is new in what you follow, every day or every week, to everyone who asks for it in their
  email settings. **Get a summary by email** under **Get alerts** on New leads there.
  ([Email summaries](docs/workspaces.md#email-summaries))
- **API keys** shows how to use a key with Claude Code, Codex, other MCP clients and the HTTP API.
- A new account no longer stays on "Your account isn't ready yet" until **Try again** is pressed.

## 0.18.1 (2026-12-22)

- Ask answers more questions, and faster. It could lose the words of a search it made for a company, made the same search
  again and again, and lost long answers; six everyday questions that mostly failed now get an answer in half the time.
  Self-hosters can set how long a model thinks with `Ai:ThinkingLevel`; `low` suits Ask.
- The worker stops asking Finnhub or Polygon for a while after they answer that it asked too often.

## 0.18.0 (2026-12-22)

Sign-in, workspaces, plans, usage, API keys, connected assistants and the frame of every page now come from the packages
that all the apps share, so they look and work the same everywhere. That leaves about 19,000 lines less here.

### For everyone

- The menu, workspace switcher, sign-in, footer, **Connect an assistant** and **API keys** are the ones of the other apps.
- The Settings and Profile pages are gone. Your name, Teams, plans and usage are in Accounts, and the account menu and the
  workspace switcher lead there.
- A link to a workspace you can't open says so.
- A change of someone's role or of the plan reaches their API keys, private feeds and assistants within ten minutes. Keys
  and feeds no longer stop when their owner hasn't signed in for a while.
- The old addresses `/markets`, `/ticker/<symbol>`, `/w/<workspace>/atlas`, `/w/<workspace>/agents` and
  `/w/<workspace>/settings` no longer lead anywhere.

### For API clients and assistants

- New error types: `insufficient-scope` (403, was `api-key-not-allowed`), `accounts-unavailable` (503, was
  `commerce-unavailable` for purchases) and `too-large` (413, was `request-too-large`). `account-not-ready` is 403 (was 409).
  Every problem has its name in `code` too. The members `error`, `message` and `details` are gone.
  [Problems](docs/api.md#problems) lists them all.
- A key of a workspace whose plan has no API keys gets 402 `feature-not-included`, not 401.
- A key or an assistant may send 60 requests a minute, and all of one person's together 120.
- `/api/config` has the shape that all the apps share: `app`, `signIn`, `account`, `customization` and `settings`. Ask's
  models are in `settings.ai.models`. `GET /api/me` replaces `/api/auth/me`.

### For self-hosters

Settings and chart values changed. The old ones are refused, or stop the start, so change them with the upgrade.

| Before | Now | Helm |
| --- | --- | --- |
| `Auth:Oidc:Authority` | `Accounts:Issuer` | `config.accounts.issuer` |
| `Auth:Oidc:MetadataAddress` | `Accounts:MetadataAddress` | `config.accounts.metadataAddress` |
| `Usage:ControlPlane:BaseUrl` | `Accounts:ApiUrl` | `config.accounts.apiUrl` |
| `Usage:ControlPlane:ClientSecret` | `Accounts:ClientSecret` | Secret key `accounts-client-secret` (was `usage-client-secret`) |
| `Connectors:Issuer` and the links to Accounts | `Accounts:Url` | `config.accounts.url` |
| `App:Links:Docs`, `Support`, `Terms`, `Privacy`, `Repository` | `Links:documentation`, `support`, `terms`, `privacy`, `source` | `config.links.*` |
| `Mcp:Enabled`, `Assistant:Enabled` | `Features:mcp`, `Features:assistant` | `config.features.*` |
| `Mcp:CallsPerMinute` | `RateLimits:Agent` | `config.rateLimits.agent` |
| `Ingestion:AllowPrivateAddresses` | `Outbound:AllowedHosts` | `config.outbound.allowedHosts` |

- Gone: the rest of `Auth:*`, `Usage:*` and `App:Links:*`, `Connectors:DisplayName`, `Cors:*`, `Mcp:TokenModeClaimMaxAgeHours`
  and `Alerts:*`. The clients in Accounts have fixed names, `biostox` for the browser and `biostox-service` for the server,
  or those of `Instance:Id`.
- `App:PublicUrl` is required. [Shared settings](docs/shared-settings.md) has everything that all the apps read the same way.
- With Compose, `.env` holds settings under their own names, such as `Ai__Provider` and `Finnhub__ApiKey`.
- The chart refuses shared settings in `config.extraAppSettings` and in `extraEnv`, so each has one place. The migration
  Job needs only the database settings.
- Accounts has to be 0.15.0 or newer. The upgrade drops what Accounts replaced, such as people's names and email addresses:
  back up first.

## 0.17.0 (2026-12-22)

Biostox now always runs with **Accounts**, which holds people, teams, plans, usage and email. Everything that ran it
without Accounts is gone.

- Required: the sign-in settings (`Auth:Oidc:Authority`, `Auth:Oidc:ClientId`) and Accounts' service API
  (`Usage:ControlPlane:BaseUrl`, `TokenUrl`, `ClientId`, `ClientSecret`).
- Removed: the installation without sign-in (`Auth:Mode`, `Auth:LocalUser:*`), sending ID tokens to the API
  (`Auth:Oidc:UseIdToken`), managing teams, members, roles and invitations in the app (`Workspaces:Source`), local
  plans (`Entitlements:*`), local usage, its page and running on when usage can't be reported (`Usage:Meter`,
  `Usage:FailOpen`, `Usage:StrictReservationResponses`), admission lists (`Instance:Admission` and its lists,
  `Operator:Subjects`), and MCP sign-in at the identity provider (`Mcp:OAuth:*`; connections through Accounts and API
  keys stay). `Workspaces:Product` is now `Instance:Id`. The chart refuses the removed keys.
- Removed: Biostox's own email digest, with the SMTP settings (`Email:*`, `config.email`, `secrets.smtpPassword`), its
  signing secret, the subscriptions and the unsubscribe page. Private feeds are unchanged.
- Removed: `compose.oidc.yaml`, `compose.release.yaml` and the Keycloak demo. Accounts' development stack runs the two
  together ([README](README.md#run-it-on-your-computer)).
- Removed: reading claims without `limits`, `unlimited` or a revision, and upgrade steps from before 0.4. Upgrade
  Accounts first.
- The seven lenses with a 3D model work alike: labels are on, **Orbit**, **Isolate selected** and **Focus selected** are
  everywhere, and the model fills the screen on a phone. Moving the pointer over a model takes less work.

## 0.16.0 (2026-12-22)

- Filter clinical studies by phase, status, sponsor, treatment and disease area in Explore, Readouts, saved views, Ask,
  the API and MCP (`study`). Explore's **More filters** holds them with the domains and record kinds.
- Explore's results list the records the open lens can place, with a switch to every match, so the list and the picture
  above it agree. The CSV holds what the list does.
- A search lists its best matches first. **Newest** orders them by date.
- Readouts opens on drug and biologic trials with a company sponsor, says how many there are and pages through all of
  them. **Every study** adds the rest. The API answers `total` and `nextCursor` in place of `truncated`.
- New rules for placing records reach everything already stored within minutes, instead of over days.
- A question Ask couldn't answer is free, up to 20 a day in a workspace. One it couldn't finish now lists the records it
  had found, and counts what it used. Each question is one usage record (`assistant-run:<id>`) instead of one per model
  call.
- A page that couldn't load says so with a Try again button, now also on Profile and Curation. A Catalogs entry is called
  unavailable only when it doesn't exist.
- Readouts opens in a tenth of a second on an installation with tens of thousands of studies, instead of several seconds.
- Every number and date follows the region set for the installation or by the person's browser, which some lists did not.
- Built with Angular 22, so building from source needs Node.js 22.22.3 or newer.

## 0.15.0 (2026-12-22)

- The light theme is readable. Pages, cards, charts and dialogs follow the theme's colours, and only the 3D views stay
  dark. CI checks every page in both themes.
- Community profiles are gone: the pages, the API, the `community` switch in `Features` and their three tables with
  everything in them. The chart refuses `config.features.community`.
- Programs keeps its search and filters in the address, so Back and a shared link restore them.
- Reviewing something on New reaches the server even when you leave the page at once.
- Ask shows the answer when you ask from the list of conversations, and closes when you open a cited record, which it
  used to cover.
- Names you hide in the Ecosystem, Industry, Consumer and Laboratory views stay hidden while a metric replays.
- A study's record shows what it measures, its arms, who can join, why it stopped and its drugs' other names, and says
  once how its source knows its places.
- The FDA calendar has one row per application, kind of date and day, with every exclusivity code and patent in it.
- Markets says how many price histories couldn't be loaded and can try them again. Large counts read "13,331".
- Pages say the installation's own name (`App:Name`) wherever they said Biostox.
- Biostox now holds the trials people track. Companies' active Phase 2 and 3 studies are loaded whatever their age,
  then companies' studies that ended in the last two years, then every other active study of the last five years.
  Loading takes a few hours after the upgrade instead of weeks, and an upgraded installation loads them again to fill
  in the new facts below. `Ingestion:Sources:ClinicalTrials:HistoryIntervalMinutes` is now how often the older studies
  are checked for changes, and its default is 360 (was 60).
- The refresh of known studies works again. It had failed on every run, because the registry sends a token
  for a next page with every full page. It now refreshes 500 studies every 15 minutes.
- Studies also keep why they stopped, their arms, primary outcomes, age limits, other names of their drugs and the
  registry's MeSH terms.
- openFDA's original approvals now go back to 1938 instead of 90 days. They are read once after the upgrade and again
  every 30 days, and never count as new.
- A ClinicalTrials.gov sweep that loses its place goes on from the last date it stored, and reports a failure when the
  registry keeps refusing instead of starting over for ever. A source that hasn't succeeded for a day is logged as an
  error.
- One article PubMed can't return, or one company the SEC can't answer for, no longer holds up the others.
- A full batch of email digests is followed by the next one at once.
- AI enrichment of records asks for structured output with a real length limit, and a record the provider fails on is
  tried three times at most while the others go on.
- A long name with an emoji at the 100-character mark no longer stops sign-in.
- An assistant connected through the account center keeps working when the workspace is renamed or something else about
  it changes. Only a change of the person's role or plan asks them to open Biostox once, and it says so
  (403 `connection-needs-sign-in`) instead of asking the assistant to sign in again.
- Private feeds answer at most 600 requests in 10 minutes per address. Feed and unsubscribe links are left out of the
  web server's access log, and the backend's logs name people by Biostox's own id, never by email or sign-in id.
- Feeds and other fetched links can't reach private networks through Teredo or IPv4-translated IPv6 addresses, nor
  Azure's platform address.
- The tools' descriptions say what several domains mean: a record in any of them matches. Ask names every tool it uses.
- Refusals that had an empty body are problems with a `type` (`feature-disabled`, `api-key-not-allowed`,
  `not-found`), and docs/workspaces.md lists every type.
- `ConnectionStrings:UsersDatabase` is gone. It moved every table, so it was a second name for the database; the backend
  refuses to start while it is set. Put its value in `ConnectionStrings:Database`.

## 0.14.1 (2026-12-22)

- Building from source now gets the shared packages (0.1.0-rc.2) from a private registry instead of archives in the
  repository. Run `python3 -I cloudbuild/packages.py` before `npm ci`, a .NET restore or an image build
  (CONTRIBUTING.md). The published images and chart work as before.

## 0.14.0 (2026-12-22)

Biostox now builds on versioned shared packages, with a few fixes to sign-in and consent. There are no changes to
settings, the API, the chart or the database schema.

- The design tokens, shared controls and shared app code (sign-in, footer, settings, community pages, workspace
  home) now come from two versioned packages, `@jagveerllc/design` and `@jagveerllc/platform`, and the shared backend code
  from the `Jagveer.Platform` .NET packages. The repository carries the exact archives (`spa/biostox/vendor/`,
  `backend/vendor/`), so building from source needs no extra registry or token.
- Sign-in state is kept per identity provider and client, so installations that share an origin no longer disturb
  each other's sign-in. A sign-in that is under way during the upgrade still completes.
- A 401 ends the session only when it comes from the app's own API. Before, a 401 from any address did.
- Permission to measure a campaign belongs to the person who gave it. Someone else signing in on the same tab is
  asked again, and permission saved by an earlier version is dropped.
- With `Workspaces:Source=token`, a claim that lists more than 50 workspaces is refused as a whole, like any other
  malformed claim.
- Today asks for a measurement receipt only while the person still allows it, also when the request had to wait.
- Builds install exactly the locked .NET dependencies (`packages.lock.json`, restored with `--locked-mode`). After
  changing a dependency, run `dotnet restore` and commit the lock files.

## 0.13.0 (2026-12-22)

Biostox gets optional community profiles and a light theme, and self-hosters can brand an installation and switch
features off.

- Community profiles: people who sign in through OIDC can choose a handle, a display name, a short bio and links under
  **Community profile** in the footer. A profile is private until its owner makes it public, and then only other
  signed-in members see it. People can follow, block and report each other, export their community data and withdraw
  the profile. Operators (`Operator:Subjects`) review the reports, so set at least one before you rely on them.
  `Features:community=false` turns it off and still lets people export or delete what they had.
- People can choose the System, Light or Dark theme in the footer. Dark stays the default. `Branding:Theme` changes
  the default and `Branding:AllowUserTheme=false` hides the choice.
- Operators can set the logo, favicon, social image, tagline, accent color and font (`Branding:*`), order or hide menu
  entries, add links and hide the app switcher or the "Powered by" line (`Navigation:*`, `Links:*`). In Helm these are
  `config.branding`, `config.navigation` and `config.links`. An invalid value stops startup and names the key.
- Feature switches (`Features:*`, all on by default): `community`, `apiKeys`, `teamCreation`, `connectors` and
  `assistant`. A switched-off feature answers 404 or refuses its credentials, and existing keys can still be listed
  and revoked.
- One control plane can serve several Biostox installations. Each has its own `Instance:Id`, database, browser client
  and service client. Leave `Instance:Id` unset on an existing installation. The database records the ID with the
  identity provider at startup and refuses a different one later.
- An Ask turn that is still waiting when the operator turns the assistant off ends without calling the model.
- The chart's images can be pinned by digest (`backend.image.digest`, `frontend.image.digest`).

## 0.12.0 (2026-12-21)

Self-hosters can control who joins and what each workspace gets, and the database is tied to one identity provider.

- Before upgrading, check that `Auth:Oidc:Authority` still names your existing issuer. The first OIDC start after the upgrade records
  it in the database (`IdentityAuthority`), and later starts refuse a different issuer before they serve requests or
  run jobs, because the same subject at another issuer can be another person ([self-hosting.md](docs/self-hosting.md)).
- Operators can restrict who may join. `Instance:Admission` is `open` (the default), `invite`, `approval` or `closed`,
  with exact OIDC subjects in `Instance:InvitedSubjects`, `Instance:ApprovedSubjects` and `Operator:Subjects`. People who
  already have an account keep it, and the workspace screen explains a refused sign-in and lets people try again.
- In local mode, `Entitlements:Grants` gives one workspace its own tier, features and limits, with a reason and an
  optional end date, instead of the installation's default.
- With a control plane, Ask can require a separate purchase (`Commerce:Resources:Assistant`). It is off unless you set it.
  A refused check answers 402 `purchase-required` with a link to buy, and nothing is spent.
- The control plane's account and team sync and assistant connections work without usage metering
  (`Usage:ControlPlane:Enabled` with `Usage:Meter=none`). `Usage:Meter=http` works as before.
- Switching from local workspaces to a control plane never drops a team's members. A person in a local team that isn't
  linked yet gets 409 `workspace-migration-required`, and nothing changes until an operator links the team
  ([workspaces.md](docs/workspaces.md)). `deploy/migration-inventory.sql` lists users, workspaces and memberships to compare
  before the switch.
- Workspace claims with an end date stop giving access when it passes, in workers too. Claims with duplicate entries are
  refused, and so are version 2 claims that leave out a limit.

## 0.11.2 (2026-12-21)

First sign-in and SEC Company Facts recover from a taken handle and from temporary failures.

- First sign-in retries a generated handle that is already taken. A handle you choose yourself still reports a conflict.
- Temporary SEC Company Facts failures now retry after a short pause and keep the last good figures.

## 0.11.1 (2026-12-21)

Pages no longer fail or sign people out when a session ends, and rolling updates no longer drop requests.

- A request made while the app starts goes out as whoever is signed in once startup ends. Before, when the stored
  session turned out to be over, the request failed with "The signed-in account changed" before it reached the server,
  and the page showed an error instead of loading. When a session can't be renewed for the moment (the identity
  provider unreachable, a laptop waking up), requests fail as network errors and the session is kept, instead of going
  out without a token, answering 401 and signing the person out.
- Helm chart: a stopping API or frontend pod keeps serving for `shutdownDelaySeconds` (20 s, a preStop sleep, on
  Kubernetes 1.30 and later) while the load balancer or ingress stops sending it requests, then gets SIGTERM;
  `terminationGracePeriodSeconds` (API 50, frontend 30) covers the wait and the shutdown after it. The chart refuses a
  grace period that doesn't outlast the wait, and 0 turns the wait off
  ([self-hosting.md](docs/self-hosting.md)). A new pod also has to stay ready for
  `minReadySeconds` (30) before an old one stops, so the load balancer is already sending it requests (a zone the
  Service had no pods in can take that long to join).

## 0.11.0 (2026-12-19)

- Ask can offer more than one AI model. Administrators list extra models with `Ai:Models` (Helm
  `config.ai.models`), each with an optional name and a usage multiplier for models that cost more to run; a
  **Model** menu then appears next to **Ask**, and the choice is remembered in the browser. A model with
  multiplier 2 counts twice its tokens against `ai_tokens`. `/api/config` lists the models as `ai.models`, and
  Ask's turns accept an optional `model` ([configuration](docs/configuration.md#offering-more-than-one-model)).
  With no `Ai:Models` nothing changes.
- Fixed: on Gemini and Vertex AI, Ask's tool steps lost their arguments (searches ran without their filters), because
  Vertex orders a structured output's properties alphabetically unless told otherwise. Ask's step schema now
  carries `propertyOrdering` in the order the prompt writes it. Ask can also now pass `following` and `days` to
  upcoming readouts, which the step couldn't express before.
- `Ai:Models` entries take `OutputMultiplier` and `CachedInputMultiplier` (Helm `outputMultiplier`,
  `cachedInputMultiplier`), so each model's output (thinking included) and cached input can count at their own
  weights, for example to charge every model at what its provider charges. Both default to the entry's
  `UsageMultiplier`, and every multiplier may now be any value above 0 up to 1000. Ask meters each call as input
  not from the cache × usage + cached input × cached-input + output × output, rounded up, from the provider's own
  counts (Gemini's tool-use prompt tokens count as input); reservations weigh the output allowance by the output
  multiplier. With the defaults, metering is unchanged.
- Optional campaign measurement with Xygnal (off by default): with sign-in on, an installation can report a
  consented visitor's first verified use (a Today feed on a later day within 14 days of their first follow) as a
  signed event without names, account identifiers or content.

## 0.10.0 (2026-12-19)

- Create and revoke workspace API keys from the account menu or workspace settings, including on
  standalone installations. The same key works on [selected research API routes](docs/agents.md#api-keys)
  and MCP. Keys default to read-only access for 90 days. Following or unfollowing requires permission.
- The Workspaces migration `RetireMcpOnlyTokens` revokes old `biostox_pat_` credentials.
  Replace them with API keys and switch key management from `agent-tokens` to `api-keys`. Existing
  `biostox_key_` keys and OAuth connections are unaffected. Downgrading does not restore revoked tokens.

## 0.9.1 (2026-12-18)

Dependency updates.

- Google.Apis.Auth 1.80.0 and refreshed .NET 10 SDK and ASP.NET base images. The end-to-end tests use
  Playwright 1.66.0.

## 0.9.0 (2026-12-17)

Fixes and cleanup from the December audit. Self-hosters: the image registry is now required, and there is one migration.

- Apply the `CheckCompanyFactsAndDropUnusedTaxonomy` migration before upgrading the API and worker. It records when
  each company's SEC facts were last checked, so companies SEC has no facts for are checked once a refresh interval
  instead of on every sweep. It also drops two unused taxonomy tables and an unused index. A downgrade removes the
  rows of companies without facts; the worker checks them again.
- The Helm chart has no default image registry: set `global.imageRegistry` (and `image.repositoryPrefix` if your
  path needs one). `compose.release.yaml` needs `BIOSTOX_REGISTRY`, which replaces `BIOSTOX_IMAGE_PREFIX`, and
  `BIOSTOX_VERSION`.
- New chart values `config.connectors.issuer`, `config.connectors.displayName` and
  `config.usage.strictReservationResponses` replace the same settings under `config.extraAppSettings`. A link set to
  `""` in `config.links` now hides it instead of falling back to the app's default.
- `Connectors:DisplayName` names the account center on the Connect page (default: the issuer's host). The page's
  copy button now works like the one on Agents.
- Creating a saved view or a feed answers 201 Created. A workspace you can't read answers the `not-found` problem.
  Profile updates answer 400 `invalid-name` for a bad name, and 409 `handle-taken` also when two people claim a
  handle at once.
- A deleted account is signed out at its next request. Long assistant answers and source texts are cut without
  splitting a character. Ask opens a cited record in the lens that shows it. The FDA calendar's list scrolls
  with the keyboard. In forced colours (Windows high contrast), pressed toggles show the system's selection colours.
- The redirects kept from before 0.3 (`/about`, `/billing`, `/pricing`, `/dashboard` and the old product's pages) are
  gone: those paths show Page not found.

## 0.8.0 (2026-12-16)

Explore on phones and without 3D, PubMed warning notices and clearer subscriptions.

- Explore keeps your place when you return from a record and distinguishes
  lens counts from all results. Phone layouts leave room for the visual.
  Body and Cell have selectable 2D diagrams when 3D is unavailable.
  Links starting with `/explore` open in your current or home workspace.
- Watch and Follow now show when a subscription is active.
- PubMed warnings now remove flagged papers from active evidence and leave
  dated history. Apply the additive `PubMedPublicationNotices` migration before
  upgrading the API and worker. Existing citations update on subsequent sweeps.
  Older versions ignore warnings. Downgrade requires an empty notices table.
- Corrected company aliases remove stale matches. Research tools show reporting
  periods, subject names and study links. Mobile searches open their results.
- Account changes clear stale workspace roles. Connector verification outages
  return 503. Jagveer Accounts operators can enable `Usage:StrictReservationResponses`
  with `Usage:FailOpen=false`.

## 0.7.0 (2026-12-14)

Connect ChatGPT, Claude, Codex or Claude Code to one Personal or Team workspace
through Jagveer Accounts. Open `/connect` on an enabled server to get started.

- Compare research activity and SEC figures, trace a program back to its
  sources, check Today and export research as a CSV with citations. Licensed
  quotes and price history stay in Biostox.
- Allow an assistant to manage your follows and mark individual updates as
  reviewed. A separate permission lets it save Explore views. Sharing a view
  with a Team requires an explicit request.
- For self-hosters, [Jagveer Accounts connections](docs/agents.md)
  are optional and off by default. Existing agent tokens and standalone OAuth
  retain their original tools.

## 0.6.0 (2026-12-14)

On phones, Explore gives the model most of the screen and opens research records on demand.

- Tap the current view to switch lenses. Open Search, Filters or the model guide when you need them.
- Tap the result count to read matching records. A direct link to a record opens it in the reader.
  Return to the model without losing your selection or changing your desktop panel settings.
- On phones, catalog cards take up less space and search text is larger.

## 0.5.1 (2026-12-13)

Workspace switching, dialog accessibility and usage receipt fixes.

- Switching workspaces keeps Members, Settings or Usage open when available there. Resource links,
  filters and page fragments stay with the original workspace.
- Dialogs keep alerts and their links available to keyboard and screen reader users. Saved views and
  unsubscribe links announce loading once. Catalog and Today buttons explicitly avoid form submission.
- The usage worker retries incomplete billing receipts with the original reservation or idempotency key,
  so an empty success response cannot silently drop a charge. Workers skip locked rows and can
  acknowledge delivery after the caller disconnects.

## 0.5.0 (2026-12-13)

Ask limits across replicas, durable usage retries and account erasure. Apply the new `WorkspacesDbContext` and `UsageDbContext` migrations.

- Switching workspaces clears drafts, member actions and usage from the
  previous workspace. Mobile menus now close on an outside click.
- Added keyboard navigation for menus, page announcements and a skip link.
  Sign-in retries keep the original destination. Hosted installations can
  show an Apps menu from their account center.
- Ask now checks concurrent turns, hourly starts and workspace call budgets
  across replicas. Reopening a running thread avoids duplicate tool steps.
- Account deletion blocks access while erasure retries. Team deletion
  records unfinished work, and failures no longer stall other erasures.
- Pending HTTP usage reports retry with their original operation keys. Only
  an explicitly released reservation can fall back to a new usage record.
  After account erasure, commits still use their reservation ID. Reports that
  require a missing subject log the operation ID for manual reconciliation.
- Fixed membership ordering on token refresh, stale catalog links across
  workspaces, profile update responses and rate limiter cleanup.
- Operators should apply the new `WorkspacesDbContext` and `UsageDbContext`
  migrations and keep a worker running for retries.

## 0.4.0 (2026-12-13)

### New

- **Explore across lenses.** Keep your selection as you move among models, a map of subject
  connections and Globe's places, clusters or density. Hide individual panels or use Immersive.
  Five guided journeys open filtered views of the collection. Saved views now keep subject
  and place filters across all lenses. The team action says Save & share.
- **Compare activity over time.** Display record counts, linked companies, awards or growth
  on the lenses. Replay uses event dates from today's records. NIH reported amounts and
  NSF estimates are separate, with missing data identified.
- **Choose Today as your home.** Explore remains the default. Today brings personal updates,
  upcoming study dates, workspace views and research trends together. The choice applies to
  this browser, user and workspace. Direct links still open their destination.
- **Review New at your own pace.** Opening New no longer marks anything read. Review arrivals
  or changes individually, or mark the entire snapshot reviewed. Later changes appear again.
  The API adds `POST …/new/review` and an independent cursor for changes.
- **Follow a program.** Browse 20 reviewed programs with evidence timelines and links to
  study registrations, publications and other sources. Follow one to track linked records.
- **Explore company evidence.** Browse a treemap or compare up to five listings. Company pages
  add record dates, available SEC figures and selected FDA milestones. SEC data and market
  prices remain optional.
- **Ask in context.** Edit suggested questions on Explore, record and company pages. Open a
  cited development in a visualization with the filters used for that question.
- **ClinicalTrials.gov coverage.** Follow the progress of older active study imports and
  refreshes of known records in Sources. Historical registrations stay out of New.
- **Watch a record, and see what changed.** When ingestion stores a newer version of a study, award or preprint,
  Biostox notes each tracked fact that changed: a study's status, phases, enrollment, primary completion and
  completion dates and whether results are posted; an award's amount and end date; a preprint's version and its
  journal DOI. A record's page lists them under History. Watch on a record's page follows that one record, and New
  now lists, above what arrived, followed or watched records with outstanding changes, with
  each change ("Status: Recruiting → Active, not recruiting"); the badge counts them too. Studies now also show
  their primary completion date (estimated or actual), whether results are posted and when. API: follow `kind`
  `development`; `GET …/new` adds `changes` on its first page; a record's page adds `changes`. MCP: `follow` watches
  a record, `whats_new` adds `changed`, `get_development` adds `changes`.
- **Download Explore's results as CSV.** Download CSV under the result count saves what the current filters match,
  newest first, up to 5,000 records: the card, the source and Biostox links, and the facts that compare across
  records (a study's status, phases, enrollment, sponsor, conditions and dates; an award's amount and institute; an
  approval's application; a preprint's DOI and version). Cells a spreadsheet would run as a formula are neutralised.
  API: `POST …/explore/export`.
- **Company pages.** Each public company has a page of its own (`/w/{slug}/c/{symbol}`, linked from record pages
  and the Markets lens): its listing and, with market data, its quote and six months of closes; how many of its
  records are of each kind; the active studies due to complete within a year, by their primary completion date; its
  clinical studies by stage (furthest first) with status, enrollment and results; and the latest changes to its
  records. API: `GET …/markets/{symbol}/pipeline`. MCP and Ask: `get_company`.
- **Readouts.** A new Readouts page (`/w/{slug}/readouts`, in the navigation) lists the active clinical studies due
  to reach their primary completion within 30 days, 90 days or a year, across every company, soonest first and
  grouped by month, with each study's status, phases, enrollment, companies and estimated or actual date. Narrow it
  with Explore's filters (a company page's "Readouts for …" link opens its own) or to what you follow and watch.
  API: `POST …/explore/readouts`. MCP and Ask: `upcoming_readouts`.
- **Approvals and preprints are record kinds of their own.** Biostox now ingests FDA approvals from openFDA (new drug
  and biologic applications, and device premarket approvals in the biotech-related panels) and preprints from bioRxiv
  and medRxiv. Each has its own facts (application numbers, review priority and designations; the preprint's
  category, version, licence and the DOI of its published version), and the rules place them in the lenses like
  studies and awards. Explore filters by record kind (`kinds`, in the URL, saved views, follows of a view and the
  MCP tools), and its facets count each kind. A preprint says it hasn't been peer reviewed. docs/sources.md has
  the sources' terms; `Ingestion:Sources:OpenFda`, `BioRxiv` and `MedRxiv` (the chart's `sources.openFda`,
  `sources.bioRxiv` and `sources.medRxiv`) configure them, on by default like the other keyless sources.
- **SEC filings.** With `Ingestion:Sources:Sec:UserAgent` set (the chart's `sources.sec.userAgent`: your name and a
  contact email, which the SEC asks automated clients to declare), the worker reads SEC EDGAR every six hours for
  each listed company that has a CIK and adds its current, quarterly and annual reports (8-K, 6-K, 10-Q, 10-K, 20-F
  and amendments) filed in the last 90 days as a new record kind, `Filing`. Each links to its company by CIK, never
  by name, and shows its form, the 8-K items in words ("Results of operations", "Other events"), its filing and
  report dates and accession number, and links to the filing; no filing text is copied. Explore, saved views,
  follows, the CSV export (new `form`, `items`, `filing_date`, `report_date`, `accession_number` and `cik` columns),
  the MCP tools and Ask know the kind. Off by default: startup never needs the setting.
- **Results published.** Once a day the worker asks PubMed which journal articles cite each stored study's NCT
  number and lists them on the study's page under Results published (title, journal, date, PMID and DOI, each
  linking to PubMed), leaving out reviews, comments, editorials and protocols. An article new to a study Biostox
  already had is also a change in its History, so New shows it to whoever watches or follows the study. Keyless and
  on by default (`Ingestion:Sources:PubMed:*`; set `Email` to give NCBI a contact address). API: a record's page
  adds `publications`; MCP: `get_development` adds `publications`; the sources list adds `pubmed`.
- **Ask reads your follows, your New list and the workspace's saved views.** The assistant can now call
  `list_follows`, `whats_new` and `list_saved_views`, so "what's new for me" and "what does our saved view show"
  work. It still cites only records.
- **New looks back up to a year.** If you were away, New lists unreviewed arrivals for your follows up to a year
  back (it was 30 days). Each read examines at most the newest 20,000 records, so it stays
  as quick as before: when more arrived, the counts cover the newest of them and say so (`3,120+`, "counted for
  what arrived since …"), and Show more goes on further back. The API's `GET …/new` adds `countsFrom`; a page can
  now come back short, or empty, with a `nextCursor`.
- **New in your feed reader and your inbox.** Get alerts on New makes a private Atom feed of your New, and Saved
  views a feed of one view, for any feed reader, Slack or an email-to-RSS service: records that arrived (and records
  that changed) in the last 30 days, linking to Biostox and the source. The address is shown once and works without
  signing in, but every read checks you are still a member, so leaving a team, deleting the view or revoking the
  feed stops it at once. With email on (`Email:Provider=smtp`, off by default), Get alerts also offers a daily or
  weekly email digest of New per workspace, sent by the worker to the address your sign-in verified, only when
  something is new, with a one-click unsubscribe. API: `…/feeds`, `GET /api/feeds/{secret}`, `…/digest`,
  `/api/digest/unsubscribe`; `/api/config` adds `features.email` (docs/workspaces.md, "Feeds" and "Email digest").
- **Deleted accounts are erased.** In token mode with the control plane's usage meter, the worker reads the control
  plane's account-deletion feed every minute and erases each deleted person: what is theirs in every workspace
  (memberships, invitations, agent tokens, follows, New's markers, feeds, email digests, Ask's threads and pending
  suggestions), their Personal workspace with all its content, and their user. Teams keep their content (the control
  plane decides which teams go), but nothing there names the person any more: their saved views are by a "Former
  member", the Usage page lists their usage under "Former member", and decided suggestions they made or reviewed keep
  no submitter or reviewer. Only the subject is remembered, so an older token answers 403 `account-deleted` instead of
  bringing the person back, even one that was signing in for the first time as the deletion arrived
  (docs/workspaces.md, "Account deletion").

- **Getting started.** The docs open with a page for a first visit (docs/getting-started.md): workspaces and roles,
  Explore's lenses and filters, records and company pages, Follow, Watch and New, saved views, Catalogs, Ask and
  agents. Every docs page now starts with front matter (title, description, sidebar order) for the product site.
- **Many more companies.** Records now link to 722 listed companies instead of 28: the pharmaceutical, biotech,
  diagnostics and research companies SEC EDGAR lists on U.S. exchanges, recorded from data.sec.gov, with reviewed
  aliases for the spellings registries use (openFDA's "VERTEX PHARMS INC") and the subsidiaries companies list in their
  annual reports (Hospira for Pfizer, the Janssen companies for Johnson & Johnson). Matching stays exact; names two
  companies share, and ambiguous ones such as "Merck" alone, are never aliases. Stored records are linked when the API
  next starts. The market-data worker now asks only for companies linked to a record or followed, and `/markets` lists
  only companies with records. The directory is built by `scripts/discovery/build-issuer-directory.py` (docs/sources.md,
  "Market data").

### Fixes

- **Explore and personal updates.** Place filters keep their exact labels and round-trip
  through links. Following in Markets uses the companies you follow. Switching workspaces
  no longer carries over pending follow actions. Saved view names and private feed changes
  survive delayed responses.
- **Source updates.** The worker retries incomplete result pages and repeated registry
  page tokens, keeps the newest study and preprint revisions, and preserves Unicode
  characters when shortening text for storage.
- **Digests.** A failed delivery uses only that subscription's retries for that period.
- **Account deletion.** A malformed page no longer lets the worker skip a deletion.
  Repeated subjects advance the cursor safely. Usage for erased accounts appears under
  Former member.
- **The API takes access tokens only.** In `oidc` mode it accepted any token from the identity provider with the
  right issuer and audience, including the SPA's ID token, which sign-out puts in a URL (`id_token_hint`) and so
  ends up in browser history and the provider's logs. It now refuses a token whose `typ` names another kind
  (Keycloak's `ID`, `Refresh`, `Logout`), one that carries `at_hash` or `c_hash`, and one issued to another client
  (`azp`: `Auth:Oidc:ClientId`, plus any in the new `Auth:Oidc:AuthorizedParties`); with `Auth:Oidc:UseIdToken`
  only the client check applies. The MCP server's OAuth tokens are refused when
  they are ID tokens.
- **Every error is a problem that says what to fix.** Validation failures answered `{error: "ValidationError",
  message: "One or more validation errors occurred.", details}`, so the web app showed that sentence instead of what
  was wrong. Every error is now an RFC 9457 problem with a `type` (`invalid-request`, `forbidden`, `not-found`,
  `request-refused`, `conflict`, `upstream-error`, `ai-disabled`, `unavailable`, `timeout`, `internal-error`; the
  list is in docs/workspaces.md, "Problems") and a `detail` to show; a validation problem lists its messages per
  JSON member in `errors`. `error`, `message` (now the same as `detail`) and `details` stay for older clients. A
  request the client closed is no longer answered with a 400 (it is logged as 499), a cancellation on the server's
  side is a 503 rather than a 400, and an error after a download or event stream has started aborts it instead of
  ending it as if it were complete. Creating teams, inviting, making agent tokens and suggesting tools past their
  rate limit now answer a `rate-limited` problem with `Retry-After` instead of an empty 429, and a profile handle
  that is taken is `handle-taken`.
- **Feeds and short sources no longer wait for long backfills.** The worker ran its sources one at a time, so on a
  new installation the hourly FDA and NSF feeds waited for every page of the 90-day ClinicalTrials.gov backfill, the
  bio.tools sweep and both preprint servers (over ten minutes). It now runs up to `Ingestion:Concurrency` sources at
  once (3), and each run stops after `Ingestion:MaxRunMinutes` (3) and continues from its cursor on the next poll.
  Requests are now spaced per server rather than per source, so bioRxiv and medRxiv, which share one, still go at
  most one request every 1.1 seconds between them. Chart: `config.ingestion.concurrency` and `maxRunMinutes`.
- **FDA approvals link to their companies.** An approval's sponsor (Drugs@FDA) or applicant (device PMAs) now links it
  to a listed company the way a study's lead sponsor does, so approvals show in the Markets lens, company follows and
  company pages. Records stored before their company, alias or relation was known are linked when the API next
  starts (where migrations run).
- openFDA titles read as FDA writes them: the brand in title case and generic names in lower case ("Onswik (insulin
  efsitora alfa-gobe), BLA 761408"), not all capitals. Facts keep openFDA's spelling. A stored approval takes the new
  title when it is next ingested; that isn't reported as a change.
- **Controls are named by what they show.** Screen readers and voice control heard a different name from the one on
  screen on almost every control of Explore and Catalogs. A result card is now one button named by the record's title
  (its date, source, kind and summary describe it), a lens is named by its label and count, Catalogs' View details
  and Markets' 1M, 3M and 6M buttons start with their visible text, the account menu names the person it shows, and
  Follow and Watch keep their label when pressed (the pressed state says you follow). The Cell lens's counts note is
  readable against its panel, and record pages and New no longer skip a heading level.
- **Domains and kinds is beside the time window on a phone**, not at the far end of the sideways-scrolling lens strip,
  and its filters open under that bar. No page scrolls sideways at phone width.
- The 3D lenses no longer warn that three.js's soft shadow maps are deprecated on every load.
- A medRxiv record's evidence names the medRxiv server, not bioRxiv. The classification revision is now 3, so the
  worker reclassifies stored records once after the upgrade.
- **Deleted teams are erased.** In token mode, a team deleted in the control plane only left its members' claims, so
  Biostox kept its follows, saved views, Ask's threads, pending suggestions and agent tokens, and the agent tokens
  went on working. With the control plane's usage meter, the worker now asks the control plane about every team
  every 5 minutes (`POST /v1/workspaces/state`) and erases each one it deleted: the team is soft-deleted with its
  memberships, agent tokens and invitations, and its content is erased (decided catalog suggestions stay in the
  curators' history, no longer linked to the team). A token from before the deletion no longer brings the team or its
  members back (docs/workspaces.md, "Team deletion").

### Upgrading

- Apply the Intelligence migrations for personal review history, historical study tracking,
  PubMed links (`StudyPublications`) and the SEC financial cache. New ingestion settings are documented in [configuration](docs/configuration.md).
- A migration adds the `DevelopmentChanges` table (Intelligence context). Changes are noted from the first ingestion
  after the upgrade; facts the stored records didn't have yet (a study's primary completion date and results) are
  read from then on and never reported as changes.
- The Users migrations add `DeletedAccounts` and widen account subjects from 200 to
  255 characters.
- A migration adds the `AlertFeeds` and `DigestSubscriptions` tables (Intelligence context) and `EmailVerified` to
  `Users` (Users context), filled from the `email_verified` claim at each person's next request. To send the digest,
  set `Email:*` and `App:SigningSecret` (at least 32 characters; the chart's `config.email` and
  `secrets.signingSecret`), and make sure the worker runs: it sends the digests (docs/configuration.md).
- A migration adds a `Cik` column (the SEC's Central Index Key) to `Issuers`; the next start fills it in for the
  bundled companies.
- Two migrations: one adds a record-kind key to every stored record's facets, the other replaces the index on
  `FirstSeenAt` with one on `(FirstSeenAt, Id)`. See [migration modes](docs/self-hosting.md#upgrades-and-migrations).
- On their first run the new sources backfill like the others: openFDA 90 days, bioRxiv and medRxiv 30 days each.
- In `oidc` mode, scripts or tools that call the API with access tokens from another client of the identity provider
  (a password-grant or service client) are now refused: add those clients to `Auth:Oidc:AuthorizedParties` (the
  chart's `config.auth.oidc.authorizedParties`). The web app's own client needs nothing.
- Clients that read an error's `error` code or `details` keep working, but `message` now says what was wrong (it is
  the same as `detail`), and errors are `application/problem+json`. Read `type`, `detail` and `errors` instead.
- With `Usage:Meter=http`, the service client (`Usage:ControlPlane:ClientId`) needs the control plane's client role
  `workspaces:read`, and the control plane must map it to `biostox` among its workspace service API's clients. Until
  then the worker logs a warning every 5 minutes and deleted teams stay.
- Releases are built on Google Cloud Build and are no longer published to `ghcr.io` or as GitHub Releases. Images
  (`linux/amd64` only) and the chart go to a private registry for now: build the images from the release's tag and
  set the chart's `global.imageRegistry` and `image.repositoryPrefix` to your registry.

## 0.3.1

A patch release: one sign-in fix and dependency updates. Nothing to change when you upgrade from 0.3.0, and no new
migrations.

### Fixes

- **A signed-out start-up no longer leaves the page blank.** With sign-in (`Auth:Mode=oidc`), opening the app with a
  session the identity provider no longer accepted (for example after its realm was reset) showed an empty page
  instead of the sign-in page: the app tried to send you to sign in while it was still starting, and the start-up
  and the page's guards waited for each other. Now the guards send you to sign in, with the page you asked for kept
  for after sign-in.

### Dependencies

- .NET 10.0.16 (ASP.NET Core, Entity Framework Core and the Microsoft.Extensions packages).
- The MCP C# SDK (`ModelContextProtocol.AspNetCore`) 2.4.1, still pinned to one exact version. The `/mcp` tools'
  schemas are unchanged.

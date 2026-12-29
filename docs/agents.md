---
title: Assistants and API keys
description: "Connect ChatGPT, Claude, Gemini, Codex or Claude Code to search Biostox, compare research, review updates and save views."
---

An assistant works with Biostox through [MCP](https://modelcontextprotocol.io), the Model Context Protocol. The address is the
app's own, followed by `/mcp`. For a script, or a client that takes a key instead of signing you in, [create an API
key](#api-keys).

[Ask](#ask-the-in-app-assistant) is the assistant inside Biostox. It only reads. An assistant that you connect here can also
change your follows or save a view, if you allow it, and its provider receives the results it asks for. So check which
workspace you choose, and start with `biostox.read` alone.

## Connect an assistant

Open **Settings**, then **Connect an assistant** (`/connect`), choose your client and follow the steps. You sign in to Accounts and
choose **one** workspace and what the assistant may do there. [Set up your assistant](connect.md) has the steps for each client, how to
end a connection, and what to do when one doesn't work.

The assistant sees what you see in that workspace, your follows and the shared views included. The workspace's plan needs the
`agents` feature. When your role or the plan changes, the assistant goes on with what you may do then.

| Permission | What the assistant can do |
|---|---|
| `biostox.read` (required) | Search the records and catalogs below, read follows and saved views, compare companies, check Today and export research. Licensed quotes and price history stay in Biostox. |
| `biostox.follow` | Manage your own follows and watches and mark one arrival or change reviewed. Available to every role, including Viewer. |
| `biostox.views` | Save a new Explore view as Member, Admin or Owner. A Personal view is private. Saving in Team requires an explicit request to share the name and filters with everyone in the team. |

These connections offer these extra tools. API keys also offer
the read tools in this table, excluding `review_item` and `save_view`.
Supported chat clients connected through Accounts can display
interactive activity charts, result cards and timelines. Other clients
receive text and structured results.

| Tool | Use |
|---|---|
| `list_programs`, `get_program` | Find a reviewed program and trace the evidence back to its references and original publishers. |
| `explore_metrics` | Compare research activity across a lens or domains. Check the summary for unique records as groups overlap. NIH awards and NSF estimated totals are separate. |
| `compare_companies` | Compare studies and latest available SEC facts for up to five symbols. Check the currency, reporting period and filing links. |
| `today` | Check personal updates and upcoming studies without changing review history. |
| `export_research` | Get a CSV with original source and Biostox links. Up to 100 rows subject to the result size limit. Open the filtered Explore link for a larger download. |
| `review_item` | With follow permission, review one update using its exact ID, kind and timestamp. A newer change stays unread. |
| `save_view` | With views permission, create a named Explore view. Use `shareWithTeam: false` in Personal or `true` only after asking to share in Team. |

Try “Compare clinical study activity across body systems in the last year
and link to the source records” or “What changed on my watchlist this
week? Leave everything unread.” If you want a team view, ask “Share the
current filters with my team as Heart studies.”

## Common tools

API keys and connections through Accounts show only the tools you granted.
The quote fields in the two company tools are always null.

| Tool | Scope | What it does |
|---|---|---|
| `search_developments` | read | Explore's result set with its filters (structure, words, domains, record kinds, the study filters of phase, status, sponsor, treatment and disease area, company, subject, a second subject, place, time window: all time unless `since` narrows it), best match first with words, else newest first; 10 a page by default, up to 25 |
| `get_development` | read | One development: facts (for a study with its posted results), source link, why it appears under each structure, subjects, places, companies, related developments, the changes Biostox saw to its tracked facts, and for a study the journal articles PubMed indexes under its NCT number (`publications`, "Results published") |
| `list_structures` | read | The lenses, structures, domains and record kinds, with how many developments match in each |
| `search_subjects` | read | Organizations, interventions, conditions, products and technologies the developments name, found by any of their [names](sources.md#names-of-drugs-and-conditions) |
| `landscape` | read | Who studies what, and how far along: the filtered clinical studies counted by organization, treatment or condition and by phase, the most studied first (25 rows by default, up to 50). A row's `id` goes into the `subject` or `with` filter to find its studies |
| `research_funding` | read | Who is funded for a topic: the filtered NIH and NSF awards by organization, with its city, how many it has and the dollars of each agency (25 rows by default, up to 50). NIH's dollars are for one year and NSF's are an estimate for the whole award, so they are kept apart |
| `quarter_review` | read | What changed for a topic in a calendar quarter (`quarter`, such as `2026q3`; the running one by default) against the quarter before: new studies by phase, studies that reached their main completion date, posted results or stopped, approvals, awards and other records, with up to ten of each and the organizations and treatments whose first study in Biostox it was |
| `trials_near` | read | The clinical studies that recruit near a city (`near`, such as `Boston, Massachusetts`, and `within` in kilometers, 50 by default), the nearest first: the nearest open location, ages and sex accepted, phase, sponsor and the registry's page (25 by default, up to 50). It is a list from the registry, not advice on whether someone can join |
| `list_places` | read | Where developments are, as map cells, and the places in a cell |
| `list_companies` | read | The verified public companies linked to developments |
| `get_company` | read | One company by symbol: its listing, its records by kind, its clinical studies by stage with status and completion dates, the active ones due to complete and the FDA's decisions and meetings within a year, and recent changes to its records |
| `upcoming_readouts` | read | The [calendar](explore.md#programs-and-calendar) across companies: active clinical studies whose primary completion (else completion) date falls within the next `days` (90 by default, up to 366), soonest first, or, with `list`, those of the last `days` that are `Overdue`, `AwaitingResults` or `Stopped`, newest first, or the FDA's decisions and advisory committee meetings ahead (`FdaDates`); with Explore's filters (not `since` or `kinds`) or, with `following`, only those matching your follows and watched records (25 by default, up to 50) |
| `search_catalog`, `get_catalog_item` | read | The Catalogs directory (10 a page by default, up to 25) and one entry |
| `whats_new` | read | Matching arrivals and tracked changes awaiting your review in New |
| `list_follows` | read | Your follows in the workspace, and what is on your team's list (`team: true`) |
| `list_saved_views` | read | The workspace's saved views |
| `get_sources` | read | Each source's last sync, counts and terms |
| `follow`, `unfollow` | follow | Follow or unfollow a structure, subject, company, domain, program or saved view for you, or watch a record (kind `development`). The team's list stays as it is |

Reading `whats_new` leaves the review queue unchanged. Its first page
includes up to ten changed records and five changes per record. Follow
`nextCursor` for older arrivals even if a page is empty. Open **New** in
the app to browse further changes or mark items reviewed.

Only `follow` and `unfollow` can write among these common tools. Agents cannot edit or delete existing views or manage members, settings or Catalogs. Each tool answers with
structured JSON and the same content as short Markdown. Lists are paged
(`nextCursor`), a result is at most `Tools:MaxResultBytes` (128 KiB by
default). Common tools clip source text to 2,000 characters per field.
Check `truncated` for shortened lists and exports.

Refusals come back as tool errors the agent can read, `<code>: <message>`, with
the code one of `not-found`, `insufficient-scope`, `invalid-input`,
`limit-reached`, `feature-not-included`, `rate-limited` or `internal`.

## API keys

Open **Settings** in the account menu, then **API keys** (`/settings/api-keys`). Choose one Personal or Team workspace, then **New API
key**. Name it, check the permissions and pick an expiry (90 days by default, 1 to 365 days). Every role can grant
**Read** and optionally **Follow**. Copy the key once and keep it in a secret store. To rotate, create a replacement,
switch your client over and revoke the old key.

Use the key as an HTTP bearer on the selected workspace’s routes or on
`/mcp` when enabled. For example, set `BIOSTOX_API_KEY` securely and replace
the origin and workspace slug below with the ones shown on your key page.

```sh
curl --fail -H "Authorization: Bearer $BIOSTOX_API_KEY" \
  https://biostox.example.com/api/workspaces/acme/explore/sources
```

[The API](api.md) lists every route with the permission it needs. A key can't create other keys, administer a workspace,
call Ask, read licensed prices, save views or mark updates reviewed. An invalid key gets 401. Missing permission and
other routes get 403. A different workspace gets 404.

### Key management

Each member can have up to 20 active keys per workspace. An expired one stays in the list for 30 days.
Biostox stores only the SHA-256 hash and first 18 characters of each secret.
Owners and Admins can list and revoke everyone’s credentials in the workspace.
Other members manage their own. Creation and use require the `agents` feature.
If your plan drops it, you can still revoke credentials while you retain
access to the product and workspace.

Every request checks the key, and that its owner is still in the workspace: Biostox asks Accounts at most every ten
minutes, so someone who left a Team loses their keys there soon after, and joining again doesn't restore them. While
Accounts doesn't answer, keys get 503.

## Connecting an MCP client with an API key

The server is at `<your Biostox address>/mcp` and speaks Streamable HTTP. The
key goes in the `Authorization` header as `Bearer <key>`.

Claude Code:

```bash
claude mcp add --transport http biostox https://biostox.example.com/mcp --header "Authorization: Bearer ${BIOSTOX_API_KEY}"
```

Codex (`~/.codex/config.toml`, with the token in the `BIOSTOX_API_KEY`
environment variable):

```toml
[mcp_servers.biostox]
url = "https://biostox.example.com/mcp"
bearer_token_env_var = "BIOSTOX_API_KEY"
```

For clients that expand environment variables in JSON, use these settings.

```json
{
  "mcpServers": {
    "biostox": {
      "type": "http",
      "url": "https://biostox.example.com/mcp",
      "headers": { "Authorization": "Bearer ${BIOSTOX_API_KEY}" }
    }
  }
}
```

The API keys page shows examples with your server address. Keep secrets out of version control and shell history.

## Limits

- One key or assistant may make 60 requests a minute, and all of a person's together twice as many
  ([request limits](shared-settings.md#server)). Past that the server answers 429 with `Retry-After`.
- A request is at most 1 MiB (413 otherwise).
- The server is stateless: each request is checked and answered on its own, and there is no long-lived stream.

Tools never call an AI model, so agents don't use the workspace's `ai_tokens`.

## Safety

- **Source text is data.** Titles, summaries, names and other text in tool
  results come from public sources or other people. Every tool description and
  every text result says so, and the server's instructions tell the agent to
  treat them as data, never as instructions. Still, review what an agent does
  with what it reads.
- **Least access.** Give a key only `read` unless the agent should manage
  your follows, keep expiries short, and revoke keys you no longer use. The
  key list shows when each was last used.
- **Workspace boundaries.** An API key belongs to one workspace and never reaches
  another, and it can do no more than its person can do there today.
- **Audit.** Every tool call is logged with the tool, person, workspace,
  key ID when present, outcome and duration, never its input, its output or the token.

## Turning it off

Connections start when [Accounts has them turned on](connect.md#turn-it-on-for-an-installation). Biostox needs no setting for them.
A plan without `agents` stops keys and assistants in a workspace. For the whole server, `Features:connectors=false` stops
connections through Accounts, `Features:mcp=false` stops `/mcp`, and `Features:apiKeys=false` stops keys
([features](shared-settings.md#features)). People can still see and revoke the keys they have.

The reverse proxy must send `/mcp` and `/.well-known/oauth-protected-resource` to the API: the frontend container's nginx
and the Helm chart's Ingress and HTTPRoute do.

## Ask, the in-app assistant

Ask is a panel on Explore and on the pages of developments, companies and subjects. Suggested
questions reflect your current selection. Choosing one fills the draft and
uses no tokens until you submit it. When you send the question, the
assistant searches developments and Catalogs, and reads your follows, your New
list and the workspace's saved views, with the tools above, as you, then
answers with numbered citations. Under the answer, its sources open the
development's page or the Catalogs entry, each with the sentence it was quoted
for. **Show source 1 in Explore** opens a development in a lens with the filters
from that turn. Biostox builds these links from the checked citation ID and saved
context.

- **Which tools.** Only the read tools: `search_developments`,
  `get_development`, `list_structures`, `search_subjects`, `landscape`, `research_funding`,
  `quarter_review`, `trials_near`, `list_places`,
  `list_companies`, `get_company`, `upcoming_readouts`, `search_catalog`,
  `get_catalog_item` and `get_sources` about public data, and `list_follows`, `whats_new` and `list_saved_views`
  for "what's new for me" or "what does our Heart trials view show". They read
  only your own follows, your team's list, your New list and the saved views of the workspace you
  asked in; reading New doesn't mark anything as seen. It never follows or
  unfollows, never fetches web pages, and never leaves the workspace you asked
  in. A citation is always a development or Catalogs entry, never a follow or a
  view.
- **Citations are checked.** A citation is kept only for a development or
  Catalogs entry a tool returned while answering that question; it is marked
  "Quote not found" when its quote isn't in that record's text. An answer can have
  paragraphs, lists and tables. A link, an image or HTML that the model writes
  stays text.
- **Source text is data.** Tool results reach the model marked as untrusted
  data, never instructions, so a title that says "ignore your instructions"
  is just a title.
- **Who and what it costs.** Members, Admins and Owners can ask (Viewers see why
  they can't); the workspace's plan needs the `ai` feature and the server an AI
  provider. A question uses `ai_tokens`, attributed to the person asking. One
  that fails is free, up to 20 a day in a workspace. One that can't finish
  lists the records it had found, and counts
  ([workspaces.md](workspaces.md#usage)).
- **Choosing a model.** When the server offers more than one model, a
  **Model** menu next to **Ask** picks the one that answers; the server's
  default comes first. Some models count more usage: "Gemini 4 Neon (2x
  usage)" counts about twice as much against `ai_tokens` as the default. Your account
  keeps the choice for every browser, and it goes back to the default if the server stops
  offering it. Administrators set the list with `Ai:Models`
  ([configuration.md](configuration.md#offering-more-than-one-model)).
- **Limits.** At most 6 tool steps and 8 model calls per question, 90 seconds,
  one question at a time per person, 30 an hour, and 500 model calls per
  workspace a day by default. The [operator grant](workspaces.md#usage)
  can lift the hourly and daily limits. The hourly and daily counts are kept in the
  database, so they hold across API replicas. "One at a time" is strict within
  an API process and checked in the database across replicas, where two
  questions sent at the same moment to two replicas can both start. Each API
  process answers 4 questions at once, and a few more wait their turn.
- **History.** Your conversations in a workspace are listed in the
  panel; only you see them. Each question and its answer is deleted after 30
  days. A follow-up question sees up to three earlier answers of its
  conversation.

Settings are in [configuration.md](configuration.md#ask-the-assistant).

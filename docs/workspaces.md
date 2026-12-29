---
title: Workspaces, follows and plans
description: "Who can do what in a Personal or Team workspace, how follows, New, notes, saved views and feeds work, and what a plan includes."
---

People use Biostox in a **workspace**. Everyone has a Personal one and can belong to any number of Teams. The switcher at
the top changes between them, and Biostox opens the last one you used. Explore's records and Catalogs are the same in all of
them. What a workspace has of its own is its saved views, its [notes on records](#notes-on-records)
and, in a Team, a list of what the team follows. What you have in it is your follows, your reviews in New, your
feeds, your API keys and your questions to Ask.

**Accounts** keeps the people, Teams, roles and plans of every app. Create a Team, invite someone, change a role or upgrade
there: the workspace switcher and the account menu open the right page. Changes reach Biostox within minutes.

## Roles

| Role | Can |
| --- | --- |
| Viewer | Open everything, follow things and review New, make private feeds, suggest tools for [Catalogs](catalogs.md#suggest-a-tool-and-curation), and make [API keys](agents.md#api-keys) |
| Member | Also [ask questions](agents.md#ask-the-in-app-assistant), change what the team follows, write [notes on records](#notes-on-records), tag them and assign them, comment on the next [briefing](#briefings), save views, and rename or delete their own |
| Admin | Also choose where [briefings](#briefings) are posted, rename or delete anyone's saved views, remove anyone's notes, and see and revoke everyone's API keys |
| Owner | The same as an Admin here. Owners manage the Team itself in Accounts |

Your own follows, Today, New and feeds are personal even in a Team: nobody else sees them.

If something is missing, check the workspace in the switcher first, then your role in it. When Biostox says that the plan
doesn't include it, an Owner can change the plan in Accounts.

## Follows, New and saved views

- **Your follows** are personal to you in one workspace: nobody else sees
  them, and they don't carry over to another workspace. Follow a structure
  (Heart), a subject (an organization, intervention or condition), a public
  company, a domain, a program or one of the workspace's saved views, or watch one record
  (Watch on its page). At most 1,000 per person per workspace. Following
  something already followed changes nothing.
- **The team's list** has follows that everyone in a Team shares, at most 1,000
  too. New, Today, Calendar, feeds and email summaries match them for each
  member, together with the member's own. What is on both counts once, as the
  member's own. Members and above change the list, and Viewers see it.
  Everyone reviews New for themselves. A Personal workspace has no such list.
- **Changes**: when ingestion stores a newer version of a record, Biostox notes
  each tracked fact that took another value: a study's status, phases,
  enrollment, primary completion and completion dates, and whether results are
  posted; an award's amount and end date; a preprint's version, and its journal
  DOI when it appears. A fact a record didn't have before isn't a change (except
  the journal DOI), so a source that starts sending one floods nothing. A
  journal article PubMed newly lists under a study's NCT number is one too
  ("Results published"), once PubMed's first sweep of the stored studies has
  finished. A record's page lists its changes under History, and a study's
  page its PubMed articles under Results published.
- **Following a list**: on Today, paste up to 100 names, for yourself or the
  team. A trial number
  watches that study; a ticker, a company's name or one of its other names
  follows the company; a structure, domain, program or name in the records
  follows that. Capital letters and a company's "Inc" or "plc" don't matter,
  but a ticker is written in capitals. When a treatment and a condition have
  the same name, the treatment is followed. A name that nothing has exactly
  comes back with the closest companies and subjects (for the first 20 such
  names). A list that would pass the limit of 1,000 follows nothing.
- **New** (`/w/{slug}/new`, with a count beside Today in the menu, `99+`
  above 99) lists matching arrivals and tracked changes for review.
  Each person has a separate review history in each workspace. Opening
  Today or New leaves that history alone. Mark one arrival or change
  reviewed, or mark everything through the page's snapshot reviewed,
  including unloaded pages. A later change to the same record appears
  again. These actions leave your follows and Atom feeds alone.
  Before the first bulk review the initial window is seven days. New
  never looks back more than a year. A followed saved view matches its
  filters without its time window. Program follows match linked stored
  records. Historical study imports do not count as fresh arrivals.
  Counts for a window with more than 20,000 arrivals cover the newest
  20,000 and say so. Pages can be short or empty and still have more
  results. Tracked changes have their own pagination.
- **Saved views** (`/w/{slug}/views`) name an Explore view (its lens,
  structure, search, domains, record kinds, study filters, company, subject, place and time window; not the
  open record or the results) for the whole workspace. Members and above save
  them from Explore using **Save & share** in a team or **Save view** in a
  personal workspace. The person who saved one may rename or delete it while
  they are still a Member or above, and Admins and Owners may rename or delete
  any. Names are unique in a workspace, ignoring case; at most 500 views per
  workspace. Deleting a view deletes everyone's follows of it.
- Losing access to a workspace hides all of it: its saved views, its notes and
  your follows and review history there answer 404 like the workspace itself.

## Notes on records

Under a record on its own page is what the workspace keeps about it. Everyone in the workspace reads it, Members and above
change it, and nobody outside sees it. In a Personal workspace it is only yours.

- **Assigned to** is one person of the team who looks after the record. What is assigned to you shows on your Today. The
  list has the members who have opened Biostox.
- **Tags** are words of your own, such as "priority", up to 10 on a record and in small letters.
- **Notes** are text of up to 4,000 characters, up to 100 on a record. The person who wrote one can change it, and they and
  Admins and Owners can remove it.

**Notes** in the account menu (`/w/{slug}/notes`) lists these records, the one that changed last first, by person or by tag.
A workspace can keep something about 10,000 records. When a source changes a record, its notes stay. Notes aren't in Explore's
search and CSV files, feeds or briefings, and API keys, connected assistants and Ask don't read them.
[Take your work along](#take-your-work-along) says how to get them all in one file.

## Feeds

A feed is a private address that another program can read without signing in:

- **New** or one **saved view**, as Atom, for a feed reader, Slack or an
  email-to-RSS service. Make one under **Get alerts** on New, or on Saved views.
- **Calendar**, as iCalendar, for Google Calendar, Outlook or Apple Calendar.
  Make one under **In your calendar app** on Calendar.

Any member may make them for themselves, at most 20 per person per workspace.

- The address (`/api/feeds/biostox_feed_…`) is shown once, when the feed is
  made: Biostox keeps only a hash of it. Anyone who has it can read the feed,
  so keep it private, and revoke it (on New, Saved views or Calendar) if it
  leaks; a revoked address answers 404 at once. The lists show each feed's first
  characters and when it was last read.
- Every read checks that the person still belongs to the workspace, at most ten
  minutes late. A feed stops (404, and it is deleted) when they don't, or when
  their account, the workspace or the saved view was deleted. While the
  workspace's plan doesn't include Biostox, it has one entry that says so.
- A feed of New lists what New would show for the person's follows over the
  last 30 days, without moving their marker: the newest 50 records that
  arrived and the 25 most recently changed ones (each change an entry of its
  own, "Changed: …", with what changed). A view's feed lists what the view's
  filters match, without its time window. Each entry links to the record in
  Biostox and, when the source gave one, to the source; titles and summaries
  are the sources' text, sent as plain text.
- A calendar has an all-day event for each active study the person follows or
  watches that is due within a year, and for each FDA decision and meeting, at
  most the 500 soonest of each. A date that the
  source gives as a month only is on the month's last day. When the date moves
  the event moves with it, and a study that is no longer active leaves. How
  often a calendar app looks is up to the app; many do so a few times a day.
- Readers may keep a feed for 5 minutes (`Cache-Control: private,
  max-age=300`, an `ETag`).

## Email summaries

Accounts has everyone's email settings. People who ask there for a summary every day or every week get one from Biostox
when something is new in what they or their teams follow, and none when nothing is.

- A daily summary goes out just after 10:00 UTC, a weekly one on Mondays. It covers the time since the last one.
- One email covers all of a person's workspaces that they can open at that moment. It has the numbers of new and changed
  records, and lists the newest 20 that arrived and 10 that changed, each with a link to the record.
- It doesn't move New's marker: records stay in the review queue until they are reviewed there.

## Briefings

A briefing is a post in a chat, in Slack or Microsoft Teams, with what is new for a workspace: what matches
[the team's list](#follows-new-and-saved-views), or in a Personal workspace what you follow yourself. An Owner or Admin
sets it up with **Set up briefings** on New, or under **Briefings** in the settings: the address of a webhook in that chat, and one or both of these.

- **Every weekday** at 10:00 UTC, with what is new since the weekday before. Monday's goes back to Friday.
- **Every Monday** at 10:00 UTC, with what was new in the last week and what is due in the next two: dates of the FDA, and
  studies that are to reach their primary completion. With both, Monday has only this one.

Each lists up to 10 new records, 5 that changed and 5 dates, and says how many there are. Every line links to its record,
which people open with their own account. When nothing is new or due, nothing is posted.

Members and above can put a **comment** at the top of the next briefing, on New. There is one at a time, with the name of
who wrote it last. Once it is posted it is gone, and it waits when nothing is.

Instead of a chat, a briefing can go to a server of your own as signed JSON
([Standard Webhooks](https://www.standardwebhooks.com)). Its `data` has `text`, `url`, `place`, `detail` (the comment),
`items` with a `text`, `url` and `detail` each, and `item` with the `workspace` and the time it covers, `from` and `to`. A
post that doesn't go through is tried again for about 17 hours. When the chat says that the address is gone, briefings are
turned off, and their page says so.

## Settings

**Settings** in the account menu has everything about you and, below it, about the open workspace. What you change there is
saved at once.

| Page | What it has |
| --- | --- |
| **General** | The theme, dates and numbers, shortcuts of a single key, and the AI model for Ask. They follow you to every browser. The first three are the same in every app |
| **API keys**, **Connect an assistant** | [How other programs get in](agents.md) |
| **Account**, **Email** | Your name, sign-in and what you get by email, in Accounts |
| The workspace's **General** | Its name, address and your role. Owners and Admins change it in Accounts |
| **Briefings** | For Owners and Admins: [where they are posted](#briefings) |
| **Export** | For Owners and Admins: [a copy of the workspace](#take-your-work-along) |

## Report a bug

Choose **Report a bug** in the account menu and say what went wrong. Leave out passwords and private data.
On an installation with [Support](self-hosting.md#operator-cutover), the report includes your description,
account identifier and app version. The app skips screenshots and browser logs. Check Support for replies.

On the default Accounts route, review the screenshot and browser logs before sending. You can leave either
out. Replies go to your email address. A 3D view appears in the picture as you see it.
If the menu has no reporting option, use the installation's support contact.

## Links

A link to a page has the workspace in it: `/w/{slug}/today`, `/explore`, `/new`, `/notes`, `/views`, `/settings`,
`/programs`, `/calendar`, `/catalogs`, or a record's or a company's page. Explore keeps its lens, filters and open record in
the address, so a teammate sees the same view. A link to a workspace you can't open says so.

`/w/{slug}` alone opens Today, or the page that `Navigation:LandingPage` names ([Shared settings](shared-settings.md)).

## Plans

| In the plan | What it allows |
| --- | --- |
| `ai` | [Ask](agents.md#ask-the-in-app-assistant) |
| `agents` | [API keys and connected assistants](agents.md). Without it, existing keys stop working and can still be revoked |

Biostox has no limits of its own in a plan. When a plan doesn't include something, the message links to the upgrade page.

### Usage

Ask uses the workspace's included usage and credit, which all apps share, under the meter `ai_tokens`: the tokens that the
AI provider reports for a question and its answer, each kind times the [weight of the chosen model](configuration.md#offering-more-than-one-model).
Before the first call Biostox reserves about what a question uses, and afterwards it charges what was used. An
answer counts, also a partial one and one you stopped. A question that failed is free, up to 20 a day in a workspace.
AI that the server uses to [enrich records or match names](configuration.md#ai-enrichment) isn't charged to anyone.

**Operator workspaces.** For a workspace created and still owned by someone listed in Accounts' `Operator:Unlimited`,
the product grant can include `usage` in its `unlimited` list. Ask then skips the hourly question limit and daily
model call cap. You still need access to Ask, and the [limits on each question](agents.md#ask-the-in-app-assistant)
still apply. Turning off billing can give everyone unlimited included usage, but that alone leaves these AI limits in place.

## Take your work along

**Export** in the [settings](#settings) (`/w/{slug}/settings/export`) gives Owners and Admins a ZIP with what the workspace keeps: records with
their tags and who looks after them, notes, saved views, what the team follows and what they follow themselves. Each kind is a
CSV file that opens in a spreadsheet, and `README.txt` says what is in which. What others follow for themselves, questions to
Ask, feeds, API keys, the settings for briefings and suggested tools aren't in it. The ZIP can be up to 128 MiB.

The records themselves come from public sources. [Explore](explore.md) has a CSV file of any result set. API keys and assistants
can't download the ZIP.

## Deleted accounts and Teams

Deleting an account in Accounts deletes the Personal workspace here and everything the person had in others: follows,
reviews, feeds, questions, keys, a comment for the next briefing and suggestions nobody has decided about. Views they saved
and notes they wrote in a Team stay, by a "Former member". Records that were assigned to them are assigned to nobody, what
they added to a team's list stays, and tools they suggested stay in Catalogs without their name.

Deleting a Team deletes everything it had here. Both take a few minutes and can't be undone, so
[take the work along](#take-your-work-along) first.

---
title: Sources
description: "Where Explore's records come from, what Biostox keeps from each source, the terms that apply, and how records are placed in the lenses."
---

Everything Biostox shows comes from public sources. This page lists each one:
what it provides, how Biostox reads it, how often, and the terms that apply.
When you add a source, record it here.

## Trace a record to its source

1. Open the record. Read the passage that explains why it is in a lens, and
   follow the link to the source.
2. Compare the source's status and dates with the record and its **History**.
   Biostox reads most sources once a day or more often, so the source can be ahead.
3. If a record is missing or looks old, open **Sources** in Explore: the line
   under the title, or **More** on a phone. It shows when each source was last
   read and any error.

What Biostox leaves out is under [Limits today](status.md#limits-today).

## On this page

- [Live sources](#live-sources)
- [What Biostox keeps](#what-biostox-keeps)
- [How records are classified and placed](#how-records-are-classified-and-placed)
- [Names of drugs and conditions](#names-of-drugs-and-conditions)
- [The bundled collection](#the-bundled-collection)
- [Optional AI enrichment](#optional-ai-enrichment)
- [Catalogs](#catalogs)
- [bio.tools (Catalogs)](#biotools-catalogs)
- [Company financials, exclusivity and patents](#company-financials-exclusivity-and-patents)
- [Market data](#market-data)
- [Programs and organization identities](#programs-and-organization-identities)
- [Bundled maps, anatomy and places](#bundled-maps-anatomy-and-places)
- [Regenerating bundled data](#regenerating-bundled-data)

## Live sources

The worker reads these keyless public sources on a schedule
([configuration](configuration.md#ingestion)); none needs an account or a key.
SEC EDGAR asks every automated client to name its operator and a contact, so
it stays off until the operator sets that name.
The first live sweeps for studies, awards, approvals and SEC
filings start 90 days back. The preprint servers start 30 days back.
Historical studies, earlier awards and approvals, the FDA's dates, PubMed and
bio.tools have their own schedules below. The worker runs three sources at
once. One run reads at most 50 pages in three minutes, and a source with more to read goes on
30 seconds later.
Explore's Sources drawer shows each source's last sync, how many records
it holds, how many are new in
the last 24 hours, and any error (a short message; the API also returns its
code, such as `http-503`, as `code`). What a source's first run
brings in is its backfill, not news, so it isn't counted as new, and neither
is the bundled collection, which counts all its 437 records. bio.tools is
listed too, as the source of Catalogs (`area: "catalogs"`, counting the
entries it added); Explore's freshness line counts only the sources of
developments and PubMed, which adds articles to stored studies (its count is
those articles). The details below
were checked against the live services on 2026-12-07 (openFDA, bioRxiv,
medRxiv, SEC EDGAR and PubMed on 2026-12-10, the Federal Register on
2026-12-22).

Each successful page and the worker's position are saved together.
If ClinicalTrials.gov repeats a page token, a PubMed search returns an
incomplete page or an award source reports more results but sends an empty
page, the worker reports an error and retries from the last saved position.

| Source | Explore records | Every | Terms |
|---|---|---|---|
| [ClinicalTrials.gov](https://clinicaltrials.gov/data-api/api) API v2 (U.S. National Library of Medicine) | Interventional study registrations of a drug, biological, genetic or diagnostic product | 6 h | [NLM terms and conditions](https://www.nlm.nih.gov/databases/download.html) |
| [NIH RePORTER](https://api.reporter.nih.gov/) API v2 | New research awards (type 1) | day | [NIH copyright FAQ](https://www.nih.gov/about-nih/frequently-asked-questions); RePORTER's [API policy](https://api.reporter.nih.gov/) |
| [NSF Award Search](https://resources.research.gov/common/webapi/awardapisearch-v1.htm) API v1 | Research awards matching the topics below | day | [NSF web policies](https://www.nsf.gov/policies/digital) |
| [openFDA](https://open.fda.gov/apis/) Drugs@FDA and device PMA (U.S. Food and Drug Administration) | Approvals: original approvals of new drug and biologic applications (NDA, BLA), and original premarket approvals reviewed by the in vitro diagnostic panels | day | [openFDA terms](https://open.fda.gov/terms/); data [CC0](https://open.fda.gov/license/) |
| [bioRxiv API](https://api.biorxiv.org/) for bioRxiv and medRxiv (Cold Spring Harbor Laboratory) | Preprints posted, outside the excluded categories, whose title or category names a biotech domain | day | Metadata only; each preprint's own licence, shown on the record, governs its content |
| [SEC EDGAR](https://www.sec.gov/search-filings/edgar-application-programming-interfaces) submissions API (U.S. Securities and Exchange Commission) | Filings: current reports (8-K, 6-K), quarterly and annual reports (10-Q, 10-K, 20-F) and their amendments, of the listed companies that have a CIK | 6 h, once a User-Agent is set | [Public information](https://www.sec.gov/about/privacy-information#dissemination), to be cited to the SEC; [fair access](https://www.sec.gov/search-filings/edgar-search-assistance/accessing-edgar-data) |
| SEC EDGAR's [full-text search](https://www.sec.gov/edgar/search/) and the documents it finds | FDA dates: the day by which the FDA is to decide on a company's application, as the company states it in an 8-K or 6-K | 6 h, once a User-Agent is set | As above |
| [Federal Register API](https://www.federalregister.gov/developers/documentation/api/v1) (Office of the Federal Register; notices of the FDA) | FDA dates: meetings of the FDA's advisory committees | 12 h | [Public domain](https://www.federalregister.gov/reader-aids/legal-status) |
| [PubMed](https://www.ncbi.nlm.nih.gov/books/NBK25497/) E-utilities (U.S. National Library of Medicine) | No records of its own: the journal articles indexed under a stored study's NCT number, as the study's "Results published" | day | [NLM terms and conditions](https://www.nlm.nih.gov/databases/download/terms_and_conditions.html), credited "Courtesy of the U.S. National Library of Medicine"; [E-utilities usage guidelines](https://www.ncbi.nlm.nih.gov/books/NBK25497/) |
| [FDA press releases](https://www.fda.gov/about-fda/contact-fda/stay-informed/rss-feeds/press-releases/rss.xml) (RSS) | News | hour | U.S. government work (public domain) |
| [NSF news](https://www.nsf.gov/rss/rss_www_news.xml) (RSS) | News | hour | U.S. government work (public domain) |

**ClinicalTrials.gov.** `GET /api/v2/studies` with
`filter.advanced` limiting results to interventional studies whose
intervention type is `DRUG`, `BIOLOGICAL`, `GENETIC` or `DIAGNOSTIC_TEST`,
first posted on or after the first run's start, and last updated on or after
the cursor date; sorted by `LastUpdatePostDate`, 200 a page (the API allows up
to 1,000) with `pageToken` paging and only the fields Biostox keeps (`fields=`).
Each sweep moves the cursor to the newest update it saw, less a day, so the
store keeps every such study registered since the first run current, and the
changes of its status, phases, enrollment, primary completion and completion
dates and posted results show in New for the people who follow or watch it.
When revisions overlap, the most recent valid registry update date wins.
An older revision cannot replace a newer one already in the store.

A page token is used only for a few minutes, because the registry stops
accepting it after a while. A sweep that has to go on without one starts again
at the last date it stored, so it never repeats more than a day's studies. If
the registry refuses the next page at the same date three times, the source
reports a failure.

Two additional checks run on both new and existing installations.

- **Known studies.** Every 15 minutes the worker requests up to 500 NCT
  numbers (100 a request) from the stored studies and reviewed programs, in ID
  order. This includes older registrations, studies in the bundled collection
  and studies whose recruitment ended. An ID absent from a response stays on
  file and is checked again on the next pass.
- **Older studies.** Registrations from before the live window are loaded in
  four passes, newest first: the active Phase 2 and 3 studies that companies
  sponsor, whatever their age; the companies' Phase 2 and 3 studies that were
  completed, terminated or withdrawn and updated in the last two years; then
  every other active study registered in the last 1,825 days; then the
  companies' Phase 2 and 3 studies with posted results, whatever their age.
  Active means not yet recruiting, recruiting, enrolling by invitation, active
  but not recruiting, or suspended. The passes go on every poll until they are done,
  which takes a few hours. After that, every six hours the worker reads what
  the registry changed since the last check and keeps the studies it already
  has or would load.

The **Sources** drawer shows the live registration window, what is loading, how
far back the active studies go, and when the last pass over known IDs
finished. A newly imported historical study keeps its original registration
date and stays out of New and the 24-hour count. Later changes to a tracked
fact can appear in New. Biostox sends one request at a time to the registry,
at least a second apart. NLM asks
reusers to name NLM as the source, not to imply its endorsement, and to keep
data current or say that it may not be: each record links to its registry page
and Explore shows when it was last synced.

**NIH RePORTER.** `POST /v2/projects/search` for awards with an award notice
date in a 30-day window, award type 1 (new), subprojects excluded, ordered by
application id, 500 a page (the maximum); the API serves offsets up to 14,999,
so a window with more results is halved first. Only identifiers, title, dates,
amount, institute and the organization's name and city are requested, never
abstracts, investigators or contacts. RePORTER asks for at most one request a
second and large jobs at night or on weekends; Biostox spaces requests by more
than a second and its daily run is a few requests. RePORTER refreshes weekly,
so each run re-reads the last two weeks. Once a month a second sweep reads the
awards of the last three years up to a month ago, about 41,000 in some 110
requests, so that [funding](explore.md#who-gets-the-funding) covers more
than the newest ones. They aren't counted as new.

**NSF Award Search.** `GET /services/v1/awards.json` with `dateStart` and
`dateEnd` (the award date; both are needed), `rpp=25` (the maximum) and offset
paging; a query returns at most 3,000 results. The keyword parameter takes
fewer than 254 characters, so the topics are sent as OR groups, one
query each. The API returns whole award records and ignores `printFields`;
Biostox keeps only the fields listed below and drops the rest (abstracts,
investigator and program officer names, e-mail addresses, phone numbers,
street addresses). No rate limit is published; requests are a second apart.
Each run re-reads the last week. As for NIH, a monthly sweep reads the last three
years, about 1,400 awards.

The topics are the ones the bundled collection was built from: fermentation,
biomanufacturing, biofuel, synthetic biology, biosensor, bioremediation, soil
microbiome, wastewater, aquaculture, crop genome, food safety, cultured meat,
plant microbiome, genome editing, protein engineering and RNA. They are matched
against each award's full record.

**openFDA.** Two queries per 30-day window, by date, 100 results a page with
`skip` paging (openFDA serves skips up to 25,000), sorted by application number.
Drugs: `GET /drug/drugsfda.json` searching applications with an approved (`AP`)
original (`ORIG`) submission dated in the window, NDA and BLA only (not
generics). An application is one result whatever it holds, and the search
matches it when any submission meets each term, so Biostox keeps only the
original submissions approved in the window, one record each; most results are
supplements and make none. Devices: `GET /device/pma.json` for decisions in the
window with no supplement number, approved (`APPR`, `APRL`), reviewed by the
clinical chemistry, hematology, immunology, microbiology, medical genetics,
pathology or toxicology panel. A window with no results answers 404 with the
error `NOT_FOUND`, which Biostox reads as empty; any other error fails the run.
openFDA updates weekly, so each run re-reads the last two weeks. The approvals
of earlier years, back to 1938, are read by the same two queries in one range up
to 30 days ago: about 65 requests after the first start and once a week, because
labels change and FDA corrects old records too. They aren't news. For the drugs
on each page, `GET /drug/label.json` gives the current labels by application
number, 20 numbers a request, the newest first and without repackagers' copies:
about 300 more requests for the earlier years. The first label that says what
the drug is for counts. openFDA lists some labels without their application
number, Wegovy's and Ozempic's among them. For an approval that is left without
one, about 150 more requests look for labels with no number by the brand name
(`spl_product_data_elements`), 20 brands at a time. The newest that lists the
brand with the approval's active ingredient counts, and it has to be for a drug
that is swallowed when the approval is, or injected when that is. A drug sold
under its generic name isn't looked up this way. About six in ten applications
have a label; the others are no longer marketed, or their label isn't in
openFDA. It limits keyless clients per IP address; Biostox's daily run is a few
requests a second apart. openFDA asks that its data not be used for medical
decisions and implies no FDA endorsement; its data is CC0. openFDA spells most
names in capitals: a record's title writes the brand in title case and generic
names in lower case, as FDA's announcements do ("Onswik (insulin efsitora
alfa-gobe), BLA 761408"); its facts keep openFDA's spelling.

**bioRxiv and medRxiv.** `GET /details/{biorxiv|medrxiv}/{from}/{to}/{cursor}/json`
for each 30-day window, 30 preprints a call (the API's page) by the cursor
offset. The API returns each version separately. Biostox keeps one record
per DOI on each server and uses the highest version number, even when pages
arrive out of order. A correction at the same version can still change
the record. Preprints in a category outside Biostox's topics make no record: on
bioRxiv animal behavior and cognition, evolutionary biology, paleontology,
scientific communication and education and zoology; on medRxiv health
economics, health informatics, health policy, health systems and quality
improvement, medical education, medical ethics, nursing, primary care
research, public and global health and sports medicine. Nor do those whose
title and category name no biotech domain. The API returns abstracts and
author lists; Biostox drops them. The API page publishes no rate limit or
terms; requests are a second apart. About 7,000 bioRxiv and 1,000 medRxiv
preprints are posted a month, so a sweep is a few hundred requests. Each run
re-reads the last two days.

**SEC EDGAR.** `GET https://data.sec.gov/submissions/CIK##########.json` for
each company in the issuer list that has a CIK (the SEC's Central Index Key,
ten digits), one request per company in CIK order, more than a second apart
(the SEC allows ten a second). The answer lists the company's recent filings
(at least the last year's); Biostox keeps forms 8-K, 6-K, 10-Q, 10-K and 20-F
and their amendments filed in the last 90 days, one record per accession number, and leaves out the rest
(ownership and insider reports, proxies, registration statements). Each run
re-reads the whole window for every company, so a company added to the list
has its filings on the next run, and a filing that hasn't changed costs no
write. A CIK EDGAR doesn't know (404) is passed over; an answer for another
company fails the run. The SEC asks automated clients to declare a User-Agent
naming the operator and a contact address ("Sample Company Name
AdminContact@sample.com") and answers 403 to those that don't, so the source
is off until `Ingestion:Sources:Sec:UserAgent` is set
([configuration](configuration.md#ingestion)); startup never needs it. The
SEC's information is public and may be copied; it asks to be cited as the
source and that nothing suggest its affiliation or approval. Biostox keeps the
filing's index entry and links to the filing. It copies no text of the filing,
except the one sentence described next.

**FDA dates.** The FDA doesn't publish when it is to decide on an application.
Companies do, in their current reports: "The FDA set a PDUFA target action date
of June 14, 2027." EDGAR's full-text search finds the 8-K and 6-K documents
that name such a date, a week at a time from eleven months back, and the worker
reads those of the companies it knows. Fixed rules, not AI, take a date when
one sentence names both the target ("PDUFA", "BsUFA" or "target action date")
and a whole day that is still ahead. "In the first quarter" is no date. The
record keeps that sentence word for word, its filing, the date, and the drug
when the sentence names exactly one that the company's stored studies list. A
later filing that says the date moved, or that the FDA has decided, changes the
record. The date is the company's own account, and the FDA can decide sooner,
later or not at all.

The FDA announces its advisory committees' meetings in the Federal Register.
One request reads the notices of the last year, and each
meeting is one record with its committee, topic, day and docket. Nominations,
renewals of committees and the tobacco committee are left out. A notice that
amends another changes that meeting. When it says that the date changed but the
Federal Register's data doesn't give the new one, the record says so and links
to the notice.

**PubMed.** NCBI's E-utilities, keyless. The source walks the stored
ClinicalTrials.gov studies in id order, 100 at a time: one `esearch` for
their NCT numbers in PubMed's secondary source ID field
(`NCT04368728[si] OR …`), then `efetch` of the articles found, 25 a request.
An article counts for a study when its ClinicalTrials.gov data bank lists the
study's NCT number, unless its publication types make it something other than
a report of the study (reviews, systematic reviews and meta-analyses,
comments, editorials, letters, errata, retractions, protocols, guidelines and
preprints). Requests are more than a second apart (NCBI allows three a second
without a key) and carry `tool=biostox` and, when
`Ingestion:Sources:PubMed:Email` is set, the operator's contact address, as
NCBI asks ([configuration](configuration.md#ingestion)). A sweep of every
stored study runs once a day. An article new to a study that the previous
complete sweep already asked about is also an entry in the study's history
("Results published"), so New lists it for the study's watchers and follows;
the first sweep only fills in what PubMed already lists.

A partial response retries from the last completed page. If a search exceeds
3,000 articles, omitted articles count as skipped and the next sweep treats
recovered results for those studies as backfill. An explicit retraction or
expression of concern removes the paper from active evidence across studies,
programs and assistant tools. The original record stays in storage and
affected studies get a dated notice in their history. A missing record alone
does not withdraw a citation. PubMed's records are
NLM data, credited on the study's page; nothing suggests NLM's endorsement.

**Feeds.** RSS or Atom, one request per feed per run. FDA's feed lists
`http://` links to its `https://` site; links on a feed's own host are upgraded.
Operators can add feeds ([configuration](configuration.md#ingestion)); check
each feed's reuse terms first. The NIH news-release feed
(`https://www.nih.gov/news-releases/feed.xml`) is not a default: it answers 403
to automated clients (checked 2026-11-26 and 2026-12-07).

Every fetch goes through Biostox's guarded HTTP client: public addresses only
(no loopback, private, link-local or metadata addresses, also after a
redirect), no proxy, at most 8 MB (feeds: 2 MB) and 60 seconds a request. A
redirect never goes from `https` to `http`, and only `User-Agent` and `Accept`
follow a redirect to another site. A feed nested more than 32 elements deep is
refused. A request that gets a server error is sent up to three more times
within half a minute, unless the server names a later time. A source that still
fails backs off and shows its error in the Sources drawer; the others carry on.

Source text is untrusted. Control characters (other than tabs and line breaks)
are removed and broken characters replaced before anything is stored, and a
record dated more than a day ahead is skipped, as is one that can't be read or
that the database refuses; none of these stops the rest of its page. A source's
position never moves past today.

### Hosts

A server with closed egress needs HTTPS to these hosts, each only while its
source is on:

| Host | For |
|---|---|
| `clinicaltrials.gov` | ClinicalTrials.gov |
| `api.fda.gov` | FDA approvals |
| `api.biorxiv.org` | bioRxiv and medRxiv |
| `api.reporter.nih.gov`, `api.nsf.gov` | Research awards |
| `eutils.ncbi.nlm.nih.gov` | PubMed |
| `data.sec.gov` | SEC filings and company figures (off without a contact) |
| `efts.sec.gov`, `www.sec.gov` | FDA decision dates in SEC filings (off without a contact) |
| `www.federalregister.gov` | FDA advisory committee meetings |
| `bio.tools` | Catalogs |
| Each feed's own host | News and announcements |

Market data and AI providers have hosts of their own
([market data](self-hosting.md#market-data-providers),
[AI](self-hosting.md#ai-providers)).

## What Biostox keeps

Factual fields only, and a one-paragraph summary written by Biostox for API
records:

- **Studies**: NCT id, brief title, status, why a study stopped, phases, study
  type, purpose, allocation, masking, enrollment, conditions, keywords,
  intervention names, types and registered other names, arm names and types,
  primary outcome names and time frames, each arm's posted values for up to
  five primary outcomes and how the sponsor compared the arms, sex, age limits
  and whether healthy volunteers are accepted, the registry's MeSH terms, lead
  sponsor and its class, collaborators, first-posted, last-update, start,
  completion and results dates, and each site's city, state, country,
  coordinates and whether it recruits.
  Lists and texts are capped, and descriptions, full eligibility criteria,
  secondary outcomes, side effects and contacts aren't kept.
- **NIH awards**: application id, project number, title, activity code,
  administering institute, amount, fiscal year, award notice, start and end
  dates, and the organization's name and city.
- **NSF awards**: award id, title, program, estimated total amount, award,
  start and end dates, and the awardee's name and city.
- **Drug and biologic approvals**: application number and type, the original
  submission's number, date, class, review priority and designations, the
  sponsor, brand names, active ingredients, dosage forms, routes and
  pharmacologic classes, and of the drug's current label its date, its address
  at DailyMed and what it says the drug is for ("Indications and Usage", up to
  12,000 characters, split into lines, without its cross-references). The rest
  of the label, approval letters and reviews are not copied.
- **Device approvals**: PMA number, decision date, applicant and its city,
  trade and generic names, review panel and product code. The approval order
  and its statement of what the device is approved for are not copied.
- **Preprints**: DOI, title, version, posting date, category, type, licence
  code, the journal DOI once published, and the corresponding author's
  institution. No abstract, author list or full text.
- **SEC filings**: accession number, form, filing date, period of report, the
  8-K item numbers and their names, the filer's CIK, EDGAR name, SIC code and
  industry, and the link to the primary document. No filing text, exhibits,
  financial data, addresses or phone numbers are copied from submissions. The
  separate [financials cache](#company-financials-exclusivity-and-patents) reads SEC Company Facts.
- **FDA dates**: the date, and for a decision the filing's form, date, accession
  number and link, the company, the drug, and the sentence that states the date
  (at most 500 characters). For a meeting the notice's number, date and link, the
  committee, its topic and the docket. No other text of a filing or notice.
- **PubMed articles** (on a study): PMID, title, journal, publication date
  (the electronic date when PubMed has one, else the issue's) and DOI, and the
  link to the article on PubMed. No abstract, author list, affiliations or
  full text.
- **Feed items**: title, link, publication date, publisher, the feed's own
  summary cut to 500 characters, and a GeoRSS point if the feed gives one. The
  article itself is never fetched or copied.

Biostox does not keep abstracts, study descriptions, results other than the
primary outcomes above, investigator names or contact details, street
addresses, images or full documents. Every record links to its original. Facts and titles are not protected by copyright;
public access does not make every piece of contributed prose public domain,
which is why narrative text is left out. A preprint's text stays under its own
licence (many are "no reuse without permission"); only its metadata is kept. No government endorsement is implied.

**What a record does not establish.** A trial registration is not evidence of
efficacy, approval or availability; its status is the registry's value at the
last update, not recruitment advice. An award is funding, not a result. A
press release or company announcement is its publisher's own statement. An
approval is the FDA's action on one application: the approved labeling or
order, not the record, says what the product is approved for, and it is not a
recommendation. The label shown with it is the drug's current one, which may
cover more, or less, than that approval did. A preprint has not been peer reviewed, and its findings may
change in later versions or in a journal. A filing is the company's own report
to the SEC: the filing, not the record, says what it reports, and neither is
investment advice. An FDA date is when a decision or a meeting is due, not what
will come of it. An article PubMed indexes under a study's NCT number
reports on that study by its authors' account; Biostox doesn't check what it
concludes, and secondary analyses count as well as the primary report. The
item page says which kind of record it is.

Records keep stable ids: `ctg-<nct id>`, `nih-<application id>`,
`nsf-<award id>`, `fda-<nda|bla><number>-<original submission number>` (drugs
and biologics, `fda-bla761377-2`), `fda-<pma number>` (devices, `fda-p220016`),
`biorxiv-` or `medrxiv-` and the DOI's suffix with its dots as hyphens
(`biorxiv-2026-12-05-771024`), `sec-<accession number>`
(`sec-0001551152-26-000033`), `fda-decision-<CIK>-<first date>`,
`fda-meeting-<Federal Register document number>`, and `news-<first 16 hex digits of the SHA-256 of the
canonical link>`. A live record with the id of a bundled one updates that
record (its facts, subjects, places and rule links follow the source; reviewed
links and issuers stay), so nothing is duplicated.

## How records are classified and placed

**Domains and structures.** One deterministic, versioned rule set (revision 6)
gives each record its domains (biopharma, diagnostics, synthetic biology,
industrial, food, agriculture, environment, tools) and links it to the 39
structures of the Body, Cell, Ecosystem, Production, Industry, Consumer and
Laboratory lenses. It merges the rules the bundled collection was built with
(`scripts/discovery/build-corpus.py`) and the former headline rules: whole
words in the title name a structure ("Heart", "cardiac"), and for a study also
its registered conditions, keywords and interventions. Each link keeps the
text it matched and says where it was found; it is a topic index, not a claim
about mechanism, efficacy or where something happens in the body.

- A study is biopharma, plus diagnostics when it registers a diagnostic test,
  food or synthetic biology when its title says so.
- An NIH award takes the domains its title names, or tools.
- An NSF award takes the domains its title names; one about plants or crops
  isn't biopharma. Awards for workshops, training, travel or education, awards
  whose title names no biotechnology topic, environment-only titles with
  nothing biological, and the awards reviewed out of scope when the collection
  was built are left out.
- A drug or biologic approval is biopharma, a device approval diagnostics,
  plus the domains their titles (brand and ingredient, trade and generic name)
  name.
- A preprint takes the domains its title names and the one its category
  implies (for example cancer biology and immunology biopharma, pathology
  diagnostics, genomics and bioinformatics tools, synthetic biology, plant
  biology agriculture); one with neither is left out.
- A filing is biopharma, or what its filer's SIC code implies (2835 in vitro
  diagnostics and 8071 medical laboratories diagnostics, 3821 and 3826
  laboratory and analytical instruments tools), plus the domains its title
  (the company's name, the form and the 8-K items) names. It links to a
  structure only when that title names one.
- A feed item takes the domains its headline names, possibly none; feed items
  are never left out.

Replaying the bundled ClinicalTrials.gov, NIH and NSF records through the rules
reproduces every link they were built with, with the same matched text, and
adds the links the merged terms and study fields find. When the rules change,
the worker reclassifies stored rule links in batches; reviewed and AI links
stay.

**Places.** Device approvals: the applicant's U.S. city, matched to the
gazetteer as for awards. Drug approvals, preprints and filings have no place. Clinical studies: the site coordinates the registry gives
(`geoPoint`, which may be city-level), sites at one point grouped, at most 250
per study. A point recruits when one of its sites does. NIH and NSF awards: the awardee organization's city, matched exactly
(state and name, accents and punctuation ignored, a few reviewed
administrative names such as Nashville-Davidson) to the bundled U.S. Census
2025 places gazetteer; a name that fits several places, or a place outside the
U.S., stays unplaced. This is where the organization is, not where the research
happens. Feed items: only a GeoRSS point the publisher gives. Nothing is
geocoded from free text.

**Companies (Markets).** A record is linked to a listed issuer only when the
name of its lead sponsor or a collaborator (studies), its awardee (awards), or
its sponsor or applicant (approvals) equals one of the issuer's aliases (case,
spacing and trailing punctuation ignored). Product names, headlines, preprint
authors' institutions and organizations a news item mentions are never
matched. Records stored before an issuer or alias existed are linked when the
API next starts. An SEC filing, or an FDA decision date from one, is linked by its CIK to every issuer with that
CIK (role `Filer`), never by name; when the issuer list changes, the filings
still in the window follow it on the next run. Which companies there are,
and their aliases, is described under [Market data](#market-data).

**Network.** Organizations, interventions, conditions and publishers named in
the records. Appearing in the same record is a co-mention, not a partnership.

## Names of drugs and conditions

Keytruda, pembrolizumab, MK-3475 and lambrolizumab are one drug, and records write all four. Biostox knows which names
mean the same, so a search for one finds the records of all, Network and Follow treat them as one subject, and a record
keeps the name its source wrote. A name means what the first of these says:

1. **A curator** who [agreed with a suggested match](#suggested-matches).
2. **The bundled list** (`catalog/names/names.tsv`): about 6,900 drugs and conditions that trials name, with 28,000 names.
   It comes from [MeSH](https://www.nlm.nih.gov/mesh/meshhome.html) 2026, courtesy of the U.S. National Library of Medicine,
   with a few additions and corrections of our own. The NLM hasn't endorsed Biostox, and its newest data may differ
   ([terms](https://www.nlm.nih.gov/databases/download/terms_and_conditions.html)).
3. **FDA approvals**: a brand means its ingredient when every approval of the brand has that one ingredient.
4. **Studies**: a sponsor registers the other names of a treatment. A development code registered next to a known drug means
   that drug. Any other name needs two studies that agree, and no more than one in five that don't.

Names are compared without case, spaces, hyphens and accents, and without what doesn't change the drug or condition: a dose,
a form such as "tablet", a salt, or an abbreviation in brackets. A placebo of a drug, a combination, and a stage or subtype
of a condition are never the drug or condition itself. The worker reads what the sources say about names again every hour,
so a match that no longer holds comes apart.

Words in quotes are searched as they are: `"keytruda"` finds only records that write it.

### Suggested matches

With `Ingestion:Ai:SuggestNames` ([configuration](configuration.md#ai-enrichment)) an AI model looks at names that at least
three records use and nothing above explains, such as "SBRT" or "Breast Cancer Metastatic". It gets the names alone, as
untrusted data, and answers with better known ones. When Biostox has one of those, the pair waits under **Names** in
the **Name matches** queue in [Administration](configuration.md#delegating-curation) or local **Curation** (`/curation/names`) with the model's reason, for the same [curators](catalogs.md#suggest-a-tool-and-curation)
who review tools. **Same** joins the two within the hour, and **Not the same** keeps them apart. Either can be changed
later. A model never joins names by itself, each name is asked about once, and nothing more is asked while 100 pairs wait.

## The bundled collection

Explore ships with a fixed collection of **437 records**, so a new install is
never empty and works offline. It was captured on 2026-11-03 (UTC) from the
APIs above; the company announcements were reviewed on 2026-11-04. The records
are dated 2019-10-21 to 2026-11-02. It is imported into the database when
migrations run (after its hashes are checked) and only adds records that aren't
stored yet, so a newer version of a record from a live source is never replaced
by the bundled one.

| Source | Records | A record is | Terms reviewed |
|---|---:|---|---|
| ClinicalTrials.gov | 140 | An interventional study registration (drug, biological or diagnostic), 96 of them industry-sponsored | [NLM terms](https://www.nlm.nih.gov/databases/download.html) |
| NIH RePORTER | 130 | A research award, fiscal years 2025–2026 | [NIH copyright FAQ](https://www.nih.gov/about-nih/frequently-asked-questions) |
| NSF Awards | 143 | A research award | [NSF web policies](https://www.nsf.gov/policies/digital), [intellectual property](https://www.nsf.gov/policies/intellectual-property) |
| U.S. FDA, DOE and EPA | 15 | An agency announcement (13 FDA, 1 DOE, 1 EPA) | U.S. government works |
| Company announcements | 9 | A product or application announcement from Spiber, Evonik, Givaudan, Novonesis, MycoWorks (via PR Newswire), Illumina, Beckman Coulter Life Sciences, ZEISS or Norgen Biotek | The publisher's own page, linked from each record |

Some records carry individually reviewed links: Industry, Consumer,
Laboratory, Agriculture and Climate topics, agency announcements' places, and
55 links between 54 records and 28 listed issuers. 357 records have 586 map
points. The collection leans toward
biomedical research; food, agriculture, industrial and non-U.S. coverage is
thinner.

## Optional AI enrichment

Off by default ([configuration](configuration.md#ingestion)). When an operator
turns it on with an AI provider, each new or changed source record is sent once,
as untrusted data, for a short summary and extra topic links. Every link must
quote a passage of the record verbatim and name a known structure, or nothing is
stored. AI links are labelled as such, and the record names the provider, model
and prompt version. A daily token budget caps it. Classification never depends
on it.

## Catalogs

Catalogs' bundled entries are described in [catalogs.md](catalogs.md). The
reviewed directory's descriptions were written for Biostox from each tool's
primary sources (official repositories, vendor and data-provider pages). The
36 tools imported from Bio.Dev, a directory by the same authors, keep
Bio.Dev's short descriptions, licence notes and official links; nothing else
from it is kept. Entries link out to each tool's own site and documentation;
no software, model weights, datasets, logos or images are copied. Tools that
people suggest are text a curator approved; Biostox never fetches the
addresses they give.

## bio.tools (Catalogs)

The worker also reads the [bio.tools](https://bio.tools/) registry of
bioinformatics software and databases for Catalogs
([catalogs](catalogs.md#biotools-entries), [settings](configuration.md#ingestion)).
It needs no key and no AI. Checked against the live API on 2026-12-07:

- `GET https://bio.tools/api/t?format=json&page=N&per_page=100&sort=name&ord=asc`.
  The API honours `per_page` up to 100 and answers with `count`, `next`
  (`?page=N+1`, or null on the last page) and `list`; a page is about 330 KB.
  The registry held 35,562 tools. Biostox builds each page's address itself
  and follows only the next page number.
- A full sweep (about 360 requests, a little over a second apart) runs every
  week by default. It is a repeatable pass in name order, not a snapshot: a
  tool added or renamed during a sweep is picked up by the next one. A tool
  removed from the registry stays in Catalogs.
- Biostox keeps each tool's registry id, name, description (as plain text,
  at most 2,000 characters), https homepage (else its registry page), licence
  as the registry states it, the first organization credited (an institute,
  consortium, project or division; never a person) and the date the record
  last changed. EDAM topics and operations become tags through a committed
  table. Contacts, people, publications, downloads and documentation links
  are not kept. Each entry links to its registry page.
- **Terms.** bio.tools registry metadata is
  [CC BY 4.0](https://biotools.readthedocs.io/en/latest/license.html):
  Biostox credits it on each entry ("… in the bio.tools registry"). Each
  tool's own licence is separate and is what the licence note shows.

## Company financials, exclusivity and patents

The company page and Markets comparisons use the U.S. Securities and Exchange
Commission’s [Company Facts API](https://www.sec.gov/search-filings/edgar-application-programming-interfaces).
The worker uses the same contact, host, pacing, page budget and interval as SEC
filings. It requests one JSON file per CIK linked to at least one development,
with a 24 MiB response limit. No price key is needed. The [SEC’s fair access
policy](https://www.sec.gov/search-filings/edgar-search-assistance/accessing-edgar-data)
applies. A failed refresh leaves the last dated figures in place.

The cache keeps up to twelve recent values per measure for cash, long-term or
noncurrent debt, research expense and operating cash flow. It uses standardized
US GAAP and IFRS concepts in 10-Q, 10-K and 20-F submissions and amendments.
Open a measure to see the exact periods, currencies, concepts and links to the
filings. Quarter, year-to-date and annual amounts can cover overlapping dates.
Some issuers supply different concepts or no comparable figures. No amounts
are inferred, summed across debt categories or converted between currencies.

The dates of approvals, exclusivity and patents are a bundled extract of public
records from the U.S. Food and Drug Administration. See [FDA website policies](https://www.fda.gov/about-fda/about-website/website-policies).
The company link uses an exact normalized match from an applicant’s full name
to a unique alias in the issuer directory, then the listing’s CIK. Aliases
include verified subsidiaries. Unmatched names, ambiguous owners and missing
dates are omitted. A listing here does not establish current ownership.

- The [Orange Book](https://www.fda.gov/drugs/drug-approvals-and-databases/orange-book-data-files)
  release dated December 11, 2026 supplies product approvals, exclusivity
  dates and applicant-submitted patent dates. The extract includes Rx and OTC
  NDA products. Patents and exclusivities join by application type, number
  and product number. Patent use codes and delisting requests remain visible.
- The [October 2026 Purple Book](https://purplebooksearch.fda.gov/downloads)
  supplies original approvals and listed exclusivity dates for licensed
  biologics. The extract reads the full product list. An update or addition
  to a monthly release does not create a new approval.

The extract starts January 1, 2022. It is separate from live openFDA ingestion
and creates no alerts. The dates do not predict generic or biosimilar launch.

To refresh locally, download the [Orange Book ZIP](https://www.fda.gov/media/76860/download?attachment)
and a monthly [Purple Book CSV](https://www.accessdata.fda.gov/drugsatfda_docs/PurpleBook/2026/purplebook-search-October-data-download.csv).
Keep the original files to check the hashes later. Run the following from
the repository root with Python 3.10 or later, using an English date locale.

```sh
python3 scripts/discovery/build-regulatory.py --orange orange.zip --purple purple.csv
python3 scripts/discovery/build-regulatory.py --orange orange.zip --purple purple.csv --check
```

Review changed applicants and dates in `catalog/research/regulatory.json`,
update the release references above and rebuild the backend. The extract
records both input hashes. The FDA replaces the ZIP in place.

## Market data

The Markets lens's companies come from a bundled directory of 722 listed
companies (`catalog/research/issuer-directory.json`), plus any an operator
adds ([`Markets:Issuers`](configuration.md#market-data)):

- The **28 issuer identities reviewed with the collection**, each checked
  against the SEC's company tickers file.
- **Companies SEC EDGAR lists** with a ticker on a U.S. exchange and a
  pharmaceutical, biological product, diagnostics, laboratory instrument,
  medical laboratory or commercial research industry code (SIC 2833–2836,
  3826, 8071, 8731), recorded on 2026-12-10 from `data.sec.gov` (U.S.
  government data): the companies that reported shares outstanding in the
  last two years, and each one's name, tickers, exchanges and industry code.
  Each one's aliases are its SEC name with and without its legal form
  ("Jade Biosciences, Inc.", "Jade Biosciences"); a one-word name without its
  legal form is an alias only when it has five letters or more.
- **Reviewed aliases** (`catalog/research/issuer-aliases.json`, 60
  entries): the spellings registries use for a company's own name
  (ClinicalTrials.gov's "Bristol-Myers Squibb", openFDA's "VERTEX PHARMS INC")
  and subsidiaries the company itself lists in its latest annual report
  (Pfizer's Hospira, Johnson & Johnson's Janssen companies), each with the
  filing or registry search it rests on. A few listed companies outside those
  industry codes (Boston Scientific, Medtronic, GE HealthCare) are included
  this way.

An alias names one company: a name two companies share is dropped from both,
and ambiguous or unlisted names are excluded ("Merck" alone, Merck KGaA,
Genentech and Roche, whose shares aren't listed in the U.S.). The lens and
`/markets` list only companies linked to at least one record.
`scripts/discovery/build-issuer-directory.py` builds the directory from those
three files; `--refresh-sec` records the SEC listings again. SEC asks
automated clients to name themselves in their User-Agent: the script sends a
generic one unless you pass `--user-agent` with your name and address.

Prices are off until you choose a provider. With
[IEX](https://www.iex.io/legal/hist-data-terms) the worker reads each day's last
trade there from IEX's historical files, a day old, and fills the months before
with closing prices from the SEC's
[files of failed deliveries](https://www.sec.gov/data-research/sec-markets-data/fails-deliver-data)
(U.S. government data), for every company in the directory. IEX lets anyone pass
its historical data on with a credit, which Biostox shows under the prices. With
[Finnhub](https://finnhub.io/) or [Polygon](https://polygon.io/) keys it caches
quotes (Finnhub, every 15 minutes while the U.S. market is open) and daily
closes (Polygon, once a day) for the companies linked to a record or followed by
someone. Those are licensed to you: personal plans don't let you show them to
other people. The lens attributes every price and chart to its provider with
the time it was current. See [Market data](configuration.md#market-data).

## Programs and organization identities

[Programs](explore.md#programs-and-calendar) groups reviewed records by therapy, vaccine,
instrument, material or product. The initial collection covers 20 programs.
Search names, aliases, applications and organizations. Open a program to see
what the sources say about each application and who took part. A sponsor,
collaborator or applicant has that role on the cited record. Ownership and
commercial rights would need their own evidence.

The versioned list in `catalog/research/programs.json` binds an event to
a specific development ID or an external primary citation. Each entry
specifies the role of the event and its application. For example,
[Vertex’s study](https://clinicaltrials.gov/study/NCT03745287) and
[Cajal’s study](https://clinicaltrials.gov/study/NCT07901933) both use
the code CTX001. Only the former belongs to Casgevy. A search for CTX001
can find both. The code alone never adds a trial to a program.

- ClinicalTrials.gov entries use the first-posted date. A registry citation
  can appear before the worker stores the study. When stored, the page uses
  its current registration, phases, sponsor, collaborators and status,
  and links to the local record. It includes up to 50 recent PubMed links
  per study, matching on the NCT identifier. Across a program, the same
  PMID or DOI appears once. A linked paper can discuss several studies.
- The four reviewed journal articles use their issue dates and DOI links.
  Their [OpenAlex](https://openalex.org/) work IDs were checked against each
  DOI and title. [CORDIS](https://cordis.europa.eu/) and OpenAlex searches
  use the public program name only when you click. These searches are for
  discovery. Their results may include unrelated publications or grants
  and never enter the timeline or your follows automatically.
- FDA events show the dated action for that application. The
  [FDA Casgevy page](https://www.fda.gov/vaccines-blood-biologics/casgevy)
  links to each package insert. The current label governs approved uses.
  Nonmedical products link to the supplier announcement and retain the
  source’s own description of its role.
- Follow a program to include matching stored records and tracked changes
  in your workspace’s personal New list. External citations alone do not
  generate updates. The collection is selective and can miss earlier
  studies, filings, approvals and research outside these reviewed links.

Organization links preserve the original subject, spelling, role and follow.
Exact normalized aliases use the issuer directory above. Subsidiaries keep
their own identity. The reviewed academic and research organizations in
`catalog/research/organization-identities.json` use permanent
[Research Organization Registry](https://ror.org/) IDs, checked against
the public ROR v2 records and linked individually. ROR metadata is
[CC0](https://ror.org/terms/). Biostox leaves an unrecognized name
unresolved. No ROR or OpenAlex API key or account is needed.

## Bundled maps, anatomy and places

| Asset | Source | Licence |
|---|---|---|
| Body lens meshes, a woman's and a man's body | [HuBMAP Human Reference Atlas 1.10](https://humanatlas.io/3d-reference-library), Kristen Browne, Heidi Schlehlein and colleagues; the brain is the [Allen Human Reference Atlas 3D, 2020](https://community.brain-map.org/t/allen-human-reference-atlas-3d-2020-new/405), © Allen Institute for Brain Science | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| Globe texture | [Natural Earth](https://www.naturalearthdata.com/) 1:110m land and boundaries | Public domain ([terms](https://www.naturalearthdata.com/about/terms-of-use/)) |
| U.S. places gazetteer (`catalog/gazetteer/us-places.csv`) | [U.S. Census Bureau 2025 Gazetteer, places](https://www.census.gov/geographies/reference-files/2025/geo/gazetter-file.html) | Public domain (U.S. government work) |

The licence files for the SPA assets ship next to them in
`spa/biostox/public/`. The other lenses' 3D scenes are original work made for
Biostox. Map boundaries are reference cartography and carry no claim about
sovereignty. Nothing is loaded from a tile or map service at runtime.

## Regenerating bundled data

The collection, its per-record source extractions and their hashes are in
`catalog/discovery/` (`provenance.md` there has the full method). Rebuilding
needs no network:

```bash
python3 scripts/discovery/build-corpus.py
python3 scripts/discovery/validate-corpus.py
```

`scripts/discovery/research-sources.py` queries the source APIs again for a
new capture; its output needs review before it replaces anything.

The gazetteer is built from the Census archive
(`2025_Gaz_place_national.zip`, SHA-256
`49644173a453469d9bd77fb7a493b027f87567e209edaf2078aac7543ac2ee29`), which you
download yourself:

```bash
python3 scripts/discovery/build-gazetteer.py path/to/2025_Gaz_place_national.zip          # or add --check
```

The names of drugs and conditions come from the yearly MeSH files and the names that a running Biostox has seen;
`scripts/names/build-names.py` says how to get both:

```bash
python3 scripts/names/build-names.py --descriptors desc2026.gz --supplements supp2026.gz --used used.csv
```

The ingestion tests replay trimmed live responses from
`backend/Biostox.Tests/Ingestion/Recorded/`;
`scripts/discovery/record-source-fixtures.py` records them again (about a dozen
requests, a second apart).

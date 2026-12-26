# Provenance of the bundled collection

This directory holds the collection Biostox ships so that a new install works offline: **437 records**, revision
`2026-11-04.3`. [docs/sources.md](../../docs/sources.md) summarizes it for users; this page records how it was made
and how its integrity is checked.

## What it contains

Agency and API records were captured on **2026-11-03 UTC**; nine company announcements were reviewed on
**2026-11-04 UTC**. The records are dated 2019-10-21 to 2026-11-02:

| Source | Records |
|---|---:|
| ClinicalTrials.gov study registrations (96 industry-sponsored) | 140 |
| NIH RePORTER awards | 130 |
| NSF awards | 143 |
| FDA, DOE and EPA announcements | 15 |
| Company announcements (Spiber, Evonik, Givaudan, Novonesis, MycoWorks via PR Newswire, Illumina, Beckman Coulter Life Sciences, ZEISS, Norgen Biotek) | 9 |

It is a bounded sample, not a live feed, a complete index or a directory of approved products. Awards and trial
registrations don't establish outcomes. The original 15-record review is kept as
[research/initial-collection-provenance.md](research/initial-collection-provenance.md).

## Files

| File | Holds |
|---|---|
| `collection.json` | The records (schema 1): title, date, summary, domains, structure links, subjects, places and public-company links, each with its source |
| `sources/<id>.json` | One factual extraction per record: the exact API request, the received response's SHA-256, the allowlisted fields and the editorial summary |
| `policy.json` | The review: each source URL with its extraction's hash, and the SHA-256 of the exact bytes of `collection.json` |
| `research/` | Reviewed inputs: API facts, city points, agency locations, the application-link packet and the counts report |
| `../research/market-identities.json` | The 28 reviewed public issuers, their aliases and each record's issuer evidence |

## Integrity

`source.contentHash` is the SHA-256 of the retained extraction file, including its final newline, not of the remote
page. `policy.json` pins every source URL with that hash and the bytes of `collection.json`, so a change to any
returned claim (a structure link, a coordinate, a summary) needs a new review pin.

The backend embeds these files and checks every pin before importing anything: the collection hash, each
extraction's hash, the review of each source, and that the collection's 31 structures are the ones Explore defines
in code. A mismatch stops startup. The process that applies database migrations then imports the records,
the issuers and their reviewed links into the development store. The import is idempotent and only inserts records
whose id isn't stored yet, so a record a live source has since updated keeps the source's version.

## What is retained

Captures keep identifiers, titles, dates, phase and status, organization, sponsor and intervention names, and
reported locations. They exclude abstracts, study narratives, results tables, investigator names and contact
details, street addresses and media. `EditorialSummary` text is written for Biostox, not quoted. The original
agency extractions keep their previously reviewed short passages.

Programmatic access followed the official [ClinicalTrials.gov API guidance](https://www.nlm.nih.gov/pubs/techbull/ja25/ja25_clinical_trials_screen-scraping.html),
the [NIH RePORTER API](https://api.reporter.nih.gov/) and the [NSF Awards API](https://resources.research.gov/common/webapi/awardapisearch-v1.htm),
with sequential calls at least 1.1 seconds apart. The [NLM data and copyright notice](https://www.nlm.nih.gov/databases/download.html),
[NIH copyright FAQ](https://www.nih.gov/about-nih/frequently-asked-questions),
[NSF web policy](https://www.nsf.gov/policies/digital) and
[NSF intellectual-property policy](https://www.nsf.gov/policies/intellectual-property) were reviewed. Public access
doesn't make all contributed prose public domain, so only factual fields and original summaries are kept; the
[U.S. Copyright Office](https://www.copyright.gov/history/copyright-exhibit/lifecycle/) treats facts and titles as
unprotected. No government endorsement is implied.

## How records are placed

**Structures.** Records were selected with reproducible rules and a title-level exclusion review, not full
scientific adjudication. A `Research topic` or `Study topic` link needs an explicit term in the source title; the
store keeps it as a rule-based link with its matched text. Every other link (an indication, a reported mechanism,
a supplier-reported application, a reviewed application topic) comes from an individual review and is kept as a
curated link. No link asserts mechanism, efficacy, organism equivalence or physical localization: genomic topics
don't prove nuclear localization, and explicit prokaryotic genomic titles are excluded from the nucleus index.
185 records have no structure link and remain searchable.

The Industry, Consumer and Laboratory links come from the [application packet](research/industry-consumer-facts.json),
which pins each record id and exact source title; it never classifies by generic words such as "silk", "fiber" or
"material". The five supplier announcements it adds keep only dates, names, categories and original summaries;
their performance, sustainability, capacity and availability claims aren't adopted. The Agriculture and Climate
links are 20 individually pinned topic links across 19 NSF records.

**Places.** 357 records have 586 map points; 80 have none.

- Clinical studies: every distinct `geoPoint` the registry supplies, possibly city-level. Studies without
  coordinates stay unplaced.
- NIH and NSF awards: the awardee organization's reported city, matched to the
  [Census 2025 Places Gazetteer](https://www.census.gov/geographies/reference-files/2025/geo/gazetter-file.html),
  with explicit aliases for Saint Louis, Honolulu, Athens, Augusta, Lexington, Nashville and San Juan. This is
  where the organization is, not where the research happens; unmatched names stay unplaced.
- FDA announcements: the applicant locality verified from the agency's original correspondence during review
  ([reviewed facts](research/agency-location-facts.json)); Nutley and East Hanover use Census township points.
  These are regulatory applicant locations, not trial or manufacturing sites. The DOE and EPA points keep their
  Census 2024 provenance.

Nothing is geocoded from company names, and no nearby city is guessed.

**Public companies.** The [issuer review](../research/market-identities.json) supplies 55 links across 54 records
and 28 issuers. A clinical record needs exact agreement between the reviewed sponsor alias, the extraction's sponsor
and the record's lead-sponsor subject; every announcement link needs its own item evidence. Product names are never
matched. The collection holds no prices, filings, issuer prose or investment claims.

## Rebuilding offline

```sh
python3 scripts/discovery/enrich-agency-geography.py
python3 scripts/discovery/build-corpus.py
python3 scripts/discovery/validate-corpus.py
python3 scripts/discovery/test-market-companies.py
```

These use only the retained facts, with no network access. `build-corpus.py` runs the offline application-packet
step before restoring issuer links; `validate-corpus.py` checks the packet against its source titles and every
hash. `scripts/discovery/research-sources.py` queries the APIs again for a new capture; a new capture needs review
and new hash pins before it replaces anything. [research/report.json](research/report.json) has the counts and
hashes of this revision.

---
title: Catalogs
description: "The Catalogs directory: what is in it, licences, how entries are reviewed, the bio.tools and Bio.Dev entries, Suggest a tool and curation."
---

Catalogs (`/w/{slug}/catalogs`) is a directory of reusable resources for
biotechnology work: models, software, instruments, companies and datasets.
Explore shows what is happening; Catalogs describes the tools people use.
The two are separate: a catalog entry never creates an Explore record or a
lens placement.

## Find a tool

1. Choose a catalog, search by name or topic, and add tags. `fold`, for example, finds
   AlphaFold.
2. Open an entry. Check its organization, its source and the [licence note](#licences):
   code, weights and data can have different licences.
3. To send your selection to a teammate, copy the address.

If something is missing, [suggest it](#suggest-a-tool-and-curation).

## What's in it

Biostox ships **143 entries** in six catalogs: the reviewed directory
(107 entries, revision 2026-12-26.1) and 36 tools imported from the Bio.Dev
tool directory (revision 2026-12-07.1, see [below](#the-biodev-import)).
They are stored in the database and imported on first start, like Explore's
collection; an install works offline with nothing else configured. When the
worker runs, [bio.tools](#biotools-entries) adds the registry's open-source
software and databases.

| Catalog | Entries |
|---|---:|
| ML Models | 18 |
| Open Source Software | 64 |
| Commercial Software | 12 |
| Instruments | 25 |
| Companies | 26 |
| Datasets | 15 |

An entry is one resource with one identity, even when it belongs to several
catalogs. A model that is also open-source software is a single entry with a
membership in each, and each membership has its own tags (a structure
prediction model can be tagged `structure-prediction` as a model and
`structural-biology` as software). Counts are per catalog, so they add up to
more than 143. An instrument and the company that makes it are separate
entries; company ids start with `company-`.

Each entry has a name, a short factual description, the official website,
the organization behind it, a licence note where one applies, its catalog
memberships and the sources its description is based on, each with the date
it was read.

**One identity per tool.** Whatever adds an entry (the bundled files, an
approved suggestion, bio.tools), it is the same tool as a stored entry when
their websites match, ignoring `http`/`https`, `www.`, a trailing slash and
letter case; otherwise when their names match, ignoring case, punctuation and
spacing, and they share a catalog (so a software tool named like an
instrument stays separate). Two entries may share a vendor page (ESM-2 and
ESMFold, for example), so a website that matches more than one entry counts
only together with the name.

## Finding things

Pick a catalog, then search within it or narrow it with tags; several tags
must all match. Switching catalogs clears the tags. Opening an entry shows
all its memberships and sources. The catalog, search, tags and open entry
are kept in the URL (`?catalog=`, `q=`, repeated `tag=`, `item=`), so Back
and Forward work and a link opens the same view for a teammate.

Search runs on the server. Each word you type matches the start of a word in
an entry's name, organization, tags or description (`alpha` finds AlphaFold,
`struct pred` finds structure prediction), and the whole text also matches
anywhere in a name (`fold` finds AlphaFold). Entries are listed 60 at a time. The catalog counts always cover the whole directory; the tag
counts cover the selected catalog's entries that match the search. Reviewed
entries come before [bio.tools](#biotools-entries) ones.

## Licences

The licence note is a short description of the terms the source states. It
is not a grant and not an installation recommendation.

- **Code, weights and data can differ.** An open-source licence on a
  model's code does not cover its weights or training data unless the
  project says so. For example, AlphaFold 2's code is Apache-2.0 and its
  parameters CC BY 4.0; AlphaFold 3's parameters come under separate terms;
  Boltz-2 (MIT), Chai-1 (Apache-2.0) and RFdiffusion (BSD-3-Clause) extend
  their licence to the weights explicitly; Cellpose's code is BSD-3-Clause
  but its training data is CC BY-NC.
- **Mixed licences stay mixed.** Projects whose components carry different
  terms (Biopython, OpenMM, ilastik, Fiji) are described that way rather than
  flattened to one licence.
- **Open Source Software** membership needs a recognised open-source licence
  on the code. **Commercial Software** entries are vendor products, or
  software that is free only for academic or non-commercial use; no prices
  or contract terms are recorded.
- **Instruments and companies** have no licence note: a software licence
  doesn't apply to them.
- **Datasets** with unknown terms have an empty licence note. Public access
  is not permission to copy a dataset's contents.

Licences change. Check the project's own terms before you depend on them.

## How entries are reviewed

- Every entry's description is based on at least one primary source that
  was actually read: the official repository, the vendor's product page, the
  data provider's page or its own documentation. Secondary directories are
  not used as sources.
- Descriptions are written for Biostox. They leave out marketing claims,
  performance comparisons and anything the source doesn't support. A vendor
  page shows what a product is designed to do, not independent performance,
  regulatory status or current availability.
- Nothing is copied from the sources: no prose, images, logos, contact
  details, model weights or datasets.
- Tags describe capabilities the sources state, two to five per membership,
  in lower-case kebab-case, from one vocabulary
  (`catalog/browse/tags.json`): it gives the label of each tag that isn't
  just its slug in words (`rna-biology` is "RNA biology", `mrna` "mRNA") and
  retires near-duplicates in favour of one tag (`industrial-biotechnology` →
  `industrial-biotech`, `agriculture` → `agricultural-biotech`,
  `visualization` → `data-visualization`, `automation` → `lab-automation`).
  The builders refuse a retired tag; a curator's tag or a tag filter that uses
  one is read as its replacement. The API sends each tag's label with it
  (`tags[].label`, `memberships[].tagLabels`).

The directory is a reviewed starting set, not a complete index, a ranking or
an endorsement. Software was not installed or tested.

### Changing the directory

The reviewed entries are in `catalog/browse/research/` (one file per research
batch, each item with its sources), and the catalog definitions in
`catalog/browse/catalogs.json` (the backend checks they match its own six).
The builder checks ids, memberships, tags, source dates and URLs, and writes
`catalog/browse/collection.json`, which the backend embeds:

```bash
python3 scripts/catalogs/build-directory.py          # rebuild collection.json
python3 scripts/catalogs/build-directory.py --check  # fail if it is out of date
```

A new entry needs a primary source you have read, its access date, and a
description in your own words. A new release imports new ids on its next
start; a stored entry, including a hidden one, is never overwritten.

## The Bio.Dev import

Bio.Dev was a separate directory of about 60 bioinformatics, lab and AI tools
by the same authors, and it folded into Catalogs. Its tools were imported
once, from its seed data, by `scripts/catalogs/import-biodev.py`:

1. `extract` reads the seed files as plain data (nothing is built or run) and
   keeps only factual fields in `catalog/browse/research/biodev-tools.json`:
   name, short description, licence, maintainer, categories, pricing,
   interfaces and official links. Long-form articles, blog posts, images,
   release notes, citations and related-tool lists are dropped.
2. The build maps the snapshot onto the catalogs and writes
   `catalog/browse/biodev.json` and a report,
   `catalog/browse/research/biodev-report.json`
   (`python3 scripts/catalogs/import-biodev.py --check` fails if either is
   out of date).

Of Bio.Dev's 63 tools, **36 are new entries**, **26 were already in the
reviewed directory** and keep the reviewed entry, and **1 was left out**.

**Placement.** Licences are kept as Bio.Dev states them. A tool's catalogs
come from its categories, pricing and interfaces:

| Bio.Dev says | Catalog |
|---|---|
| AI Models as the primary category, or as another category for a tool that ships model weights | ML Models |
| Public Databases (any category) | Datasets |
| Pricing "open source" (a licence is required) | Open Source Software |
| Pricing "commercial" or "freemium", or "free for academia" for software that is neither a model nor a dataset | Commercial Software |
| Pricing "free" for a service that is neither a model, a dataset nor open source | none: not imported |

The primary category's catalog comes first. An AI Models category alone
doesn't make a tool a model: DeepChem (a library) and CHOPCHOP (a web
service) aren't placed in ML Models.

**Tags.** Each membership gets the tags of all the tool's categories, except
the one its catalog already says (AI Models in ML Models, Public Databases in
Datasets):

| Bio.Dev category | Tag |
|---|---|
| AI Models | `machine-learning` |
| Genomics & Sequencing | `genomics` |
| Single-Cell & Spatial | `single-cell` |
| Bioimage Analysis | `image-analysis` |
| Workflow Orchestration | `workflow-management` |
| Libraries & SDKs | `programming-libraries` |
| Structural Biology | `structural-biology` |
| Cheminformatics & Drug Discovery | `cheminformatics` |
| LIMS & ELN | `lab-management` |
| Lab Automation | `lab-automation` |
| Public Databases | `reference-data` |
| Molecular Biology & Editing | `molecular-biology` |

Five reviewed ML Models tags use the directory's own words: Protenix and
OpenFold3 `structure-prediction`, BindCraft and BoltzGen `protein-design`,
ESM3 & ESM C `protein-language-models`.

**Merges.** The 26 tools already listed matched a reviewed entry by website
(most by their source repository) or by name, and three by review:

- Benchling (Bio.Dev links the home page) is the directory's Benchling
  Platform.
- GROMACS matched by name only (the directory links the source repository,
  Bio.Dev the project site).
- Opentrons (the robots and their Python API) is covered by the directory's
  Opentrons company entry and its two robots.

CZ CELLxGENE Census shares a home page with CZ CELLxGENE Discover but is a
different product (the data API), so it is a new entry whose website is its
repository. CHOPCHOP, a free web service whose listed source repository no
longer exists, fits no catalog and was left out; it can be suggested again
once its licence is known.

**Links and dates.** Each entry's sources are its official links as Bio.Dev
recorded them on 2026-10-03, the date shown as "checked". Every imported
link was checked for reachability on 2026-12-07; one publication DOI that no
longer resolves was dropped.

## Suggest a tool and curation

Anyone who can open Catalogs in a workspace, Viewers included, can use
**Suggest a tool**: a name, the tool's `https://` website, a catalog and a
short description. A person can suggest up to 10 tools a day, across all
their workspaces (`429 suggestion-limit` after that). Suggestions are text:
they are shown as typed, never as HTML, and the website is stored and shown
as a link. Biostox never fetches it.

**Curators** review suggestions for the whole instance. With [delegated curation](configuration.md#delegating-curation),
open Administration and select the Biostox instance. Tool suggestions, Catalog visibility and Name matches
show plain text. What waits for a decision and what was decided are under a tab each, and so are the entries in the catalogs and the hidden
ones. Search by name or identifier. A suggested
tool’s URL stays fixed. Edit the other fields before approval and separate tags with commas. Include a plain-text
licence for open-source software. Administration requires a reason for rejecting and hiding.

In local mode curators are the people
listed in `Catalogs:Curators` (their subjects in Accounts, see
[configuration](configuration.md#catalogs)). A curator sees **Curation** in
the user menu (`/curation`), where they:

- **approve** a suggestion into a catalog with 1 to 12 tags (a retired tag
  becomes its replacement), editing its
  name and description and adding the organization and licence
  (Open Source Software needs a licence). If Catalogs already has the tool
  (same website, or same name in that catalog), approval is refused with a
  link to that entry (`409 catalog-item-exists`);
- **reject** it, with an optional note;
- **show again** entries they hid. A curator hides an entry from its detail
  in Catalogs; it disappears from every workspace's lists, counts and links,
  and stays hidden when the bundled entries are imported again.

The queue shows each suggestion's name, website, catalog, description and
dates. It doesn't say who suggested it or from which workspace. The page's
other list, **Names**, is about [names of drugs and conditions](sources.md#suggested-matches). Approved
entries are marked "Suggested by a Biostox user", and links to them carry
`rel="noopener noreferrer nofollow ugc"`. Each suggestion is reviewed once
(`409 suggestion-reviewed` after that). To everyone else the curation routes
don't exist (404).

## bio.tools entries

The worker adds tools from the [bio.tools](https://bio.tools/) registry
([sources](sources.md#biotools-catalogs)) and keeps them current with a
weekly sweep, without AI. A registry record becomes an entry only when one
of these says where it belongs:

| bio.tools says | Catalog |
|---|---|
| An OSI-approved licence (`MIT`, `GPL-3.0`, `Apache-2.0`, `Artistic-2.0`, …; Creative Commons and `CC0-1.0` aren't) | Open Source Software |
| Cost "Commercial" | Commercial Software |
| Tool type "Database portal" | Datasets (first, when it is the tool's first type) |
| Anything else (no licence, "Proprietary", "Freeware", free of charge without an open licence) | not imported |

Tags come from the record's EDAM topics and operations through
`catalog/browse/biotools-edam.json`, which maps about 190 common EDAM terms to
82 tags in the directory's vocabulary (`Genomics` → `genomics`,
`Sequence alignment` → `sequence-alignment`, …); other terms add no tag, and
a record with none gets `bioinformatics`. An entry carries at most 8.

**Identity.** The registry id is the identity within bio.tools, so a sweep
updates the entries it created before and never duplicates them. A tool that
is the same as a reviewed entry (same website, or same name in a shared
catalog) is linked to it instead: the reviewed text stays, and later sweeps
leave it alone. A tool named like an instrument or a company (bio.tools'
"VEGA" and the Vega sequencer) stays separate. If a later release adds a
reviewed entry for a tool bio.tools already added, the reviewed entry takes
its place (hidden if a curator had hidden it).

**Order.** Catalogs lists the reviewed entries (the directory, the Bio.Dev
import and approved suggestions) first, then the bio.tools entries, each by
name; search and tags apply to both. Expect roughly 14,000 bio.tools entries
after a full sweep, most of them in Open Source Software.

Curators can hide any entry; a sweep doesn't bring it back. The sweep's
progress and errors are in the worker's log (bio.tools isn't one of Explore's
sources).

## Access

The `/api/curation` routes below are available only in local mode. When delegation is enabled,
the local curation pages and detail controls are unavailable to everyone, including delegated curators.

| Route | Who | |
|---|---|---|
| `GET /api/workspaces/{slug}/catalogs?catalog=&q=&tags=&cursor=&limit=` | members | A page of entries: reviewed ones, then bio.tools ones, each by name (`limit` is 50 unless you say, at most 100), and how many match (`total`). The first page (no `cursor`) also has `catalogs` (each with `count`), `tags` (the selected catalog's, each with `count` and `label`), `entries` (visible entries, each once) and `updatedAt` |
| `GET /api/workspaces/{slug}/catalogs/items/{id}` | members | One entry |
| `POST /api/workspaces/{slug}/catalogs/suggestions` `{name, url, catalogId, description}` | members | Suggest a tool |
| `GET /api/curation/suggestions?status=pending\|approved\|rejected&cursor=&limit=` | curators | The queue, newest first |
| `POST /api/curation/suggestions/{id}/approve` `{catalogId, tags, name?, description?, organization?, license?}` | curators | The new entry |
| `POST /api/curation/suggestions/{id}/reject` `{note?}` | curators | The suggestion |
| `POST /api/curation/items/{id}/hide`, `…/unhide`; `GET /api/curation/items/hidden` | curators | Hide or show an entry; the hidden entries |

Workspace routes answer to any member of a workspace that includes Biostox,
404 to everyone else; the entries are the same for every workspace. An
unknown catalog or tags without a catalog answer
`400 catalog-filter`. `GET /api/me` says whether the caller curates
(`catalogCurator`).

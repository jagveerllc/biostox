# Historical record — initial 15-item package

The following documents revision 2026-11-02.1 before the expanded corpus and applicant-location enrichment. Its counts, empty structures, coordinates and hashes are historical.

# Curated discovery provenance

Revision `2026-11-02.1`, reviewed and captured on **2026-11-02**.

This is a bounded editorial collection of 15 real historical developments dated 2019–2025. Twelve records concern biopharma, one cultured food, one industrial biotechnology research award and one environmental remediation plan. These examples are neither a live feed nor complete domain coverage. No source is enabled for acquisition, no runtime access grant is changed, and no model-generated placement or domain-derived organ association is included.

## Retained evidence and integrity

`collection.json` contains the discoverable records. Every `source.snapshotPath` names an actual UTF-8 JSON file under `sources/`; `source.contentHash` is the lowercase SHA-256 of that file's exact bytes, including its final newline. It is **not** the hash of the remote HTML page or entire PDF. Each file explicitly identifies itself as a bounded extraction and includes its source URL, retrieval date, locators, editorial facts, limited source passages when permitted, and any supplemental evidence. We do not retain whole news pages, PDF payloads, figures, clinical labels or third-party images.

`evidence.kind = EditorialSummary` describes curator-authored factual paraphrases. Those fields are not represented as source quotations. Separately marked `selectedPassages` are brief transcriptions from the identified government source. Retained FDA/DOE text is bounded even where agency policies permit broader reuse. The EPA extraction and NCI supplementary material retain only original editorial facts and bibliographic metadata, not copied source passages.

`policy.json` registers each exact primary URL and snapshot hash with retention, display and commercial-use decisions for these packaged bytes. This decision is deliberately narrower than access to the remote source. A changed snapshot requires a new matching review entry; the policy is not a grant to scrape, republish arbitrary documents or infer rights from a hostname. Supplemental factual extracts and geographic provenance are contained inside the same reviewed, hashed snapshot.

## Rights review

- [FDA Website Policies](https://www.fda.gov/about-fda/about-website/website-policies), “Linking to or Copying Information on the FDA Website”: government text is public domain unless otherwise noted. We retain brief agency-authored passages, approval-letter facts and summaries; third-party label content, figure artwork and third-party quotations are excluded. Each record credits FDA, records the capture date and links to the source.
- [DOE Web Policies](https://www.energy.gov/web-policies), “Copyright, Restrictions and Permissions Notice”: government information is public domain, while contributed private material may have separate rights. The DOE snapshot uses the agency-authored award-table row and facts; none of the privately authored linked project documents or images is copied.
- [EPA Disclaimers](https://www.epa.gov/web-policies-and-procedures/epa-disclaimers), “Copyright Status”: rights may differ among documents. Accordingly the EPA snapshot contains only bibliographic facts, selected public geographic facts and original editorial paraphrases. It makes no blanket public-domain claim for the EPA article or linked documents.
- NCI supplemental evidence is limited to an original factual paraphrase identifying the named gliomas as brain tumors. No NCI prose, image or complete drug summary is retained.
- U.S. Census geographic facts are extracted from the official [2024 Gazetteer release](https://www.census.gov/geographies/reference-files/time-series/geo/gazetteer-files.2024.html). Only two public statistical-place records and their coordinate fields are retained; no basemap or third-party location database is included.

No government endorsement, drug recommendation or current regulatory-status claim is implied by inclusion.

## Dates and association semantics

`item.date` is the documented development date. `source.publishedAt` is the source publication date, where available from an explicit release or the page's `article:published_time` metadata. Publication metadata can be later than the event. FDA's Ohtuvayre and Voranigo snapshot pages currently report a 2026-04-29 CMS publication date, and the Qalsody announcement reports 2024-08-09. Their original approval dates remain 2024-06-26, 2024-08-06 and 2023-04-25 respectively. Each snapshot records that distinction and the displayed content date. Camzyos was approved April 28 and announced April 29, 2022. The March 21, 2025 FDA roundup reports Fabhalta approval the preceding Thursday, March 20.

Each association carries a role, biological/process context and source locator. Brain records describe an indication or reported mechanism; Lantidra's pancreas association describes donor cell origin and its liver association describes administration. DNA editing is not labeled a measured nuclear location. RNA targeting is not labeled ribosomal localization. CFTR trafficking does not assert a specific ER or Golgi location. Human-cell records are not mapped into bacterial or plant models.

The food consultation is explicitly **not** an FDA approval. The DOE record is a research-funding selection, not a working commercial plant. The EPA record describes the February 2024 announced plan; its soil association is supported by the separate EPA site profile's explicit identification of soil and debris as excavation material. Later site progress is not backdated into the announcement. The groundwater bioremediation phase is described as planned at that announcement date.

These curated records support all seven offered Body organs, three Brain results and four Cell structures. Mitochondria intentionally has no matching item. A zero count means this collection lacks evidence; it is not a claim that no developments exist. Cross-lens navigation follows explicit item associations, not domain tags or illustration geometry. The production collection includes different human/chicken/microbial contexts that must remain visible with each association rather than being treated as interchangeable production processes.

## Geographic provenance and precision

Only the DOE and EPA records have geographic placements. DOE explicitly names Salt Lake City in its award-recipient table. EPA explicitly locates Hidden Lane Landfill in Sterling, Virginia. The coordinates are **Census representative internal points for those named places**, not exact laboratory or landfill coordinates and not calculated geometric centroids. Neither point implies that all activity occurs at that coordinate.

The official source archive is [2024 National Places Gazetteer](https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2024_Gazetteer/2024_Gaz_place_national.zip). Its [record layout](https://www.census.gov/programs-surveys/geography/technical-documentation/records-layout/gaz-record-layouts/gaz24-record-layouts.html) defines `INTPTLAT` and `INTPTLONG`. Salt Lake City has GEOID `4967000`; Sterling CDP has GEOID `5175376`. Each geographic item's hashed source snapshot embeds the relevant original row, release version, archive hash, source URLs and coordinate interpretation. `sources/geography-reference.json` is a convenient duplicate of the two-row extraction; runtime integrity does not depend on this unreferenced convenience file.

## Source inventory

All sources below were retrieved on 2026-11-02. Supplemental URLs and section/page locators are retained in each corresponding snapshot.

| Development date | Record and primary source | Retained snapshot |
| --- | --- | --- |
| 2025-03-20 | [Fabhalta gains an FDA indication for C3 glomerulopathy](https://www.fda.gov/news-events/press-announcements/fda-roundup-march-21-2025) | [fda-fabhalta-c3g-approval-2025](../sources/fda-fabhalta-c3g-approval-2025.json) |
| 2024-08-06 | [FDA approves Voranigo for selected IDH-mutant gliomas](https://www.fda.gov/drugs/drug-trials-snapshots/drug-trials-snapshots-voranigo) | [fda-voranigo-approval-2024](../sources/fda-voranigo-approval-2024.json) |
| 2024-07-02 | [FDA approves Kisunla for Alzheimer’s disease](https://www.fda.gov/drugs/news-events-human-drugs/fda-approves-treatment-adults-alzheimers-disease) | [fda-kisunla-approval-2024](../sources/fda-kisunla-approval-2024.json) |
| 2024-06-26 | [Ohtuvayre approved for COPD maintenance treatment](https://www.fda.gov/drugs/drug-trials-snapshots/drug-trials-snapshots-ohtuvayre) | [fda-ohtuvayre-approval-2024](../sources/fda-ohtuvayre-approval-2024.json) |
| 2024-03-14 | [FDA grants accelerated approval to Rezdiffra](https://www.fda.gov/news-events/press-announcements/fda-approves-first-treatment-patients-liver-scarring-due-fatty-liver-disease) | [fda-rezdiffra-approval-2024](../sources/fda-rezdiffra-approval-2024.json) |
| 2024-02-15 | [EPA announces the next Hidden Lane cleanup phase](https://www.epa.gov/newsreleases/excavation-efforts-mark-new-milestone-hidden-lane-landfill-superfund-remediation) | [epa-hidden-lane-remediation-2024](../sources/epa-hidden-lane-remediation-2024.json) |
| 2023-12-08 | [FDA approves the first CRISPR-based therapy](https://www.fda.gov/news-events/press-announcements/fda-approves-first-gene-therapies-treat-patients-sickle-cell-disease) | [fda-casgevy-approval-2023](../sources/fda-casgevy-approval-2023.json) |
| 2023-07-06 | [Leqembi moves to traditional FDA approval](https://www.fda.gov/news-events/press-announcements/fda-converts-novel-alzheimers-disease-treatment-traditional-approval) | [fda-leqembi-traditional-approval-2023](../sources/fda-leqembi-traditional-approval-2023.json) |
| 2023-06-28 | [Donor pancreatic islet therapy receives FDA approval](https://www.fda.gov/news-events/press-announcements/fda-approves-first-cellular-therapy-treat-patients-type-1-diabetes) | [fda-lantidra-approval-2023](../sources/fda-lantidra-approval-2023.json) |
| 2023-05-19 | [FDA approves a topical gene therapy for DEB wounds](https://www.fda.gov/news-events/press-announcements/fda-approves-first-topical-gene-therapy-treatment-wounds-patients-dystrophic-epidermolysis-bullosa) | [fda-vyjuvek-approval-2023](../sources/fda-vyjuvek-approval-2023.json) |
| 2023-04-25 | [Qalsody receives accelerated approval for SOD1-ALS](https://www.fda.gov/drugs/news-events-human-drugs/fda-approves-treatment-amyotrophic-lateral-sclerosis-associated-mutation-sod1-gene) | [fda-qalsody-approval-2023](../sources/fda-qalsody-approval-2023.json) |
| 2023-01-26 | [DOE selects a syngas-fermentation project for biofuel funding](https://www.energy.gov/cmei/fuels/articles/us-department-energy-awards-118-million-accelerate-domestic-biofuel-production) | [doe-utah-syngas-fermentation-award-2023](../sources/doe-utah-syngas-fermentation-award-2023.json) |
| 2022-11-16 | [FDA completes its first cultured-animal-food consultation](https://www.fda.gov/food/hfp-constituent-updates/fda-completes-first-pre-market-consultation-human-food-made-using-animal-cell-culture-technology) | [fda-upside-cell-culture-consultation-2022](../sources/fda-upside-cell-culture-consultation-2022.json) |
| 2022-04-28 | [Camzyos approved for obstructive hypertrophic cardiomyopathy](https://www.fda.gov/drugs/news-events-human-drugs/fda-approves-new-drug-improve-heart-function-adults-rare-heart-condition) | [fda-camzyos-approval-2022](../sources/fda-camzyos-approval-2022.json) |
| 2019-10-21 | [FDA approves the Trikafta combination for cystic fibrosis](https://www.accessdata.fda.gov/drugsatfda_docs/appletter/2019/212273Orig1s000ltr.pdf) | [fda-trikafta-original-approval-2019](../sources/fda-trikafta-original-approval-2019.json) |

## Validation

Verified 15 unique item IDs, 17 unique structure IDs, all domain IDs against the list of domains (`BiotechTaxonomy.cs` has it today), ISO date strings, nonempty role/context/locators, existing association targets, safe snapshot paths, all 15 SHA-256 values, all 15 exact policy URL/hash pairs, and the two embedded Census coordinate rows. No application code or source-registry state was changed.

- Collection SHA-256: `19701d84fdfae080ab7b4caaa3ba66a11719d69b32a0d3d5f920b3f8cae10b85`
- Policy SHA-256: `dd01eae52ab4fe4bdcb65954f46d82a1b1ad228014b8fdea175a5dddaef32687`
- Downloaded Census ZIP SHA-256: `cf262fc92b2326f7a8c62a89d156a60eb17d64d6d35f7a62310c43bb08972c06`

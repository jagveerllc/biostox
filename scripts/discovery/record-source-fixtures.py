#!/usr/bin/env python3
"""Records trimmed live responses for the ingestion adapters' tests.

Makes about a dozen requests, one per second, with the same parameters the adapters send, and writes them to
backend/Biostox.Tests/Ingestion/Recorded/. Responses are trimmed to a few records and to the fields the adapters
read: no abstracts, investigator names or contact details are kept, and page tokens are replaced. Run it by hand when a source changes its
format; review the diff before committing.

    python3 scripts/discovery/record-source-fixtures.py [--since 2026-12-04] [--horizon 2026-09-08] [--only openfda]

--only records one group (studies, awards, feeds, openfda, preprints, sec, pubmed) and leaves the others' files alone.

SEC asks automated clients to name themselves and a contact address in the User-Agent, and data.sec.gov refuses
requests that don't (403): `--only sec` needs SEC_USER_AGENT ("Example Labs admin@example.org").
"""
import argparse
import datetime as dt
import json
import os
from pathlib import Path
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'backend/Biostox.Tests/Ingestion/Recorded'
AGENT = 'Biostox-Ingestion/1.0 (+https://github.com/jagveerllc/biostox)'

CTGOV = 'https://clinicaltrials.gov/api/v2/studies'
CTGOV_FIELDS = ['NCTId', 'BriefTitle', 'OverallStatus', 'WhyStopped', 'Phase', 'StudyType', 'LeadSponsorName', 'LeadSponsorClass',
                'CollaboratorName', 'Condition', 'Keyword', 'InterventionName', 'InterventionType',
                'InterventionOtherName', 'StartDate', 'CompletionDate', 'PrimaryCompletionDate',
                'PrimaryCompletionDateType', 'StudyFirstPostDate', 'LastUpdatePostDate', 'ResultsFirstPostDate',
                'HasResults', 'EnrollmentCount', 'DesignAllocation', 'DesignMasking', 'DesignPrimaryPurpose',
                'ArmGroupLabel', 'ArmGroupType', 'PrimaryOutcomeMeasure', 'PrimaryOutcomeTimeFrame', 'Sex',
                'MinimumAge', 'MaximumAge', 'HealthyVolunteers', 'LocationStatus', 'LocationCity', 'LocationState', 'LocationCountry',
                'LocationGeoPoint', 'ConditionMeshId', 'ConditionMeshTerm', 'ConditionAncestorId',
                'InterventionMeshId', 'InterventionMeshTerm',
                'OutcomeMeasureType', 'OutcomeMeasureTitle', 'OutcomeMeasureTimeFrame', 'OutcomeMeasureParamType',
                'OutcomeMeasureDispersionType', 'OutcomeMeasureUnitOfMeasure', 'OutcomeMeasureTypeUnitsAnalyzed',
                'OutcomeGroupId', 'OutcomeGroupTitle', 'OutcomeDenomUnits', 'OutcomeDenomCountGroupId',
                'OutcomeDenomCountValue', 'OutcomeClassTitle', 'OutcomeCategoryTitle', 'OutcomeMeasurementGroupId',
                'OutcomeMeasurementValue', 'OutcomeMeasurementSpread', 'OutcomeMeasurementLowerLimit',
                'OutcomeMeasurementUpperLimit', 'OutcomeAnalysisGroupId', 'OutcomeAnalysisPValue',
                'OutcomeAnalysisStatisticalMethod', 'OutcomeAnalysisParamType', 'OutcomeAnalysisParamValue',
                'OutcomeAnalysisCIPctValue', 'OutcomeAnalysisCILowerLimit', 'OutcomeAnalysisCIUpperLimit']
# Posted results of three kinds: a mean change and a share, a count of events with a hazard ratio, and a median that one arm
# didn't reach.
CTGOV_RESULTS = ['NCT04184622', 'NCT03574597', 'NCT02578680']
NIH = 'https://api.reporter.nih.gov/v2/projects/search'
NIH_FIELDS = ['ApplId', 'FiscalYear', 'ProjectNum', 'CoreProjectNum', 'ProjectTitle', 'Organization', 'AwardNoticeDate',
              'ProjectStartDate', 'ProjectEndDate', 'ProjectDetailUrl', 'AwardAmount', 'AgencyIcAdmin', 'ActivityCode',
              'AwardType']
NIH_ORG = ['org_name', 'org_city', 'org_state', 'org_country']
NSF = 'https://api.nsf.gov/services/v1/awards'
NSF_KEEP = ['id', 'title', 'date', 'startDate', 'expDate', 'awardeeName', 'awardeeCity', 'awardeeStateCode',
            'awardeeCountryCode', 'fundProgramName', 'estimatedTotalAmt', 'fundsObligatedAmt', 'agency', 'transType']
OPENFDA = 'https://api.fda.gov'
OPENFDA_DRUG_KEEP = ['application_number', 'sponsor_name']
OPENFDA_SUBMISSION_KEEP = ['submission_type', 'submission_number', 'submission_status', 'submission_status_date',
                           'submission_class_code', 'submission_class_code_description', 'review_priority',
                           'submission_property_type']
OPENFDA_PRODUCT_KEEP = ['product_number', 'brand_name', 'active_ingredients', 'dosage_form', 'route', 'marketing_status']
OPENFDA_PMA_KEEP = ['pma_number', 'supplement_number', 'applicant', 'city', 'state', 'zip', 'decision_date', 'decision_code',
                    'advisory_committee', 'advisory_committee_description', 'trade_name', 'generic_name', 'product_code']
# A label with its summary beside the full wording, one with subsections and two makers' labels, and one from before 2006.
OPENFDA_LABELS = ['NDA206426', 'NDA214621', 'NDA212782', 'NDA017426']
DIAGNOSTIC_PANELS = ['CH', 'HE', 'IM', 'MI', 'MG', 'PA', 'TX']
BIORXIV = 'https://api.biorxiv.org/details'
PREPRINT_KEEP = ['title', 'doi', 'date', 'version', 'type', 'license', 'category', 'author_corresponding_institution',
                 'published', 'server']
SEC = 'https://data.sec.gov/submissions'
# AbbVie (8-K, 10-Q, Forms 3, 4 and 144 that are left out) and Novo Nordisk (6-K, a foreign private issuer).
SEC_COMPANIES = {'sec-abbvie.json': '0001551152', 'sec-novo-nordisk.json': '0000353278'}
SEC_KEEP = ['cik', 'entityType', 'sic', 'sicDescription', 'name', 'tickers', 'exchanges']
SEC_FILING_KEEP = ['accessionNumber', 'filingDate', 'reportDate', 'acceptanceDateTime', 'act', 'form', 'items', 'primaryDocument',
                   'primaryDocDescription']
PUBMED = 'https://eutils.ncbi.nlm.nih.gov/entrez/eutils'
# Two finished vaccine trials with many articles indexed under their NCT numbers, and a study of the bundled collection
# with none.
PUBMED_STUDIES = ['NCT04368728', 'NCT04470427', 'NCT07911553']
PUBMED_CHUNK = 25
# What the adapter reads of an article; the rest (abstracts, authors and affiliations, references, MeSH) is dropped.
PUBMED_DROP = ['Abstract', 'OtherAbstract', 'AuthorList', 'InvestigatorList', 'ReferenceList', 'MeshHeadingList', 'ChemicalList',
               'KeywordList', 'GrantList', 'CommentsCorrectionsList', 'SupplMeshList', 'PersonalNameSubjectList', 'GeneSymbolList',
               'CoiStatement', 'Pagination', 'Language', 'VernacularTitle', 'ObjectList', 'NumberOfReferences']
FEEDS = {'fda-press-releases.xml': 'https://www.fda.gov/about-fda/contact-fda/stay-informed/rss-feeds/press-releases/rss.xml',
         'nsf-news.xml': 'https://www.nsf.gov/rss/rss_www_news.xml'}


def fetch(url, payload=None, agent=AGENT, form=None):
    time.sleep(1.1)
    data = urllib.parse.urlencode(form).encode() if form is not None else None if payload is None else json.dumps(payload).encode()
    if form is not None:
        payload = form
    kind = 'application/x-www-form-urlencoded' if form is not None else 'application/json'
    headers = {'User-Agent': agent, **({'Content-Type': kind} if payload is not None else {})}
    request = urllib.request.Request(url, data=data, headers=headers, method='POST' if payload is not None else 'GET')
    try:
        with urllib.request.urlopen(request, timeout=90) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, error.read()


def write(name, value):
    path = OUT / name
    path.write_text(value if isinstance(value, str) else json.dumps(value, indent=1, ensure_ascii=False) + '\n')
    print('wrote', path.relative_to(ROOT))


def ctgov_query(since, horizon, **extra):
    advanced = (f'AREA[LastUpdatePostDate]RANGE[{since},MAX] AND AREA[StudyFirstPostDate]RANGE[{horizon},MAX] '
                'AND AREA[StudyType]INTERVENTIONAL AND AREA[InterventionType](DRUG OR BIOLOGICAL OR GENETIC OR DIAGNOSTIC_TEST)')
    params = {'format': 'json', 'pageSize': 3, 'sort': 'LastUpdatePostDate:asc', 'fields': ','.join(CTGOV_FIELDS),
              'filter.advanced': advanced, **extra}
    return CTGOV + '?' + urllib.parse.urlencode(params)


def trim_studies(body, keep=3):
    page = json.loads(body)
    page['studies'] = page['studies'][:keep]
    if 'nextPageToken' in page:
        # An opaque token; a readable stand-in keeps secret scanners quiet.
        page['nextPageToken'] = 'next-page'
    for study in page['studies']:
        module = study['protocolSection'].get('contactsLocationsModule')
        if module:
            module['locations'] = module.get('locations', [])[:3]
        results = study.get('resultsSection', {}).get('outcomeMeasuresModule')
        if results:
            # One secondary outcome stays, for the adapter to leave out.
            primary = [o for o in results['outcomeMeasures'] if o['type'] == 'PRIMARY']
            results['outcomeMeasures'] = primary + [o for o in results['outcomeMeasures'] if o['type'] != 'PRIMARY'][:1]
    return page


def nih_body(criteria, limit=3):
    return {'criteria': {**criteria, 'exclude_subprojects': True}, 'include_fields': NIH_FIELDS, 'offset': 0,
            'limit': limit, 'sort_field': 'appl_id', 'sort_order': 'asc'}


def trim_nih(body):
    page = json.loads(body)
    page['meta'] = {k: page['meta'][k] for k in ['total', 'offset', 'limit', 'sort_field', 'sort_order']}
    for row in page['results']:
        row['organization'] = {k: row['organization'].get(k) for k in NIH_ORG}
        row['agency_ic_admin'] = {k: (row.get('agency_ic_admin') or {}).get(k) for k in ['code', 'abbreviation', 'name']}
    return page


def trim_nsf(body, keep=3):
    page = json.loads(body)
    awards = page['response'].get('award', [])[:keep]
    page['response']['award'] = [{k: a[k] for k in NSF_KEEP if k in a} for a in awards]
    return page


def openfda_drugs_query(start, end, skip=0, limit=3):
    search = (f'submissions.submission_type:ORIG AND submissions.submission_status:AP AND '
              f'submissions.submission_status_date:[{start:%Y%m%d} TO {end:%Y%m%d}] AND '
              '(application_number:NDA* OR application_number:BLA*)')
    return (f'{OPENFDA}/drug/drugsfda.json?search={urllib.parse.quote(search)}&sort=application_number:asc'
            f'&limit={limit}&skip={skip}')


def openfda_devices_query(start, end, skip=0, limit=3):
    search = (f'decision_date:[{start:%Y%m%d} TO {end:%Y%m%d}] AND supplement_number:"" AND '
              f'advisory_committee:({" OR ".join(DIAGNOSTIC_PANELS)})')
    return f'{OPENFDA}/device/pma.json?search={urllib.parse.quote(search)}&sort=pma_number:asc&limit={limit}&skip={skip}'


def openfda_labels_query(applications):
    search = (f'openfda.application_number:({" OR ".join(sorted(applications))}) AND '
              'NOT _exists_:openfda.original_packager_product_ndc')
    return f'{OPENFDA}/drug/label.json?search={urllib.parse.quote(search)}&sort=effective_time:desc&limit=40'


def trim_openfda_meta(page):
    meta = page['meta']
    page['meta'] = {k: meta[k] for k in ['disclaimer', 'terms', 'license', 'last_updated'] if k in meta}
    page['meta']['results'] = meta['results']


def trim_drugs(body):
    page = json.loads(body)
    trim_openfda_meta(page)
    kept = []
    for application in page['results']:
        row = {k: application[k] for k in OPENFDA_DRUG_KEEP if k in application}
        # The originals and the latest few supplements: enough to show that only approved originals count.
        submissions = application.get('submissions', [])
        originals = [s for s in submissions if s.get('submission_type') == 'ORIG']
        others = sorted((s for s in submissions if s.get('submission_type') != 'ORIG'),
                        key=lambda s: s.get('submission_status_date', ''), reverse=True)[:2]
        row['submissions'] = [{k: s[k] for k in OPENFDA_SUBMISSION_KEEP if k in s} for s in originals + others]
        row['products'] = [{k: p[k] for k in OPENFDA_PRODUCT_KEEP if k in p} for p in application.get('products', [])[:3]]
        openfda = application.get('openfda', {})
        row['openfda'] = {k: openfda[k] for k in ['brand_name', 'generic_name', 'pharm_class_epc'] if k in openfda}
        kept.append(row)
    page['results'] = kept
    return page


def trim_devices(body):
    page = json.loads(body)
    trim_openfda_meta(page)
    page['results'] = [{k: pma[k] for k in OPENFDA_PMA_KEEP if k in pma} for pma in page['results']]
    return page


def trim_labels(body):
    page = json.loads(body)
    trim_openfda_meta(page)
    page['results'] = [{**{k: label[k] for k in ['set_id', 'effective_time', 'indications_and_usage'] if k in label},
                        'openfda': {k: label['openfda'][k] for k in ['application_number', 'brand_name']}}
                       for label in page['results']]
    return page


def trim_preprints(body, keep=4):
    page = json.loads(body)
    page['collection'] = [{k: p[k] for k in PREPRINT_KEEP if k in p} for p in page.get('collection', [])[:keep]]
    return page


def record_openfda(today):
    start, end = today - dt.timedelta(days=40), today - dt.timedelta(days=1)
    # openFDA matches an application when any submission matches each term, so most results are only supplements
    # approved in the window: keep two applications with an original approved in it and one without.
    status, body = fetch(openfda_drugs_query(start, end, limit=100))
    assert status == 200, (status, body[:200])
    page = json.loads(body)
    in_window = lambda a: any(s.get('submission_type') == 'ORIG' and s.get('submission_status') == 'AP'
                              and f'{start:%Y%m%d}' <= s.get('submission_status_date', '') <= f'{end:%Y%m%d}'
                              for s in a.get('submissions', []))
    page['results'] = [a for a in page['results'] if in_window(a)][:2] + [a for a in page['results'] if not in_window(a)][:1]
    write('openfda-drugs.json', trim_drugs(json.dumps(page)))
    status, body = fetch(openfda_devices_query(dt.date(today.year - 1, 1, 1), end))
    assert status == 200, (status, body[:200])
    write('openfda-devices.json', trim_devices(body))
    status, body = fetch(openfda_labels_query(OPENFDA_LABELS))
    assert status == 200, (status, body[:200])
    write('openfda-labels.json', trim_labels(body))
    status, body = fetch(openfda_devices_query(dt.date(2001, 1, 1), dt.date(2001, 1, 1)))
    assert status == 404, (status, body[:200])
    write('openfda-not-found.json', json.loads(body))


def record_preprints(today):
    day = today - dt.timedelta(days=4)
    for server in ['biorxiv', 'medrxiv']:
        status, body = fetch(f'{BIORXIV}/{server}/{day}/{day}/0/json')
        assert status == 200, (status, body[:200])
        write(f'{server}-page.json', trim_preprints(body))
    status, body = fetch(f'{BIORXIV}/medrxiv/{today + dt.timedelta(days=30)}/{today + dt.timedelta(days=31)}/0/json')
    assert status == 200, (status, body[:200])
    write('preprints-empty.json', json.loads(body))


def trim_sec(body, since, keep=40):
    """The company's identity and industry, and its filings since `since` (at most `keep`, newest first): no address,
    phone, tax number or former names."""
    page = json.loads(body)
    recent = page['filings']['recent']
    rows = [i for i, date in enumerate(recent['filingDate']) if date >= since][:keep]
    trimmed = {k: page[k] for k in SEC_KEEP if k in page}
    trimmed['filings'] = {'recent': {k: [recent[k][i] for i in rows] for k in SEC_FILING_KEEP}, 'files': []}
    return trimmed


def record_sec(today):
    agent = os.environ.get('SEC_USER_AGENT')
    if not agent or '@' not in agent:
        raise SystemExit('SEC filings: set SEC_USER_AGENT to a name and contact email ("Example Labs admin@example.org").')
    since = (today - dt.timedelta(days=120)).isoformat()
    for name, cik in SEC_COMPANIES.items():
        status, body = fetch(f'{SEC}/CIK{cik}.json', agent=agent)
        assert status == 200, (status, body[:200])
        write(name, trim_sec(body, since))
    status, body = fetch(f'{SEC}/CIK0000000001.json', agent=agent)
    assert status == 404, (status, body[:200])


def trim_pubmed(body):
    """The articles' identifiers, titles, journals, dates, publication types and data bank links: no abstracts,
    authors, affiliations or references. Keeps the declaration and DOCTYPE the service sends."""
    text = body.decode('utf-8')
    head = text[:text.index('<PubmedArticleSet')]
    root = ET.fromstring(body)
    for article in root.iter('PubmedArticle'):
        for parent in article.iter():
            for child in list(parent):
                if child.tag in PUBMED_DROP:
                    parent.remove(child)
    return head + ET.tostring(root, encoding='unicode') + '\n'


def record_pubmed():
    tool = {'tool': 'biostox'}
    term = ' OR '.join(f'{nct}[si]' for nct in PUBMED_STUDIES)
    status, body = fetch(f'{PUBMED}/esearch.fcgi', form={'db': 'pubmed', 'term': term, 'retmode': 'json', 'retmax': '1000', **tool})
    assert status == 200, (status, body[:200])
    search = json.loads(body)
    write('pubmed-esearch.json', search)
    ids = search['esearchresult']['idlist']
    for n, start in enumerate(range(0, len(ids), PUBMED_CHUNK), 1):
        status, body = fetch(f'{PUBMED}/efetch.fcgi',
                             form={'db': 'pubmed', 'id': ','.join(ids[start:start + PUBMED_CHUNK]), 'retmode': 'xml', **tool})
        assert status == 200, (status, body[:200])
        write(f'pubmed-efetch-{n}.xml', trim_pubmed(body))


def main(since, horizon, only):
    OUT.mkdir(parents=True, exist_ok=True)
    today = dt.date.today()
    if only in (None, 'openfda'):
        record_openfda(today)
    if only in (None, 'preprints'):
        record_preprints(today)
    if only == 'sec' or (only is None and os.environ.get('SEC_USER_AGENT')):
        record_sec(today)
    if only in (None, 'pubmed'):
        record_pubmed()
    if only in (None, 'studies'):
        record_studies(since, horizon)
    if only in (None, 'awards'):
        record_awards(horizon)
    if only in (None, 'feeds'):
        record_feeds()


def record_studies(since, horizon):
    status, body = fetch(ctgov_query(since, horizon))
    assert status == 200, (status, body[:200])
    write('ctgov-page.json', trim_studies(body))
    status, body = fetch(ctgov_query('2020-01-01', '2020-01-01', **{'filter.ids': 'NCT07911553'}))
    assert status == 200, (status, body[:200])
    write('ctgov-seed-study.json', trim_studies(body, keep=1))
    # A company's study that was stopped: the reason, other names, arms, outcomes and the registry's MeSH terms.
    status, body = fetch(ctgov_query('2020-01-01', '2020-01-01', **{'filter.ids': 'NCT04887831'}))
    assert status == 200, status
    write('ctgov-stopped-study.json', trim_studies(body, keep=1))
    status, body = fetch(ctgov_query('2000-01-01', '2000-01-01', **{'filter.ids': ','.join(CTGOV_RESULTS)}))
    assert status == 200, status
    write('ctgov-results.json', trim_studies(body))
    status, body = fetch(ctgov_query(since, horizon, pageToken='not-a-token'))
    write('ctgov-bad-token.txt', f'{status}\n{body.decode()}\n')


def record_awards(horizon):
    window = {'award_notice_date': {'from_date': horizon, 'to_date': dt.date.today().isoformat()}, 'award_types': ['1']}
    status, body = fetch(NIH, nih_body(window))
    assert status == 200, (status, body[:200])
    write('nih-page.json', trim_nih(body))
    status, body = fetch(NIH, nih_body({'appl_ids': [11444918]}))
    assert status == 200, (status, body[:200])
    write('nih-seed-award.json', trim_nih(body))

    us = lambda iso: dt.date.fromisoformat(iso).strftime('%m/%d/%Y')
    query = {'keyword': '"genome editing" OR RNA OR biosensor', 'dateStart': us(horizon),
             'dateEnd': dt.date.today().strftime('%m/%d/%Y'), 'rpp': 3, 'offset': 0, 'sortKey': 'startDate'}
    status, body = fetch(NSF + '.json?' + urllib.parse.urlencode(query))
    assert status == 200, (status, body[:200])
    write('nsf-page.json', trim_nsf(body))
    status, body = fetch(NSF + '.json?' + urllib.parse.urlencode({'id': '2702004'}))
    assert status == 200, (status, body[:200])
    write('nsf-seed-award.json', trim_nsf(body, keep=1))
    status, body = fetch(NSF + '.json?' + urllib.parse.urlencode({**query, 'sortKey': 'date'}))
    write('nsf-error.json', json.loads(body))


def record_feeds():
    for name, url in FEEDS.items():
        status, body = fetch(url)
        assert status == 200, (url, status)
        text = body.decode('utf-8')
        head, _, rest = text.partition('<item>')
        items = ['<item>' + part for part in rest.split('<item>')]
        kept = items[:3]
        tail = kept[-1].split('</item>')[0] + '</item>\n  </channel>\n</rss>\n'
        write(name, head + ''.join(kept[:-1]) + tail)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    today = dt.date.today()
    parser.add_argument('--since', default=(today - dt.timedelta(days=3)).isoformat())
    parser.add_argument('--horizon', default=(today - dt.timedelta(days=90)).isoformat())
    parser.add_argument('--only', choices=['studies', 'awards', 'feeds', 'openfda', 'preprints', 'sec', 'pubmed'])
    args = parser.parse_args()
    main(args.since, args.horizon, args.only)

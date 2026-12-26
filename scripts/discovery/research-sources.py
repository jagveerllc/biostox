#!/usr/bin/env python3
"""Manual, bounded official-API research capture; no application acquisition activation.

Only allowlisted factual fields survive capture. Abstracts, narratives, investigator/contact
details and full API payloads are not retained. Running again writes a new research capture;
it does not change the reviewed application package. See build-corpus.py for offline replay.
"""
import datetime as dt
import argparse
import hashlib
import json
from pathlib import Path
import time
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'catalog/discovery/research/api-facts.json'
QUERIES = {
    'nsf': ['fermentation', 'biomanufacturing', 'biofuel', 'synthetic biology',
            'biosensor', 'bioremediation', 'soil microbiome', 'wastewater',
            'aquaculture', 'crop genome', 'food safety', 'cultured meat',
            'plant microbiome', 'genome editing', 'protein engineering', 'RNA'],
    'nih': ['mitochondria', 'membrane', 'RNA', 'genome editing', 'protein trafficking',
            'brain', 'heart', 'kidney', 'liver', 'pancreas'],
    'ctg': ['gene therapy', 'RNA', 'CRISPR', 'cell therapy', 'brain cancer',
            'heart failure', 'liver disease', 'kidney disease', 'skin disease', 'lung cancer'],
    'ctgIndustry': ['gene therapy', 'RNA', 'cell therapy', 'monoclonal antibody'],
}

def fetch(url, payload=None):
    request = urllib.request.Request(url, data=None if payload is None else json.dumps(payload).encode(),
        headers={'User-Agent': 'Biostox-research/1.0 (bounded public metadata research)',
                 **({'Content-Type': 'application/json'} if payload else {})})
    with urllib.request.urlopen(request, timeout=60) as response:
        raw = response.read()
    return json.loads(raw), hashlib.sha256(raw).hexdigest()

def select(data, fields):
    return {field: data[field] for field in fields if field in data}

def capture(providers=None):
    output = json.loads(OUT.read_text()) if providers and OUT.exists() else {'retrievedAt': dt.datetime.now(dt.timezone.utc).isoformat(), 'batches': [], 'failures': []}
    if providers:
        output['batches'] = [b for b in output['batches'] if b['provider'] not in providers]
    for provider, queries in QUERIES.items():
        if providers and provider not in providers:
            continue
        for query in queries:
            if provider == 'nsf':
                url = 'https://api.nsf.gov/services/v1/awards.json?' + urllib.parse.urlencode({
                    'keyword': f'"{query}"' if ' ' in query else query,
                    'rpp': 25, 'offset': 1, 'sortKey': 'startDate'})
                payload = None
            elif provider == 'nih':
                url = 'https://api.reporter.nih.gov/v2/projects/search'
                payload = {'criteria': {'fiscal_years': [2025, 2026],
                    'advanced_text_search': {'operator': 'and', 'search_field': 'projecttitle', 'search_text': query}},
                    'limit': 35, 'include_fields': ['ApplId', 'FiscalYear', 'ProjectNum', 'CoreProjectNum',
                    'ProjectTitle', 'Organization', 'AwardNoticeDate', 'ProjectStartDate', 'ProjectDetailUrl']}
            else:
                url = 'https://clinicaltrials.gov/api/v2/studies?' + urllib.parse.urlencode({
                    'query.term': query, 'pageSize': 25, 'format': 'json',
                    'sort': 'StudyFirstPostDate:desc', 'filter.advanced': 'AREA[StudyType]INTERVENTIONAL' +
                    (' AND AREA[LeadSponsorClass]INDUSTRY' if provider == 'ctgIndustry' else '')})
                payload = None
            try:
                data, digest = fetch(url, payload)
                if provider == 'nsf':
                    records = [select(r, ['id', 'title', 'date', 'startDate', 'awardeeName', 'awardeeCity',
                        'awardeeStateCode', 'awardeeCountryCode', 'perfCity', 'perfStateCode', 'perfCountryCode',
                        'program', 'fundProgramName']) for r in data['response']['award']]
                elif provider == 'nih':
                    records = []
                    for r in data['results']:
                        row = select(r, ['appl_id', 'fiscal_year', 'project_num', 'core_project_num', 'project_title',
                            'project_start_date', 'award_notice_date', 'project_detail_url'])
                        row['organization'] = select(r['organization'], ['org_name', 'org_city', 'org_state', 'org_country'])
                        records.append(row)
                else:
                    records = []
                    for study in data['studies']:
                        p = study['protocolSection']
                        records.append({
                            'identification': select(p['identificationModule'], ['nctId', 'briefTitle']),
                            'status': select(p['statusModule'], ['overallStatus', 'studyFirstPostDateStruct', 'lastUpdatePostDateStruct']),
                            'sponsor': p.get('sponsorCollaboratorsModule', {}).get('leadSponsor', {}),
                            'conditions': p.get('conditionsModule', {}).get('conditions', []),
                            'design': select(p.get('designModule', {}), ['studyType', 'phases']),
                            'interventions': [select(i, ['type', 'name']) for i in p.get('armsInterventionsModule', {}).get('interventions', [])],
                            'locations': [select(loc, ['facility', 'city', 'state', 'country', 'geoPoint']) for loc in p.get('contactsLocationsModule', {}).get('locations', [])],
                        })
                output['batches'].append({'provider': provider, 'query': query, 'url': url,
                    'requestBody': payload, 'responseSha256': digest,
                    'retrievedAt': dt.datetime.now(dt.timezone.utc).isoformat(), 'records': records})
                print(provider, query, len(records), flush=True)
            except Exception as error:
                output['failures'].append({'provider': provider, 'query': query, 'url': url, 'error': str(error)})
                print('FAILED', provider, query, str(error), flush=True)
            OUT.write_text(json.dumps(output, indent=2, ensure_ascii=False) + '\n')
            time.sleep(1.1)

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--provider', action='append', choices=list(QUERIES))
    capture(parser.parse_args().provider)

#!/usr/bin/env python3
"""Deterministic integrity and provenance checks for the packaged discovery corpus."""
import collections
import hashlib
import importlib.util
import json
import math
from pathlib import Path
import re
from urllib.parse import urlsplit

ROOT=Path(__file__).resolve().parents[2]
BASE=ROOT/'catalog/discovery'
spec=importlib.util.spec_from_file_location('build_corpus',Path(__file__).with_name('build-corpus.py'))
builder=importlib.util.module_from_spec(spec);spec.loader.exec_module(builder)

def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def valid_date(value):
    assert builder.parse_date(value)==value, value
def text(value,maxlen):assert isinstance(value,str) and 0<len(value)<=maxlen, str(value)[:100]
def url(value):
    p=urlsplit(value);assert p.scheme=='https' and p.hostname and '.' in p.hostname and not p.username

def validate():
    c=json.loads((BASE/'collection.json').read_text());p=json.loads((BASE/'policy.json').read_text())
    assert sha(BASE/'collection.json')==p['collectionHash']
    assert c['dataset']['revision']==p['revision'] and c['dataset']['id']==p['datasetId']
    assert 350<=len(c['items'])<=1000
    ids=[i['id'] for i in c['items']];assert len(ids)==len(set(ids))
    structures={s['id'] for s in c['structures']};assert len(structures)==len(c['structures'])==39
    app_spec=importlib.util.spec_from_file_location('applications',Path(__file__).with_name('enrich-industry-consumer.py'))
    apps=importlib.util.module_from_spec(app_spec);app_spec.loader.exec_module(apps)
    packet=json.loads(apps.PACKET.read_text())
    application_ids={s['id'] for s in packet['structures']}
    new_ids={a['id'] for a in packet['announcements']}
    grants={(s['url'],s['contentHash']) for s in p['sources']};assert len(grants)==len(p['sources'])
    domain_counts=collections.Counter();mapped=0
    for item in c['items']:
        assert re.fullmatch('[a-z0-9][a-z0-9-]{0,119}',item['id'])
        assert item['kind'] in ['Announcement','ResearchAward','ClinicalStudy']
        text(item['title'],500);text(item['summary'],3000);valid_date(item['date'])
        assert item['date']<=c['dataset']['asOf']
        assert set(item['domains'])<=set(builder.DOMAIN_RULES) and item['domains']
        domain_counts.update(item['domains'])
        source=item['source'];url(source['url']);text(source['license'],1000)
        path=BASE/source['snapshotPath'];assert sha(path)==source['contentHash'] and path.stat().st_size<1_000_000
        assert (source['url'],source['contentHash']) in grants
        snapshot=json.loads(path.read_text())
        assert snapshot['sourceUrl']==source['url']
        assert snapshot['geography']==item['geography']
        assert snapshot['associationBasis']==item['associations']
        expected=apps.expected_links(item,packet)
        actual=[a for a in item['associations'] if a['structureId'] in application_ids or item['id'] in new_ids]
        assert actual==expected, item['id']
        if expected:
            assert snapshot['applicationReview']['sha256']==sha(apps.PACKET)
        assert len(item['associations'])<=30 and len(item['subjects'])<=30 and len(item['geography'])<=250
        for association in item['associations']:
            assert association['structureId'] in structures
            for key,limit in [('role',200),('context',1000),('explanation',2000),('locator',1000)]:text(association[key],limit)
            if item['id'].startswith(('nsf-','nih-','ctg-')) and association['structureId'] not in application_ids:
                assert re.search(builder.STRUCTURE_RULES[association['structureId']],item['title'],re.I)
                assert association['role'] in ['Research topic','Study topic']
        for geo in item['geography']:
            assert math.isfinite(geo['latitude']) and -90<=geo['latitude']<=90
            assert math.isfinite(geo['longitude']) and -180<=geo['longitude']<=180
            for key,limit in [('label',500),('role',200),('context',1000),('locator',1000)]:text(geo[key],limit)
        mapped+=bool(item['geography'])
        if item['id'].startswith(('nsf-','nih-','ctg-')):
            facts=snapshot['facts']
            serialized=json.dumps(facts)
            for forbidden in ['abstractText','abstract_text','briefSummary','detailedDescription','piEmail','pi_names','principal_investigators','contacts','phone','email']:
                assert not re.search(r'"'+forbidden+r'"\s*:',serialized), forbidden
            if item['id'].startswith('ctg-'):
                assert source['url'].endswith(facts['identification']['nctId'])
                assert item['date']==facts['status']['studyFirstPostDateStruct']['date']
                coordinate_set={(loc['geoPoint']['lat'],loc['geoPoint']['lon']) for loc in facts['locations'] if 'geoPoint' in loc}
                assert coordinate_set=={(g['latitude'],g['longitude']) for g in item['geography']}
            elif item['id'].startswith('nih-'):
                assert item['date']==facts['award_notice_date'][:10]
                assert source['url']==facts['project_detail_url']
            else:
                assert source['url'].endswith(facts['id'])
                assert item['date']==builder.parse_date(facts['date'])
            if not item['id'].startswith('ctg-'):
                assert len(snapshot['geographySources'])==len(item['geography'])
                for g,s in zip(item['geography'],snapshot['geographySources']):
                    assert g['latitude']==float(s['INTPTLAT']) and g['longitude']==float(s['INTPTLONG'])
                    assert s['sourceUrl']==builder.GAZ_URL
    assert set(domain_counts)==set(builder.DOMAIN_RULES)
    identity_path=ROOT/'catalog/research/market-identities.json'
    if identity_path.exists():
        market_spec=importlib.util.spec_from_file_location('market_enrichment',Path(__file__).with_name('enrich-market-companies.py'))
        market=importlib.util.module_from_spec(market_spec);market_spec.loader.exec_module(market)
        identities=json.loads(identity_path.read_text())
        expected,proofs=market.expected_mappings(c,identities,lambda path:json.loads((BASE/path).read_text()))
        for item in c['items']:
            actual=item.get('publicCompanies',[])
            assert actual==expected.get(item['id'],[]),item['id']
            snapshot=json.loads((BASE/item['source']['snapshotPath']).read_text())
            assert snapshot.get('publicCompanies',[])==actual
            if actual:
                assert snapshot['publicCompanyEvidence']==proofs[item['id']]
                assert snapshot['publicCompanyIdentityReview']['sha256']==sha(identity_path)
                for company in actual:
                    assert set(company)=={'symbol','exchange','name','role','sourceUrl','locator'}
                    url(company['sourceUrl']);text(company['name'],500);text(company['role'],200);text(company['locator'],1000)
        print(f'Validated {len(expected)} item–issuer mappings against the exact identity review and source sponsor facts.')
    assert all(any(a['structureId']==id for item in c['items'] for a in item['associations']) for id in application_ids)
    print(f'Validated {len(ids)} records, {len(grants)} exact source hashes, {len(structures)} structures, {mapped} mapped records and all eight domains.')
    print('Collection SHA256:',sha(BASE/'collection.json'))
    print('Policy SHA256:',sha(BASE/'policy.json'))

if __name__=='__main__':validate()

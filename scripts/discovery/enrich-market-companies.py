#!/usr/bin/env python3
"""Apply only reviewed item–issuer relations, offline, then re-pin the package.

No fuzzy matching, ticker discovery, live quotes, or general alias-based promotion occurs.
Clinical evidence must agree with both the source sponsor and its Organization subject.
"""
import collections
import hashlib
import json
from pathlib import Path
import re
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[2]
BASE = ROOT / 'catalog/discovery'
IDENTITIES = ROOT / 'catalog/research/market-identities.json'
REVIEW_ADDENDUM = (' Public-company links retain only reviewed factual issuer identifiers and explicit item relationships from catalog/research/market-identities.json. Exact clinical sponsor identity is checked; subsidiary/partner roles keep their separate primary evidence. No issuer articles, filings, prices, logos or investment claims are republished.')

def write(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + '\n')

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def https(value):
    parsed = urlsplit(value)
    assert parsed.scheme == 'https' and parsed.hostname and '.' in parsed.hostname and not parsed.username, value

def expected_mappings(collection, identities, read_snapshot):
    """Return reviewed DTOs and retained proof chains; fail closed on identity drift."""
    items = {item['id']: item for item in collection['items']}
    assert len(items) == len(collection['items'])
    mappings = collections.defaultdict(list)
    proofs = collections.defaultdict(list)
    symbols = set()
    aliases = set()
    for issuer in identities['issuers']:
        assert re.fullmatch(r'[A-Z][A-Z0-9.-]{0,14}', issuer['symbol'])
        assert issuer['symbol'] not in symbols
        symbols.add(issuer['symbol'])
        assert issuer['exchange'] in ['Nasdaq', 'NYSE']
        assert issuer['listingSource']['locator'] and issuer['identityLocator']
        https(issuer['identitySourceUrl'])
        https(issuer['listingSource']['url'])
        for alias in issuer['aliases']:
            assert alias and alias not in aliases, alias
            aliases.add(alias)
        for evidence in issuer['itemEvidence']:
            assert evidence['itemId'] in items, evidence['itemId']
            item = items[evidence['itemId']]
            snapshot = read_snapshot(item['source']['snapshotPath'])
            https(evidence['sourceUrl'])
            assert evidence['locator'] and evidence['role']
            if item['id'].startswith('ctg-'):
                assert item['kind'] == 'ClinicalStudy'
                sponsor = snapshot['facts']['sponsor']['name']
                assert sponsor == evidence.get('sourceOrganization'), (item['id'], sponsor)
                assert sponsor in issuer['aliases'], (item['id'], sponsor, issuer['symbol'])
                assert any(subject['kind'] == 'Organization' and subject['relation'] == 'Lead sponsor'
                           and subject['label'] == sponsor for subject in item['subjects'])
                assert evidence['sourceUrl'] == item['source']['url']
                if evidence['role'] == 'Parent of lead sponsor':
                    assert any(sponsor in proof['aliases'] for proof in issuer['aliasEvidence']), item['id']
                else:
                    assert evidence['role'] == 'Lead sponsor'
            else:
                # Non-study links need their explicit, individually reviewed item evidence.
                assert item['kind'] == 'Announcement' and item['id'].startswith(('fda-', 'doe-', 'epa-'))
            assert not any(m['symbol'] == issuer['symbol'] for m in mappings[item['id']])
            mappings[item['id']].append({key: issuer[key] for key in ['symbol', 'exchange', 'name']} |
                {key: evidence[key] for key in ['role', 'sourceUrl', 'locator']})
            proofs[item['id']].append({
                'symbol': issuer['symbol'], 'exchange': issuer['exchange'], 'name': issuer['name'],
                'cik': issuer['cik'], 'reviewedAt': identities['reviewedAt'],
                'identitySourceUrl': issuer['identitySourceUrl'], 'identityLocator': issuer['identityLocator'],
                'identityNote': issuer['identityNote'], 'listingSource': issuer['listingSource'],
                'aliasEvidence': issuer['aliasEvidence'], 'itemEvidence': evidence,
            })
    return dict(mappings), dict(proofs)

def enrich():
    collection = json.loads((BASE / 'collection.json').read_text())
    policy = json.loads((BASE / 'policy.json').read_text())
    identities = json.loads(IDENTITIES.read_text())
    snapshots = {i['source']['snapshotPath']: json.loads((BASE / i['source']['snapshotPath']).read_text()) for i in collection['items']}
    mappings, proofs = expected_mappings(collection, identities, snapshots.__getitem__)
    reviews = {(p['url'], p['contentHash']): p for p in policy['sources']}
    for item in collection['items']:
        source = item['source']
        snapshot = snapshots[source['snapshotPath']]
        review = reviews[(source['url'], source['contentHash'])]
        company_links = mappings.get(item['id'])
        if company_links:
            item['publicCompanies'] = company_links
            snapshot['publicCompanies'] = company_links
            snapshot['publicCompanyEvidence'] = proofs[item['id']]
            snapshot['publicCompanyIdentityReview'] = {
                'path': 'catalog/research/market-identities.json', 'sha256': sha(IDENTITIES),
                'reviewedAt': identities['reviewedAt'],
                'scope': 'Explicit reviewed item relations; exact clinical lead sponsor aliases only. No general entity resolution or price information.',
            }
            if REVIEW_ADDENDUM not in review['reviewBasis']:
                review['reviewBasis'] += REVIEW_ADDENDUM
        else:
            item.pop('publicCompanies', None)
            for key in ['publicCompanies', 'publicCompanyEvidence', 'publicCompanyIdentityReview']:
                snapshot.pop(key, None)
            review['reviewBasis'] = review['reviewBasis'].replace(REVIEW_ADDENDUM, '')
        write(BASE / source['snapshotPath'], snapshot)
        source['contentHash'] = sha(BASE / source['snapshotPath'])
        review['contentHash'] = source['contentHash']
    write(BASE / 'collection.json', collection)
    policy['collectionHash'] = sha(BASE / 'collection.json')
    if REVIEW_ADDENDUM not in policy['scope']:
        policy['scope'] += REVIEW_ADDENDUM
    write(BASE / 'policy.json', policy)
    counts = {
        'reviewedAt': identities['reviewedAt'], 'identityReviewSha256': sha(IDENTITIES),
        'issuerCount': len({m['symbol'] for rows in mappings.values() for m in rows}),
        'mappedItemCount': len(mappings), 'relationCount': sum(map(len, mappings.values())),
        'clinicalStudyCount': sum(item_id.startswith('ctg-') for item_id in mappings),
        'announcementCount': sum(not item_id.startswith('ctg-') for item_id in mappings),
        'bySymbol': dict(sorted(collections.Counter(m['symbol'] for rows in mappings.values() for m in rows).items())),
        'unmappedItemCount': len(collection['items']) - len(mappings),
        'collectionSha256': sha(BASE / 'collection.json'), 'policySha256': sha(BASE / 'policy.json'),
    }
    write(BASE / 'research/market-mapping-report.json', counts)
    report_path = BASE / 'research/report.json'
    if report_path.exists():
        report = json.loads(report_path.read_text())
        report['collectionSha256'] = counts['collectionSha256']
        report['policySha256'] = counts['policySha256']
        report['publicCompanyMappedItems'] = counts['mappedItemCount']
        report['publicCompanyRelations'] = counts['relationCount']
        report['publicCompanyIssuers'] = counts['issuerCount']
        write(report_path, report)
    print(f'Mapped {counts["mappedItemCount"]} items to {counts["issuerCount"]} reviewed issuers through {counts["relationCount"]} explicit relations.')
    return counts

if __name__ == '__main__':
    enrich()

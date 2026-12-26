#!/usr/bin/env python3
"""Replay individually reviewed Ecosystem, Industry, Consumer and Laboratory application links.

No network, fuzzy classification, geographic guessing, or issuer inference.
Existing mappings are retained; new application links require a pinned source title.
"""
import collections
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BASE = ROOT / 'catalog/discovery'
PACKET = BASE / 'research/industry-consumer-facts.json'
LICENSE = ('Selected factual names, dates, product categories and independently authored summaries only. '
           'Original corporate announcements, trademarks and media retain their owners’ rights; '
           'no article prose, photographs, contact details or performance tables are redistributed.')
REVIEW = (' Exact factual extraction and Biostox-authored text reviewed for the Ecosystem/Industry/Consumer/Laboratory '
          'application indexes. Only individually named source applications are mapped. This does not '
          'license the original corporate announcement or endorse supplier performance claims. '
          'Factual information and titles are not protected by copyright: '
          'https://www.copyright.gov/history/copyright-exhibit/lifecycle/.')
LEGACY_REVIEW = REVIEW.replace('Ecosystem/', '')
OLDER_REVIEW = LEGACY_REVIEW.replace('/Laboratory', '')


def write(path, data):
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + '\n')


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def expected_links(item, packet):
    links = []
    for row in packet['existingAssociations']:
        if row['itemId'] != item['id']:
            continue
        assert item['source']['title'] == row['sourceTitle'], item['id']
        links.append({key: row[key] for key in ['structureId', 'context', 'explanation', 'locator']} |
                     {'role': 'Reviewed application topic'})
    for row in packet['announcements']:
        if row['id'] != item['id']:
            continue
        assert item['source']['title'] == row['sourceTitle'], item['id']
        links.extend({'structureId': target, 'role': 'Supplier-reported application',
                      'context': 'Dated company announcement; application and process are source-reported. No independent performance or current availability finding is implied.',
                      'explanation': explanation, 'locator': row['locator']}
                     for target, explanation in row['targets'].items())
    return links


def enrich():
    packet = json.loads(PACKET.read_text())
    collection = json.loads((BASE / 'collection.json').read_text())
    policy = json.loads((BASE / 'policy.json').read_text())
    reviews = {(s['url'], s['contentHash']): s for s in policy['sources']}
    items = {item['id']: item for item in collection['items']}
    new_ids = {row['id'] for row in packet['announcements']}
    new_structures = {s['id'] for s in packet['structures']}
    for row in packet['announcements']:
        item = {'id': row['id'], 'kind': 'Announcement', 'title': row['title'],
                'date': row['date'], 'summary': row['summary'], 'domains': row['domains'],
                'source': {'url': row['url'], 'title': row['sourceTitle'], 'publisher': row['publisher'],
                           'publishedAt': row['date'], 'retrievedAt': row.get('retrievedAt', packet['retrievedAt']),
                           'contentHash': '', 'snapshotPath': f'sources/{row["id"]}.json', 'license': LICENSE},
                'evidence': {'text': row['summary'], 'kind': 'EditorialSummary', 'locator': row['locator']},
                'associations': [], 'geography': [],
                'subjects': [{'id': 'organization-' + hashlib.sha256(name.encode()).hexdigest()[:16],
                              'label': name, 'kind': 'Organization', 'relation': 'Named in announcement'}
                             for name in row['organizations']] +
                            [{'id': 'product-' + hashlib.sha256(name.encode()).hexdigest()[:16],
                              'label': name, 'kind': 'Product', 'relation': 'Announced product or material'}
                             for name in row['products']]}
        item['associations'] = expected_links(item, packet)
        snapshot = {'captureFormat': 'biostox-factual-announcement-extraction-v1',
                    'sourceUrl': row['url'], 'sourceTitle': row['sourceTitle'], 'publisher': row['publisher'],
                    'publishedAt': row['date'], 'retrievedAt': row.get('retrievedAt', packet['retrievedAt']),
                    'captureNote': packet['captureMethod'], 'facts': row['facts'],
                    'editorialSummary': row['summary'], 'associationBasis': item['associations'], 'geography': [],
                    'geographyNote': 'Place names in the announcement are retained as facts where supplied; no verified coordinate binding was added.',
                    'applicationReview': {'path': str(PACKET.relative_to(ROOT)), 'sha256': sha(PACKET)}}
        path = BASE / item['source']['snapshotPath']
        write(path, snapshot)
        item['source']['contentHash'] = sha(path)
        items[item['id']] = item
        reviews[(row['url'], item['source']['contentHash'])] = {
            'url': row['url'], 'contentHash': item['source']['contentHash'],
            'retention': True, 'display': True, 'commercialUse': True,
            'reviewBasis': 'Package review ' + packet['retrievedAt'][:10] + '.' + REVIEW}
    updated_reviews = []
    for item in items.values():
        source = item['source']
        review = reviews[(source['url'], source['contentHash'])]
        review['reviewBasis'] = review['reviewBasis'].replace(LEGACY_REVIEW, '').replace(OLDER_REVIEW, '')
        if item['id'] not in new_ids:
            links = expected_links(item, packet)
            old = [a for a in item['associations'] if a['structureId'] not in new_structures]
            if links or len(old) != len(item['associations']):
                item['associations'] = old + links
                path = BASE / source['snapshotPath']
                snapshot = json.loads(path.read_text())
                snapshot['associationBasis'] = item['associations']
                snapshot['applicationReview'] = {'path': str(PACKET.relative_to(ROOT)), 'sha256': sha(PACKET)}
                write(path, snapshot)
                source['contentHash'] = sha(path)
                review['contentHash'] = source['contentHash']
                if REVIEW not in review['reviewBasis']:
                    review['reviewBasis'] += REVIEW
        updated_reviews.append(review)
    collection['items'] = sorted(items.values(), key=lambda i: (i['date'], i['id']), reverse=True)
    collection['structures'] = [s for s in collection['structures'] if s['id'] not in new_structures] + packet['structures']
    collection['dataset'].update({'revision': packet['revision'], 'asOf': packet['retrievedAt'][:10],
        'coverage': f'{len(items)} selected historical source records: 140 ClinicalTrials.gov studies, 273 NIH/NSF awards, 15 agency announcements and {len(new_ids)} company announcements. Agriculture, Climate, Industry, Consumer and Laboratory application links are individually reviewed against retained sources. Supplier announcements are not independent performance findings. The collection is not a live feed or comprehensive index; unsupported locations and applications remain unmapped.'})
    write(BASE / 'collection.json', collection)
    policy.update({'revision': packet['revision'], 'reviewedOn': packet['retrievedAt'][:10],
                   'collectionHash': sha(BASE / 'collection.json'), 'sources': updated_reviews})
    policy['scope'] = policy['scope'].replace(LEGACY_REVIEW, '').replace(OLDER_REVIEW, '')
    if REVIEW not in policy['scope']:
        policy['scope'] += REVIEW
    write(BASE / 'policy.json', policy)
    report = json.loads((BASE / 'research/report.json').read_text())
    report.update({'recordCount': len(items), 'publisherCounts': dict(collections.Counter(i['source']['publisher'] for i in items.values())),
                   'domainCounts': dict(collections.Counter(d for i in items.values() for d in i['domains'])),
                   'structureCounts': dict(collections.Counter(a['structureId'] for i in items.values() for a in i['associations'])),
                   'unmappedGeographicRecords': sum(not i['geography'] for i in items.values()),
                   'unmappedStructureRecords': sum(not i['associations'] for i in items.values()),
                   'collectionSha256': sha(BASE / 'collection.json'), 'policySha256': sha(BASE / 'policy.json')})
    write(BASE / 'research/report.json', report)
    application_report = {'revision': packet['revision'], 'newAnnouncements': len(new_ids), 'recordCount': len(items),
                          'structureCount': len(collection['structures']), 'packetSha256': sha(PACKET),
                          'counts': {id: report['structureCounts'].get(id, 0) for id in sorted(new_structures)},
                          'industryItemCount': sum(any(a['structureId'].startswith('industry-') for a in i['associations']) for i in items.values()),
                          'consumerItemCount': sum(any(a['structureId'].startswith('consumer-') for a in i['associations']) for i in items.values()),
                          'laboratoryItemCount': sum(any(a['structureId'].startswith('lab-') for a in i['associations']) for i in items.values())}
    write(BASE / 'research/industry-consumer-report.json', application_report)
    print(json.dumps(application_report, indent=2))


if __name__ == '__main__':
    enrich()

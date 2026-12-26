#!/usr/bin/env python3
"""Build the separately researched resource catalogs without network requests.

The item identity is shared across catalogs; tags belong to one catalog membership.
Only factual metadata, primary source links and original descriptions are retained.
"""
import argparse
import collections
import hashlib
import json
import re
from datetime import date
from pathlib import Path
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[2]
BASE = ROOT / 'catalog/browse'
SLUG = re.compile(r'[a-z0-9]+(?:-[a-z0-9]+)*')


def encode(value):
    return (json.dumps(value, indent=2, ensure_ascii=False) + '\n').encode()


def text(value, maximum):
    assert isinstance(value, str) and value and value.strip() == value and len(value) <= maximum, value


def slug(value):
    text(value, 120)
    assert SLUG.fullmatch(value), value


def url(value):
    text(value, 2000)
    parsed = urlsplit(value)
    assert parsed.scheme == 'https' and parsed.hostname and not parsed.username and not parsed.password, value


def vocabulary():
    """The tag table (catalog/browse/tags.json): labels for tags that need one, and retired slugs."""
    table = json.loads((BASE / 'tags.json').read_text())
    assert table['schemaVersion'] == 1 and set(table) == {'schemaVersion', 'revision', 'about', 'labels', 'aliases'}
    for tag, label in table['labels'].items():
        slug(tag)
        text(label, 60)
        assert label != tag.replace('-', ' ').capitalize(), f'{tag}: the default label needs no entry'
    for retired, current in table['aliases'].items():
        slug(retired)
        slug(current)
        assert current not in table['aliases'], f'{retired}: {current} is itself retired'
    return table


def build(check=False):
    retired = vocabulary()['aliases']
    directory = json.loads((BASE / 'catalogs.json').read_text())
    assert directory['schemaVersion'] == 1
    reviewed = date.fromisoformat(directory['reviewedOn'])
    ids = set()
    for catalog in directory['catalogs']:
        slug(catalog['id'])
        assert catalog['id'] not in ids
        ids.add(catalog['id'])
        text(catalog['name'], 100)
        text(catalog['description'], 600)
    assert ids == {'ml-models', 'open-source-software', 'commercial-software', 'instruments', 'companies', 'datasets'}
    items = []
    inputs = {}
    for name in ['software-items.json', 'product-items.json']:
        path = BASE / 'research' / name
        inputs[str(path.relative_to(ROOT))] = hashlib.sha256(path.read_bytes()).hexdigest()
        items.extend(json.loads(path.read_text()))
    assert 1 <= len(items) <= 2000
    seen = set()
    counts = collections.Counter()
    tag_counts = {id: collections.Counter() for id in ids}
    for item in items:
        assert set(item) == {'id', 'name', 'description', 'website', 'organization', 'license', 'memberships', 'sources'}
        slug(item['id'])
        assert item['id'] not in seen, 'Duplicate item: ' + item['id']
        seen.add(item['id'])
        text(item['name'], 160)
        text(item['description'], 1600)
        url(item['website'])
        if item['organization'] is not None:
            text(item['organization'], 160)
        if item['license'] is not None:
            text(item['license'], 1200)
        assert 1 <= len(item['memberships']) <= len(ids)
        memberships = set()
        for membership in item['memberships']:
            assert set(membership) == {'catalogId', 'tags'}
            id = membership['catalogId']
            assert id in ids and id not in memberships, item['id']
            memberships.add(id)
            tags = membership['tags']
            assert 1 <= len(tags) <= 12 and len(set(tags)) == len(tags), item['id']
            for tag in tags:
                slug(tag)
                assert tag not in retired, item['id'] + ': ' + tag + ' is retired; use ' + retired.get(tag, '')
            counts[id] += 1
            tag_counts[id].update(tags)
        assert 1 <= len(item['sources']) <= 8
        for source in item['sources']:
            assert set(source) == {'title', 'url', 'accessedOn'}
            text(source['title'], 300)
            url(source['url'])
            assert date.fromisoformat(source['accessedOn']) <= reviewed
        if 'open-source-software' in memberships:
            assert item['license'], 'Open-source entries must state the reviewed code license.'
    assert set(counts) == ids
    directory['items'] = sorted(items, key=lambda item: (item['name'].casefold(), item['id']))
    body = encode(directory)
    report = {'revision': directory['revision'], 'reviewedOn': directory['reviewedOn'],
              'uniqueItems': len(items), 'catalogCounts': dict(sorted(counts.items())),
              'multipleCatalogItems': sum(len(item['memberships']) > 1 for item in items),
              'tagCounts': {id: dict(sorted(tags.items())) for id, tags in sorted(tag_counts.items())},
              'inputHashes': inputs, 'collectionSha256': hashlib.sha256(body).hexdigest()}
    for name, data in [('collection.json', body), ('research/report.json', encode(report))]:
        path = BASE / name
        if check:
            assert path.read_bytes() == data, 'Rebuild stale output: ' + str(path)
        else:
            path.write_bytes(data)
    print(json.dumps({k: v for k, v in report.items() if k not in ['tagCounts', 'inputHashes']}, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--check', action='store_true')
    build(parser.parse_args().check)

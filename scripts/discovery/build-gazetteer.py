#!/usr/bin/env python3
"""Builds catalog/gazetteer/us-places.csv, the city index ingestion places NIH and NSF awardees with.

Input: the U.S. Census Bureau 2025 Gazetteer national places file (public domain),
https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_Gaz_place_national.zip
(sha256 49644173a453469d9bd77fb7a493b027f87567e209edaf2078aac7543ac2ee29, the archive the bundled collection used).
Download it yourself; this script doesn't fetch anything.

Each row is a (state, city key) that names exactly one Census place, with that place's representative point
(INTPTLAT/INTPTLONG). The key is the place name without its legal suffix ("city", "town", "CDP", ...), folded to
lowercase ASCII letters and digits, as scripts/discovery/build-corpus.py matches awardee cities; its reviewed
administrative-name aliases are added. A key that names more than one place is left out, so an ambiguous city stays
unplaced instead of being guessed.

    python3 scripts/discovery/build-gazetteer.py path/to/2025_Gaz_place_national.zip
    python3 scripts/discovery/build-gazetteer.py path/to/2025_Gaz_place_national.zip --check
"""
import argparse
import collections
import csv
import hashlib
import io
from pathlib import Path
import re
import sys
import unicodedata
import zipfile

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'catalog/gazetteer/us-places.csv'
SHA256 = '49644173a453469d9bd77fb7a493b027f87567e209edaf2078aac7543ac2ee29'
SUFFIX = re.compile(r' (city|town|village|borough|CDP|municipality|city and borough|consolidated government|urban county)$')
# Reviewed administrative-name aliases (build-corpus.py CITY_ALIASES): (state, key) -> GEOID.
ALIASES = {
    ('MO', 'saintlouis'): '2965000',
    ('HI', 'honolulu'): '1571550',
    ('GA', 'athens'): '1303440',
    ('GA', 'augusta'): '1304204',
    ('KY', 'lexington'): '2146027',
    ('TN', 'nashville'): '4752006',
    ('PR', 'sanjuan'): '7276770',
}


def norm(value):
    return re.sub('[^a-z0-9]', '', unicodedata.normalize('NFKD', value.lower()).encode('ascii', 'ignore').decode())


def rows(archive_path):
    raw = Path(archive_path).read_bytes()
    digest = hashlib.sha256(raw).hexdigest()
    if digest != SHA256:
        sys.exit(f'unexpected archive sha256 {digest}; expected {SHA256}')
    archive = zipfile.ZipFile(io.BytesIO(raw))
    text = archive.read(archive.namelist()[0]).decode('utf-8')
    reader = csv.DictReader(io.StringIO(text), delimiter='|')
    reader.fieldnames = [name.strip() for name in reader.fieldnames]
    return [{key: (value or '').strip() for key, value in row.items()} for row in reader]


def build(archive_path):
    index = collections.defaultdict(list)
    for row in rows(archive_path):
        name = SUFFIX.sub('', re.sub(r' \(.*\)$', '', row['NAME']))
        key = (row['USPS'], norm(name))
        index[key].append(row)
        for alias, geoid in ALIASES.items():
            if row['GEOID'] == geoid and key != alias:
                index[alias].append(row)
    out = io.StringIO()
    writer = csv.writer(out, lineterminator='\n')
    writer.writerow(['state', 'key', 'geoid', 'name', 'latitude', 'longitude'])
    for (state, key), places in sorted(index.items()):
        if len(places) == 1 and key:
            place = places[0]
            writer.writerow([state, key, place['GEOID'], place['NAME'], place['INTPTLAT'], place['INTPTLONG']])
    return out.getvalue()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('archive')
    parser.add_argument('--check', action='store_true', help='fail if the committed file differs')
    args = parser.parse_args()
    text = build(args.archive)
    if args.check:
        if OUT.read_text() != text:
            sys.exit(f'{OUT.relative_to(ROOT)} is out of date; rebuild it')
        print(f'{OUT.relative_to(ROOT)} is up to date')
        return
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(text)
    print(f'wrote {OUT.relative_to(ROOT)}: {text.count(chr(10)) - 1} places')


if __name__ == '__main__':
    main()

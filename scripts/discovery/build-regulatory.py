#!/usr/bin/env python3
"""Build the dated public FDA supplement. No requests during app builds or browsing.

Obtain the Orange Book ZIP and a Purple Book monthly CSV from the FDA pages
below. Pass the original local files with --orange and --purple. Use --check
to compare against this release. Dates before 2022 are outside this extract.
"""
import argparse
import csv
from collections import defaultdict
from datetime import date, datetime
from hashlib import sha256
import io
import json
from pathlib import Path
import re
import unicodedata
import zipfile

ROOT = Path(__file__).resolve().parents[2] / 'catalog' / 'research'
ORANGE = 'https://www.fda.gov/drugs/drug-approvals-and-databases/orange-book-data-files'
PURPLE = 'https://purplebooksearch.fda.gov/downloads'
SINCE = '2022-01-01'


def normalize(text):
    return ' '.join(unicodedata.normalize('NFKC', text).lower().split()).rstrip('.,')


def aliases(directory):
    by_name = defaultdict(set)
    for entry in directory['issuers']:
        for alias in entry['aliases']:
            by_name[normalize(alias)].add((entry['symbol'], entry.get('cik')))
    return {key: next(iter(group)) for key, group in by_name.items() if len(group) == 1 and next(iter(group))[1]}


def day(text):
    for fmt in ('%b %d, %Y', '%B %d, %Y'):
        try:
            return datetime.strptime(text.strip(), fmt).date().isoformat()
        except ValueError:
            continue
    return None


def build(directory, orange_zip, purple_csv):
    names = aliases(directory)
    events = defaultdict(set)

    def add(applicant, name, app, number, kind, value, detail):
        when = day(value)
        owner = names.get(normalize(applicant))
        if not owner or not when or when < SINCE or not name or not re.fullmatch(r'\d{3}', number):
            return
        events[(*owner, when, app, kind, name.strip(), applicant.strip(), detail)].add(number)

    with zipfile.ZipFile(orange_zip) as book:
        def rows(source):
            info = book.getinfo(source + '.txt')
            if info.file_size > 32 * 1024 * 1024:
                raise ValueError('Unexpected FDA file size')
            return csv.DictReader(io.StringIO(book.read(info).decode('cp1252')), delimiter='~')

        def product(r):
            return (r['Appl_Type'], r['Appl_No'], r['Product_No'])

        orange_date = date(*book.getinfo('products.txt').date_time[:3]).isoformat()
        products = {}
        for r in rows('products'):
            if r['Appl_Type'] != 'N' or r['Type'] not in {'RX', 'OTC'} or not re.fullmatch(r'\d{6}', r['Appl_No']):
                continue
            key = product(r)
            if key in products:
                raise ValueError(f'Ambiguous FDA product {key}')
            products[key] = (r['Applicant_Full_Name'], r['Trade_Name'], 'NDA ' + r['Appl_No'], r['Product_No'])
            add(*products[key], 'Product approval', r['Approval_Date'], '')
        for r in rows('exclusivity'):
            if product(r) in products:
                add(*products[product(r)], 'Exclusivity expiry', r['Exclusivity_Date'], r['Exclusivity_Code'])
        for r in rows('patent'):
            if product(r) in products:
                detail = 'Patent ' + r['Patent_No']
                if r['Patent_Use_Code']:
                    detail += ' · ' + r['Patent_Use_Code']
                if r['Delist_Flag'] == 'Y':
                    detail += ' · Delisting requested'
                add(*products[product(r)], 'Listed patent expiry', r['Patent_Expire_Date_Text'], detail)

    purple = list(csv.reader(io.StringIO(purple_csv.read_text(encoding='cp1252'))))
    purple_month = datetime.strptime(purple[0][0].split(' - ')[-1], '%B %Y').strftime('%Y-%m')
    # The first section lists the monthly changes and repeats products. Read the full listing only.
    _, base = [i for i, row in enumerate(purple) if row[:2] == ['N/R/U', 'Applicant']]
    for row in purple[base + 1:]:
        if not row or not any(row):
            continue
        r = {k: value.strip() for k, value in zip(purple[base], row, strict=True)}
        if r['Licensure'] != 'Licensed' or not re.fullmatch(r'\d{6}', r['BLA Number']):
            continue
        identity = (r['Applicant'], r['Proprietary Name'] or r['Proper Name'], 'BLA ' + r['BLA Number'], r['Product Number'])
        if r['Submission Type'] == 'Original':
            add(*identity, 'Biologic approval', r['Approval Date'], r['License Type'])
        for column, kind in [
            ('Exclusivity Expiration Date', 'Exclusivity expiry'),
            ('First Interchangeable Exclusivity Exp. Date', 'Interchangeable exclusivity expiry'),
            ('Ref. Product Exclusivity Exp. Date', 'Reference exclusivity expiry'),
            ('Orphan Exclusivity Exp. Date', 'Orphan exclusivity expiry'),
        ]:
            add(*identity, kind, r[column], r['License Type'])

    by_cik = defaultdict(list)
    for (_, cik, when, app, kind, name, applicant, detail), ids in sorted(events.items()):
        by_cik[cik].append(dict(date=when, application=app, products=sorted(ids), name=name, applicant=applicant,
                                kind=kind, detail=detail))
    if not any(e['application'].startswith('NDA') for series in by_cik.values() for e in series) or not any(
            e['application'].startswith('BLA') for series in by_cik.values() for e in series):
        raise ValueError('Expected records from both FDA books')
    return dict(orangeDate=orange_date, purpleMonth=purple_month, since=SINCE,
                orangeSource=ORANGE, purpleSource=PURPLE,
                orangeSha256=sha256(orange_zip.read_bytes()).hexdigest(),
                purpleSha256=sha256(purple_csv.read_bytes()).hexdigest(), byCik=by_cik)


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument('--orange', type=Path, required=True)
    args.add_argument('--purple', type=Path, required=True)
    args.add_argument('--check', action='store_true')
    opts = args.parse_args()
    extract = build(json.loads((ROOT / 'issuer-directory.json').read_text()), opts.orange, opts.purple)
    target = ROOT / 'regulatory.json'
    content = json.dumps(extract, ensure_ascii=False, indent=1) + '\n'
    if opts.check:
        if content != target.read_text(encoding='utf-8'):
            raise SystemExit('Regulatory extract is out of date')
    else:
        target.write_text(content, encoding='utf-8')
    print(len(extract['byCik']), 'matched SEC filers')


if __name__ == '__main__':
    main()

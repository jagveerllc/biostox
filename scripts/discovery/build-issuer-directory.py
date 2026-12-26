#!/usr/bin/env python3
"""Build catalog/research/issuer-directory.json, the issuers Biostox links records to.

The directory joins three inputs, all in catalog/research/:

- market-identities.json: the 28 hand-reviewed issuers of the bundled collection (names, aliases and evidence win);
- sec-listings.json: listed companies from SEC EDGAR, recorded by --refresh-sec (pharmaceutical and biotech SIC
  codes, plus every company the reviewed files name);
- issuer-aliases.json: reviewed exact aliases (registry and openFDA spellings, subsidiaries) and excluded names.

Each SEC company's aliases are its conformed name with and without its legal form ("Jade Biosciences, Inc.",
"Jade Biosciences Inc", "Jade Biosciences"). Biostox matches them exactly against normalized organization names
(NFKC, whitespace collapsed, lower case, trailing '.' and ',' removed); never partially or fuzzily. An alias two
companies share is dropped from both and reported, and an excluded name is never an alias.

Usage:
  build-issuer-directory.py            write the directory from the recorded inputs (offline)
  build-issuer-directory.py --check    exit 1 if the directory isn't what the inputs build (CI)
  build-issuer-directory.py --refresh-sec [--user-agent UA] [--cache DIR]
                                       re-record sec-listings.json from data.sec.gov (network; slow)

SEC asks automated clients to send a User-Agent that names them and gives a contact address
(https://www.sec.gov/os/accessing-edgar-data). The default here is a generic one: pass --user-agent (or set
SEC_USER_AGENT) with your own name and address when you refresh. Requests are paced well under SEC's limit of
10 a second.
"""
import argparse
import datetime
import hashlib
import json
import os
import re
import sys
import time
import unicodedata
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RESEARCH = ROOT / 'catalog' / 'research'
IDENTITIES = RESEARCH / 'market-identities.json'
LISTINGS = RESEARCH / 'sec-listings.json'
ALIASES = RESEARCH / 'issuer-aliases.json'
DIRECTORY = RESEARCH / 'issuer-directory.json'

DEFAULT_USER_AGENT = 'biostox-issuer-directory/1.0 (open-source builder; set --user-agent to name yourself)'
FRAMES_URL = 'https://data.sec.gov/api/xbrl/frames/dei/EntityCommonStockSharesOutstanding/shares/{period}.json'
SUBMISSIONS_URL = 'https://data.sec.gov/submissions/CIK{cik:010d}.json'
EDGAR_COMPANY_URL = 'https://www.sec.gov/cgi-bin/browse-edgar?action=getcompany&CIK={cik}'

# Standard Industrial Classification codes of the companies the directory lists: medicinal chemicals (2833),
# pharmaceutical preparations (2834), in vitro and in vivo diagnostics (2835), biological products (2836), commercial
# physical and biological research (8731), laboratory analytical instruments (3826) and medical laboratories (8071).
SIC_CODES = {'2833', '2834', '2835', '2836', '8731', '3826', '8071'}

# Exchanges whose listings the market data providers quote (what MarketCurrency.Of knows as U.S. exchanges).
EXCHANGES = {'NYSE', 'Nasdaq', 'NYSE American', 'NYSE Arca', 'NYSE MKT', 'AMEX', 'Cboe BZX', 'BATS', 'CBOE'}

SYMBOL = re.compile(r'^[A-Z0-9][A-Z0-9.\-]{0,11}$')

# Legal forms at the end of a name, the spellings a registry or openFDA uses for them, and the canonical display.
LEGAL_FORMS = [
    (('& co', '& co.', '& company', 'and co', 'and co.', 'and company'), ['& Co', '& Co.', '& Company', 'and Co', 'and Company']),
    (('inc', 'inc.', 'incorporated'), ['Inc', 'Inc.', 'Incorporated']),
    (('corp', 'corp.', 'corporation'), ['Corp', 'Corp.', 'Corporation']),
    (('co', 'co.', 'company'), ['Co', 'Co.', 'Company']),
    (('ltd', 'ltd.', 'limited'), ['Ltd', 'Ltd.', 'Limited']),
    (('plc', 'p.l.c.'), ['plc']),
    (('ag',), ['AG']),
    (('sa', 's.a.'), ['SA', 'S.A.']),
    (('nv', 'n.v.'), ['NV', 'N.V.']),
    (('se',), ['SE']),
    (('a/s', 'as'), ['A/S']),
    (('ab', 'ab (publ)'), ['AB']),
    (('asa',), ['ASA']),
    (('llc', 'l.l.c.'), ['LLC']),
    (('lp', 'l.p.'), ['LP', 'L.P.']),
    (('kk', 'k.k.'), ['K.K.']),
]
FORM_BY_TOKEN = {token: spellings for tokens, spellings in LEGAL_FORMS for token in tokens}
# How a display name writes each form ("Inc.", "& Co.").
DISPLAY_FORM = {token: next((s for s in spellings if s.endswith('.')), spellings[0]) for tokens, spellings in LEGAL_FORMS
                for token in tokens}
DISPLAY_FORM.update({t: 'Ltd.' for t in ('ltd', 'ltd.', 'limited')})
# Forms written without a comma before them ("Merck & Co.", "Acme Co."): no "Acme, Co" spelling is made.
NO_COMMA = {'& co', '& co.', '& company', 'and co', 'and co.', 'and company', 'co', 'co.', 'company'}

# A one-word name without its legal form is an alias only when it is this long or longer: "Amgen" is, "Cue" isn't.
MIN_SINGLE_WORD_CORE = 5


def normalize(label):
    """SubjectKey.Normalize: NFKC, whitespace collapsed, lower case, trailing '.', ',' and spaces removed."""
    text = re.sub(r'\s+', ' ', unicodedata.normalize('NFKC', label)).strip().lower()
    return text.rstrip('., ').rstrip()


def clean_sec_name(name):
    """The conformed name without EDGAR's state or status tags ("VERTEX PHARMACEUTICALS INC / MA", "/DE/"); "A/S"
    is a legal form, not a tag."""
    text = re.sub(r'\s+', ' ', name).strip()
    while not re.search(r'\bA/S$', text, re.IGNORECASE):
        stripped = re.sub(r'\s*[/\\]\s*(?:[A-Za-z]{1,8}\s*[/\\]?)?\s*$', '', text)
        stripped = re.sub(r'\s*\([A-Z]{2}\)$', '', stripped).strip()
        if stripped == text:
            break
        text = stripped
    return re.sub(r'\bA S$', 'A/S', text)


def split_legal_form(name):
    """(core, [legal form tokens]) with up to two trailing legal forms removed ("Co., Ltd.", "Holdings Inc" keeps
    "Holdings"). "& Co" and "and Company" are one form: "Merck & Co., Inc." is "Merck" with "& co." and "inc."."""
    core = name.strip()
    forms = []
    for _ in range(2):
        match = re.search(r'(?:,\s*|\s+)((?:(?:&|and) )?[A-Za-z./]+(?: \(publ\))?)\s*$', core, re.IGNORECASE)
        if not match or match.group(1).lower() not in FORM_BY_TOKEN:
            break
        forms.insert(0, match.group(1).lower())
        core = core[:match.start()].rstrip(' ,')
    return core, forms


def display_name(sec_name):
    """A readable name for an all-capitals conformed name: words in title case, legal forms as companies write them."""
    name = clean_sec_name(sec_name)
    core, forms = split_legal_form(name)
    if any(c.islower() for c in core):
        return name
    words = []
    for word in core.split(' '):
        parts = re.split(r'([-/&.+])', word)
        words.append(''.join(p if not p.isalpha() else (p if len(p) <= 2 and p.isupper() and p not in ('OF', 'AND', 'THE') else p.capitalize()) for p in parts))
    text = ' '.join(words)
    text = re.sub(r'\b(Of|And|The|For)\b', lambda m: m.group(1).lower(), text)
    text = text[0].upper() + text[1:] if text else text
    for form in forms:
        rendered = DISPLAY_FORM[form]
        text += (', ' if rendered == 'Inc.' or (rendered == 'Ltd.' and text.endswith('Co.')) else ' ') + rendered
    return text


def legal_spellings(name):
    """The name with its last legal form in each spelling registries use ("Jade Biosciences, Inc." gives "Jade
    Biosciences Inc", "Jade Biosciences, Incorporated" ...), and the name's core without its legal forms."""
    core, forms = split_legal_form(name)
    spellings = {name}
    if forms and core:
        prefix = core
        if len(forms) > 1:
            prefix = core + ' ' + ' '.join(DISPLAY_FORM[f] for f in forms[:-1])
        for spelling in FORM_BY_TOKEN[forms[-1]]:
            spellings.add(f'{prefix} {spelling}')
            if forms[-1] not in NO_COMMA:
                spellings.add(f'{prefix}, {spelling}')
    return spellings, core if forms else None


def generated_aliases(sec_name):
    """The SEC name with and without its legal form, in the spellings registries use. A one-word core is an alias
    only when it is long enough to be a name rather than a word ("Amgen", not "Cue")."""
    spellings, core = legal_spellings(clean_sec_name(sec_name))
    aliases = set(spellings)
    if core and (len(core.split()) > 1 or len(re.sub(r'[^A-Za-z]', '', core)) >= MIN_SINGLE_WORD_CORE):
        aliases.add(core)
    return sorted(aliases, key=lambda a: (normalize(a), a))


def reviewed_spellings(alias):
    """A reviewed alias in each spelling of its legal form; never its core alone (that would be a new alias), and
    "Co" or "Company" only after "&" ("Kite, A Gilead Company" stays as it is)."""
    core, forms = split_legal_form(alias)
    if forms and forms[-1] in ('co', 'co.', 'company'):
        return [alias]
    spellings, _ = legal_spellings(alias)
    return sorted(spellings, key=lambda a: (normalize(a), a))


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def load(path):
    return json.loads(path.read_text(encoding='utf-8'))


def primary_listing(company):
    """The first ticker on an exchange the providers quote, or None."""
    for ticker, exchange in zip(company.get('tickers') or [], company.get('exchanges') or []):
        if exchange in EXCHANGES and ticker and SYMBOL.match(ticker.upper()):
            return ticker.upper(), ('NYSE American' if exchange in ('NYSE MKT', 'AMEX') else exchange)
    return None


def build():
    identities = load(IDENTITIES)
    listings = load(LISTINGS)
    reviewed = load(ALIASES)
    errors = []

    by_cik = {int(c['cik']): c for c in listings['companies']}
    excluded = {normalize(e['organization']): e for e in reviewed.get('excluded', [])}

    issuers = {}
    # The reviewed identities first: their names, exchanges and aliases stand.
    for item in identities['issuers']:
        cik = int(item['cik'])
        issuers[item['symbol']] = {
            'symbol': item['symbol'], 'exchange': item['exchange'], 'name': item['name'], 'cik': f'{cik:010d}',
            'sic': (by_cik.get(cik) or {}).get('sic'), 'identitySourceUrl': item['identitySourceUrl'],
            'basis': 'reviewed', 'aliases': {s: 'reviewed' for a in item['aliases'] for s in reviewed_spellings(a)},
        }
    reviewed_ciks = {int(i['cik']) for i in identities['issuers']}

    # Then every listed company in the SEC listings with a directory SIC code or a reviewed alias.
    alias_ciks = {int(e['cik']) for e in reviewed['issuers']}
    for cik, company in sorted(by_cik.items()):
        if cik in reviewed_ciks:
            symbol = next(i['symbol'] for i in issuers.values() if int(i['cik']) == cik)
            for alias in generated_aliases(company['name']):
                issuers[symbol]['aliases'].setdefault(alias, 'sec')
            continue
        if company.get('sic') not in SIC_CODES and cik not in alias_ciks:
            continue
        listing = primary_listing(company)
        if listing is None:
            if cik in alias_ciks:
                errors.append(f'CIK {cik} ({company["name"]}) has a reviewed alias but no listing the providers quote')
            continue
        symbol, exchange = listing
        if symbol in issuers:
            errors.append(f'{symbol} is listed for CIK {cik} and CIK {issuers[symbol]["cik"]}')
            continue
        issuers[symbol] = {
            'symbol': symbol, 'exchange': exchange, 'name': display_name(company['name']), 'cik': f'{cik:010d}',
            'sic': company.get('sic'), 'identitySourceUrl': EDGAR_COMPANY_URL.format(cik=f'{cik:010d}'),
            'basis': 'sec', 'aliases': {a: 'sec' for a in generated_aliases(company['name'])},
        }

    # Reviewed aliases join the issuer their CIK lists under.
    by_issuer_cik = {int(i['cik']): i for i in issuers.values()}
    for entry in reviewed['issuers']:
        issuer = by_issuer_cik.get(int(entry['cik']))
        if issuer is None:
            errors.append(f'{entry["symbol"]}: CIK {entry["cik"]} is not a listed company in sec-listings.json')
            continue
        if issuer['symbol'] != entry['symbol']:
            errors.append(f'{entry["symbol"]}: CIK {entry["cik"]} is listed as {issuer["symbol"]} now')
            continue
        for alias in entry['aliases']:
            for spelling in reviewed_spellings(alias):
                issuer['aliases'][spelling] = 'reviewed'

    # An alias is one company's or nobody's; a reviewed one beats a generated one; an excluded name is never one.
    owners = {}
    for issuer in issuers.values():
        for alias, basis in issuer['aliases'].items():
            owners.setdefault(normalize(alias), []).append((issuer['symbol'], basis, alias))
    dropped = []
    for key, claims in sorted(owners.items()):
        if key in excluded:
            for symbol, basis, alias in claims:
                if basis == 'reviewed':
                    errors.append(f'{symbol}: the reviewed alias "{alias}" is also excluded')
                issuers[symbol]['aliases'].pop(alias, None)
            dropped.append({'alias': key, 'symbols': sorted({c[0] for c in claims}), 'reason': 'excluded: ' + excluded[key]['reason']})
            continue
        symbols = {c[0] for c in claims}
        if len(symbols) == 1:
            continue
        reviewed_symbols = {c[0] for c in claims if c[1] == 'reviewed'}
        if len(reviewed_symbols) > 1:
            errors.append(f'"{key}" is a reviewed alias of {", ".join(sorted(reviewed_symbols))}')
        keep = next(iter(reviewed_symbols)) if len(reviewed_symbols) == 1 else None
        for symbol, basis, alias in claims:
            if symbol != keep:
                issuers[symbol]['aliases'].pop(alias, None)
        dropped.append({'alias': key, 'symbols': sorted(symbols),
                        'reason': f'kept for {keep}, the reviewed one' if keep else 'names more than one listed company'})

    rows = []
    for symbol in sorted(issuers):
        issuer = issuers[symbol]
        aliases = sorted(issuer['aliases'], key=lambda a: (normalize(a), a))
        # One spelling per normalized alias is enough: matching ignores case and trailing punctuation.
        seen, unique = set(), []
        for alias in aliases:
            if normalize(alias) not in seen:
                seen.add(normalize(alias))
                unique.append(alias)
        if not unique:
            errors.append(f'{symbol} has no alias left')
            continue
        rows.append({k: issuer[k] for k in ('symbol', 'exchange', 'name', 'cik', 'sic', 'identitySourceUrl', 'basis')} | {'aliases': unique})

    directory = {
        'schemaVersion': 1,
        'generatedBy': 'scripts/discovery/build-issuer-directory.py',
        'inputs': {
            'market-identities.json': sha256(IDENTITIES),
            'sec-listings.json': sha256(LISTINGS),
            'issuer-aliases.json': sha256(ALIASES),
        },
        'secRetrievedAt': listings['retrievedAt'],
        'sicCodes': sorted(SIC_CODES),
        'matchingRule': ('Exact equality of normalized names (NFKC, whitespace collapsed, lower case, trailing "." and "," '
                         'removed) between an alias and a record organization in an issuer relation (lead sponsor, '
                         'collaborator, awardee, approval sponsor or applicant). Never partial, fuzzy or product-name '
                         'matching. Generated aliases are the SEC conformed name with and without its legal form; '
                         'reviewed aliases carry their evidence in issuer-aliases.json or market-identities.json.'),
        'counts': {'issuers': len(rows), 'reviewed': sum(r['basis'] == 'reviewed' for r in rows),
                   'aliases': sum(len(r['aliases']) for r in rows), 'droppedAliases': len(dropped)},
        'issuers': rows,
        'droppedAliases': dropped,
    }
    return directory, errors


def render(directory):
    return json.dumps(directory, ensure_ascii=False, indent=1) + '\n'


# ---------------------------------------------------------------------------------------------------------------
# --refresh-sec: the network side.

class Edgar:
    def __init__(self, user_agent, cache, rate):
        self.user_agent = user_agent
        self.cache = cache
        self.interval = 1.0 / rate
        self.last = 0.0

    def get(self, url, cache_name=None):
        if cache_name and self.cache and (self.cache / cache_name).exists():
            return json.loads((self.cache / cache_name).read_text(encoding='utf-8'))
        for attempt in range(5):
            wait = self.last + self.interval - time.monotonic()
            if wait > 0:
                time.sleep(wait)
            self.last = time.monotonic()
            request = urllib.request.Request(url, headers={'User-Agent': self.user_agent, 'Accept': 'application/json'})
            try:
                with urllib.request.urlopen(request, timeout=60) as response:
                    body = json.load(response)
                break
            except urllib.error.HTTPError as e:
                if e.code == 404:
                    return None
                if e.code in (403, 429, 500, 502, 503) and attempt < 4:
                    time.sleep(10 * (attempt + 1))
                    continue
                raise SystemExit(f'{url}: HTTP {e.code}. SEC refuses clients that send too many requests or no User-Agent '
                                 'naming them; pass --user-agent "Your Name you@example.org".')
            except (urllib.error.URLError, TimeoutError) as e:
                if attempt < 4:
                    time.sleep(5 * (attempt + 1))
                    continue
                raise SystemExit(f'{url}: {e}')
        if cache_name and self.cache:
            (self.cache / cache_name).write_text(json.dumps(body), encoding='utf-8')
        return body


def quarters(today, count):
    year, quarter = today.year, (today.month - 1) // 3 + 1
    periods = []
    for _ in range(count):
        quarter -= 1
        if quarter == 0:
            year, quarter = year - 1, 4
        periods.append(f'CY{year}Q{quarter}I')
    return periods


def refresh_sec(user_agent, cache, rate):
    edgar = Edgar(user_agent, cache, rate)
    today = datetime.date.today()
    # Companies that reported their shares outstanding (every 10-K, 10-Q, 20-F and 40-F cover) in the last two years.
    candidates = {}
    periods = quarters(today, 9)
    for period in periods:
        frame = edgar.get(FRAMES_URL.format(period=period))
        for row in (frame or {}).get('data', []):
            candidates[int(row['cik'])] = row['entityName']
        print(f'{period}: {len(candidates)} companies so far', file=sys.stderr)
    required = {int(i['cik']) for i in load(IDENTITIES)['issuers']} | {int(e['cik']) for e in load(ALIASES)['issuers']}
    for cik in required:
        candidates.setdefault(cik, '')

    companies = []
    for n, cik in enumerate(sorted(candidates), 1):
        if n % 250 == 0:
            print(f'{n}/{len(candidates)} submissions read, {len(companies)} kept', file=sys.stderr)
        submission = edgar.get(SUBMISSIONS_URL.format(cik=cik), f'CIK{cik:010d}.json')
        if submission is None:
            continue
        keep = cik in required or (submission.get('sic') in SIC_CODES and submission.get('tickers'))
        if not keep:
            continue
        companies.append({
            'cik': f'{cik:010d}',
            'name': submission.get('name') or '',
            'tickers': submission.get('tickers') or [],
            'exchanges': [e or '' for e in submission.get('exchanges') or []],
            'sic': submission.get('sic') or '',
            'sicDescription': submission.get('sicDescription') or '',
        })
    listings = {
        'schemaVersion': 1,
        'retrievedAt': datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat().replace('+00:00', 'Z'),
        'source': ('U.S. Securities and Exchange Commission, EDGAR (U.S. government data). Candidates: companies in the '
                   'XBRL frames of dei:EntityCommonStockSharesOutstanding for ' + ', '.join(periods) + ' (' +
                   FRAMES_URL.format(period='{period}') + '); each one\'s name, tickers, exchanges and SIC code from ' +
                   SUBMISSIONS_URL.format(cik=0).replace('0000000000', '{cik}') + '.'),
        'retained': ('Companies with a ticker and one of the directory\'s SIC codes (' + ', '.join(sorted(SIC_CODES)) +
                     '), and every company market-identities.json or issuer-aliases.json names. Factual identifiers '
                     'only; no filings, prices or addresses.'),
        'companies': companies,
    }
    LISTINGS.write_text(json.dumps(listings, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
    print(f'{LISTINGS.relative_to(ROOT)}: {len(companies)} companies', file=sys.stderr)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--check', action='store_true', help='fail if the directory is not what the inputs build')
    parser.add_argument('--refresh-sec', action='store_true', help='re-record sec-listings.json from data.sec.gov')
    parser.add_argument('--user-agent', default=os.environ.get('SEC_USER_AGENT', DEFAULT_USER_AGENT))
    parser.add_argument('--cache', type=Path, help='keep each submissions answer here, so a refresh can resume')
    parser.add_argument('--rate', type=float, default=4.0, help='requests a second (SEC allows at most 10)')
    args = parser.parse_args()

    if args.refresh_sec:
        if args.cache:
            args.cache.mkdir(parents=True, exist_ok=True)
        refresh_sec(args.user_agent, args.cache, min(args.rate, 8.0))

    directory, errors = build()
    for error in errors:
        print('error:', error, file=sys.stderr)
    if errors:
        return 1
    text = render(directory)
    if args.check:
        if not DIRECTORY.exists() or DIRECTORY.read_text(encoding='utf-8') != text:
            print(f'{DIRECTORY.relative_to(ROOT)} is out of date: run scripts/discovery/build-issuer-directory.py', file=sys.stderr)
            return 1
        print(f'{DIRECTORY.relative_to(ROOT)} is up to date ({directory["counts"]["issuers"]} issuers)')
        return 0
    DIRECTORY.write_text(text, encoding='utf-8')
    print(f'{DIRECTORY.relative_to(ROOT)}: {json.dumps(directory["counts"])}')
    return 0


if __name__ == '__main__':
    sys.exit(main())

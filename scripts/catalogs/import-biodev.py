#!/usr/bin/env python3
"""Import the Bio.Dev tool directory into Catalogs, offline.

Bio.Dev was a separate tool directory that folded into Biostox Catalogs. Its seed data (TypeScript object
literals) is read once with `extract` into a reviewed snapshot, `catalog/browse/research/biodev-tools.json`, which
keeps only the factual fields Catalogs uses: name, short description, licence, maintainer, categories, pricing,
interfaces and official links. Long-form articles, blog posts, images, release notes and related-tool lists are
dropped. The default stage then maps the snapshot onto the six catalogs and writes `catalog/browse/biodev.json`
plus `catalog/browse/research/biodev-report.json`. The mapping and every merge with the reviewed directory are
documented in docs/catalogs.md.

    python3 scripts/catalogs/import-biodev.py extract --dir <folder with categories.ts and tools-*.ts>
    python3 scripts/catalogs/import-biodev.py extract --git <checkout> --ref <ref>   # reads committed objects only
    python3 scripts/catalogs/import-biodev.py           # rebuild biodev.json from the snapshot
    python3 scripts/catalogs/import-biodev.py --check   # fail if biodev.json or the report is stale

Nothing is fetched, built or executed: the TypeScript files are parsed as plain literals, and anything that isn't
a literal (a spread, a call, an interpolated template) stops the import.
"""
import argparse
import collections
import hashlib
import json
import re
import subprocess
import sys
import unicodedata
from datetime import date
from pathlib import Path
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[2]
BASE = ROOT / 'catalog/browse'
SNAPSHOT = BASE / 'research/biodev-tools.json'
OUTPUT = BASE / 'biodev.json'
REPORT = BASE / 'research/biodev-report.json'
SOURCE_FILES = ['categories.ts', 'tools-ai.ts', 'tools-omics.ts', 'tools-imaging-workflows.ts',
                'tools-libraries-structural.ts', 'tools-chem-lab.ts', 'tools-data-molbio.ts']
SOURCE_DIR = 'src/endpoints/seed/data'
SLUG = re.compile(r'[a-z0-9]+(?:-[a-z0-9]+)*')
KEPT_TOOL_FIELDS = ['slug', 'title', 'categories', 'description', 'pricing', 'license', 'interfaces', 'maintainer',
                    'links']
KEPT_LINKS = ['websiteUrl', 'githubUrl', 'docsUrl', 'pypiUrl', 'dockerUrl', 'publicationUrl']


# --- A strict parser for the object literals in the seed files ------------------------------------------------

class LiteralError(ValueError):
    pass


class Literals:
    """Parses JSON-like JavaScript literals: objects, arrays, strings (', ", `), numbers, true/false/null."""

    def __init__(self, text, position):
        self.text = text
        self.at = position

    def skip(self):
        while self.at < len(self.text):
            if self.text[self.at].isspace():
                self.at += 1
            elif self.text.startswith('//', self.at):
                end = self.text.find('\n', self.at)
                self.at = len(self.text) if end < 0 else end
            elif self.text.startswith('/*', self.at):
                end = self.text.find('*/', self.at)
                if end < 0:
                    raise LiteralError('unterminated comment')
                self.at = end + 2
            else:
                return

    def peek(self):
        self.skip()
        return self.text[self.at] if self.at < len(self.text) else ''

    def expect(self, char):
        if self.peek() != char:
            raise LiteralError(f'expected {char!r} at {self.at}, found {self.text[self.at:self.at + 20]!r}')
        self.at += 1

    def value(self):
        char = self.peek()
        if char == '{':
            return self.object()
        if char == '[':
            return self.array()
        if char in '\'"`':
            return self.string()
        match = re.compile(r'-?\d+(?:\.\d+)?').match(self.text, self.at)
        if match:
            self.at = match.end()
            return float(match.group()) if '.' in match.group() else int(match.group())
        for word, result in (('true', True), ('false', False), ('null', None)):
            if re.compile(word + r'\b').match(self.text, self.at):
                self.at += len(word)
                return result
        raise LiteralError(f'not a literal at {self.at}: {self.text[self.at:self.at + 40]!r}')

    def object(self):
        self.expect('{')
        result = {}
        while self.peek() != '}':
            if self.text.startswith('...', self.at):
                raise LiteralError(f'spread at {self.at}')
            if self.peek() in '\'"':
                key = self.string()
            else:
                match = re.compile(r'[A-Za-z_$][A-Za-z0-9_$]*').match(self.text, self.at)
                if not match:
                    raise LiteralError(f'bad key at {self.at}')
                key = match.group()
                self.at = match.end()
            if key in result:
                raise LiteralError(f'duplicate key {key}')
            self.expect(':')
            result[key] = self.value()
            if self.peek() == ',':
                self.at += 1
            elif self.peek() != '}':
                raise LiteralError(f'expected , or }} at {self.at}')
        self.at += 1
        return result

    def array(self):
        self.expect('[')
        result = []
        while self.peek() != ']':
            if self.text.startswith('...', self.at):
                raise LiteralError(f'spread at {self.at}')
            result.append(self.value())
            if self.peek() == ',':
                self.at += 1
            elif self.peek() != ']':
                raise LiteralError(f'expected , or ] at {self.at}')
        self.at += 1
        return result

    def string(self):
        quote = self.text[self.at]
        self.at += 1
        out = []
        escapes = {'n': '\n', 't': '\t', 'r': '\r', 'b': '\b', 'f': '\f', 'v': '\v', '0': '\0'}
        while True:
            if self.at >= len(self.text):
                raise LiteralError('unterminated string')
            char = self.text[self.at]
            if char == quote:
                self.at += 1
                return ''.join(out)
            if char == '\\':
                following = self.text[self.at + 1]
                if following == 'u':
                    out.append(chr(int(self.text[self.at + 2:self.at + 6], 16)))
                    self.at += 6
                    continue
                if following == '\n':
                    self.at += 2
                    continue
                out.append(escapes.get(following, following))
                self.at += 2
                continue
            if quote == '`' and self.text.startswith('${', self.at):
                raise LiteralError(f'interpolated template at {self.at}')
            if char == '\n' and quote != '`':
                raise LiteralError('newline in string')
            out.append(char)
            self.at += 1


def exported_array(text, name=None):
    pattern = r'export const (\w+)\s*:\s*\w+\[\]\s*=\s*'
    matches = [m for m in re.finditer(pattern, text) if name is None or m.group(1) == name]
    if len(matches) != 1:
        raise LiteralError('expected exactly one exported array')
    parser = Literals(text, matches[0].end())
    value = parser.array()
    parser.skip()
    if parser.text[parser.at:].strip() not in ('', ';'):
        raise LiteralError('unexpected code after the exported array')
    return value


# --- extract: the seed files -> the reviewed snapshot ----------------------------------------------------------

def read_sources(args):
    files = {}
    for name in SOURCE_FILES:
        if args.dir:
            files[name] = (Path(args.dir) / name).read_text(encoding='utf-8')
        else:
            files[name] = subprocess.run(['git', '-C', args.git, 'show', f'{args.ref}:{SOURCE_DIR}/{name}'],
                                         check=True, capture_output=True, text=True).stdout
    return files


def extract(args):
    files = read_sources(args)
    if args.git:
        recorded = subprocess.run(['git', '-C', args.git, 'log', '-1', '--format=%cs', args.ref, '--', SOURCE_DIR],
                                  check=True, capture_output=True, text=True).stdout.strip()
    elif args.recorded_on:
        recorded = args.recorded_on
    else:
        sys.exit('extract --dir needs --recorded-on')
    date.fromisoformat(recorded)
    categories = [{'slug': c['slug'], 'title': c['title'], 'description': c['description']}
                  for c in exported_array(files['categories.ts'], 'categories')]
    tools = []
    for name in SOURCE_FILES[1:]:
        for tool in exported_array(files[name]):
            kept = {key: tool[key] for key in KEPT_TOOL_FIELDS if key in tool}
            kept['links'] = {key: tool['links'][key] for key in KEPT_LINKS if key in tool.get('links', {})}
            tools.append(kept)
    snapshot = {
        'source': 'Bio.Dev tool directory seed data',
        'recordedOn': recorded,
        'inputHashes': {name: hashlib.sha256(text.encode()).hexdigest() for name, text in files.items()},
        'categories': categories,
        'tools': tools,
    }
    SNAPSHOT.write_bytes(encode(snapshot))
    print(f'{len(tools)} tools and {len(categories)} categories written to {SNAPSHOT.relative_to(ROOT)}')


def encode(value):
    return (json.dumps(value, indent=2, ensure_ascii=False) + '\n').encode()


# --- build: the snapshot -> biodev.json ------------------------------------------------------------------------

REVISION = '2026-12-07.1'
REVIEWED_ON = '2026-12-07'

# Bio.Dev categories as Catalogs tags. A membership carries the tags of all the tool's categories, except the one
# its catalog already says (AI Models in ML Models, Public Databases in Datasets).
CATEGORY_TAGS = {
    'ai-models': 'machine-learning',
    'genomics': 'genomics',
    'single-cell': 'single-cell',
    'imaging': 'image-analysis',
    'workflows': 'workflow-management',
    'libraries': 'programming-libraries',
    'structural-biology': 'structural-biology',
    'cheminformatics': 'cheminformatics',
    'lims-eln': 'lab-management',
    'lab-automation': 'lab-automation',
    'databases': 'reference-data',
    'molecular-biology': 'molecular-biology',
}
CATALOG_CATEGORY = {'ml-models': 'ai-models', 'datasets': 'databases'}

# Reviewed tags that say more than a category does, in the directory's existing vocabulary.
EXTRA_TAGS = {
    ('protenix', 'ml-models'): ['structure-prediction'],
    ('openfold3', 'ml-models'): ['structure-prediction'],
    ('bindcraft', 'ml-models'): ['protein-design'],
    ('boltzgen', 'ml-models'): ['protein-design'],
    ('esm', 'ml-models'): ['protein-language-models'],
}

# Every Bio.Dev tool that is already in the reviewed directory, and the entry that represents it. The reviewed
# entry wins whole. Most match by official URL or name (the identity rule); the rest were matched by review.
EXPECTED_MERGES = {
    'alphafold3': 'alphafold-3', 'boltz': 'boltz-2', 'evo2': 'evo-2', 'rfdiffusion': 'rfdiffusion',
    'proteinmpnn': 'proteinmpnn', 'scanpy': 'scanpy', 'seurat': 'seurat', 'scvi-tools': 'scvi-tools',
    'cellpose': 'cellpose', 'napari': 'napari', 'fiji': 'fiji', 'qupath': 'qupath', 'stardist': 'stardist',
    'nextflow': 'nextflow', 'snakemake': 'snakemake', 'galaxy': 'galaxy', 'biopython': 'biopython',
    'gromacs': 'gromacs', 'openmm': 'openmm', 'rdkit': 'rdkit', 'opentrons': 'company-opentrons',
    'uniprot': 'uniprot', 'rcsb-pdb': 'protein-data-bank', 'alphafold-db': 'alphafold-protein-structure-database',
    'snapgene': 'snapgene', 'benchling': 'benchling-platform',
}
REVIEWED_MERGES = {
    'benchling': 'Bio.Dev lists the Benchling platform at its home page; the directory has it as Benchling Platform.',
    'gromacs': 'Matched by name only (the directory links the source repository, Bio.Dev the project site).',
    'opentrons': 'Bio.Dev describes the Opentrons robots and their Python API; the directory has the company and '
                 'both robots (Opentrons Flex, OT-2).',
}
# Bio.Dev tools that share an official URL with a directory entry but are a different product.
DISTINCT = {
    'cellxgene-census': ('https://github.com/chanzuckerberg/cellxgene-census',
                         'The Census data API shares a home page with CZ CELLxGENE Discover; its repository is its '
                         'website here.'),
}
# Links that don't resolve (every imported link was checked on the review date; publisher pages that refuse
# automated requests count as reachable). They are left out of the sources.
DEAD_LINKS = {
    'https://doi.org/10.5334/jors.146': 'DOI not registered (404)',
}


def normalized_url(value):
    parts = urlsplit(value.strip())
    host = (parts.hostname or '').lower()
    if host.startswith('www.'):
        host = host[4:]
    port = f':{parts.port}' if parts.port and parts.port not in (80, 443) else ''
    path = parts.path.rstrip('/')
    query = f'?{parts.query}' if parts.query else ''
    return (host + port + path + query).lower()


def normalized_name(value):
    folded = unicodedata.normalize('NFKC', value).casefold()
    return ' '.join(re.sub(r'[^\w]+|_', ' ', folded).split())


class Directory:
    """The reviewed directory's identities: one per item, matched by normalized website, then by normalized name."""

    def __init__(self, items):
        self.ids = {item['id'] for item in items}
        self.by_url = collections.defaultdict(list)
        self.by_name = collections.defaultdict(list)
        for item in items:
            self.by_url[normalized_url(item['website'])].append(item)
            self.by_name[normalized_name(item['name'])].append(item)

    def match(self, urls, name):
        key = normalized_name(name)
        for url in urls:
            candidates = self.by_url.get(normalized_url(url), [])
            if len(candidates) == 1:
                return candidates[0]['id'], 'url'
            named = [c for c in candidates if normalized_name(c['name']) == key]
            if len(named) == 1:
                return named[0]['id'], 'url'
        named = self.by_name.get(key, [])
        if len(named) == 1:
            return named[0]['id'], 'name'
        return None, None


def catalogs_for(tool):
    """The catalogs a Bio.Dev tool belongs to, its primary category's first. See docs/catalogs.md."""
    categories = tool['categories']
    primary = categories[0]
    model = 'ai-models' in categories and (primary == 'ai-models' or 'weights' in tool['interfaces'])
    data = 'databases' in categories
    software = []
    if tool['pricing'] == 'open-source':
        software.append('open-source-software')
    elif tool['pricing'] in ('commercial', 'freemium'):
        software.append('commercial-software')
    elif tool['pricing'] == 'academic' and not model and not data:
        software.append('commercial-software')
    first = [c for c, on in (('ml-models', model and primary == 'ai-models'),
                             ('datasets', data and primary == 'databases')) if on]
    rest = [c for c in software + [c for c, on in (('ml-models', model), ('datasets', data)) if on] if c not in first]
    return first + rest


def tags_for(tool, catalog):
    tags = [CATEGORY_TAGS[c] for c in tool['categories'] if c != CATALOG_CATEGORY.get(catalog)]
    tags = EXTRA_TAGS.get((tool['slug'], catalog), []) + tags
    if not tags:
        tags = [CATEGORY_TAGS[CATALOG_CATEGORY[catalog]]]
    return list(dict.fromkeys(tags))[:12]


LINK_TITLES = [('websiteUrl', 'website'), ('githubUrl', 'source repository'), ('docsUrl', 'documentation'),
               ('pypiUrl', 'PyPI package'), ('dockerUrl', 'container image'), ('publicationUrl', 'publication')]


def check_text(value, maximum):
    assert isinstance(value, str) and value and value.strip() == value and len(value) <= maximum, value


def check_url(value):
    check_text(value, 2000)
    parts = urlsplit(value)
    assert parts.scheme == 'https' and parts.hostname and not parts.username and not parts.password, value


def build(check=False):
    retired = json.loads((BASE / 'tags.json').read_text())['aliases']
    snapshot = json.loads(SNAPSHOT.read_text())
    recorded = snapshot['recordedOn']
    assert date.fromisoformat(recorded) <= date.fromisoformat(REVIEWED_ON)
    categories = {c['slug'] for c in snapshot['categories']}
    assert categories == set(CATEGORY_TAGS), 'Bio.Dev categories changed; review CATEGORY_TAGS'
    directory = Directory(json.loads((BASE / 'collection.json').read_text())['items'])
    items, merges, excluded, dropped = [], [], [], []
    seen = set()
    for tool in snapshot['tools']:
        slug, name = tool['slug'], tool['title']
        assert SLUG.fullmatch(slug) and slug not in seen, slug
        seen.add(slug)
        assert tool['categories'] and set(tool['categories']) <= categories, slug
        links = tool['links']
        website = DISTINCT[slug][0] if slug in DISTINCT else links.get('websiteUrl') or links.get('githubUrl')
        if slug in DISTINCT:
            existing, how = None, None
        elif slug in REVIEWED_MERGES:
            existing, how = EXPECTED_MERGES[slug], 'review'
        else:
            existing, how = directory.match([u for u in (links.get('websiteUrl'), links.get('githubUrl')) if u], name)
        assert EXPECTED_MERGES.get(slug) == existing, f'{slug}: matched {existing}, expected {EXPECTED_MERGES.get(slug)}'
        if existing:
            merges.append({'tool': slug, 'into': existing, 'by': how})
            continue
        catalogs = catalogs_for(tool)
        if not catalogs:
            excluded.append({'tool': slug, 'reason': 'No catalog fits: a free service that is neither open source '
                                                     'under a stated licence, a model nor a dataset.'})
            continue
        sources, urls = [], set()
        for key, label in LINK_TITLES:
            url = links.get(key)
            if not url or url in urls:
                continue
            if url in DEAD_LINKS:
                dropped.append({'tool': slug, 'url': url, 'status': DEAD_LINKS[url]})
                continue
            check_url(url)
            urls.add(url)
            sources.append({'title': f'{name} — {label}', 'url': url, 'accessedOn': recorded})
        assert website not in DEAD_LINKS and 1 <= len(sources) <= 8, slug
        check_url(website)
        license = tool.get('license')
        if 'open-source-software' in catalogs:
            assert license, f'{slug}: open-source entries state their licence'
        item = {
            'id': slug,
            'name': name,
            'description': tool['description'],
            'website': website,
            'organization': tool.get('maintainer'),
            'license': license,
            'memberships': [{'catalogId': c, 'tags': tags_for(tool, c)} for c in catalogs],
            'sources': sources,
        }
        assert slug not in directory.ids, f'{slug} is already a directory id'
        check_text(item['name'], 160)
        check_text(item['description'], 1600)
        for optional, maximum in (('organization', 160), ('license', 1200)):
            if item[optional] is not None:
                check_text(item[optional], maximum)
        for membership in item['memberships']:
            assert 1 <= len(membership['tags']) <= 12 and all(SLUG.fullmatch(t) for t in membership['tags'])
            assert not set(membership['tags']) & set(retired), f'{slug}: a retired tag (catalog/browse/tags.json aliases)'
        items.append(item)
    assert set(EXPECTED_MERGES) <= seen, 'An expected merge names a tool Bio.Dev no longer has'
    items.sort(key=lambda item: (item['name'].casefold(), item['id']))
    body = encode({'schemaVersion': 1, 'revision': REVISION, 'reviewedOn': REVIEWED_ON, 'items': items})
    counts = collections.Counter(m['catalogId'] for item in items for m in item['memberships'])
    tag_counts = collections.defaultdict(collections.Counter)
    for item in items:
        for membership in item['memberships']:
            tag_counts[membership['catalogId']].update(membership['tags'])
    report = {
        'revision': REVISION, 'reviewedOn': REVIEWED_ON, 'linksRecordedOn': recorded,
        'tools': len(snapshot['tools']), 'imported': len(items), 'merged': len(merges), 'excluded': excluded,
        'catalogCounts': dict(sorted(counts.items())),
        'tagCounts': {c: dict(sorted(t.items())) for c, t in sorted(tag_counts.items())},
        'merges': [dict(m, reason=REVIEWED_MERGES[m['tool']]) if m['tool'] in REVIEWED_MERGES else m for m in merges],
        'distinct': [{'tool': slug, 'website': website, 'reason': reason} for slug, (website, reason) in DISTINCT.items()],
        'droppedLinks': dropped,
        'snapshotSha256': hashlib.sha256(SNAPSHOT.read_bytes()).hexdigest(),
        'biodevSha256': hashlib.sha256(body).hexdigest(),
    }
    for path, data in ((OUTPUT, body), (REPORT, encode(report))):
        if check:
            assert path.read_bytes() == data, 'Rebuild stale output: ' + str(path.relative_to(ROOT))
        else:
            path.write_bytes(data)
    print(json.dumps({k: report[k] for k in ('imported', 'merged', 'excluded', 'catalogCounts')}, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest='command')
    extract_parser = sub.add_parser('extract')
    source = extract_parser.add_mutually_exclusive_group(required=True)
    source.add_argument('--dir')
    source.add_argument('--git')
    extract_parser.add_argument('--ref', default='HEAD')
    extract_parser.add_argument('--recorded-on', help='with --dir: the date the seed data was recorded (YYYY-MM-DD)')
    parser.add_argument('--check', action='store_true')
    arguments = parser.parse_args()
    if arguments.command == 'extract':
        extract(arguments)
    else:
        build(arguments.check)

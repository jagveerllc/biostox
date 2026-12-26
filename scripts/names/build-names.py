#!/usr/bin/env python3
"""Builds catalog/names/names.tsv: which names of drugs and conditions mean the same thing.

Inputs, none of them kept in this repository:

  --descriptors  desc<year>.gz of MeSH (https://nlmpubs.nlm.nih.gov/projects/mesh/<year>/xmlmesh/)
  --supplements  supp<year>.gz of the same release
  --used         a CSV of the names that records use, from a Biostox database that has read its sources for a while:

    psql -c "\\copy (SELECT s.\\"Kind\\", s.\\"Label\\", count(*) FROM \\"Subjects\\" s
             JOIN \\"DevelopmentSubjects\\" d ON d.\\"SubjectId\\" = s.\\"Id\\"
             WHERE s.\\"Kind\\" IN ('Condition', 'Intervention', 'Product') GROUP BY 1, 2) TO used.csv CSV"

MeSH has about 300,000 substances and diseases, most of which no trial ever names, so only those in --used are written.
The output has one line per thing: its MeSH id, Condition or Intervention, the name records use most, then
its other names. Names that differ only in case, spaces, punctuation or British spelling are written once, because the
app compares names by the same key (SubjectNameKey).
"""
import argparse
import collections
import csv
import gzip
import pathlib
import re
import unicodedata
import xml.etree.ElementTree as ET

OUTPUT = pathlib.Path(__file__).resolve().parents[2] / "catalog" / "names" / "names.tsv"
# What MeSH has no name for, or only a longer one than trials use: a name of the thing, then its others.
EXTRA = {
    "HIV Infections": ["HIV Infection", "HIV", "HIV-1", "HIV-1 Infection", "Human Immunodeficiency Virus", "HIV/AIDS"],
    "Solid Tumor": ["Solid Neoplasm", "Solid Cancer", "Solid Tumor Malignancy", "Solid Malignancy", "Malignant Solid Neoplasm",
                    "Malignant Solid Tumor", "Adult Solid Tumor", "Solid Tumor Cancer"],
    "Advanced Solid Tumor": ["Advanced Solid Neoplasm", "Advanced Solid Cancer", "Advanced Solid Malignancy",
                             "Advanced Solid Tumor Malignancy", "Advanced Malignant Solid Neoplasm", "Advanced Malignant Solid Tumor"],
    "Hepatocellular Carcinoma": ["Hepatocellular Cancer"],
    "Non-alcoholic Fatty Liver Disease": ["Metabolic Dysfunction-Associated Steatotic Liver Disease", "MASLD"],
    "Plaque Psoriasis": ["Psoriasis Vulgaris", "Chronic Plaque Psoriasis"],
    "COVID-19": ["COVID", "SARS-CoV-2", "COVID-19 Disease"],
    "Maturity Onset Diabetes of the Young": ["MODY"],
}
# What MeSH keeps apart and trials use for one condition: every name of the second goes to the first.
SAME = [
    ("Chronic Kidney Diseases", "Chronic Renal Insufficiency"), ("Glioblastoma", "Glioblastoma Multiforme"), ("Dry Eye Syndromes", "Dry Eye"),
    ("Breast Neoplasms", "Breast Carcinoma"), ("Pancreatic Neoplasms", "Pancreatic Carcinoma"), ("Acne Vulgaris", "Acne"),
    ("Age-Related Macular Degeneration", "Macular Degeneration"), ("Alcohol Use Disorder", "Alcoholism"), ("Nicotine Dependence", "Tobacco Dependence"),
    ("Papillomavirus Infections", "HPV Infection"), ("Interstitial Cystitis", "Bladder Pain Syndrome"),
]
# Names that MeSH gives to a wider or another condition than trials mean by them.
WRONG = {
    "Sarcoma": ["Soft Tissue Sarcoma"], "Liver Neoplasms": ["Hepatocellular Cancer"],
    "Type 2 Diabetes Mellitus": ["MODY (Maturity-onset diabetes of the young)", "Maturity-Onset Diabetes", "Maturity-Onset Diabetes Mellitus"],
}
# Names to list a condition under when the one records use most is an odd one.
LABELS = {"HIV-1-infection": "HIV Infection"}
GREEK = {"α": "alpha", "β": "beta", "γ": "gamma", "δ": "delta", "κ": "kappa", "λ": "lambda", "μ": "mu", "ω": "omega"}
BRITISH = [("tumour", "tumor"), ("aemia", "emia"), ("haem", "hem"), ("oedema", "edema"), ("oesoph", "esoph"),
           ("paediatric", "pediatric"), ("diarrhoea", "diarrhea"), ("leucocyt", "leukocyt"), ("sulph", "sulf"),
           ("coeliac", "celiac"), ("foetal", "fetal"), ("gynaec", "gynec"), ("orthopaedic", "orthopedic")]
MAX_NAME = 80
# A systematic chemical name: locants ("2-(3,4-dihydroxy…"), which nobody searches for.
SYSTEMATIC = re.compile(r"\d,\d|\(\d|\d\(|\)-|-\(|\[|yl\)|\*")
ACRONYM = re.compile(r"^[A-Za-z]{1,4}s?$")
LIST = re.compile(r"\b(and|or)\b", re.I)
# "TS-1": a cancer drug in trials, and titanium silicide in MeSH's supplement.
SHORT_CODE = re.compile(r"^[A-Za-z]{1,3}[- ]?\d$")
DOSE = re.compile(r"\s*\b\d[\d.,/]*\s*(mg|mcg|µg|ug|g|ml|%|iu|units?)\b.*$", re.I)


def key(name: str) -> str:
    """The same as SubjectNameKey.Of in the app: letters and digits only, in American spelling."""
    text = "".join(GREEK.get(c, c) for c in unicodedata.normalize("NFKC", name).lower())
    text = "".join(c for c in unicodedata.normalize("NFD", text) if unicodedata.category(c) != "Mn")
    text = re.sub(r"[^a-z0-9]", "", text)
    for british, american in BRITISH:
        text = text.replace(british, american)
    return text


def in_order(name: str, known: set[str]) -> str:
    """"Leukemia, Myeloid, Acute" as people write it: "Acute Myeloid Leukemia".

    "Hand, Foot and Mouth Disease" is a list and stays as it is. "Neoplasms, Head and Neck" isn't one: MeSH also has
    "Head and Neck Neoplasms". known has the keys of the names that MeSH writes without a comma.
    """
    turned = " ".join(reversed(name.split(", ")))
    return name if LIST.search(name) and key(turned) not in known else turned


def records(path: str, tag: str):
    """(id, tree numbers, class, [names of a concept, the preferred one first]) of each record of a MeSH file."""
    prefix = tag.removesuffix("Record")
    with gzip.open(path) as file:
        for _, element in ET.iterparse(file, events=("end",)):
            if element.tag != tag:
                continue
            concepts = []
            for concept in element.iterfind("ConceptList/Concept"):
                terms = [(t.get("ConceptPreferredTermYN") != "Y", t.findtext("String"))
                         for t in concept.iterfind("TermList/Term") if t.get("IsPermutedTermYN") != "Y"]
                concepts.append((concept.get("PreferredConceptYN") != "Y", [name for _, name in sorted(terms, key=lambda t: t[0])]))
            # A supplement's own fields keep its whole tag as their prefix, a descriptor's only the first word.
            yield (element.findtext(prefix + "UI") or element.findtext(tag + "UI"),
                   [t.text for t in element.iterfind("TreeNumberList/TreeNumber")], element.get("SCRClass"),
                   [names for _, names in sorted(concepts, key=lambda c: c[0])])
            element.clear()


def cancers(concepts: list[list[str]]) -> list[list[str]]:
    """Trials call breast cancer "Breast Neoplasms" and "Breast Cancer"; MeSH keeps the two apart, this list doesn't."""
    def site(name: str) -> str:
        return key(re.sub(r"\b(neoplasms?|cancers?|tumou?rs?|of the|of)\b", "", name, flags=re.I))
    first, rest = concepts[0], []
    sites = {site(n) for n in first if re.search("neoplasm", n, re.I)}
    for names in concepts[1:]:
        if any(re.search("cancer", n, re.I) and site(n) in sites for n in names):
            first = first + names
        else:
            rest.append(names)
    return [first, *rest]


def things(descriptors, supplements):
    """(id, kind, names) of each disease and substance, with the names as MeSH writes them."""
    parents = {t.rpartition(".")[0] for _, trees, _, _ in descriptors for t in trees}
    for number, trees, scr, concepts in descriptors + supplements:
        disease = scr == "3" or any(t.startswith(("C", "F")) for t in trees)
        drug = scr in ("1", "2", "4", "5", "6") or any(t.startswith("D") for t in trees)
        if disease:
            # Each concept is a condition of its own: MeSH files steatohepatitis under fatty liver disease.
            for n, names in enumerate(cancers(concepts)):
                yield f"{number}.{n}" if n else number, "Condition", names
        elif drug and any(t in parents for t in trees):
            # A class with drugs of its own below it: only what is called the same, not what belongs to it.
            yield number, "Intervention", concepts[0]
        elif drug:
            main_name, *others = [n for names in concepts for n in names]
            yield number, "Intervention", [main_name, *(n for n in others if scr is None or not SHORT_CODE.match(n))]


def corrected(found: list[tuple[str, str, list[str]]]) -> list[tuple[str, str, list[str]]]:
    """MeSH's conditions with SAME, WRONG and EXTRA applied."""
    conditions = [names for _, kind, names in found if kind == "Condition"]

    def named(name: str) -> list[str] | None:
        wanted = key(name)
        by_main = (names for names in conditions if names and key(names[0]) == wanted)
        return next(by_main, None) or next((names for names in conditions if any(key(n) == wanted for n in names)), None)

    for name, others in WRONG.items():
        wrong = {key(n) for n in others}
        names = named(name)
        names[:] = [n for n in names if key(n) not in wrong]
    for name, second in SAME:
        first, other = named(name), named(second)
        if first is None or other is None:
            raise SystemExit(f"MeSH has no {name if first is None else second}")
        if first is not other:
            first.extend(other)
            other.clear()
    for name, others in EXTRA.items():
        names = named(name)
        if names is None:
            names = [name]
            found.append(("extra-" + key(name), "Condition", names))
        names.extend(others)
    return [thing for thing in found if thing[2]]


def usable(kind: str, name: str) -> bool:
    if not 3 <= len(name) <= MAX_NAME or not key(name):
        return False
    if kind == "Condition":
        return True
    return not SYSTEMATIC.search(name) and not ACRONYM.match(name) and ", " not in name


def abbreviates(short: str, name: str) -> bool:
    """Whether the letters of a short form come in the name in their order: NSCLC isn't short for "Lung Cancer"."""
    letters = iter(key(name))
    return key(name)[:1] == key(short)[:1] and all(letter in letters for letter in key(short) if letter.isalpha())


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--descriptors", required=True)
    parser.add_argument("--supplements", required=True)
    parser.add_argument("--used", required=True)
    parser.add_argument("--output", default=str(OUTPUT))
    args = parser.parse_args()

    mesh = list(things(list(records(args.descriptors, "DescriptorRecord")), list(records(args.supplements, "SupplementalRecord"))))
    known = {key(name) for _, _, names in mesh for name in names if ", " not in name}
    found = corrected([(number, kind, [in_order(name, known) for name in names]) for number, kind, names in mesh])

    used: dict[str, collections.Counter] = {"Condition": collections.Counter(), "Intervention": collections.Counter()}
    spelling: dict[tuple[str, str], collections.Counter] = collections.defaultdict(collections.Counter)
    acronyms: dict[str, collections.Counter] = collections.defaultdict(collections.Counter)
    with open(args.used, newline="", encoding="utf-8") as file:
        for kind, label, count in csv.reader(file):
            kind = "Condition" if kind == "Condition" else "Intervention"
            plain = unicodedata.normalize("NFKC", re.sub(r"[®™©]", "", label))
            for name in {plain, re.sub(r"\s*\([^)]*\)", "", plain), DOSE.sub("", plain)} | set(re.findall(r"\(([^()]+)\)", plain)):
                form = in_order(name.strip(" -,;:("), known)
                used[kind][key(form)] += int(count)
                spelling[kind, key(form)][form] += int(count)
            short = re.fullmatch(r"(.+?)\s*\(([A-Z][A-Za-z0-9-]{1,9})\)", plain)
            if short and kind == "Condition" and sum(c.isupper() for c in short[2]) >= 2 and abbreviates(short[2], short[1]):
                acronyms[short[2]][key(short[1])] += int(count)

    # A name goes to the thing it is the main name of, else to the only one that has it; an ambiguous one to neither.
    owner: dict[tuple[str, str], str | None] = {}
    for main_name in (True, False):
        claims: dict[tuple[str, str], set[str]] = collections.defaultdict(set)
        for number, kind, names in found:
            for form in names[:1] if main_name else names[1:]:
                if usable(kind, form) and (not ACRONYM.match(form) or used[kind][key(form)] >= 5):
                    claims[kind, key(form)].add(number)
        for claim, numbers in claims.items():
            owner.setdefault(claim, next(iter(numbers)) if len(numbers) == 1 else None)
    # "Non-small Cell Lung Cancer (NSCLC)": what most write in brackets after one condition is its short form.
    for short, meanings in acronyms.items():
        owners = collections.Counter()
        for meaning, count in meanings.items():
            if number := owner.get(("Condition", meaning)):
                owners[number] += count
        if not owners:
            continue
        (number, count), total = owners.most_common(1)[0], sum(owners.values())
        if count >= 5 and count >= (0.75 if len(short) > 2 else 0.9) * total:
            owner[("Condition", key(short))] = number
            spelling["Condition", key(short)][short] += count

    lines = []
    extra = collections.defaultdict(list)
    for (kind, name_key), number in owner.items():
        if number:
            extra[kind, number].append(name_key)
    for number, kind, names in found:
        forms: dict[str, str] = {}
        for form in names:
            if usable(kind, form) and owner.get((kind, key(form))) == number:
                forms.setdefault(key(form), form)
        for name_key in extra[kind, number]:
            if name_key not in forms and spelling[kind, name_key]:
                forms[name_key] = spelling[kind, name_key].most_common(1)[0][0]
        if not any(used[kind][k] for k in forms):
            continue
        # The label: a drug's main name when records use it (its brand can be more common), else what records call the thing
        # most, unless that is a short form.
        full = [k for k in forms if not ACRONYM.match(forms[k])] or list(forms)
        main_key = key(names[0])
        label_key = main_key if kind == "Intervention" and main_key in full and used[kind][main_key] else max(
            full, key=lambda k: (used[kind][k], -list(forms).index(k)))
        # In the spelling they use most. Capitals only shout, except in a name with a number: COVID-19.
        spelled = {s: count for s, count in spelling[kind, label_key].items() if any(c.isdigit() for c in s) or s not in (s.lower(), s.upper())}
        label = max(spelled, key=spelled.get) if spelled else forms[label_key]
        if label.isupper() and not ACRONYM.match(label) and not any(c.isdigit() for c in label):
            label = label.lower()
        label = label[:1].upper() + label[1:] if label[1:2].islower() or " " in label else label
        if label in LABELS:
            label, label_key = LABELS[label], key(LABELS[label])
        lines.append((kind, number, label.replace("\t", " "), [forms[k].replace("|", " ") for k in forms if k != label_key]))
    lines.sort(key=lambda line: (line[0], line[2].lower(), line[1]))
    pathlib.Path(args.output).write_text("".join(f"{n}\t{k}\t{label}\t{'|'.join(names)}\n" for k, n, label, names in lines), encoding="utf-8")
    print(f"{len(lines)} things with {sum(len(line[3]) + 1 for line in lines)} names")


if __name__ == "__main__":
    main()

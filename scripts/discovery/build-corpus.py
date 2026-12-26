#!/usr/bin/env python3
"""Offline replay of a bounded research selection. Never fetches or enables acquisition.

ResearchTopic mappings are exact named-topic matches against retained titles. They are
navigation aids, not mechanism assertions, experimental outcomes, or taxonomic equivalence.
"""
import argparse
import collections
import csv
import datetime as dt
import hashlib
import io
import json
from pathlib import Path
import re
import runpy
import unicodedata
import zipfile

ROOT = Path(__file__).resolve().parents[2]
BASE = ROOT / 'catalog/discovery'
FACTS = json.loads((BASE / 'research/api-facts.json').read_text())
ASOF = FACTS['retrievedAt'][:10]
GAZ_URL = 'https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_Gaz_place_national.zip'
FIELDS = ['USPS', 'GEOID', 'NAME', 'INTPTLAT', 'INTPTLONG']
DOMAIN_RULES = {
 'biopharma': r'\b(therap\w*|drug\w*|vaccine\w*|cancer|tumor|tumour|cardiac|heart|brain|neuro\w*|kidney|renal|liver|hepatic|pancrea\w*|skin|lung|diabet\w*|disease\w*|immune|immuno\w*|wound)\b',
 'diagnostics': r'\b(diagnos\w*|biosens\w*|biomarker\w*|detection|detecting|detect|sensor\w*)\b',
 'synbio': r'\b(synthetic biology|genome editing|gene editing|crispr\w*|engineering\s+(?:novel\s+)?(?:cell\w*|microb\w*|protein\w*|enzyme\w*|bacter\w*)|protein engineering|enzyme engineering)\b',
 'industrial': r'\b(biomanufactur\w*|ferment\w*|bioprocess\w*|biofuel\w*|bioplastic\w*|biomaterial\w*|biocatal\w*|bioreactor\w*|methane|biocement\w*)\b',
 'food': r'\b(food\w*|cultured meat|cultivated meat|foodborne|dairy|fermented|probiotic\w*)\b',
 'agriculture': r'\b(agricultur\w*|crop\w*|plant\w*|aquacultur\w*|livestock|cattle|poultry|oyster\w*|mussel\w*|fish\w*|wheat|rice|maize|soybean\w*|rhizosph\w*|seed\w*)\b',
 'environment': r'\b(soil\w*|wastewater|groundwater|bioremediat\w*|remediat\w*|ecosystem\w*|marine|ocean\w*|environment\w*|ecolog\w*|nitrogen cycling|carbon cycling|microbial consorti\w*|microbial electrochem\w*)\b',
 'tools': r'\b(microscop\w*|imaging|sequenc\w*|genom\w*|genetic\w*|rna|dna|protein\w*|mitochond\w*|membrane\w*|microfluid\w*|bioelectronic\w*|spectrom\w*|transcript\w*|microbiom\w*|crispr\w*|enzyme\w*)\b',
}
STRUCTURE_RULES = {
 'brain': r'\bbrain\b', 'heart': r'\bheart\b', 'lungs': r'\blungs?\b',
 'liver': r'\bliver\b', 'kidneys': r'\bkidneys?\b', 'pancreas': r'\bpancrea\w*\b', 'skin': r'\bskin\b',
 'cell-genome': r'\b(genome|genomic|dna|gene editing|crispr\w*)\b',
 'cell-rna': r'\b(rna|mrna|ribosom\w*)\b',
 'cell-energy': r'\bmitochond\w*\b',
 'cell-boundary': r'\b(cell membrane|plasma membrane|membrane protein|membrane fusion|membrane dynamics|membrane remodeling)\b',
 'cell-trafficking': r'\b(protein trafficking|protein glycosylation|protein processing|golgi|endoplasmic reticulum)\b',
 'soil': r'\b(soil\w*|rhizosph\w*)\b',
 'water': r'\b(wastewater|groundwater|freshwater|marine|aquacultur\w*|ocean\w*)\b',
 'cultivation': r'\b(ferment\w*|cell culture|cultured meat|cultivated meat|bioreactor\w*|microbioreactor\w*)\b',
 'products': r'\b(biofuel\w*|bioplastic\w*|biomaterial\w*|biomanufactur\w*|food production|chemical production)\b',
 'quality': r'\b(food safety|foodborne|quality control|process analytics|process monitoring)\b',
}
# The regions of the body that came after the collection. It keeps its reviewed links, and its records from the registries
# are placed on these by the backend's rules (DevelopmentRules), which know them.
LATER_REGIONS = [('eyes','Eyes','body-sensory'),('breast','Breast','body-reproductive'),('bowel','Bowel','body-digestive'),
 ('bladder','Bladder','body-urinary'),('uterus','Uterus and ovaries','body-reproductive'),('prostate','Prostate','body-reproductive'),
 ('blood','Blood','body-circulatory'),('bones','Bones and joints','body-skeletal')]
EXCLUDE = r'\b(workshop\w*|conference\w*|travel|fellowship\w*|training|curriculum|education|educational|instructional|REU|pedagogy|community college|earthquake|quantum computing)\b'
REVIEW_EXCLUSIONS = {
 '2511843': 'Generic materials-characterization equipment; retained title does not establish a biological application.',
 '2511312': 'Generic materials-science microscopy; retained title does not establish a biological application.',
 '2509979': 'Generic elemental environmental analysis; retained title does not establish biotechnology.',
 '2511702': 'Generic elemental mass spectrometry; retained title does not establish a biological application.',
 '2601258': 'Generic oceanographic elemental analysis; retained title does not establish biotechnology.',
 '2532908': 'Electrochemical methane oxidation, not source-supported biological conversion.',
 '2543343': 'Metal-organic-framework membranes, not cell membranes or source-supported biotechnology.',
 '2527226': 'Food distribution logistics, not biotechnology.',
 '2431762': 'Chemical catalytic membrane reactors, not source-supported biotechnology.',
 '2509743': 'Broad agriculture AI testbed; insufficient biological method context in retained fields.',
 '2531126': 'Food-science software infrastructure; insufficient biological method context in retained fields.',
 '2552852': 'Assistive communication device; insufficient biotechnology context in retained fields.',
 '11395366': 'Mentoring award; no specific biotechnology development established by retained title.',
 '11275618': 'Caregiver support intervention rather than biotechnology development.',
 '11297277': 'Transplant allocation policy research rather than biotechnology development.',
 '11237572': 'Clinic/readmission service intervention rather than biotechnology development.',
 '11399869': 'Health disparities intervention; retained fields do not establish biotechnology development.',
 '11412582': 'Working group title with insufficient biotechnology development context.',
}
CITY_ALIASES = {
    ('MO', 'saintlouis'): '2965000',
    ('HI', 'honolulu'): '1571550',
    ('GA', 'athens'): '1303440',
    ('GA', 'augusta'): '1304204',
    ('KY', 'lexington'): '2146027',
    ('TN', 'nashville'): '4752006',
    ('PR', 'sanjuan'): '7276770',
}

def write(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + '\n')

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def norm(value):
    return re.sub('[^a-z0-9]', '', unicodedata.normalize('NFKD', value.lower()).encode('ascii','ignore').decode())

def slug(value):
    return re.sub('[^a-z0-9]+', '-', value.lower()).strip('-')[:100]

def parse_date(value):
    if not value:
        return None
    try:
        return dt.datetime.strptime(value, '%m/%d/%Y').date().isoformat() if '/' in value else dt.date.fromisoformat(value[:10]).isoformat()
    except ValueError:
        return None

def cities(gazetteer):
    if gazetteer:
        raw = Path(gazetteer).read_bytes()
        archive = zipfile.ZipFile(io.BytesIO(raw))
        rows = list(csv.DictReader(io.StringIO(archive.read(archive.namelist()[0]).decode()), delimiter='|'))
        meta = {'sourceUrl': GAZ_URL, 'retrievedAt': ASOF, 'archiveSha256': hashlib.sha256(raw).hexdigest()}
    else:
        saved = json.loads((BASE / 'research/city-points.json').read_text())
        rows, meta = saved['rows'], {k: v for k,v in saved.items() if k != 'rows'}
    index = collections.defaultdict(list)
    for row in rows:
        name = re.sub(r' \(.*\)$', '', row['NAME'])
        name = re.sub(r' (city|town|village|borough|CDP|municipality|city and borough|consolidated government|urban county)$', '', name)
        index[(row['USPS'],norm(name))].append(row)
        for alias,geoid in CITY_ALIASES.items():
            if row['GEOID']==geoid and (row['USPS'],norm(name))!=alias:index[alias].append(row)
    return index, meta

def main(gazetteer):
    collection = json.loads((BASE / 'collection.json').read_text())
    old_policy = json.loads((BASE / 'policy.json').read_text())
    originals = [i for i in collection['items'] if not i['id'].startswith(('ctg-', 'nih-', 'nsf-'))]
    original_keys = {(i['source']['url'], i['source']['contentHash']) for i in originals}
    policies = [p for p in old_policy['sources'] if (p['url'],p['contentHash']) in original_keys]
    index, gaz_meta = cities(gazetteer)
    used_places = {}
    selected = []
    seen_ids, seen_titles, seen_cores = set(), set(), set()
    exclusions = collections.Counter()
    provider_counts = collections.Counter()
    candidates = []
    for b in FACTS['batches']:
        for row in b['records']:
            provider = 'ctg' if b['provider'].startswith('ctg') else b['provider']
            candidates.append((provider, b, row))
    # Round-robin by topic gives each researched concept a chance; industry trial records
    # precede other trials so the example contains named product developers too.
    candidates.sort(key=lambda entry: (0 if entry[0] != 'ctg' or entry[2]['sponsor'].get('class') == 'INDUSTRY' else 1))
    queues = collections.defaultdict(list)
    for p,b,r in candidates:
        queues[(p,b['query'],b['provider'])].append((p,b,r))
    ordered=[]
    for n in range(max(map(len,queues.values()))):
        for q in queues.values():
            if n<len(q):ordered.append(q[n])
    # Two passes reserve space for industry-sponsored trials without discarding public research.
    ordered.sort(key=lambda entry: 0 if entry[0]=='ctg' and entry[2]['sponsor'].get('class')=='INDUSTRY' else 1)
    limits={'nsf':170,'nih':130,'ctg':140}
    for provider,b,row in ordered:
        if provider_counts[provider]>=limits[provider]: continue
        if provider=='nsf':
            native=str(row['id']); title=row['title']; date=parse_date(row.get('date'))
            org=row.get('awardeeName',''); city=row.get('awardeeCity',''); state=row.get('awardeeStateCode',''); country=row.get('awardeeCountryCode','')
            url='https://www.nsf.gov/awardsearch/showAward?AWD_ID='+native
            publisher='U.S. National Science Foundation'; locator='NSF Awards API: title'; kind='ResearchAward'
            if native in REVIEW_EXCLUSIONS: exclusions['reviewed-out-of-scope']+=1;continue
            if re.search(EXCLUDE,title,re.I): exclusions['education-or-out-of-scope']+=1;continue
            domains=[d for d,pattern in DOMAIN_RULES.items() if re.search(pattern,title,re.I)]
            if re.search(r'\b(plant\w*|crop\w*)\b',title,re.I) and 'biopharma' in domains:
                domains.remove('biopharma')
            if not domains:exclusions['no-title-supported-biotech-topic']+=1;continue
            if domains==['environment'] and not re.search(r'\b(bio\w*|microb\w*|bacter\w*|fung\w*|soil|ecosystem|ecolog\w*)\b',title,re.I):
                exclusions['nonbiological-environment']+=1;continue
            summary=f'NSF award {native}, recorded {date}, supports {org}. The award title identifies the research topic below; this funding record does not establish completed results.'
        elif provider=='nih':
            native=str(row['appl_id']); title=row['project_title']; date=parse_date(row.get('award_notice_date'))
            if native in REVIEW_EXCLUSIONS:exclusions['reviewed-out-of-scope']+=1;continue
            if row.get('core_project_num') in seen_cores:continue
            org=row['organization'].get('org_name','');city=row['organization'].get('org_city','');state=row['organization'].get('org_state','');country=row['organization'].get('org_country','')
            url=row['project_detail_url'];publisher='NIH RePORTER';locator='RePORTER Project API: project_title';kind='ResearchAward'
            domains=[d for d,pattern in DOMAIN_RULES.items() if re.search(pattern,title,re.I)] or ['tools']
            summary=f'NIH RePORTER lists award {row["project_num"]} to {org}, with award notice dated {date}. This is funded research, not evidence that the project has achieved its aims.'
        else:
            native=row['identification']['nctId'];title=row['identification']['briefTitle'];date=parse_date(row['status'].get('studyFirstPostDateStruct',{}).get('date'))
            if not any(i.get('type') in ['DRUG','BIOLOGICAL','DIAGNOSTIC_TEST'] for i in row['interventions']):exclusions['non-biomedical-product-study']+=1;continue
            org=row['sponsor'].get('name','');url='https://clinicaltrials.gov/study/'+native;publisher='ClinicalTrials.gov';locator='protocolSection.identificationModule.briefTitle';kind='ClinicalStudy'
            domains=['biopharma']
            if any(i.get('type')=='DIAGNOSTIC_TEST' for i in row['interventions']):domains.append('diagnostics')
            if re.search(r'\b(probiotic|food|nutrition)\w*\b',title,re.I):domains.append('food')
            if re.search(r'\b(CRISPR|gene editing|genome editing)\b',title,re.I):domains.append('synbio')
            phases=', '.join(p.replace('PHASE','Phase ') for p in row['design'].get('phases',[])) or 'Phase not specified'
            summary=f'Registry record {native}, first posted {date}; sponsor: {org}. {phases}. Status at capture: {row["status"].get("overallStatus","UNKNOWN").replace("_"," ").lower()}. Registration is not evidence of efficacy, approval, or current availability.'
        item_id=provider+'-'+native.lower()
        if item_id in seen_ids or title.casefold() in seen_titles:continue
        if not date or date>ASOF or date<'2020-01-01':exclusions['missing-or-outside-date-window']+=1;continue
        if len(title)>480:exclusions['title-too-long']+=1;continue
        associations=[]
        # Only explicit words in the retained title support these topic associations.
        for structure,pattern in STRUCTURE_RULES.items():
            match=re.search(pattern,title,re.I)
            if not match:continue
            # Genomic concepts are not a physical nucleus placement for prokaryotic research.
            if structure=='cell-genome' and re.search(r'\b(bacter\w*|microb\w*|prokaryot\w*|Clostridium|Escherichia)\b',title,re.I):continue
            associations.append({'structureId':structure,'role':'Research topic' if kind=='ResearchAward' else 'Study topic',
                'context':'Topic named in the source title; species, mechanism and subcellular localization are not inferred. '+('Clinical registry context; no efficacy finding is implied.' if provider=='ctg' else 'Funded research scope, not a completed result.'),
                'explanation':f'The source title explicitly names “{match.group(0)}”. This connection is a research-topic index, not proof of a biological mechanism or measured location.',
                'locator':locator})
        geo=[];geo_basis=[]
        if provider=='ctg':
            locations={}
            for j,loc in enumerate(row['locations']):
                point=loc.get('geoPoint',{})
                if not isinstance(point.get('lat'),(int,float)) or not isinstance(point.get('lon'),(int,float)):continue
                label=', '.join(str(loc.get(k,'')) for k in ['city','state','country'] if loc.get(k))
                key=(point['lat'],point['lon'],label)
                locations.setdefault(key,[]).append(j)
            if len(locations)>250:exclusions['too-many-locations']+=1;continue
            for (lat,lon,label),indexes in locations.items():
                geo.append({'label':label,'latitude':lat,'longitude':lon,'role':'Study location',
                    'context':f'Registry-reported study location. Coordinates come from ClinicalTrials.gov geoPoint and may represent a locality; they are not independently surveyed facility positions. {len(row["locations"])} location records in the captured study; duplicate coordinates are grouped.',
                    'locator':'protocolSection.contactsLocationsModule.locations['+','.join(map(str,indexes))+'].{city,state,country,geoPoint}'})
        elif country in ['US','USA','UNITED STATES'] and city and state:
            matches=index.get((state,norm(city)),[])
            if len(matches)==1:
                place=matches[0];used_places[place['GEOID']]={k:place[k] for k in FIELDS}
                field='awardeeCity/awardeeStateCode' if provider=='nsf' else 'organization.org_city/org_state'
                geo.append({'label':f'{city.title()}, {state}, United States','latitude':float(place['INTPTLAT']),'longitude':float(place['INTPTLONG']),
                    'role':'Awardee organization city','context':f'City of the funded organization as reported by the award source; not the research performance site or a facility address. Coordinate is the U.S. Census 2025 representative point for {place["NAME"]}, matched by city/state or a reviewed administrative-name alias.',
                    'locator':f'{field}; Census 2025 Places GEOID {place["GEOID"]}, INTPTLAT/INTPTLONG'})
                geo_basis.append({'sourceUrl':GAZ_URL,**{k:place[k] for k in FIELDS}})
        subjects=[{'id':'organization-'+hashlib.sha256(org.encode()).hexdigest()[:16],'label':org[:500],'kind':'Organization','relation':'Lead sponsor' if provider=='ctg' else 'Awardee'}] if org else []
        if provider=='ctg':
            for intervention in row['interventions'][:20]:
                label=intervention.get('name','')
                if label and len(label)<=500:
                    subjects.append({'id':'intervention-'+hashlib.sha256(label.encode()).hexdigest()[:16],'label':label,'kind':'Intervention','relation':'Registered intervention'})
        license_text='Selected factual identifiers, titles, dates, organization names and location metadata, with Biostox-authored summaries. No abstracts, clinical narratives, investigator/contact details, results tables, images or full documents are republished. Source content can have separate rights; this extraction does not grant reuse rights in the original record.'
        snapshot={'captureFormat':'biostox-public-metadata-extraction-v1','sourceUrl':url,'publisher':publisher,'retrievedAt':b.get('retrievedAt',FACTS['retrievedAt']),
            'apiRequest':b['url'],'apiRequestBody':b['requestBody'],'responseSha256':b['responseSha256'],
            'captureNote':'Allowlisted factual fields from the retrieved official API response. Response hash identifies the received API bytes; the source.contentHash identifies only this retained extraction. Topic associations are deterministic exact-title indexing, not manual scientific adjudication.',
            'facts':row,'editorialSummary':summary,'associationBasis':associations,'geography':geo,'geographySources':geo_basis}
        path=BASE/'sources'/f'{item_id}.json';write(path,snapshot)
        source={'url':url,'title':title,'publisher':publisher,'publishedAt':date,'retrievedAt':b.get('retrievedAt',FACTS['retrievedAt']),
            'contentHash':digest(path),'snapshotPath':f'sources/{item_id}.json','license':license_text}
        item={'id':item_id,'kind':kind,'title':title,'date':date,'summary':summary,'domains':domains,'source':source,
            'evidence':{'text':summary,'kind':'EditorialSummary','locator':('protocolSection.statusModule.studyFirstPostDateStruct; sponsorCollaboratorsModule.leadSponsor; designModule.phases' if provider=='ctg' else 'date; awardeeName; title' if provider=='nsf' else 'award_notice_date; project_num; organization.org_name; project_title')},
            'associations':associations,'subjects':subjects,'geography':geo}
        selected.append(item);seen_ids.add(item_id);seen_titles.add(title.casefold());provider_counts[provider]+=1
        if provider=='nih':seen_cores.add(row.get('core_project_num'))
        basis={'nsf':'https://www.nsf.gov/policies/digital; https://resources.research.gov/common/webapi/awardapisearch-v1.htm',
            'nih':'https://api.reporter.nih.gov/; https://www.nih.gov/about-nih/frequently-asked-questions',
            'ctg':'https://www.nlm.nih.gov/databases/download.html; https://www.nlm.nih.gov/pubs/techbull/ja25/ja25_clinical_trials_screen-scraping.html'}[provider]
        policies.append({'url':url,'contentHash':source['contentHash'],'retention':True,'display':True,'commercialUse':True,
            'reviewBasis':f'Package review {ASOF}: {basis}. Official programmatic public access verified. This permission covers only the selected factual metadata and original editorial text in this exact retained extraction, not contributor abstracts, clinical descriptions, publications, images or other copyrighted expression. U.S. Copyright Office identifies facts and titles as unprotected: https://www.copyright.gov/history/copyright-exhibit/lifecycle/. Census coordinates are federal public geographic facts.'})
    items=originals+selected
    counts=collections.Counter(d for i in items for d in i['domains'])
    source_counts=collections.Counter(i['source']['publisher'] for i in items)
    geographic=sum(bool(i['geography']) for i in items)
    collection['items']=sorted(items,key=lambda i:(i['date'],i['id']),reverse=True)
    collection['dataset'].update({'revision':ASOF+'.2','label':'Biotechnology research and developments','asOf':ASOF,
        'coverage':f'{len(items)} selected source records: {len(originals)} historical agency announcements, {provider_counts["ctg"]} ClinicalTrials.gov study registrations, and {provider_counts["nsf"]+provider_counts["nih"]} NIH/NSF research awards. Captured {ASOF}; not a live feed or comprehensive index. New topic links use explicit source-title mentions, not inferred mechanisms. {geographic} records have supported geographic locations; others remain unmapped. Awards are funding records and trial registration does not establish efficacy or approval.'})
    skin=next(i for i,s in enumerate(collection['structures']) if s['id']=='skin')
    later={region for region,_,_ in LATER_REGIONS}
    collection['structures']=[s for s in collection['structures'] if s['id'] not in later]
    collection['structures'][skin+1:skin+1]=[{**collection['structures'][skin],'id':region,'label':label,'referenceFeatureId':feature}
        for region,label,feature in LATER_REGIONS]
    for structure in collection['structures']:
        if structure['lens']=='cell':structure['context']='Reference animal-cell anatomy. Each association identifies its own research context; topic indexing does not establish organism, mechanism or physical localization in the pictured organelle.'
        if structure['id']=='cell-rna':structure['label']='RNA biology'
        if structure['id']=='water':structure['label']='Water / aquatic environments';structure['context']='Freshwater, groundwater, wastewater and marine research contexts; the specific environment is stated by each source association.'
    write(BASE/'collection.json',collection)
    old_policy.update({'revision':collection['dataset']['revision'],'reviewedOn':ASOF,'collectionHash':digest(BASE/'collection.json'),'sources':policies,
        'scope':'Exact packaged metadata extractions and original editorial text only. Existing bounded agency passages retain their original review. New official API records contain factual titles/identifiers/dates/organizations/locations, not abstracts, clinical narratives, investigator contacts, results tables or media. Source-title indexing establishes a named research topic only, never clinical efficacy, mechanism, species equivalence or precise biological localization. These package grants do not enable acquisition, establish general source permissions or license original third-party content.'})
    write(BASE/'policy.json',old_policy)
    write(BASE/'research/city-points.json',{**gaz_meta,'rows':sorted(used_places.values(),key=lambda r:r['GEOID'])})
    report={'recordCount':len(items),'newSourceCounts':dict(provider_counts),'publisherCounts':dict(source_counts),'domainCounts':dict(counts),
        'structureCounts':dict(collections.Counter(a['structureId'] for i in items for a in i['associations'])),
        'geographicRecords':geographic,'geographicPlacements':sum(len(i['geography']) for i in items),'unmappedGeographicRecords':len(items)-geographic,
        'industrySponsoredStudies':sum(i['id'].startswith('ctg-') and json.loads((BASE/i['source']['snapshotPath']).read_text())['facts']['sponsor'].get('class')=='INDUSTRY' for i in selected),
        'excludedCandidateReasons':dict(exclusions),'retrievalFailures':FACTS['failures'],'collectionSha256':digest(BASE/'collection.json'),'policySha256':digest(BASE/'policy.json')}
    write(BASE/'research/report.json',report)
    write(BASE/'research/reviewed-exclusions.json',REVIEW_EXCLUSIONS)
    # Restore the separately reviewed application indexes and primary company announcements.
    if (BASE/'research/industry-consumer-facts.json').exists():
        runpy.run_path(str(Path(__file__).with_name('enrich-industry-consumer.py')))['enrich']()
    # Regenerating source snapshots must not silently discard the separately reviewed issuer links.
    if (ROOT/'catalog/research/market-identities.json').exists():
        runpy.run_path(str(Path(__file__).with_name('enrich-market-companies.py')))['enrich']()
    print((BASE/'research/report.json').read_text())

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--gazetteer');main(parser.parse_args().gazetteer)

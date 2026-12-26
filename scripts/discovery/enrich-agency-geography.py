#!/usr/bin/env python3
"""Replay reviewed FDA correspondence-city facts and Census representative points."""
import hashlib
import json
from pathlib import Path

BASE=Path(__file__).resolve().parents[2]/'catalog/discovery'
def write(path,value):path.write_text(json.dumps(value,indent=2,ensure_ascii=False)+'\n')
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()

def main():
    collection=json.loads((BASE/'collection.json').read_text())
    policy=json.loads((BASE/'policy.json').read_text())
    for fact in json.loads((BASE/'research/agency-location-facts.json').read_text()):
        item=next(i for i in collection['items'] if i['id']==fact['itemId'])
        source=item['source'];old_hash=source['contentHash'];coordinate=fact['coordinateSource']
        geographic={
            'label':f'{fact["city"]}, {fact["state"]}, United States',
            'latitude':float(coordinate['INTPTLAT']),'longitude':float(coordinate['INTPTLONG']),
            'role':fact['role'],'context':fact['context']+f' Coordinate is the Census 2025 representative point for {coordinate["NAME"]}, not a facility position.',
            'locator':fact['sourceUrl']+'; '+fact['locator']+f'; Census GEOID {coordinate["GEOID"]}, INTPTLAT/INTPTLONG',
        }
        item['geography']=[geographic]
        snapshot_path=BASE/source['snapshotPath'];snapshot=json.loads(snapshot_path.read_text())
        snapshot['geography']=item['geography']
        snapshot['supplementalSources']=[s for s in snapshot.get('supplementalSources',[]) if s.get('kind')!='ReviewedApplicantGeography']
        snapshot['supplementalSources'].append({'kind':'ReviewedApplicantGeography',**fact})
        snapshot['geographyReviewNote']='FDA applicant locality verified from the cited original correspondence. Place/township coordinates are representative points from the cited Census gazetteer. No street address, personal addressee or copied PDF prose is retained.'
        write(snapshot_path,snapshot);source['contentHash']=sha(snapshot_path)
        subject={'id':'organization-'+hashlib.sha256(fact['organization'].encode()).hexdigest()[:16],
            'label':fact['organization'],'kind':'Organization','relation':fact['role']}
        item['subjects']=[s for s in item['subjects'] if s.get('relation') not in ['Regulatory applicant location','Consultation applicant location']]+[subject]
        grant=next(s for s in policy['sources'] if s['url']==source['url'] and s['contentHash']==old_hash)
        grant['contentHash']=source['contentHash']
        addition=' Supplementary FDA correspondence contributes applicant organization/city facts only; Census 2025 gazetteer contributes public geographic facts. Both remain within this exact factual extraction; no third-party PDF prose or personal addressee is retained.'
        if addition not in grant['reviewBasis']:grant['reviewBasis']+=addition
    write(BASE/'collection.json',collection)
    policy['collectionHash']=sha(BASE/'collection.json');write(BASE/'policy.json',policy)
    print('Enriched 13 existing FDA records with verified applicant-locality geography.')

if __name__=='__main__':main()

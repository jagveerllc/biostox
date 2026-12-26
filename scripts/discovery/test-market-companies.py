#!/usr/bin/env python3
"""Focused identity-boundary regressions; no network or market-price calls."""
import copy
import importlib.util
import json
from pathlib import Path
import unittest

SCRIPT = Path(__file__).with_name('enrich-market-companies.py')
SPEC = importlib.util.spec_from_file_location('market_companies', SCRIPT)
MARKET = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MARKET)

class MarketIdentityTests(unittest.TestCase):
    def setUp(self):
        self.collection = json.loads((MARKET.BASE / 'collection.json').read_text())
        self.identities = json.loads(MARKET.IDENTITIES.read_text())

    @staticmethod
    def read_snapshot(path):
        return json.loads((MARKET.BASE / path).read_text())

    def mappings(self):
        return MARKET.expected_mappings(self.collection, self.identities, self.read_snapshot)[0]

    def test_reviewed_packet_counts_and_distinct_partner_roles(self):
        mapped = self.mappings()
        self.assertEqual((len(mapped), sum(map(len, mapped.values()))), (54, 55))
        self.assertEqual({m['symbol'] for m in mapped['fda-casgevy-approval-2023']}, {'VRTX', 'CRSP'})
        self.assertEqual(mapped['fda-ohtuvayre-approval-2024'][0]['role'], 'Current parent after acquisition')
        self.assertEqual(mapped['fda-leqembi-traditional-approval-2023'][0]['role'], 'Co-commercialization partner')

    def test_case_changed_alias_is_rejected(self):
        self.identities['issuers'][0]['aliases'][0] = 'abbvie'
        with self.assertRaises(AssertionError): self.mappings()

    def test_new_item_is_not_promoted_by_an_existing_alias(self):
        clone = copy.deepcopy(next(i for i in self.collection['items'] if i['id'] == 'ctg-nct07896434'))
        clone['id'] = 'ctg-unreviewed'
        self.collection['items'].append(clone)
        self.assertNotIn(clone['id'], self.mappings())

    def test_duplicate_alias_is_rejected(self):
        self.identities['issuers'][1]['aliases'].append(self.identities['issuers'][0]['aliases'][0])
        with self.assertRaises(AssertionError): self.mappings()

    def test_changed_source_sponsor_is_rejected(self):
        self.identities['issuers'][0]['itemEvidence'][0]['sourceOrganization'] = 'Pfizer'
        with self.assertRaises(AssertionError): self.mappings()

    def test_intervention_cannot_replace_a_lead_sponsor(self):
        item = next(i for i in self.collection['items'] if i['id'] == 'ctg-nct07896434')
        for subject in item['subjects']:
            if subject['relation'] == 'Lead sponsor': subject['relation'] = 'Registered intervention'
        with self.assertRaises(AssertionError): self.mappings()

    def test_unknown_item_evidence_is_rejected(self):
        self.identities['issuers'][0]['itemEvidence'][0]['itemId'] = 'ctg-unknown'
        with self.assertRaises(AssertionError): self.mappings()

if __name__ == '__main__':
    unittest.main()

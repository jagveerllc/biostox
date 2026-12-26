/** Synthetic Explore API responses for tests. Not imported by application code. */
import type {
  DiscoveryStructure,
  ExploreCard,
  ExploreDevelopment,
  ExplorePlacesResult,
  ExploreQueryResult,
  ExploreSource,
  ExploreSubjectsResult,
  ExploreTaxonomy,
  Funding,
  NearbyTrials,
  QuarterReview,
} from './explore.types';

const structure = (
  id: string,
  lens: DiscoveryStructure['lens'],
  label: string,
  context = 'Test context'
): DiscoveryStructure => ({
  id,
  lens,
  label,
  parentId: null,
  referenceFeatureId: id,
  context,
  presetIds: [],
});

export function testTaxonomy(): ExploreTaxonomy {
  return {
    revision: 1,
    lenses: [
      { id: 'markets', label: 'Markets' },
      { id: 'globe', label: 'Globe' },
      { id: 'network', label: 'Network' },
      { id: 'body', label: 'Body' },
      { id: 'cell', label: 'Cell' },
      { id: 'laboratory', label: 'Laboratory' },
    ],
    structures: [
      structure('brain', 'body', 'Brain', 'Human'),
      structure('heart', 'body', 'Heart', 'Human'),
      structure('cell-genome', 'cell', 'Nucleus / DNA'),
      structure('cell-rna', 'cell', 'RNA biology'),
      structure('lab-sequencing', 'laboratory', 'Sequencing'),
    ],
    domains: [
      { id: 'biopharma', label: 'Biopharma' },
      { id: 'tools', label: 'Tools and infrastructure' },
    ],
  };
}

export function testCard(overrides: Partial<ExploreCard> = {}): ExploreCard {
  return {
    id: 'test-announcement',
    kind: 'Announcement',
    title: 'Test development',
    date: '2026-11-01',
    publisher: 'Test publisher',
    summary: 'Synthetic summary',
    domains: ['biopharma'],
    structureIds: ['brain', 'cell-rna'],
    placeCount: 1,
    companies: ['TEST'],
    enriched: false,
    ...overrides,
  };
}

export function testQueryResult(overrides: Partial<ExploreQueryResult> = {}): ExploreQueryResult {
  return {
    total: 2,
    items: [
      testCard(),
      testCard({
        id: 'ctg-nct0000002',
        kind: 'ClinicalStudy',
        title: 'Second development',
        date: '2026-10-01',
        structureIds: ['heart'],
        placeCount: 0,
        companies: [],
      }),
    ],
    nextCursor: null,
    searchedNames: [],
    closestNames: [],
    subjectLabel: null,
    withLabel: null,
    facets: {
      lenses: {
        markets: 1,
        globe: 1,
        network: 2,
        body: 2,
        cell: 1,
        ecosystem: 0,
        bioprocess: 0,
        industry: 0,
        consumer: 0,
        laboratory: 0,
      },
      structures: { brain: 1, heart: 1, 'cell-rna': 1, 'lab-sequencing': 0 },
      domains: { biopharma: 2, tools: 0 },
      companies: [{ symbol: 'TEST', exchange: 'NASDAQ', name: 'Example Biotechnology', count: 1 }],
      study: {},
      kinds: {
        ClinicalStudy: 0,
        ResearchAward: 0,
        Approval: 1,
        FdaDate: 0,
        Preprint: 0,
        Filing: 0,
        News: 0,
        Announcement: 1,
      },
    },
    freshness: { updatedAt: '2026-11-25T10:00:00Z', sources: 4, failing: 0 },
    ...overrides,
  };
}

/** A study's `results` fact: one outcome with two arms and a comparison. */
export function testResults() {
  return {
    primary: 1,
    outcomes: [
      {
        measure: 'Progression-free survival',
        timeFrame: 'Up to 21 months',
        shows: 'Median (95% Confidence Interval)',
        unit: 'Months',
        arms: [
          { title: 'Example drug', participants: 410 },
          { title: 'Placebo', participants: 1206 },
        ],
        rows: [{ values: ['8.8 (7.6 to 9.2)', '4.9 (4.7 to 5.5)'] }],
        comparisons: [
          {
            arms: ['Example drug', 'Placebo'],
            estimate: 'Hazard Ratio (HR) 0.52 (95% CI 0.43 to 0.64)',
            pValue: '<0.00001',
            method: 'Log Rank',
          },
        ],
      },
    ],
  };
}

export function testDevelopment(overrides: Partial<ExploreDevelopment> = {}): ExploreDevelopment {
  return {
    id: 'test-announcement',
    kind: 'Announcement',
    title: 'Test development',
    date: '2026-11-01',
    summary: 'Synthetic summary',
    url: 'https://example.org/source',
    publisher: 'Test publisher',
    license: 'Test only',
    firstSeenAt: '2026-11-02T00:00:00Z',
    changedAt: '2026-11-02T00:00:00Z',
    domains: ['biopharma'],
    facts: { status: 'RECRUITING', phases: ['PHASE2'], amount: 1250000 },
    evidence: {
      text: 'Synthetic evidence summary',
      kind: 'EditorialSummary',
      locator: 'Paragraph 1',
    },
    associations: [
      {
        structureId: 'brain',
        lens: 'body',
        basis: 'rule',
        role: 'Disease context',
        context: 'Human',
        explanation: 'The source title explicitly names “Brain”.',
        locator: 'Title',
        matchedText: 'Brain',
      },
      {
        structureId: 'cell-rna',
        lens: 'cell',
        basis: 'curated',
        role: 'Mechanism',
        context: 'Molecular function',
        explanation: 'Test source identifies RNA mechanism',
        locator: 'Paragraph 1',
        matchedText: null,
      },
    ],
    subjects: [
      {
        id: 'organization-0123456789abcdef',
        label: 'Test Org',
        kind: 'Organization',
        relation: 'Lead sponsor',
      },
    ],
    places: [
      {
        key: '42.3601,-71.0589',
        label: 'Boston, MA',
        latitude: 42.3601,
        longitude: -71.0589,
        role: 'Study site',
        context: 'Test site',
        precision: 'exact',
      },
    ],
    companies: [
      {
        symbol: 'TEST',
        exchange: 'NASDAQ',
        name: 'Example Biotechnology',
        role: 'Sponsor',
        sourceUrl: 'https://example.org/company',
        basis: 'curated',
      },
    ],
    enrichment: null,
    qualifier:
      'An announcement is its publisher’s own account. Its claims are not independent findings.',
    related: [testCard({ id: 'ctg-nct0000002', title: 'Second development' })],
    ...overrides,
  };
}

export function testSubjects(
  overrides: Partial<ExploreSubjectsResult> = {}
): ExploreSubjectsResult {
  return {
    total: 2,
    items: [
      {
        id: 'organization-0123456789abcdef',
        label: 'Test Org',
        kind: 'Organization',
        count: 2,
        alsoCalled: [],
      },
      {
        id: 'intervention-0123456789abcdef',
        label: 'Test Drug',
        kind: 'Intervention',
        count: 1,
        alsoCalled: ['TD-1234', 'Testia'],
      },
    ],
    kindCounts: { Organization: 1, Intervention: 1 },
    nextCursor: null,
    subjectId: null,
    ...overrides,
  };
}

export function testPlaces(): ExplorePlacesResult {
  return {
    located: 1,
    cells: [
      { key: '42.4,-71.1', latitude: 42.36, longitude: -71.06, count: 1, label: 'Boston, MA' },
    ],
  };
}

export function testSources(): ExploreSource[] {
  return [
    {
      key: 'ctgov',
      label: 'ClinicalTrials.gov',
      publisher: 'U.S. National Library of Medicine',
      enabled: true,
      lastSuccessAt: '2026-11-25T08:00:00Z',
      lastAttemptAt: '2026-11-25T10:00:00Z',
      lastError: 'http-503: The source answered 503 Service Unavailable.',
      itemCount: 1200,
      newLast24h: 14,
      nextRunAt: '2026-11-25T16:00:00Z',
      terms: 'Factual fields only; see https://www.nlm.nih.gov/databases/download.html.',
    },
    {
      key: 'nsf',
      label: 'NSF Awards',
      publisher: 'U.S. National Science Foundation',
      enabled: false,
      lastSuccessAt: null,
      lastAttemptAt: null,
      lastError: null,
      itemCount: 0,
      newLast24h: 0,
      nextRunAt: null,
      terms: 'Factual award fields.',
    },
  ];
}

export function testFunding(overrides: Partial<Funding> = {}): Funding {
  return {
    awards: 14,
    total: 2,
    nih: { awards: 12, reported: 11, usd: 5_260_000 },
    nsf: { awards: 2, reported: 0, usd: null },
    from: '2024-03-04',
    through: '2026-12-09',
    rows: [
      {
        id: 'organization-1',
        label: 'Harbor University',
        place: 'Boston, MA',
        awards: 13,
        nih: { awards: 12, reported: 11, usd: 5_260_000 },
        nsf: { awards: 1, reported: 0, usd: null },
        latest: '2026-12-09',
      },
      {
        id: 'organization-2',
        label: 'Lake Institute',
        place: null,
        awards: 1,
        nih: { awards: 0, reported: 0, usd: null },
        nsf: { awards: 1, reported: 0, usd: null },
        latest: '2024-03-04',
      },
    ],
    ...overrides,
  };
}

/** A running quarter for a topic, on day 83 of it. */
export function testQuarter(overrides: Partial<QuarterReview> = {}): QuarterReview {
  const none = { awards: 0, reported: 0, usd: null };
  return {
    quarter: '2026q4',
    label: 'Q4 2026',
    from: '2026-10-01',
    through: '2026-12-22',
    beforeFrom: '2026-07-01',
    beforeThrough: '2026-09-21',
    running: true,
    watchedSince: '2026-08-15',
    counts: [
      { id: 'ClinicalStudy', label: 'New clinical studies', now: 1240, before: 1300 },
      { id: 'Phase1', label: 'Phase 1', now: 0, before: 0 },
      { id: 'Phase3', label: 'Phase 3', now: 12, before: 9 },
      { id: 'Completed', label: 'Reached their main completion date', now: 4, before: 4 },
      { id: 'Stopped', label: 'Stopped early', now: 1, before: null },
      { id: 'ResearchAward', label: 'Research awards', now: 3, before: 0 },
    ],
    dollars: { nih: { awards: 3, reported: 3, usd: 1_200_000 }, nsf: none },
    dollarsBefore: { nih: none, nsf: none },
    lists: [
      {
        kind: 'Stopped',
        total: 1,
        items: [
          {
            id: 'study-1',
            title: 'Drug A in lupus',
            date: '2026-11-03',
            organization: 'Harbor Bio',
            phases: ['Phase2', 'Phase3'],
            whyStopped: 'Slow enrollment',
          },
        ],
      },
      {
        kind: 'Phase3',
        total: 12,
        items: [
          {
            id: 'study-2',
            title: 'Drug B in lupus',
            date: '2026-12-01',
            organization: null,
            phases: ['Phase3'],
            whyStopped: null,
          },
        ],
      },
    ],
    newcomers: [
      {
        kind: 'Organization',
        total: 30,
        items: [{ id: 'organization-1', label: 'Harbor Bio', studies: 2 }],
      },
    ],
    subjects: [],
    ...overrides,
  };
}

export function testNearby(overrides: Partial<NearbyTrials> = {}): NearbyTrials {
  const trial: NearbyTrials['items'][number] = {
    id: 'ctg-1',
    title: 'Drug A in lupus',
    sponsor: 'Harbor Bio',
    phases: ['Phase2', 'Phase3'],
    sex: 'FEMALE',
    minimumAge: '18 Years',
    maximumAge: '65 Years',
    healthyVolunteers: false,
    updated: '2026-11-02',
    url: 'https://clinicaltrials.gov/study/NCT00000001',
    nearest: 'Boston, Massachusetts, United States',
    kilometers: 0,
    places: 1,
  };
  return {
    place: { key: '42.3601,-71.0589', label: 'Boston, Massachusetts, United States' },
    within: 50,
    total: 2,
    items: [
      trial,
      {
        ...trial,
        id: 'ctg-2',
        title: 'Drug B in lupus',
        sponsor: null,
        phases: [],
        sex: 'ALL',
        minimumAge: '6 Months',
        maximumAge: null,
        healthyVolunteers: true,
        updated: null,
        nearest: 'Worcester, Massachusetts, United States',
        kilometers: 45,
        places: 3,
      },
    ],
    subjects: [],
    ...overrides,
  };
}

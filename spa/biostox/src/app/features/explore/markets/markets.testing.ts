import type { CompanyPipeline, FdaDate, MarketDetail, PipelineStudy } from './markets.api';

export function testStudy(overrides: Partial<PipelineStudy> = {}): PipelineStudy {
  return {
    id: 'ctg-nct00000001',
    title: 'A Study',
    eventDate: '2026-11-20',
    stage: 'PHASE2',
    phases: ['PHASE2'],
    status: 'RECRUITING',
    statusGroup: 'active',
    interventions: [],
    conditions: [],
    enrollment: null,
    primaryCompletionDate: null,
    primaryCompletionDateType: null,
    completionDate: null,
    hasResults: null,
    whyStopped: null,
    ...overrides,
  };
}

export function testFdaDate(overrides: Partial<FdaDate> = {}): FdaDate {
  return {
    id: 'fda-decision-0001551152-2027-03-31',
    title: 'FDA decision on Drug A (AbbVie)',
    eventDate: '2026-12-01',
    event: 'DECISION',
    due: '2027-03-31',
    dateChanged: false,
    drug: 'Drug A',
    committee: null,
    topic: null,
    ...overrides,
  };
}

export function testPipeline(overrides: Partial<CompanyPipeline> = {}): CompanyPipeline {
  return {
    symbol: 'ABBV',
    kinds: [],
    studyCount: 0,
    studies: [],
    upcoming: [],
    fdaDates: [],
    changes: [],
    ...overrides,
  };
}

export function testMarketDetail(overrides: Partial<MarketDetail> = {}): MarketDetail {
  return {
    issuer: {
      symbol: 'ABBV',
      exchange: 'NYSE',
      name: 'AbbVie Inc.',
      identitySourceUrl: 'https://www.sec.gov/cgi-bin/browse-edgar?CIK=0001551152',
      developmentCount: 3,
      currency: 'USD',
    },
    quote: null,
    bars: null,
    barsProvider: null,
    ...overrides,
  };
}

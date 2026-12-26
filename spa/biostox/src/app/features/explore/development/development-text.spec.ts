import {
  basisLabel,
  changeParts,
  changeValue,
  factLabel,
  factRows,
  formatDay,
  fullDate,
  kindLabel,
  relativeDay,
  safeUrl,
  withoutCaveats,
  pubMedUrl,
} from './development-text';

describe('Development text', () => {
  it('lists known facts first, in order, as words', () => {
    expect(
      factRows({
        custom_note: 'Kept',
        amount: 1250000,
        status: 'NOT_YET_RECRUITING',
        phases: ['EARLY_PHASE1', 'PHASE2'],
        enrollment: 1200,
        studyType: 'NA',
        conditions: ['Asthma', ' ', 'COPD'],
        nested: { ignored: true },
        empty: '',
      })
    ).toEqual([
      { key: 'phases', label: 'Phase', value: 'Early phase 1, Phase 2' },
      { key: 'status', label: 'Status', value: 'Not yet recruiting' },
      { key: 'studyType', label: 'Study type', value: 'Not applicable' },
      { key: 'enrollment', label: 'Enrollment', value: '1,200' },
      { key: 'conditions', label: 'Conditions', value: 'Asthma, COPD' },
      { key: 'amount', label: 'Amount', value: '$1,250,000' },
      { key: 'custom_note', label: 'Custom note', value: 'Kept' },
    ]);
    expect(factRows(null)).toEqual([]);
  });

  it('reads what a study measures, its arms, who can join and its drugs’ other names', () => {
    const rows = factRows({
      whyStopped: 'Slow enrollment',
      otherNames: { semaglutide: ['Ozempic', 'Wegovy'], placebo: [] },
      arms: [{ label: 'High dose', type: 'EXPERIMENTAL' }, { label: 'Placebo' }],
      primaryOutcomes: [{ measure: 'Change in HbA1c', timeFrame: 'Week 40' }],
      sex: 'ALL',
      minimumAge: '18 Years',
      masking: 'QUADRUPLE',
      conditionAncestors: ['D004700'],
      conditionTerms: [{ term: 'Obesity', id: 'D009765' }],
    });
    expect(rows.map((r) => [r.label, r.value])).toEqual([
      ['Why it stopped', 'Slow enrollment'],
      ['Also called', 'semaglutide: Ozempic, Wegovy'],
      ['Arms', 'High dose (experimental); Placebo'],
      ['What it measures', 'Change in HbA1c (Week 40)'],
      ['Who can join', 'All sexes'],
      ['Youngest age', '18 Years'],
      ['Masking', 'Quadruple'],
    ]);
  });

  it('says what the FDA is to do and when, in words', () => {
    const rows = factRows({
      fdaEvent: 'ADVISORY_COMMITTEE',
      dueDate: '2027-02-10',
      status: 'DATE_CHANGED',
      committee: 'Oncologic Drugs Advisory Committee',
      docket: 'FDA-2026-N-1234',
    });
    expect(rows.map((r) => [r.label, r.value])).toEqual([
      ['What is due', 'Advisory committee'],
      ['FDA date', 'Feb 10, 2027'],
      ['Status', 'Date changed'],
      ['Advisory committee', 'Oncologic Drugs Advisory Committee'],
      ['Docket', 'FDA-2026-N-1234'],
    ]);
  });

  it('reads an SEC filing’s form, items and dates, with its item codes folded into the items', () => {
    expect(
      factRows({
        form: '8-K',
        accessionNumber: '0001551152-26-000033',
        filingDate: '2026-10-30',
        reportDate: '2026-10-28',
        items: ['Results of operations', 'Financial statements and exhibits'],
        itemCodes: ['2.02', '9.01'],
        cik: '0001551152',
        filer: 'AbbVie Inc.',
        sic: '2834',
        industry: 'Pharmaceutical Preparations',
      })
    ).toEqual([
      { key: 'form', label: 'Form', value: '8-K' },
      {
        key: 'items',
        label: 'Items',
        value: 'Results of operations, Financial statements and exhibits',
      },
      { key: 'filingDate', label: 'Filed', value: 'Oct 30, 2026' },
      { key: 'reportDate', label: 'Period of report', value: 'Oct 28, 2026' },
      { key: 'accessionNumber', label: 'Accession number', value: '0001551152-26-000033' },
      { key: 'filer', label: 'Filer', value: 'AbbVie Inc.' },
      { key: 'cik', label: 'CIK', value: '0001551152' },
      { key: 'industry', label: 'Industry', value: 'Pharmaceutical Preparations' },
      { key: 'sic', label: 'SIC code', value: '2834' },
    ]);
    expect(kindLabel('Filing')).toBe('SEC filing');
  });

  it('reads a study’s milestones, and a changed fact’s values as its row shows them', () => {
    expect(
      factRows({
        hasResults: true,
        resultsFirstPostedDate: '2026-11-30',
        completionDate: '2027-06',
        primaryCompletionDate: '2027-01-15',
        primaryCompletionDateType: 'ESTIMATED',
      })
    ).toEqual([
      {
        key: 'primaryCompletionDate',
        label: 'Primary completion',
        value: 'Jan 15, 2027 (estimated)',
      },
      { key: 'completionDate', label: 'Completion', value: 'Jun 2027' },
      { key: 'hasResults', label: 'Results posted', value: 'Yes' },
      { key: 'resultsFirstPostedDate', label: 'Results first posted', value: 'Nov 30, 2026' },
    ]);
    expect(factLabel('status')).toBe('Status');
    expect(factLabel('publishedDoi')).toBe('Journal DOI');
    expect(factLabel('someNewFact')).toBe('Some new fact');
    expect(changeValue('status', 'ACTIVE_NOT_RECRUITING')).toBe('Active not recruiting');
    expect(changeValue('phases', 'PHASE2, PHASE3')).toBe('Phase 2, Phase 3');
    expect(changeValue('enrollment', '1200')).toBe('1,200');
    expect(changeValue('amount', '1300000')).toBe('$1,300,000');
    expect(changeValue('hasResults', 'true')).toBe('Yes');
    expect(changeValue('primaryCompletionDate', '2027-01-15')).toBe('Jan 15, 2027');
    expect(changeValue('publishedDoi', null)).toBe('none');
    expect(changeValue('version', '2')).toBe('2');
    expect(changeParts('status', null, 'RECRUITING')).toEqual({
      label: 'Status',
      before: 'none',
      after: 'Recruiting',
    });
    expect(changeParts('publishedDoi', null, '10.1/x')).toEqual({
      label: 'Journal DOI',
      before: null,
      after: '10.1/x',
    });
    expect(changeParts('resultsPublished', null, 'Results (PMID 1)')).toEqual({
      label: 'Results published',
      before: null,
      after: 'Results (PMID 1)',
    });
    expect(pubMedUrl('33378609')).toBe('https://pubmed.ncbi.nlm.nih.gov/33378609/');
  });

  it('shortens long lists and keeps text as it came', () => {
    const conditions = Array.from({ length: 15 }, (_, i) => `C${i}`);
    expect(factRows({ conditions })[0].value).toMatch(/C11 and 3 more$/);
    expect(factRows({ sponsor: '<b>Acme</b>' })[0].value).toBe('<b>Acme</b>');
  });

  it('reads dates as dates and keeps a feed’s id out of the record’s facts', () => {
    expect(
      factRows({
        feed: 'fda-press-releases',
        publishedAt: '2026-12-03T11:11:03.0000000-05:00',
        startDate: '2027-01',
        firstPostedDate: '2026-11-02',
        projectNumber: '2026-11',
      })
    ).toEqual([
      { key: 'startDate', label: 'Start', value: 'Jan 2027' },
      { key: 'firstPostedDate', label: 'First posted', value: 'Nov 2, 2026' },
      { key: 'projectNumber', label: 'Project number', value: '2026-11' },
      { key: 'publishedAt', label: 'Published', value: 'Dec 3, 2026' },
    ]);
  });

  it('formats calendar days without the viewer’s time zone, and instants with it', () => {
    expect(formatDay('2026-11-02')).toBe('Nov 2, 2026');
    expect(fullDate('2026-11-02')).toBe('November 2, 2026');
    expect(formatDay('2026-11')).toBe('Nov 2026');
    expect(formatDay('2026-02-30')).toBeNull();
    expect(formatDay('not a date')).toBeNull();
    expect(fullDate('not a date')).toBe('not a date');
    expect(formatDay('2026-12-03T16:11:03.1234567Z')).toMatch(/^Dec [34], 2026$/);
    expect(fullDate('2026-12-03T16:11:03Z')).toMatch(
      /^December [34], 2026 at \d{1,2}:\d{2}\s[AP]M /
    );
  });

  it('says how long ago a day was, in calendar days', () => {
    const now = new Date(2026, 11, 7, 9, 30).getTime();
    expect(relativeDay('2026-12-07', now)).toBe('today');
    expect(relativeDay('2026-12-06', now)).toBe('yesterday');
    expect(relativeDay('2026-12-02', now)).toBe('5 days ago');
    expect(relativeDay('2026-11-20', now)).toBe('2 weeks ago');
    expect(relativeDay('2026-08-01', now)).toBe('4 months ago');
    expect(relativeDay('2026-10-30', now)).toBe('1 month ago');
    expect(relativeDay('2023-11-01', now)).toBe('3 years ago');
    expect(relativeDay('2026-12-10', now)).toBe('in 3 days');
    expect(relativeDay(new Date(2026, 11, 6, 23, 0).toISOString(), now)).toBe('yesterday');
    expect(relativeDay('2026-11', now)).toBeNull();
    expect(relativeDay('soon', now)).toBeNull();
  });

  it('names kinds and bases, strips repeated caveats and allows only https links', () => {
    expect(kindLabel('ResearchAward')).toBe('Research award');
    expect(kindLabel('Unknown')).toBe('Development');
    expect(basisLabel('rule')).toBe('Topic match');
    expect(
      withoutCaveats(
        'Phase 2. Registration is not evidence of efficacy, approval, or current availability.'
      )
    ).toBe('Phase 2.');
    expect(safeUrl('https://example.org/a')).toBe('https://example.org/a');
    expect(safeUrl('javascript:alert(1)')).toBeNull();
    expect(safeUrl('http://example.org')).toBeNull();
    expect(safeUrl('https://user:pw@example.org')).toBeNull();
  });
});

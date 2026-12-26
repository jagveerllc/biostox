import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideTestFollows } from '@/core/follows/follows.testing';
import { testDevelopment, testResults, testTaxonomy } from '@/core/intelligence/explore.testing';
import type { ExploreDevelopment } from '@/core/intelligence/explore.types';
import { DevelopmentDetailComponent } from './development-detail.component';

function render(item: ExploreDevelopment, inputs: Record<string, unknown> = {}) {
  TestBed.configureTestingModule({ providers: [provideRouter([]), provideTestFollows()] });
  const fixture = TestBed.createComponent(DevelopmentDetailComponent);
  fixture.componentRef.setInput('item', item);
  fixture.componentRef.setInput('structures', testTaxonomy().structures);
  for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
  fixture.detectChanges();
  return {
    fixture,
    component: fixture.componentInstance,
    element: fixture.nativeElement as HTMLElement,
  };
}

describe('Development detail', () => {
  it('links to a reviewed program and cites the organization without replacing the subject', () => {
    const { element } = render(
      testDevelopment({
        programs: [
          {
            id: 'casgevy',
            name: 'Casgevy',
            role: 'FDA approval',
            application: 'Sickle cell disease',
          },
        ],
        subjects: [
          {
            id: 'organization-1',
            label: 'YALE UNIVERSITY',
            kind: 'Organization',
            relation: 'Awardee',
            identity: {
              id: 'ror-03v76x132',
              name: 'Yale University',
              symbol: null,
              relationship: 'spelling',
              sourceUrl: 'https://ror.org/03v76x132',
              locator: 'ROR',
            },
          },
        ],
      }),
      { mode: 'page', slug: 'acme' }
    );
    expect(element.querySelector('.program')?.getAttribute('href')).toBe(
      '/w/acme/programs/casgevy'
    );
    expect(element.querySelector('.chips a')?.getAttribute('href')).toBe(
      '/w/acme/s/organization-1'
    );
    expect(element.querySelector('a[href="https://ror.org/03v76x132"]')?.textContent).toContain(
      'Yale University'
    );
  });

  it('shows facts, the matched text per lens, subjects, places, companies, the source and the qualifier once', () => {
    const { element } = render(testDevelopment(), { lens: 'cell' });
    expect(element.querySelector('h2')?.textContent).toContain('Test development');
    expect(element.querySelectorAll('[data-testid="record-note"]')).toHaveLength(1);
    expect(element.querySelector('[data-testid="record-label"]')).toBeNull();
    expect(element.textContent).toContain('not independent findings');
    const facts = element.querySelector('.facts')!.textContent!;
    expect(facts).toContain('Recruiting');
    expect(facts).toContain('Phase 2');
    expect(facts).toContain('$1,250,000');
    const groups = [...element.querySelectorAll('.lens-group')];
    expect(groups.map((g) => g.querySelector('.lens-name')?.textContent?.trim())).toEqual([
      'Cell',
      'Body',
    ]);
    expect(groups[1].querySelector('mark')?.textContent).toBe('Brain');
    expect(groups[1].textContent).toContain('Topic match');
    expect(groups[0].textContent).toContain('Curated');
    expect(element.textContent).toContain('Test Org');
    expect(element.textContent).toContain('Boston, MA');
    expect(element.querySelector('app-place-map .dot')).not.toBeNull();
    expect(element.textContent).toContain('TEST · Example Biotechnology');
    const source = element.querySelector<HTMLAnchorElement>('.source-link')!;
    expect(source.href).toBe('https://example.org/source');
    expect(source.rel).toContain('noopener');
  });

  it('says in its own section what an approved drug’s label says it is for', () => {
    const { element } = render(
      testDevelopment({
        kind: 'Approval',
        facts: {
          ...testDevelopment().facts,
          labelDate: '2026-10-08',
          indications: ['EXAMPLE is indicated for:', 'Asthma', 'Eczema'],
          labelUrl: 'https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=1',
        },
      })
    );
    const label = element.querySelector('[data-testid="record-label"]')!;
    expect(label.querySelector('app-indications p')?.textContent).toBe('EXAMPLE is indicated for:');
    expect([...label.querySelectorAll('li')].map((li) => li.textContent)).toEqual([
      'Asthma',
      'Eczema',
    ]);
    expect(label.textContent).toContain('current label, of Oct 8, 2026.');
    expect(label.querySelector('a')?.getAttribute('href')).toBe(
      'https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=1'
    );
    expect(element.querySelector('.facts')?.textContent).not.toMatch(/Asthma|dailymed|label/i);
  });

  it('shows a study’s posted results in their own section, with the way to compare them', () => {
    const { element } = render(
      testDevelopment({
        id: 'ctg-nct02578680',
        kind: 'ClinicalStudy',
        facts: {
          ...testDevelopment().facts,
          nctId: 'NCT02578680',
          resultsFirstPostedDate: '2018-12-05',
          results: testResults(),
        },
      }),
      { slug: 'acme' }
    );
    const results = element.querySelector('[data-testid="record-results"]')!;
    expect(results.querySelectorAll('app-trial-results dd')).toHaveLength(2);
    expect(results.textContent).toContain('first posted Dec 5, 2018');
    expect([...results.querySelectorAll('a')].map((a) => a.getAttribute('href'))).toEqual([
      'https://clinicaltrials.gov/study/NCT02578680?tab=results',
      '/w/acme/compare?records=ctg-nct02578680',
    ]);
    expect(element.querySelector('.facts')?.textContent).not.toContain('Progression-free');
  });

  it('has a Watch button and lists the record’s history, newest first', () => {
    const { element } = render(
      testDevelopment({
        changes: [
          {
            field: 'status',
            before: 'RECRUITING',
            after: 'COMPLETED',
            detectedAt: '2026-12-08T10:00:00+00:00',
          },
          {
            field: 'enrollment',
            before: '100',
            after: '1200',
            detectedAt: '2026-11-20T10:00:00+00:00',
          },
        ],
      })
    );
    const watch = element.querySelector('.record-actions button')!;
    expect(watch.getAttribute('aria-label')).toBe('Watch Test development');
    const rows = [...element.querySelectorAll('[data-testid="record-history"] li')].map((li) =>
      li.textContent?.replace(/\s+/g, ' ').trim()
    );
    expect(rows).toEqual([
      'Dec 8, 2026 Status Recruiting → Completed',
      'Nov 20, 2026 Enrollment 100 → 1,200',
    ]);
  });

  it('lists the articles PubMed indexes under a study, and says when one newly appeared', () => {
    const { element } = render(
      testDevelopment({
        kind: 'ClinicalStudy',
        changes: [
          {
            field: 'resultsPublished',
            before: null,
            after: 'Efficacy of the vaccine (N Engl J Med, 2020-12-30; PMID 33378609)',
            detectedAt: '2026-12-08T10:00:00+00:00',
          },
        ],
        publications: [
          {
            pmid: '33378609',
            title: 'Efficacy of the <b>vaccine</b>',
            journal: 'N Engl J Med',
            publishedOn: '2020-12-30',
            doi: '10.1056/NEJMoa2035389',
            firstSeenAt: '2026-12-08T10:00:00+00:00',
          },
          {
            pmid: '1',
            title: 'An older report',
            journal: null,
            publishedOn: '2019',
            doi: null,
            firstSeenAt: '2026-12-01T10:00:00+00:00',
          },
        ],
      })
    );
    const history = element.querySelector('[data-testid="record-history"] li')!;
    expect(history.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Dec 8, 2026 Results published Efficacy of the vaccine (N Engl J Med, 2020-12-30; PMID 33378609)'
    );
    const section = element.querySelector('[data-testid="record-publications"]')!;
    expect(section.querySelector('[role="heading"]')?.textContent?.trim()).toBe(
      'Results published'
    );
    const links = [...section.querySelectorAll('a')];
    expect(links.map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Efficacy of the <b>vaccine</b> ↗', 'https://pubmed.ncbi.nlm.nih.gov/33378609/'],
      ['An older report ↗', 'https://pubmed.ncbi.nlm.nih.gov/1/'],
    ]);
    expect(links[0].getAttribute('rel')).toBe('noopener noreferrer');
    expect([...section.querySelectorAll('small')].map((s) => s.textContent)).toEqual([
      'N Engl J Med · Dec 30, 2020 · PMID 33378609',
      '2019 · PMID 1',
    ]);
    expect(section.textContent).toContain('Courtesy of the U.S. National Library of Medicine');
  });

  it('shows no articles on a record that isn’t a study', () => {
    const { element } = render(
      testDevelopment({
        kind: 'ResearchAward',
        publications: [
          {
            pmid: '1',
            title: 'Not shown',
            journal: null,
            publishedOn: null,
            doi: null,
            firstSeenAt: '2026-12-01T10:00:00+00:00',
          },
        ],
      })
    );
    expect(element.querySelector('[data-testid="record-publications"]')).toBeNull();
  });

  it('has no history section without changes', () => {
    const { element } = render(testDevelopment());
    expect(element.querySelector('[data-testid="record-history"]')).toBeNull();
  });

  it('renders source text as text, never as markup, and drops unsafe links', () => {
    const hostile = '<img src=x onerror="alert(1)"><b>bold</b>';
    const item = testDevelopment({
      title: hostile,
      summary: hostile,
      url: 'javascript:alert(1)',
      facts: { sponsor: hostile },
      evidence: { text: hostile, kind: 'SourceRecord', locator: hostile },
      subjects: [
        { id: 'other-0123456789abcdef', label: hostile, kind: 'Other', relation: hostile },
      ],
      associations: [
        { ...testDevelopment().associations[0], matchedText: hostile, explanation: hostile },
      ],
      companies: [
        { ...testDevelopment().companies[0], name: hostile, sourceUrl: 'http://insecure.example' },
      ],
    });
    const { element } = render(item);
    expect(element.querySelector('img:not(app-place-map img)')).toBeNull();
    expect(element.querySelector('b')).toBeNull();
    expect(element.querySelector('h2')?.textContent).toBe(hostile);
    expect(element.querySelector('mark')?.textContent).toBe(hostile);
    expect(element.querySelector('.source-link')).toBeNull();
    expect(element.querySelector('.companies .minor')).toBeNull();
  });

  it('keeps the name a source writes, and says what it is listed under', () => {
    const { element } = render(
      testDevelopment({
        subjects: [
          {
            id: 'intervention-0123456789abcdef',
            label: 'TD-1234',
            kind: 'Intervention',
            relation: 'Drug',
            means: 'Test Drug',
          },
        ],
      })
    );
    const chip = element.querySelector('[aria-labelledby="subjects-heading"] li')!;
    expect(chip.textContent).toContain('TD-1234');
    expect(chip.querySelector('small')?.textContent).toBe('Test Drug · Drug');
    expect(chip.querySelector('app-follow-button button')?.getAttribute('aria-label')).toBe(
      'Follow Test Drug'
    );
  });

  it('emits the aside’s actions', () => {
    const { component, element } = render(testDevelopment());
    const events: string[] = [];
    component.associationSelected.subscribe((a) => events.push(`structure:${a.structureId}`));
    component.subjectSelected.subscribe((id) => events.push(`subject:${id}`));
    component.placeSelected.subscribe((key) => events.push(`place:${key}`));
    component.companySelected.subscribe((symbol) => events.push(`company:${symbol}`));
    component.relatedSelected.subscribe((id) => events.push(`related:${id}`));
    for (const selector of [
      '.association .structure',
      '.chips button',
      '.places button',
      '.companies button',
      '.related button',
    ])
      element.querySelector<HTMLButtonElement>(selector)!.click();
    expect(events).toEqual([
      'structure:brain',
      'subject:organization-0123456789abcdef',
      'place:42.3601,-71.0589',
      'company:TEST',
      'related:ctg-nct0000002',
    ]);
  });

  it('links into Explore and to related pages on the item page', () => {
    const { element } = render(testDevelopment(), { mode: 'page', slug: 'acme' });
    expect(element.querySelector('h1')?.textContent).toContain('Test development');
    const href = (selector: string) =>
      element.querySelector<HTMLAnchorElement>(selector)?.getAttribute('href');
    expect(href('.association .structure')).toBe('/w/acme/explore?lens=body&structure=brain');
    expect(href('.chips a')).toBe('/w/acme/s/organization-0123456789abcdef');
    expect(href('.places a')).toBe('/w/acme/explore?lens=globe&place=42.3601,-71.0589');
    expect(href('.related a')).toBe('/w/acme/d/ctg-nct0000002');
  });

  it('dates the record in words, and keeps where it came from under Source details', () => {
    const { element } = render(
      testDevelopment({
        facts: { feed: 'fda-press-releases', publishedAt: '2026-12-03T11:11:03.0000000-05:00' },
        evidence: {
          text: 'Synthetic summary',
          kind: 'SourceRecord',
          locator: 'protocolSection.statusModule; designModule.phases',
        },
      })
    );
    const time = element.querySelector<HTMLTimeElement>('.eyebrow time')!;
    expect(time.dateTime).toBe('2026-11-01');
    expect(time.title).toBe('November 1, 2026');
    expect(time.textContent).toMatch(/ ago$|^yesterday$|^today$|^in /);
    const facts = element.querySelector('.facts')!.textContent!;
    expect(facts).toContain('Published');
    expect(facts).toContain('Dec 3, 2026');
    expect(facts).not.toContain('fda-press-releases');
    // The evidence repeats the summary, so it isn't shown again.
    expect(element.querySelector('.source-evidence')).toBeNull();
    const details = element.querySelector<HTMLDetailsElement>('[data-testid="source-details"]')!;
    expect(details.open).toBe(false);
    expect(details.querySelector('summary')?.textContent).toBe('Source details');
    expect(details.textContent).toContain('fda-press-releases');
    expect([...details.querySelectorAll('.locators code')].map((c) => c.textContent)).toEqual([
      'protocolSection.statusModule',
      'designModule.phases',
    ]);
    expect(details.textContent).toContain('Fields in the source');
    expect(details.textContent).toContain('Test only');
    expect(details.textContent).toContain('test-announcement');
    const main = element.cloneNode(true) as HTMLElement;
    main.querySelector('[data-testid="source-details"]')!.remove();
    expect(main.textContent).not.toContain('protocolSection');
    expect(main.textContent).not.toContain('fda-press-releases');
  });

  it('shows source evidence that says more than the summary', () => {
    const { element } = render(testDevelopment());
    expect(element.querySelector('.source-evidence')?.textContent).toContain(
      'Synthetic evidence summary'
    );
  });

  it('says once how a study’s source knows its places', () => {
    const place = testDevelopment().places[0]!;
    const { element } = render(
      testDevelopment({
        places: [
          { ...place, context: 'Registry sites.' },
          { ...place, key: '1,1', label: 'Elsewhere', context: 'Registry sites.' },
        ],
      })
    );
    expect(element.querySelectorAll('.places li')).toHaveLength(2);
    expect(element.textContent!.split('Registry sites.')).toHaveLength(2);
  });

  it('says so when a record has no structures or places', () => {
    const { element } = render(testDevelopment({ associations: [], places: [] }));
    expect(element.textContent).toContain('No body, cell or system structure');
    expect(element.textContent).toContain('supplies no location');
    expect(element.querySelector('app-place-map')).toBeNull();
  });
});

import { TestBed } from '@angular/core/testing';
import { testDevelopment, testResults } from '@/core/intelligence/explore.testing';
import { type PostedResults, postedResults, registryResultsUrl } from './trial-results';
import { TrialResultsComponent } from './trial-results.component';

const text = (element: Element | null | undefined) =>
  element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

function render(results: PostedResults) {
  const fixture = TestBed.createComponent(TrialResultsComponent);
  fixture.componentRef.setInput('results', results);
  fixture.detectChanges();
  return { fixture, element: fixture.nativeElement as HTMLElement };
}

describe('Trial results', () => {
  it('shows each arm’s value, what it is and how the sponsor compared the arms', () => {
    const { element } = render(testResults());
    expect(text(element.querySelector('.measure'))).toBe('Progression-free survival');
    expect([...element.querySelectorAll('.detail')].map(text)).toEqual([
      'Up to 21 months',
      'Median (95% Confidence Interval), Months',
    ]);
    expect([...element.querySelectorAll('dl > div')].map(text)).toEqual([
      'Example drug 410 people8.8 (7.6 to 9.2)',
      'Placebo 1,206 people4.9 (4.7 to 5.5)',
    ]);
    expect(text(element.querySelector('li'))).toBe(
      'Example drug vs. PlaceboHazard Ratio (HR) 0.52 (95% CI 0.43 to 0.64) · p <0.00001 · Log Rank'
    );
    expect(element.querySelector('button')).toBeNull();
  });

  it('explains NA, leaves out arms without a value, and shows the other rows when asked', () => {
    const outcome = testResults().outcomes[0];
    const { element, fixture } = render({
      primary: 3,
      outcomes: [
        {
          ...outcome,
          shows: 'Participants (share)',
          unit: 'Participants',
          comparisons: undefined,
          rows: [
            { title: 'Week 12', values: ['NA', '12 (1%)'] },
            { title: 'Week 24', values: [null, '14 (1.2%)'] },
            { title: 'Week 36', values: ['3 (0.7%)', '15 (1.2%)'] },
            { title: 'Week 48', values: ['4 (1%)', '16 (1.3%)'] },
          ],
          moreRows: 1,
        },
      ],
    });
    expect([...element.querySelectorAll('.row')].map(text)).toEqual([
      'Week 12',
      'Week 24',
      'Week 36',
    ]);
    expect(element.querySelectorAll('dd')).toHaveLength(5);
    expect(element.textContent).toContain('NA: the sponsor could not estimate it');
    expect(element.textContent).toContain(
      'The registry has 2 more primary outcomes and 1 more row.'
    );
    expect(element.textContent).not.toContain('Participants (share), Participants');
    const more = element.querySelector('button')!;
    expect(text(more)).toBe('Show 1 more row');
    more.click();
    fixture.detectChanges();
    expect(element.querySelectorAll('.row')).toHaveLength(4);
    expect(element.querySelector('button')).toBeNull();
  });

  it('reads a record’s results and its registry address, or nothing', () => {
    const study = testDevelopment({ facts: { nctId: 'NCT02578680', results: testResults() } });
    expect(postedResults(study)?.outcomes).toHaveLength(1);
    expect(registryResultsUrl(study)).toBe(
      'https://clinicaltrials.gov/study/NCT02578680?tab=results'
    );
    expect(postedResults(testDevelopment())).toBeNull();
    expect(registryResultsUrl(testDevelopment({ facts: { nctId: 'NCT1/../x' } }))).toBeNull();
  });
});

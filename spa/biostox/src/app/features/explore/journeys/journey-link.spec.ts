import { type Journey, JOURNEYS } from './journey';
import { MAX_HINT, MAX_STOPS, journeyFragment, readJourney, stopView } from './journey-link';

const code = (value: unknown) =>
  'journey=' + btoa(typeof value === 'string' ? value : JSON.stringify(value)).replace(/=+$/, '');

describe('The link of a journey', () => {
  it('holds the titles, the texts in any language and each stop’s whole view', () => {
    const journey: Journey = {
      title: 'Zelltherapie für die 10b 🧬',
      stops: [
        {
          title: 'Forschung',
          hint: 'Wer bezahlt?\nWarum?',
          view: { lens: 'bioprocess', q: 'CAR-T' },
        },
        {
          title: 'Ein Datensatz',
          hint: '',
          view: { kinds: ['ClinicalStudy'], since: '2026q3', item: 'ctg-1', all: true },
        },
      ],
    };
    const fragment = journeyFragment(journey);
    expect(fragment).toMatch(/^journey=[\w-]+$/);
    expect(readJourney(fragment)).toEqual({
      ...journey,
      stops: journey.stops.map((stop) => ({ ...stop, view: stopView(stop) })),
    });
    for (const own of JOURNEYS) expect(readJourney(journeyFragment(own))).not.toBe('broken');
  });

  it('is cut to length, and its views hold only what Explore knows', () => {
    const stop = ['t', 'x'.repeat(900), 'lens=nowhere&kinds=Nonsense&company=<b>&q=lupus&evil=1'];
    const read = readJourney(code({ title: 'a'.repeat(100), stops: Array(40).fill(stop) }));
    const { title, stops } = read as Journey;
    expect([title.length, stops.length, stops[0].hint.length]).toEqual([80, MAX_STOPS, MAX_HINT]);
    expect(stops[0].view).toEqual(stopView({ title: '', hint: '', view: { q: 'lupus' } }));
  });

  it('says when it is broken, and leaves other addresses alone', () => {
    expect(readJourney(null)).toBeNull();
    expect(readJourney('results')).toBeNull();
    const whole = journeyFragment(JOURNEYS[0]);
    for (const broken of [
      'journey=',
      whole.slice(0, 60),
      whole.slice(0, -9),
      'journey=%%%',
      code('null'),
      code({ title: 'x' }),
      code({ title: 'x', stops: [] }),
      code({ title: 'x', stops: [[1, 2, 3]] }),
      'journey=' + 'A'.repeat(70_000),
    ])
      expect(readJourney(broken)).toBe('broken');
  });
});

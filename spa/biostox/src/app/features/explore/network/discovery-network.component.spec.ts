import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { testDevelopment, testSubjects } from '@/core/intelligence/explore.testing';
import {
  DiscoveryNetworkComponent,
  SUBJECT_SEARCH_DEBOUNCE_MS,
  type SubjectDirectory,
} from './discovery-network.component';

function directory(overrides: Partial<SubjectDirectory> = {}): SubjectDirectory {
  const subjects = testSubjects();
  return {
    status: 'ready',
    items: subjects.items,
    total: subjects.total,
    kindCounts: subjects.kindCounts,
    hasMore: false,
    moreStatus: 'idle',
    ...overrides,
  };
}

function render() {
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(DiscoveryNetworkComponent);
  fixture.componentRef.setInput('directory', directory());
  fixture.detectChanges();
  const component = fixture.componentInstance;
  const events: string[] = [];
  component.subjectSelected.subscribe((id) => events.push(`subject:${id}`));
  component.searchChanged.subscribe((q) => events.push(`search:${q}`));
  component.kindChanged.subscribe((k) => events.push(`kind:${k}`));
  component.moreRequested.subscribe(() => events.push('more'));
  return { fixture, component, events, element: fixture.nativeElement as HTMLElement };
}

describe('Network subject directory', () => {
  afterEach(() => vi.useRealTimers());

  it('lists server-counted subjects with kind counts, and asks for search, kind and more pages', () => {
    vi.useFakeTimers();
    const { fixture, events, element } = render();
    const cards = element.querySelectorAll('.subject-card');
    expect(cards).toHaveLength(2);
    expect(cards[0].textContent).toContain('Test Org');
    expect(cards[0].textContent).toContain('2 developments');
    expect(cards[0].textContent).not.toContain('Also');
    expect(cards[1].textContent).toContain('Also TD-1234, Testia');
    const kinds = [...element.querySelectorAll<HTMLButtonElement>('.groups button')];
    expect(kinds[0].textContent).toContain('All subjects');
    expect(kinds[0].textContent).toContain('2');
    expect(kinds[1].textContent).toContain('Organizations');
    kinds[2].click();
    expect(events).toContain('kind:Intervention');

    const search = element.querySelector<HTMLInputElement>('#network-search')!;
    search.value = 'Mod';
    search.dispatchEvent(new Event('input'));
    search.value = 'Moder';
    search.dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(SUBJECT_SEARCH_DEBOUNCE_MS);
    expect(events.filter((e) => e.startsWith('search:'))).toEqual(['search:Moder']);

    fixture.componentRef.setInput('directory', directory({ hasMore: true, total: 30 }));
    fixture.detectChanges();
    expect(element.querySelector('.pagination')?.textContent).toContain('2 of 30');
    element.querySelector<HTMLButtonElement>('.pagination button')!.click();
    expect(events).toContain('more');

    cards[1].dispatchEvent(new Event('click'));
    expect(events).toContain('subject:intervention-0123456789abcdef');
  });

  it('shows the full type mix while filtering, and has no slices when the search is empty', () => {
    const { fixture, element, events } = render();
    fixture.componentRef.setInput('kind', 'Intervention');
    fixture.componentRef.setInput(
      'directory',
      directory({
        total: 1,
        kindCounts: { Organization: 3, Intervention: 1 },
      })
    );
    fixture.detectChanges();

    const ring = element.querySelector<HTMLButtonElement>('.groups .all')!;
    expect(ring.getAttribute('aria-pressed')).toBe('false');
    expect(ring.textContent).toContain('4');
    const slices = ring.querySelectorAll('circle[data-kind]');
    expect(slices).toHaveLength(2);
    expect(slices[0].getAttribute('stroke-dasharray')).toBe('75 100');
    expect(slices[1].getAttribute('stroke-dashoffset')).toBe('-75');
    ring.click();
    expect(events).toEqual(['kind:null']);

    fixture.componentRef.setInput('directory', directory({ items: [], total: 0, kindCounts: {} }));
    fixture.detectChanges();
    expect(ring.querySelectorAll('circle[data-kind]')).toHaveLength(0);
  });

  it('shows a focused subject’s connections, which move the focus', () => {
    const { fixture, events, element } = render();
    const [org, drug] = testSubjects().items;
    fixture.componentRef.setInput('subject', { ...org, count: 2 });
    fixture.componentRef.setInput('connections', [drug]);
    fixture.componentRef.setInput('total', 2);
    fixture.detectChanges();
    expect(element.querySelector('.focus-card h2')?.textContent).toContain('Test Org');
    expect(element.querySelector('.show-results')?.textContent).toContain('2 developments');
    const connection = element.querySelector<HTMLButtonElement>('.connections .subject-card')!;
    expect(connection.textContent).toContain('1 shared development');
    connection.click();
    expect(events).toContain('subject:intervention-0123456789abcdef');
    element.querySelector<HTMLButtonElement>('.back')!.click();
    expect(events).toContain('subject:null');
  });

  it('cites the organization without changing the focused subject, and rejects unsafe links', () => {
    const { fixture, element } = render();
    const org = testSubjects().items[0];
    const identity = {
      id: 'ror-03v76x132',
      name: 'Yale University',
      relationship: 'spelling',
      symbol: null,
      sourceUrl: 'https://ror.org/03v76x132',
      locator: 'Research Organization Registry',
    };
    fixture.componentRef.setInput('subject', { ...org, label: 'YALE UNIVERSITY', identity });
    fixture.detectChanges();
    expect(element.querySelector('.focus-card h2')?.textContent).toBe('YALE UNIVERSITY');
    expect(element.querySelector('.identity')?.getAttribute('href')).toBe(identity.sourceUrl);
    fixture.componentRef.setInput('subject', {
      ...org,
      identity: { ...identity, sourceUrl: 'javascript:bad()' },
    });
    fixture.detectChanges();
    expect(element.querySelector('.identity')).toBeNull();
  });

  it('lists the open development’s subjects with their relations', () => {
    const { fixture, element } = render();
    fixture.componentRef.setInput('item', testDevelopment());
    fixture.detectChanges();
    const card = element.querySelector('.subject-card');
    expect(card?.textContent).toContain('Test Org');
    expect(card?.textContent).toContain('Lead sponsor');
  });

  it('lists a subject the source writes under two names once, as Biostox lists it', () => {
    const { fixture, element } = render();
    const drug = { id: 'intervention-0123456789abcdef', kind: 'Intervention', means: 'Test Drug' };
    fixture.componentRef.setInput(
      'item',
      testDevelopment({
        subjects: [
          { ...drug, kind: 'Intervention', label: 'TD-1234', relation: 'Drug' },
          { ...drug, kind: 'Intervention', label: 'Testia', relation: 'Comparator' },
        ],
      })
    );
    fixture.detectChanges();
    const cards = element.querySelectorAll('.subject-card');
    expect(cards).toHaveLength(1);
    expect(cards[0].textContent).toContain('Test Drug');
    expect(cards[0].textContent).toContain('Drug · Comparator');
  });

  it('says when nothing matches and resets the search', () => {
    const { fixture, events, element } = render();
    fixture.componentRef.setInput('directory', directory({ items: [], total: 0 }));
    fixture.componentRef.setInput('kind', 'Condition');
    fixture.detectChanges();
    expect(element.textContent).toContain('No subjects match');
    element.querySelector<HTMLButtonElement>('.empty button')!.click();
    expect(events).toEqual(['search:', 'kind:null']);
  });
});

describe('Network connection map', () => {
  it('lets a reader traverse shared subjects with a keyboard and pages all displayed connections', () => {
    const { fixture, element, events } = render();
    const [hub, other] = testSubjects().items;
    fixture.componentRef.setInput('subject', hub);
    fixture.componentRef.setInput(
      'connections',
      Array.from({ length: 7 }, (_, i) => ({ ...other, id: 'id' + i, label: 'Topic ' + i }))
    );
    fixture.detectChanges();
    expect(element.querySelectorAll('app-connection-map .node')).toHaveLength(6);
    element.querySelector<HTMLButtonElement>('[aria-label="Next connections"]')!.click();
    fixture.detectChanges();
    const next = element.querySelector<HTMLButtonElement>('app-connection-map .node')!;
    expect(next.textContent).toContain('Topic 6');
    next.focus();
    fixture.detectChanges();
    expect(element.querySelector('app-connection-map footer')?.textContent).toContain('Topic 6');
    next.click();
    expect(events).toContain('subject:id6');
    fixture.componentRef.setInput('connections', [other]);
    fixture.detectChanges();
    expect(element.querySelector('app-connection-map .node')?.textContent).toContain(other.label);
  });
});

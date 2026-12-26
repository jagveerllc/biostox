import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { WorkspaceRole } from '@jagveerllc/platform/shell';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import { testFollow } from '@/core/follows/follows.testing';
import { FollowSetupComponent, namesIn } from './follow-setup.component';

const ACME = '/api/workspaces/acme';

function render(role: WorkspaceRole = 'Owner', forTeam = false) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      provideBiostox({ workspaces: [testTeam({ role })] }),
    ],
  });
  const fixture = TestBed.createComponent(FollowSetupComponent);
  fixture.componentRef.setInput('slug', 'acme');
  fixture.componentRef.setInput('forTeam', forTeam);
  const http = TestBed.inject(HttpTestingController);
  const element = fixture.nativeElement as HTMLElement;
  const type = (text: string) => {
    const area = element.querySelector('textarea')!;
    area.value = text;
    area.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const submit = () => element.querySelector<HTMLButtonElement>('button[type="submit"]')!;
  fixture.detectChanges();
  return { fixture, http, element, type, submit };
}

describe('namesIn', () => {
  it.each([
    ['Moderna, semaglutide\nNCT01234567; obesity', 'Moderna|semaglutide|NCT01234567|obesity'],
    ['Moderna, Inc., Pfizer', 'Moderna, Inc.|Pfizer'],
    ['Vertex Pharmaceuticals, Incyte', 'Vertex Pharmaceuticals|Incyte'],
    [' AZN ,, AZN\n\n', 'AZN'],
    [' \n , ', ''],
  ])('reads %j', (text, names) => expect(namesIn(text).join('|')).toBe(names));
});

describe('FollowSetupComponent', () => {
  it('follows a pasted list, and offers the closest names for the rest', () => {
    const { fixture, http, element, type, submit } = render();
    expect(submit().disabled).toBe(true);
    type('heart, daratumumb\nzzyzx');
    submit().click();
    fixture.detectChanges();
    expect(submit().disabled).toBe(true);
    const request = http.expectOne(`${ACME}/follows/list`);
    expect(request.request.body).toEqual({ names: ['heart', 'daratumumb', 'zzyzx'], team: false });
    const daratumumab = { kind: 'subject', targetId: 'intervention-1', label: 'Daratumumab' };
    request.flush({
      followed: [testFollow({ label: 'Heart' })],
      unmatched: [
        { name: 'daratumumb', suggestions: [daratumumab] },
        { name: 'zzyzx', suggestions: [] },
      ],
    });
    fixture.detectChanges();

    const result = element.querySelector('[data-testid="follow-result"]')!;
    expect(result.textContent).toContain('Following Heart.');
    expect(result.textContent).toContain('zzyzx');
    expect(element.querySelector('textarea')!.value).toBe('');
    result.querySelector<HTMLButtonElement>('[aria-label="Follow Daratumumab"]')!.click();
    const { label: _, ...target } = daratumumab;
    expect(
      http.expectOne((r) => r.method === 'POST' && r.url === `${ACME}/follows`).request.body
    ).toEqual({ ...target, team: false });
  });

  it('puts the choices on the team’s list, which Viewers can’t change', () => {
    const { fixture, http, element, type, submit } = render('Member', true);
    const whose = () => element.querySelector('[data-testid="follow-whose"]')!.textContent;
    const pressed = () =>
      [...element.querySelectorAll('.segment[aria-pressed="true"]')].map((b) =>
        b.textContent?.trim()
      );
    expect(pressed()).toEqual(['For the team']);
    expect(whose()).toContain('Everyone in Acme gets it');
    type('heart, daratumumb');
    submit().click();
    const request = http.expectOne(`${ACME}/follows/list`);
    expect(request.request.body.team).toBe(true);
    request.flush({
      followed: [testFollow({ team: true })],
      unmatched: [
        {
          name: 'daratumumb',
          suggestions: [{ kind: 'subject', targetId: 'intervention-1', label: 'Daratumumab' }],
        },
      ],
    });
    fixture.detectChanges();
    expect(element.textContent).toContain('The team follows Heart.');
    element
      .querySelector<HTMLButtonElement>('[aria-label="Follow Daratumumab for the team"]')!
      .click();
    expect(
      http.expectOne((r) => r.method === 'POST' && r.url === `${ACME}/follows`).request.body.team
    ).toBe(true);

    element.querySelector<HTMLButtonElement>('[data-testid="follow-for-me"]')!.click();
    fixture.detectChanges();
    expect(whose()).toContain('Only you see');

    TestBed.resetTestingModule();
    const viewer = render('Viewer', true);
    expect(viewer.element.querySelector('.segment')).toBeNull();
    expect(viewer.element.textContent).toContain('Only you see');
  });

  it('keeps the list when it could not be followed, and refuses one that is too long', () => {
    const { fixture, http, element, type, submit } = render();
    type('heart');
    submit().click();
    http
      .expectOne(`${ACME}/follows/list`)
      .flush({ type: 'follow-limit' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(element.querySelector('textarea')!.value).toBe('heart');
    expect(submit().disabled).toBe(false);

    type(Array.from({ length: 101 }, (_, i) => `name ${i}`).join('\n'));
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('at most 100');
    expect(submit().disabled).toBe(true);
  });

  it('suggests what the records are about most, without the groups that failed to load', () => {
    const { fixture, http, element } = render();
    http
      .expectOne((r) => r.url.endsWith('/markets'))
      .flush([
        { symbol: 'B', name: 'Few records', developmentCount: 1 },
        { symbol: 'A', name: 'Many records', developmentCount: 9 },
      ]);
    const subjects = http.match(`${ACME}/explore/subjects`);
    expect(subjects.map((r) => r.request.body.kind)).toEqual(['Condition', 'Intervention']);
    subjects[0]!.flush({
      total: 1,
      items: [{ id: 'condition-1', label: 'Obesity', kind: 'Condition', count: 5 }],
      kindCounts: {},
      nextCursor: null,
    });
    subjects[1]!.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect([...element.querySelectorAll('h3')].map((h) => h.textContent)).toEqual([
      'Companies with the most records',
      'Conditions studied most this year',
    ]);
    expect(
      [...element.querySelectorAll('.choices .choice')].map((c) => c.textContent?.trim())
    ).toEqual(['Many records', 'Few records', 'Obesity']);
  });
});

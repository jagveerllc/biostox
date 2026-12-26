import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, TitleStrategy } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { provideTestFollows } from '@/core/follows/follows.testing';
import { PageTitle } from '@jagveerllc/platform/shell';
import { ProgramsPage } from './programs.page';
import type { ProgramSummary } from './programs.api';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

const base = '/api/workspaces/acme/programs';
const program: ProgramSummary = {
  id: 'casgevy',
  name: 'Casgevy',
  category: 'Therapeutics',
  aliases: ['Exa-cel', 'CTX001'],
  applications: ['Sickle cell disease', 'Follow-up'],
  organizations: ['Vertex Pharmaceuticals Incorporated'],
  evidenceCount: 2,
};

async function render(path = '') {
  const follows = provideTestFollows();
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      follows,
      provideRouter([
        { path: 'w/:slug/programs', component: ProgramsPage },
        { path: 'w/:slug/programs/:programId', component: ProgramsPage },
      ]),
      { provide: TitleStrategy, useExisting: PageTitle },
    ],
  });
  const harness = await RouterTestingHarness.create();
  const component = await harness.navigateByUrl('/w/acme/programs' + path, ProgramsPage);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  return { component, element, http, follows, detect };
}

describe('Programs', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('searches reviewed aliases without merging homonyms and follows the exact program', async () => {
    const { component, element, http, follows, detect } = await render();
    http.expectOne(base).flush([
      program,
      {
        ...program,
        id: 'cajal-ctx001',
        name: 'CTX001 · Cajal Therapeutics',
        aliases: [],
        organizations: ['Cajal Therapeutics'],
      },
    ]);
    component.searchFor('ctx001');
    await detect();
    expect(element.querySelectorAll('.directory a')).toHaveLength(2);
    component.searchFor('exa-CEL');
    await detect();
    expect(element.querySelectorAll('.directory a')).toHaveLength(1);
    expect(element.querySelector('.directory a')?.getAttribute('href')).toBe(
      '/w/acme/programs/casgevy'
    );
    element.querySelector<HTMLButtonElement>('.directory button')!.click();
    expect(follows.toggled).toEqual(['program:casgevy']);
  });

  it('keeps external-only citations distinct from stored records, and filters evidence by application', async () => {
    const { component, element, http, detect } = await render('/casgevy');
    http.expectOne(base + '/casgevy').flush({
      program,
      reviewedOn: '2026-12-12',
      references: [{ label: 'Unsafe', url: 'javascript:bad()' }],
      timeline: [
        {
          title: 'FDA approval',
          role: 'Approval',
          application: 'Sickle cell disease',
          date: '2023-12-08',
          parties: [],
          developmentId: 'fda-casgevy-approval-2023',
          publisher: 'FDA',
          url: 'https://www.fda.gov/',
        },
        {
          title: 'Long-term follow-up',
          role: 'Study registration',
          application: 'Follow-up',
          date: '2019-12-23',
          parties: [{ name: 'Vertex', role: 'Lead sponsor', identity: null }],
          publisher: 'ClinicalTrials.gov',
          url: 'https://clinicaltrials.gov/study/NCT04208529',
        },
      ],
    });
    await detect();
    expect(element.querySelector('ol a')?.getAttribute('href')).toBe(
      '/w/acme/d/fda-casgevy-approval-2023'
    );
    expect(element.textContent).not.toContain('Unsafe');
    expect(element.querySelector('a[href*="cordis.europa.eu"]')?.getAttribute('href')).toContain(
      'q=%22Casgevy%22'
    );
    component.filter({ application: 'Follow-up' });
    await detect();
    expect(element.querySelectorAll('ol li')).toHaveLength(1);
    expect(element.textContent).toContain('NCT04208529');
    expect(element.textContent).toContain('Lead sponsor');
    expect(element.querySelector('ol a')?.getAttribute('href')).toBe(
      'https://clinicaltrials.gov/study/NCT04208529'
    );
  });

  it('keeps its filters in the address, so Back and a shared link restore them', async () => {
    const { component, element, http, detect } = await render('?q=vertex&category=Therapeutics');
    http.expectOne(base).flush([program, { ...program, id: 'other', category: 'Vaccines' }]);
    await detect();
    expect(element.querySelector<HTMLInputElement>('input')!.value).toBe('vertex');
    expect(element.querySelectorAll('.directory a')).toHaveLength(1);
    component.filter({ following: '1' });
    await detect();
    expect(TestBed.inject(Router).url).toBe(
      '/w/acme/programs?q=vertex&category=Therapeutics&following=1'
    );
    expect(element.textContent).toContain('No programs match');
    component.reset();
    await detect();
    expect(TestBed.inject(Router).url).toBe('/w/acme/programs');
    expect(element.querySelectorAll('.directory a')).toHaveLength(2);
  });

  it('discards a pending request when the workspace changes', async () => {
    const { http, element, detect } = await render();
    const first = http.expectOne(base);
    openWorkspace(testTeam({ slug: 'another' }));
    await detect();
    expect(first.cancelled).toBe(true);
    http.expectOne('/api/workspaces/another/programs').flush([]);
    await detect();
    expect(element.textContent).toContain('No programs match');
  });

  it('offers a path back when a program is missing', async () => {
    const { element, http, detect } = await render('/ctx001');
    http.expectOne(base + '/ctx001').flush(null, { status: 404, statusText: 'Not found' });
    await detect();
    expect(element.querySelector('[role="alert"] a')?.getAttribute('href')).toBe(
      '/w/acme/programs'
    );
  });
});

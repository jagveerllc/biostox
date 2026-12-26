import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { PipelineStudy } from './markets.api';
import { testStudy } from './markets.testing';
import { StudyRowComponent } from './study-row.component';

@Component({
  imports: [StudyRowComponent],
  template: `<app-study-row [study]="study()" slug="acme"
    ><p class="extra">Projected</p></app-study-row
  >`,
})
class Host {
  readonly study = signal<PipelineStudy>(testStudy());
}

function text(element: Element | null): string {
  return (element?.textContent ?? '').replace(/\s+/g, ' ').trim();
}

describe('StudyRowComponent', () => {
  it('shows the title as a link, status, phases, sponsor, enrollment, results and what it tests', async () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.study.set(
      testStudy({
        id: 'ctg-nct00000009',
        title: 'A <b>Study</b>',
        phases: ['PHASE2', 'PHASE3'],
        sponsor: 'Harbor <i>Bio</i>',
        enrollment: 120,
        hasResults: true,
        interventions: ['Drug A', 'Placebo'],
        conditions: ['Asthma'],
      })
    );
    fixture.detectChanges();
    await fixture.whenStable();
    const row = fixture.nativeElement as HTMLElement;
    const link = row.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/w/acme/d/ctg-nct00000009');
    expect(link.textContent).toBe('A <b>Study</b>');
    expect(link.querySelector('b')).toBeNull();
    expect([...row.querySelectorAll('app-study-row > p:first-of-type span')].map(text)).toEqual([
      'Recruiting',
      'Phase 2/3',
      'Harbor <i>Bio</i>',
      '120 enrolled',
      'Results posted',
    ]);
    expect(row.querySelector('.status')?.classList).toContain('active');
    expect(text(row.querySelector('.minor'))).toBe('Drug A, Placebo · Asthma');
    expect(text(row.querySelector('.extra'))).toBe('Projected');
  });

  it('says when the status is missing and leaves out what the study doesn’t give', async () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.study.set(
      testStudy({ status: null, statusGroup: 'other', phases: [], conditions: ['Asthma'] })
    );
    fixture.detectChanges();
    await fixture.whenStable();
    const row = fixture.nativeElement as HTMLElement;
    expect(text(row.querySelector('.status'))).toBe('Status not given');
    expect(row.textContent).toContain('No phase');
    expect(row.textContent).not.toContain('enrolled');
    expect(row.textContent).not.toContain('Results posted');
    expect(text(row.querySelector('.minor'))).toBe('Asthma');
  });
});

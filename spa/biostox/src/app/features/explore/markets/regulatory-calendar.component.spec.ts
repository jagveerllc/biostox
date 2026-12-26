import { TestBed } from '@angular/core/testing';
import { RegulatoryCalendarComponent } from './regulatory-calendar.component';

describe('Approvals, exclusivity and patents', () => {
  it('separates past approvals and future expiry dates, keeping the source and delist flag', () => {
    const fixture = TestBed.createComponent(RegulatoryCalendarComponent);
    const event = {
      application: 'NDA 123456',
      products: ['001'],
      name: 'Example',
      applicant: 'Example Co',
    };
    fixture.componentRef.setInput('calendar', {
      since: '2022-01-01',
      orangeDate: '2026-12-11',
      purpleMonth: '2026-10',
      orangeSource: 'https://www.fda.gov',
      purpleSource: 'https://purplebooksearch.fda.gov/downloads',
      items: [
        { ...event, kind: 'Product approval', date: '2022-06-01', detail: '' },
        {
          ...event,
          kind: 'Listed patent expiry',
          date: '2099-01-01',
          detail: 'Patent 123 · Delisting requested',
        },
      ],
    });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('ol')?.textContent).toContain('Delisting requested');
    expect(element.querySelector('ol')?.textContent).not.toContain('Product approval');
    expect(element.querySelector('a')?.getAttribute('href')).toBe('https://www.fda.gov');
    element.querySelectorAll('button')[1].click();
    fixture.detectChanges();
    expect(element.querySelector('ol')?.textContent).toContain('Product approval');
    fixture.componentInstance.query.set('other');
    fixture.detectChanges();
    expect(element.querySelector('[role=status]')?.textContent).toContain('0 milestones');
  });
});

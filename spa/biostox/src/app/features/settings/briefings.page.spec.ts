import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import { BriefingsPage } from './briefings.page';

describe('BriefingsPage', () => {
  it('has the channel of the workspace and what a briefing lists', async () => {
    TestBed.configureTestingModule({
      providers: [provideBiostox({ workspaces: [testTeam({ role: 'Admin' })] }), provideRouter([])],
    });
    const fixture = TestBed.createComponent(BriefingsPage);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/workspaces/acme/channel').flush(null);
    await fixture.whenStable();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('the list your team follows together, with a link');
    expect(element.querySelectorAll('input[type="checkbox"]').length).toBeGreaterThanOrEqual(2);
  });
});

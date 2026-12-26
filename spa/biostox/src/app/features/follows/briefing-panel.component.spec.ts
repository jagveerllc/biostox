import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import type { Briefing } from '@/core/follows/briefings.api';
import { provideTestFollows } from '@/core/follows/follows.testing';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import type { Workspace } from '@jagveerllc/platform/shell';
import { BriefingPanelComponent } from './briefing-panel.component';

const NEXT = '2026-12-23T10:00:00Z';

function provide(role: Workspace['role'], kind: Workspace['kind'] = 'Team') {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({
        auth: new StubAuthProvider().signIn(),
        workspaces: [testTeam({ role, kind })],
      }),
      provideTestFollows({ team: kind === 'Team' ? 'Acme' : null }),
    ],
  });
}

async function open(role: Workspace['role'], briefing: Partial<Briefing>) {
  provide(role);
  const fixture = TestBed.createComponent(BriefingPanelComponent);
  fixture.componentRef.setInput('slug', 'acme');
  const http = TestBed.inject(HttpTestingController);
  const detect = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  await detect();
  http
    .expectOne('/api/workspaces/acme/briefing')
    .flush({ nextAt: null, comment: null, ...briefing });
  await detect();
  const element = fixture.nativeElement as HTMLElement;
  const find = <T extends HTMLElement>(id: string) =>
    element.querySelector<T>(`[data-testid="${id}"]`);
  return { http, element, detect, find };
}

describe('The next briefing, on New', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('leads those who manage the workspace to set it up, and shows others nothing', async () => {
    const admin = await open('Admin', {});
    expect(admin.element.textContent).toContain('every weekday or every Monday');
    expect(admin.find('briefing-setup')!.getAttribute('href')).toBe('/w/acme/settings/briefings');
    expect(admin.find('briefing-comment')).toBeNull();
    TestBed.resetTestingModule();

    const member = await open('Member', {});
    expect(member.element.textContent!.trim()).toBe('');
  });

  it('takes one comment for the next one', async () => {
    const { http, detect, find } = await open('Member', {
      nextAt: NEXT,
      comment: { text: 'Read the first', by: 'Bob' },
    });
    expect(find('briefing-next')!.textContent).toMatch(/Wednesday, December 23/);
    expect(find('briefing')!.textContent).toContain('By Bob.');
    expect(find('briefing-setup')).toBeNull();
    const text = find<HTMLTextAreaElement>('briefing-comment')!;
    const save = find<HTMLButtonElement>('briefing-save')!;
    expect(text.value).toBe('Read the first');
    expect(save.disabled).toBe(true);

    text.value = '';
    text.dispatchEvent(new Event('input'));
    await detect();
    save.click();
    const request = http.expectOne('/api/workspaces/acme/briefing/comment');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ text: '' });
    request.flush({ nextAt: NEXT, comment: null });
    await detect();
    expect(find('briefing')!.textContent).not.toContain('By Bob');
    expect(save.disabled).toBe(true);
  });

  it('shows a Viewer what a member says', async () => {
    const { find } = await open('Viewer', { nextAt: NEXT, comment: { text: 'Hello', by: null } });
    expect(find('briefing')!.textContent).toContain('Somebody says: Hello');
    expect(find('briefing-comment')).toBeNull();
  });
});

import { HttpTestingController } from '@angular/common/http/testing';
import { effect } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { WorkspaceService } from '../workspaces/workspace.service';
import { FollowService } from './follow.service';
import { FollowsApi } from './follows.api';
import { testFollow } from './follows.testing';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

function setup() {
  const auth = new StubAuthProvider().signIn();
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({
        auth,
        workspaces: [testTeam(), testTeam({ id: 'ws-2', slug: 'beta' })],
      }),
      provideRouter([{ path: '**', children: [] }]),
    ],
  });
  return {
    auth,
    service: TestBed.inject(FollowService),
    http: TestBed.inject(HttpTestingController),
    workspaces: TestBed.inject(WorkspaceService),
  };
}

describe('FollowService', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('loads the workspace’s follows once and finds each target', () => {
    const { service, http } = setup();
    service.ensureLoaded();
    service.ensureLoaded();
    http.expectOne('/api/workspaces/acme/follows').flush([testFollow()]);
    service.ensureLoaded();
    expect(service.find('structure', 'heart')?.id).toBe('follow-1');
    expect(service.find('structure', 'lungs')).toBeNull();
  });

  it('asks once for a list that fails, and again for another page, workspace or try', () => {
    const { service, http, workspaces } = setup();
    const page = () => {
      TestBed.runInInjectionContext(() => effect(() => service.ensureLoaded()));
      TestBed.tick();
    };
    const fail = (slug: string) => {
      http.expectOne(`/api/workspaces/${slug}/follows`).error(new ProgressEvent('error'));
      TestBed.tick();
      expect(service.status()).toBe('error');
      http.expectNone(() => true);
    };
    page();
    fail('acme');
    page();
    fail('acme');
    workspaces.select('beta');
    TestBed.tick();
    fail('beta');
    service.ensureLoaded();
    http.expectOne('/api/workspaces/beta/follows').flush([testFollow()]);
    TestBed.tick();
    expect(service.status()).toBe('ready');
  });

  it('follows and unfollows, and refreshes the badge after each', () => {
    const { service, http } = setup();
    service.ensureLoaded();
    http.expectOne('/api/workspaces/acme/follows').flush([]);

    service.toggle('subject', 'organization-0123456789abcdef');
    expect(service.isPending('subject', 'organization-0123456789abcdef')).toBe(true);
    service.toggle('subject', 'organization-0123456789abcdef');
    const follow = http.expectOne({ method: 'POST', url: '/api/workspaces/acme/follows' });
    expect(follow.request.body).toEqual({
      kind: 'subject',
      targetId: 'organization-0123456789abcdef',
      team: false,
    });
    follow.flush(
      testFollow({ id: 'f2', kind: 'subject', targetId: 'organization-0123456789abcdef' })
    );
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 4, seenUpTo: null });
    expect(service.find('subject', 'organization-0123456789abcdef')?.id).toBe('f2');
    expect(service.newCount()).toBe(4);

    service.toggle('subject', 'organization-0123456789abcdef');
    http
      .expectOne({ method: 'DELETE', url: '/api/workspaces/acme/follows/f2' })
      .flush({ id: 'f2' });
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 0, seenUpTo: null });
    expect(service.find('subject', 'organization-0123456789abcdef')).toBeNull();
  });

  it('follows for the team apart from the person', () => {
    const { service, http } = setup();
    expect([service.team(), service.canChangeTeam()]).toEqual(['Acme', true]);
    service.ensureLoaded();
    http
      .expectOne('/api/workspaces/acme/follows')
      .flush([testFollow({ id: 'shared', team: true })]);
    expect(service.find('structure', 'heart')).toBeNull();
    expect(service.find('structure', 'heart', true)?.id).toBe('shared');

    service.toggle('structure', 'heart');
    expect(service.isPending('structure', 'heart', true)).toBe(false);
    http
      .expectOne({ method: 'POST', url: '/api/workspaces/acme/follows' })
      .flush(testFollow({ id: 'own' }));
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 1, seenUpTo: null });
    service.toggle('structure', 'heart', true);
    http
      .expectOne({ method: 'DELETE', url: '/api/workspaces/acme/follows/shared' })
      .flush({ id: 'shared' });
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 1, seenUpTo: null });
    expect(service.follows().map((f) => f.id)).toEqual(['own']);
  });

  it('keeps a failed follow unfollowed and lets it be tried again', () => {
    const { service, http } = setup();
    service.toggle('domain', 'food');
    http
      .expectOne({ method: 'POST', url: '/api/workspaces/acme/follows' })
      .flush({ type: 'follow-limit' }, { status: 409, statusText: 'Conflict' });
    expect(service.find('domain', 'food')).toBeNull();
    expect(service.isPending('domain', 'food')).toBe(false);
  });

  it('belongs to one workspace: switching drops its follows and ignores a late answer', () => {
    const { service, http, workspaces } = setup();
    service.ensureLoaded();
    const acme = http.expectOne('/api/workspaces/acme/follows');
    service.refreshCount();
    const count = http.expectOne('/api/workspaces/acme/new/count');
    workspaces.select('beta');
    acme.flush([testFollow()]);
    count.flush({ count: 7, seenUpTo: null });
    expect(service.follows()).toEqual([]);
    expect(service.newCount()).toBe(0);
    service.ensureLoaded();
    http.expectOne('/api/workspaces/beta/follows').flush([]);
  });

  it('merges a follow made before the original list returned, retaining other follows', () => {
    const { service, http } = setup();
    service.ensureLoaded();
    const slow = http.expectOne('/api/workspaces/acme/follows');
    service.toggle('company', 'TEST');
    const added = testFollow({ id: 'added', kind: 'company', targetId: 'TEST' });
    http.expectOne('/api/workspaces/acme/follows').flush(added);
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 1 });
    slow.flush([testFollow()]);
    expect(service.follows()).toEqual([added, testFollow()]);
  });

  it('does not treat a view edit as a complete list of follows', () => {
    const { service, http } = setup();
    service.renameView('view-1', 'Recently renamed');
    service.ensureLoaded();
    http.expectOne('/api/workspaces/acme/follows').flush([testFollow()]);
    expect(service.follows()).toEqual([testFollow()]);
  });

  it('drops older list responses across a round trip to another workspace', () => {
    const { service, http, workspaces } = setup();
    service.ensureLoaded();
    const first = http.expectOne('/api/workspaces/acme/follows');
    workspaces.select('beta');
    service.ensureLoaded();
    http.expectOne('/api/workspaces/beta/follows').flush([]);
    workspaces.select('acme');
    service.ensureLoaded();
    http.expectOne('/api/workspaces/acme/follows').flush([testFollow()]);
    first.flush([]);
    expect(service.follows()).toEqual([testFollow()]);
  });

  it('isolates pending edits, follows and the badge when another person uses the same workspace', () => {
    const { service, http, auth, workspaces } = setup();
    service.ensureLoaded();
    http.expectOne('/api/workspaces/acme/follows').flush([testFollow()]);
    service.toggle('company', 'TEST');
    const pending = http.expectOne('/api/workspaces/acme/follows');
    service.refreshCount();
    const count = http.expectOne('/api/workspaces/acme/new/count');
    auth.signIn({ sub: 'user-2' });
    workspaces.setWorkspaces([testTeam()]);
    workspaces.select('acme');
    expect(service.follows()).toEqual([]);
    expect(service.isPending('company', 'TEST')).toBe(false);
    service.ensureLoaded();
    http.expectOne('/api/workspaces/acme/follows').flush([]);
    pending.flush(testFollow({ kind: 'company', targetId: 'TEST' }));
    count.flush({ count: 8 });
    expect(service.follows()).toEqual([]);
    expect(service.newCount()).toBe(0);
  });

  it('counts New on every navigation and quietly keeps the last count on an error', async () => {
    const { service, http } = setup();
    service.watchNewCount();
    service.watchNewCount();
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 12, seenUpTo: null });
    expect(service.newCount()).toBe(12);
    await TestBed.inject(Router).navigateByUrl('/w/acme/new');
    http
      .expectOne('/api/workspaces/acme/new/count')
      .flush({ type: 'x' }, { status: 503, statusText: 'Unavailable' });
    expect(service.newCount()).toBe(12);
  });

  it('sends the marker back exactly as the API wrote it', () => {
    const { http } = setup();
    TestBed.inject(FollowsApi).markSeen('acme', '2026-12-06T09:30:00.123456+00:00').subscribe();
    expect(http.expectOne('/api/workspaces/acme/new/seen').request.body).toEqual({
      upTo: '2026-12-06T09:30:00.123456+00:00',
    });
  });
});

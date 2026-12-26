import { TestBed } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import {
  testDevelopment,
  testQueryResult,
  testTaxonomy,
} from '@/core/intelligence/explore.testing';
import { OPEN_MODEL } from '@/features/explore/model/model-scenes';
import { routes } from './app.routes';

const query = '/api/workspaces/{slug}/explore/query';

/** The first one is open. */
function configureRoutes(
  signedIn: boolean,
  workspaces = [testTeam({ id: 'ws-0', slug: 'ada', name: 'Ada', kind: 'Personal' }), testTeam()]
) {
  localStorage.clear();
  const stub = new StubAuthProvider();
  if (signedIn) {
    stub.signIn();
  }
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ auth: stub, workspaces: signedIn ? workspaces : [] }),
      provideRouter(routes),
      {
        provide: OPEN_MODEL,
        useValue: () => Promise.reject(new Error('No WebGL in route tests')),
      },
    ],
  });
}

async function navigate(url: string, signedIn: boolean, open?: string): Promise<string> {
  configureRoutes(signedIn);
  if (open) TestBed.inject(WorkspaceService).select(open);
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(url);
  return TestBed.inject(Router).url;
}

/** Answers Explore's taxonomy and then its query for `slug`, returning the query request. */
function answerExplore(slug: string) {
  const http = TestBed.inject(HttpTestingController);
  http.expectOne(`/api/workspaces/${slug}/explore/taxonomy`).flush(testTaxonomy());
  TestBed.tick();
  const request = http.expectOne(query.replace('{slug}', slug));
  request.flush(testQueryResult());
  return request;
}

describe('routes', () => {
  it('opens Today: in the personal workspace at /, and in the workspace of a link', async () => {
    expect(await navigate('/', true)).toBe('/w/ada/today');
    TestBed.resetTestingModule();
    expect(await navigate('/w/acme', true)).toBe('/w/acme/today');
  });

  it('preserves a Cell link through sign-in before loading workspace data', async () => {
    const link = '/explore?lens=cell&structure=cell-genome';
    expect(await navigate(link, false)).toBe('/signin?returnUrl=' + encodeURIComponent(link));
    TestBed.inject(HttpTestingController).expectNone((r) => r.url.startsWith('/api/workspaces/'));
  });

  it('resolves an Explore entry to an authorized workspace and keeps only valid filters', async () => {
    const url =
      '/explore?lens=cell&structure=cell-genome&returnUrl=https://example.org&since=bogus';
    expect(await navigate(url, true)).toBe('/w/ada/explore?lens=cell&structure=cell-genome');
    expect(answerExplore('ada').request.body.structure).toBe('cell-genome');
  });

  it.each(['provisioning', 'retry'])('continues to the linked Cell view after %s', async (path) => {
    configureRoutes(true);
    const workspaces = TestBed.inject(WorkspaceService);
    workspaces.markNotReady();
    let ready!: (success: boolean) => void;
    const pending = new Promise<boolean>((resolve) => (ready = resolve));
    vi.spyOn(workspaces, 'waitUntilReady').mockReturnValue(pending);
    const harness = await RouterTestingHarness.create();
    const router = TestBed.inject(Router);
    const link = '/explore?lens=cell&structure=cell-genome';
    await harness.navigateByUrl(link + '&returnUrl=https://example.org');
    expect(router.url).toContain(link);
    expect(workspaces.waitUntilReady).toHaveBeenCalled();
    if (path === 'provisioning') {
      workspaces.setWorkspaces([testTeam({ slug: 'ada' })]);
      ready(true);
    } else {
      ready(false);
      await vi.waitFor(() => {
        harness.detectChanges();
        expect(harness.routeNativeElement?.querySelector('[data-testid=not-ready]')).toBeTruthy();
      });
      harness
        .routeNativeElement!.querySelector<HTMLButtonElement>('.page button.btn-primary')!
        .click();
      TestBed.inject(HttpTestingController)
        .expectOne('/api/workspaces')
        .flush([testTeam({ slug: 'ada' })]);
    }
    await vi.waitFor(() => expect(router.url).toBe('/w/ada' + link));
    expect(answerExplore('ada').request.body.structure).toBe('cell-genome');
  });

  it('uses the active team when a link does not specify a workspace', async () => {
    expect(await navigate('/explore?lens=body&structure=heart', true, 'acme')).toBe(
      '/w/acme/explore?structure=heart'
    );
    expect(answerExplore('acme').request.body.structure).toBe('heart');
  });

  it('opens a development’s own page', async () => {
    expect(await navigate('/w/acme/d/test-announcement', true)).toBe('/w/acme/d/test-announcement');
    const http = TestBed.inject(HttpTestingController);
    http
      .expectOne('/api/workspaces/acme/explore/developments/test-announcement')
      .flush(testDevelopment());
    http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
    http.expectNone(query.replace('{slug}', 'acme'));
  });

  it('keeps an Explore deep link behind sign-in with its return URL', async () => {
    expect(await navigate('/w/acme/explore?lens=globe', false)).toBe(
      '/signin?returnUrl=%2Fw%2Facme%2Fexplore%3Flens%3Dglobe'
    );
    TestBed.inject(HttpTestingController).expectNone(query.replace('{slug}', 'acme'));
  });

  it('opens Catalogs separately from Explore', async () => {
    expect(
      await navigate('/w/acme/catalogs?catalog=ml-models&tag=structure-prediction', true)
    ).toBe('/w/acme/catalogs?catalog=ml-models&tag=structure-prediction');
    const http = TestBed.inject(HttpTestingController);
    http
      .expectOne('/api/workspaces/acme/catalogs?catalog=ml-models&tags=structure-prediction')
      .flush({
        catalogs: [],
        tags: [],
        entries: 0,
        updatedAt: null,
        items: [],
        total: 0,
        nextCursor: null,
      });
    http.expectNone(query.replace('{slug}', 'acme'));
  });

  it('opens Curation for curators and sends everyone else home', async () => {
    let navigation = navigate('/curation', true);
    let http = TestBed.inject(HttpTestingController);
    (await vi.waitFor(() => http.expectOne('/api/me'))).flush({ catalogCurator: true });
    expect(await navigation).toBe('/curation');
    http
      .expectOne('/api/curation/suggestions?status=pending')
      .flush({ items: [], nextCursor: null });

    TestBed.resetTestingModule();
    navigation = navigate('/curation', true);
    http = TestBed.inject(HttpTestingController);
    (await vi.waitFor(() => http.expectOne('/api/me'))).flush({ catalogCurator: false });
    expect(await navigation).toBe('/w/ada/today');
  });

  it('keeps a Catalogs deep link behind sign-in', async () => {
    expect(await navigate('/w/acme/catalogs?catalog=instruments', false)).toBe(
      '/signin?returnUrl=%2Fw%2Facme%2Fcatalogs%3Fcatalog%3Dinstruments'
    );
    TestBed.inject(HttpTestingController).expectNone('/api/workspaces/acme/catalogs');
  });

  it('sends signed-out users from / to the sign-in page', async () => {
    expect(await navigate('/', false)).toBe('/signin?returnUrl=%2F');
  });

  it('keeps the requested page as returnUrl', async () => {
    expect(await navigate('/curation', false)).toBe('/signin?returnUrl=%2Fcuration');
  });

  it('has the settings of the person and of the workspace, some for those who manage it', async () => {
    const pages = () =>
      [...document.querySelectorAll('[data-testid="settings-nav"] a[href^="/"]')].map((a) =>
        a.getAttribute('href')
      );
    const own = ['/settings', '/settings/api-keys', '/connect', '/w/acme/settings'];
    expect(await navigate('/settings', true, 'acme')).toBe('/settings');
    expect(pages()).toEqual([...own, '/w/acme/settings/briefings', '/w/acme/settings/export']);

    TestBed.resetTestingModule();
    configureRoutes(true, [testTeam({ role: 'Member' })]);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/w/acme/settings/export');
    expect(TestBed.inject(Router).url).toBe('/w/acme/settings');
    expect(pages()).toEqual(own);
  });

  it('keeps API key management behind sign-in', async () => {
    expect(await navigate('/settings/api-keys', false)).toBe(
      '/signin?returnUrl=%2Fsettings%2Fapi-keys'
    );
  });

  it('keeps assistant setup behind sign-in', async () => {
    expect(await navigate('/connect', false)).toBe('/signin?returnUrl=%2Fconnect');
  });

  it('keeps workspace pages behind sign-in', async () => {
    expect(await navigate('/w/acme/calendar', false)).toBe(
      '/signin?returnUrl=%2Fw%2Facme%2Fcalendar'
    );
  });

  it('asks for no workspaces before a signed-out visitor of a workspace page signs in', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideBiostox({ auth: new StubAuthProvider(), workspaces: [] }),
        provideRouter(routes),
      ],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/w/acme');

    TestBed.inject(HttpTestingController).expectNone('/api/workspaces');
    expect(TestBed.inject(Router).url).toBe('/signin?returnUrl=%2Fw%2Facme%2Ftoday');
  });

  it('sends signed-in users away from the sign-in page', async () => {
    expect(await navigate('/signin?returnUrl=%2Fw%2Facme%2Fexplore', true)).toBe('/w/acme/explore');
    answerExplore('acme');
  });

  it.each(['/bad-link', '/w/acme/typo', '/w/acme/members', '/w/acme/usage', '/invitations'])(
    'preserves %s on a missing page',
    async (url) => {
      expect(await navigate(url, true)).toBe(url);
      expect(document.title).toContain('Page not found');
    }
  );
});

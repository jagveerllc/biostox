import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { TitleStrategy, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { NEVER } from 'rxjs';
import { testDevelopment, testTaxonomy } from '@/core/intelligence/explore.testing';
import { provideTestFollows } from '@/core/follows/follows.testing';
import { NotesApi } from '@/core/notes/notes.api';
import { PageTitle } from '@jagveerllc/platform/shell';
import { DevelopmentPage } from './development.page';
import { provideBiostox, testModel } from '@/core/workspaces/workspace.testing';

async function render(id = 'test-announcement', assistant = true) {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ settings: { ai: { models: assistant ? [testModel()] : [] } } }),
      provideRouter([{ path: 'w/:slug/d/:id', title: 'Development', component: DevelopmentPage }]),
      { provide: TitleStrategy, useExisting: PageTitle },
      provideTestFollows(),
      { provide: NotesApi, useValue: { card: () => NEVER } },
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(`/w/acme/d/${id}`, DevelopmentPage);
  const http = TestBed.inject(HttpTestingController);
  http.expectOne('/api/workspaces/acme/explore/taxonomy').flush(testTaxonomy());
  const element = harness.routeNativeElement as HTMLElement;
  const detect = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  return { harness, http, element, detect };
}

describe('Development page', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('shows the development with links back into Explore', async () => {
    const { http, element, detect } = await render();
    expect(element.textContent).toContain('Loading the development');
    http
      .expectOne('/api/workspaces/acme/explore/developments/test-announcement')
      .flush(testDevelopment());
    await detect();
    expect(element.querySelector('h1')?.textContent).toContain('Test development');
    const open = [...element.querySelectorAll<HTMLAnchorElement>('.crumbs a')].map((a) =>
      a.getAttribute('href')
    );
    expect(open).toEqual(['/w/acme/explore', '/w/acme/explore?item=test-announcement']);
  });

  it('titles the tab with the record, also when another record opens in its place', async () => {
    const { harness, http, detect } = await render();
    const title = TestBed.inject(Title);
    expect(title.getTitle()).toBe('Development · Biostox');
    http
      .expectOne('/api/workspaces/acme/explore/developments/test-announcement')
      .flush(testDevelopment());
    await detect();
    expect(title.getTitle()).toBe('Test development · Biostox');
    await harness.navigateByUrl('/w/acme/d/ctg-nct0000002');
    expect(title.getTitle()).toBe('Development · Biostox');
    http
      .expectOne('/api/workspaces/acme/explore/developments/ctg-nct0000002')
      .flush(testDevelopment({ id: 'ctg-nct0000002', title: 'Second development' }));
    await detect();
    expect(title.getTitle()).toBe('Second development · Biostox');
    await harness.navigateByUrl('/w/acme/d/gone');
    http
      .expectOne('/api/workspaces/acme/explore/developments/gone')
      .flush({ type: 'not-found' }, { status: 404, statusText: 'Not Found' });
    await detect();
    expect(title.getTitle()).toBe('Development not found · Biostox');
  });

  it('opens Ask about the development, and offers no Ask where the server has none', async () => {
    const { http, element, detect } = await render();
    http
      .expectOne('/api/workspaces/acme/explore/developments/test-announcement')
      .flush(testDevelopment());
    await detect();
    element.querySelector<HTMLButtonElement>('[data-testid="ask-open"]')!.click();
    await detect();
    expect(element.querySelector('[data-testid="ask-context"]')?.textContent).toContain(
      'About: Test development'
    );
    TestBed.resetTestingModule();

    const off = await render('test-announcement', false);
    off.http
      .expectOne('/api/workspaces/acme/explore/developments/test-announcement')
      .flush(testDevelopment());
    await off.detect();
    expect(off.element.querySelector('[data-testid="ask-open"]')).toBeNull();
  });

  it('says a missing development isn’t available, and offers a retry for other errors', async () => {
    const { harness, http, element, detect } = await render('gone');
    http
      .expectOne('/api/workspaces/acme/explore/developments/gone')
      .flush({ type: 'not-found' }, { status: 404, statusText: 'Not Found' });
    await detect();
    expect(element.textContent).toContain('isn’t available');
    await harness.navigateByUrl('/w/acme/d/broken');
    http
      .expectOne('/api/workspaces/acme/explore/developments/broken')
      .flush(null, { status: 429, statusText: 'Too Many Requests' });
    await detect();
    element.querySelector<HTMLButtonElement>('app-load-error button')!.click();
    await detect();
    http
      .expectOne('/api/workspaces/acme/explore/developments/broken')
      .flush(testDevelopment({ id: 'broken' }));
    await detect();
    expect(element.querySelector('h1')?.textContent).toContain('Test development');
  });
});

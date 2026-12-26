import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StubAuthProvider } from '@jagveerllc/platform/testing';
import { provideBiostox } from '@/core/workspaces/workspace.testing';
import { MainLayout } from './main-layout';

async function render(options: { curator?: boolean; signedIn?: boolean } = {}) {
  const { curator = false, signedIn = true } = options;
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(signedIn ? {} : { auth: new StubAuthProvider(), workspaces: [] }),
      provideRouter([{ path: '**', children: [] }]),
    ],
  });
  const fixture = TestBed.createComponent(MainLayout);
  const http = TestBed.inject(HttpTestingController);
  const element = fixture.nativeElement as HTMLElement;
  fixture.detectChanges();
  if (signedIn) {
    http.expectOne('/api/me').flush({ catalogCurator: curator });
    http.expectOne('/api/workspaces/acme/new/count').flush({ count: 120, seenUpTo: null });
  }
  await fixture.whenStable();
  fixture.detectChanges();
  return { fixture, element };
}

const links = (element: HTMLElement) =>
  [...element.querySelectorAll('header nav a')].map((a) => a.getAttribute('href'));

describe('MainLayout', () => {
  it('links to the pages of the open workspace, and says how much is new', async () => {
    const { element } = await render();
    const pages = links(element).filter((href) => href?.startsWith('/w/acme/'));
    expect([...new Set(pages)]).toEqual(
      ['today', 'explore', 'calendar', 'programs', 'catalogs'].map((page) => `/w/acme/${page}`)
    );
    expect(element.querySelector('[data-testid="nav-today"]')?.textContent).toContain('99+');
  });

  it.each([true, false])('links to Curation for curators only: %s', async (curator) => {
    const { fixture, element } = await render({ curator });
    element.querySelector<HTMLButtonElement>('[data-testid="user-menu"]')!.click();
    fixture.detectChanges();
    expect(!!document.querySelector('[data-testid="user-menu-curation"]')).toBe(curator);
    for (const page of ['views', 'notes'])
      expect(
        document.querySelector(`[data-testid="user-menu-${page}"]`)?.getAttribute('href')
      ).toBe(`/w/acme/${page}`);
  });
});

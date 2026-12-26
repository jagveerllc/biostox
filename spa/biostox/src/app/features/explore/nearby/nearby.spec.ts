import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { testNearby } from '@/core/intelligence/explore.testing';
import { provideBiostox } from '@/core/workspaces/workspace.testing';
import { NearbyPage } from './nearby.page';

const url = '/api/workspaces/acme/explore/nearby';
const text = (element: Element | null | undefined) =>
  element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

async function render(query = '') {
  TestBed.configureTestingModule({
    providers: [
      provideBiostox(),
      provideRouter([{ path: 'w/:slug/nearby', component: NearbyPage }]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(`/w/acme/nearby${query}`, NearbyPage);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const settle = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
  };
  const press = async (name: string) => {
    [...element.querySelectorAll<HTMLElement>('a, button')].find((b) => text(b) === name)!.click();
    await settle();
  };
  const city = async (name: string) => {
    const input = element.querySelector<HTMLInputElement>('#city')!;
    input.value = name;
    input.dispatchEvent(new Event('input'));
    await press('Find');
    return http.expectOne(`${url}/places?q=${name}`);
  };
  return { http, element, settle, press, city };
}

describe('Trials near a place', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('finds a city, then lists the trials that recruit near it with who can join', async () => {
    const { http, element, settle, press, city } = await render('?q=lupus&since=30d&kinds=News');
    expect(text(element.querySelector('.message'))).toBe(
      'Name a condition or a treatment, and choose a city.'
    );
    (await city('Bostin')).flush([]);
    await settle();
    expect(text(element.querySelector('.city [role="status"]'))).toBe(
      'No trial here has a location with that name. Try a larger city nearby.'
    );
    (await city('Boston')).flush([
      testNearby().place,
      { key: '1.0000,2.0000', label: 'Boston, UK' },
    ]);
    await settle();
    expect([...element.querySelectorAll('.choices button')].map(text)).toEqual([
      'Boston, Massachusetts, United States',
      'Boston, UK',
    ]);

    await press('Boston, Massachusetts, United States');
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({
      q: 'lupus',
      place: '42.3601,-71.0589',
      since: 'all',
      within: 50,
      limit: 100,
    });
    request.flush(testNearby());
    await settle();
    expect(element.querySelector('.choices')).toBeNull();
    expect(element.querySelector<HTMLInputElement>('#city')!.value).toBe(
      'Boston, Massachusetts, United States'
    );
    expect(text(element.querySelector('section .note'))).toBe(
      '2 trials recruit within 50 km (31 mi) of Boston, Massachusetts, United States, the nearest first.'
    );
    const [first, second] = element.querySelectorAll('ol li');
    expect([...first.children].map(text)).toEqual([
      'Drug A in lupus',
      'Boston, Massachusetts, United States',
      'Ages 18 to 65, female onlyPhase 2 and Phase 3Harbor BioRegistry entry updated Nov 2, 2026',
      'Contacts and who can join Drug A in lupus ↗',
    ]);
    expect(first.querySelector('.registry')!.getAttribute('href')).toBe(
      'https://clinicaltrials.gov/study/NCT00000001'
    );
    expect(text(second.children[1])).toBe(
      'Worcester, Massachusetts, United States, 45 km (28 mi) away and 2 more places within the distance'
    );
    expect(text(second.children[2])).toBe('Ages 6 months and upHealthy volunteers can join');

    await press('100 km');
    const farther = http.expectOne(url);
    expect(farther.request.body).toMatchObject({ q: 'lupus', within: 100 });
    expect(element.querySelector('section[aria-busy="true"] ol')).not.toBeNull();
    farther.flush(testNearby({ within: 100, total: 0, items: [] }));
    await settle();
    expect(text(element.querySelector('section .note'))).toContain(
      'No trial recruits within 100 km (62 mi)'
    );
  });

  it('asks again for the same city after a failed search', async () => {
    const { element, settle, city } = await render();
    (await city('Boston')).flush({}, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(text(element.querySelector('.city [role="status"]'))).toContain('Try again');
    (await city('Boston')).flush([testNearby().place]);
    await settle();
    expect(element.querySelectorAll('.choices button')).toHaveLength(1);
  });

  it('names the subject of a link, shows the first 20, and tries again after a failure', async () => {
    const { http, element, settle, press } = await render(
      '?subject=condition-1&place=42.3601,-71.0589&within=250'
    );
    http.expectOne(url).flush({}, { status: 409, statusText: 'Conflict' });
    await settle();
    await press('Try again');
    const items = Array.from({ length: 100 }, (_, i) => ({
      ...testNearby().items[0],
      id: `ctg-${i}`,
    }));
    http.expectOne(url).flush(testNearby({ within: 250, total: 140, items, subjects: ['Lupus'] }));
    await settle();
    expect(text(element.querySelector('app-topic-form > p'))).toBe(
      'Only records that name Lupus. Show every trial →'
    );
    expect(element.querySelectorAll('ol li')).toHaveLength(20);
    await press('Show the first 100');
    expect(element.querySelectorAll('ol li')).toHaveLength(100);
    expect(text(element.querySelector('section .note:last-child'))).toContain(
      'These are the nearest 100.'
    );

    await press('Show every trial →');
    const all = http.expectOne(url);
    expect(all.request.body).toMatchObject({ place: '42.3601,-71.0589', within: 250 });
    expect(all.request.body.subject).toBeUndefined();
    all.flush(testNearby());
  });
});

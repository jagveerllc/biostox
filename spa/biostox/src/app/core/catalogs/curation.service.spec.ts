import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { CurationService } from './curation.service';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

describe('CurationService', () => {
  let http: HttpTestingController;
  let service: CurationService;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideBiostox()],
    });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(CurationService);
  });
  afterEach(() => http.verify());

  it('reads the curator flag once, and retries after a failure', async () => {
    let loaded = service.ensureLoaded();
    http.expectOne('/api/me').flush({}, { status: 429, statusText: 'Too Many Requests' });
    expect(await loaded).toBe(false);
    loaded = service.ensureLoaded();
    http.expectOne('/api/me').flush({ catalogCurator: true });
    expect(await loaded).toBe(true);
    expect(service.isCurator()).toBe(true);
    expect(await service.ensureLoaded()).toBe(true);
  });

  it('reviews suggestions and hides entries through the curation routes', async () => {
    const list = firstValueFrom(service.suggestions('approved', 'abc'));
    http
      .expectOne('/api/curation/suggestions?status=approved&cursor=abc')
      .flush({ items: [], nextCursor: null });
    await list;

    const approved = service.approve('id-1', { catalogId: 'datasets', tags: ['genomics'] });
    const approve = http.expectOne('/api/curation/suggestions/id-1/approve');
    expect(approve.request.body).toEqual({ catalogId: 'datasets', tags: ['genomics'] });
    approve.flush({ id: 'tool' });
    await approved;

    const rejected = service.reject('id-2', '  ');
    const reject = http.expectOne('/api/curation/suggestions/id-2/reject');
    expect(reject.request.body).toEqual({ note: null });
    reject.flush({ id: 'id-2' });
    await rejected;

    const hidden = service.setHidden('tool', true);
    http.expectOne('/api/curation/items/tool/hide').flush({ id: 'tool', hidden: true });
    await hidden;
    const shown = service.setHidden('tool', false);
    http.expectOne('/api/curation/items/tool/unhide').flush({ id: 'tool', hidden: false });
    await shown;
    const listHidden = firstValueFrom(service.hidden());
    http.expectOne('/api/curation/items/hidden').flush([]);
    expect(await listHidden).toEqual([]);
  });

  it('drops the cached privilege before rechecking a former curator', async () => {
    const initial = service.ensureLoaded();
    http.expectOne('/api/me').flush({ catalogCurator: true });
    expect(await initial).toBe(true);
    const recheck = service.ensureLoaded(true);
    expect(service.isCurator()).toBe(false);
    http.expectOne('/api/me').flush({ catalogCurator: false });
    expect(await recheck).toBe(false);
    expect(service.isCurator()).toBe(false);
  });
});

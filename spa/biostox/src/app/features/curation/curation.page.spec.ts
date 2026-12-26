import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { type Observable, Subject, of, throwError } from 'rxjs';
import { CurationService } from '@/core/catalogs/curation.service';
import type { CatalogSuggestion, CatalogSuggestionsPage } from '@/core/catalogs/catalog.types';
import { ToastService } from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { CurationPageComponent } from './curation.page';

const suggestion = (id: string): CatalogSuggestion => ({
  id,
  name: 'Tool <b>bold</b>',
  url: 'https://tool.example.org/',
  catalogId: 'datasets',
  description: 'Line one\n<script>alert(1)</script>',
  status: 'pending',
  createdAt: '2026-12-07T10:00:00+00:00',
  reviewedAt: null,
  note: null,
  itemId: null,
});

const catalogs = [
  { id: 'open-source-software', name: 'Open Source Software' },
  { id: 'datasets', name: 'Datasets' },
];

const firstPage = (): Observable<CatalogSuggestionsPage> =>
  of({ catalogs, items: [suggestion('s1'), suggestion('s2')], nextCursor: null });

async function render(
  approve: () => Promise<unknown> = () => Promise.resolve({ name: 'Tool' }),
  suggestions: (
    status: string,
    cursor?: string | null
  ) => Observable<CatalogSuggestionsPage> = firstPage
) {
  const curation = {
    suggestions: vi.fn(suggestions),
    approve: vi.fn(approve),
    reject: vi.fn().mockResolvedValue({}),
    hidden: vi.fn(() =>
      of([
        {
          id: 'samtools',
          name: 'SAMtools',
          description: 'x',
          website: 'https://www.htslib.org/',
          organization: null,
          license: 'MIT',
          origin: 'biodev',
          memberships: [],
          sources: [],
          hidden: true,
        },
      ])
    ),
    setHidden: vi.fn().mockResolvedValue({}),
  };
  const toast = { success: vi.fn() };
  TestBed.configureTestingModule({
    imports: [CurationPageComponent],
    providers: [
      provideRouter([]),
      { provide: CurationService, useValue: curation },
      { provide: ToastService, useValue: toast },
      {
        provide: WorkspaceService,
        useValue: { current: signal({ slug: 'team' }), homeSlug: () => 'team' },
      },
    ],
  });
  const fixture = TestBed.createComponent(CurationPageComponent);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return {
    fixture,
    page: fixture.componentInstance,
    curation,
    toast,
    element: fixture.nativeElement as HTMLElement,
  };
}

describe('CurationPageComponent', () => {
  it('says when a list could not be loaded, and loads it again on request', async () => {
    let fail = true;
    const { element, fixture, curation } = await render(undefined, () =>
      fail ? throwError(() => new HttpErrorResponse({ status: 503 })) : firstPage()
    );
    expect(element.textContent).toContain('The list could not be loaded.');
    expect(element.querySelectorAll('article')).toHaveLength(0);
    fail = false;
    element.querySelector<HTMLButtonElement>('app-load-error button')!.click();
    await fixture.whenStable();
    expect(curation.suggestions).toHaveBeenCalledTimes(2);
    expect(element.querySelectorAll('article')).toHaveLength(2);
  });

  it('lists pending suggestions as text with plain nofollow links', async () => {
    const { element, curation } = await render();
    expect(curation.suggestions).toHaveBeenCalledWith('pending', null);
    const card = element.querySelector('[data-suggestion="s1"]')!;
    expect(card.querySelector('h2')?.textContent).toContain('Tool <b>bold</b>');
    expect(card.querySelector('b, script')).toBeNull();
    const link = card.querySelector<HTMLAnchorElement>('a[href="https://tool.example.org/"]')!;
    expect(link.rel).toBe('noopener noreferrer nofollow ugc');
    expect(link.target).toBe('_blank');
  });

  it('approves with the curator’s catalog, tags and texts, and removes it from the queue', async () => {
    const { page, curation, toast, fixture, element } = await render();
    page.start(page.suggestions()[0]);
    const review = page.review()!;
    review.tags = 'Gene Expression, single-cell, single-cell';
    review.catalogId = 'open-source-software';
    expect(page.canApprove(review)).toBe(false);
    review.license = 'MIT';
    expect(page.canApprove(review)).toBe(true);
    await page.approve(page.suggestions()[0]);
    expect(curation.approve).toHaveBeenCalledWith('s1', {
      catalogId: 'open-source-software',
      tags: ['gene-expression', 'single-cell'],
      name: 'Tool <b>bold</b>',
      description: 'Line one\n<script>alert(1)</script>',
      license: 'MIT',
    });
    expect(toast.success).toHaveBeenCalled();
    fixture.detectChanges();
    expect(element.querySelector('[data-suggestion="s1"]')).toBeNull();
    review.tags = 'Not/Valid';
    expect(page.tagsValid(review)).toBe(false);
  });

  it('links to the entry Catalogs already has when approval finds the tool listed', async () => {
    const conflict = new HttpErrorResponse({
      status: 409,
      error: { type: 'catalog-item-exists', itemId: 'samtools' },
    });
    const { page, fixture, element } = await render(() => Promise.reject(conflict));
    page.start(page.suggestions()[0]);
    page.review()!.tags = 'genomics';
    await page.approve(page.suggestions()[0]);
    fixture.detectChanges();
    const notice = element.querySelector('[data-suggestion="s1"] .notice')!;
    expect(notice.textContent).toContain('already lists this tool');
    expect(notice.querySelector('a')?.getAttribute('href')).toBe('/w/team/catalogs?item=samtools');
  });

  it('rejects with the note, and shows hidden entries to show again', async () => {
    const { page, curation, fixture, element } = await render();
    page.start(page.suggestions()[1]);
    page.review()!.note = 'Duplicate.';
    await page.reject(page.suggestions()[1]);
    expect(curation.reject).toHaveBeenCalledWith('s2', 'Duplicate.');

    page.show('hidden');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const hidden = element.querySelector('[data-hidden-item="samtools"]')!;
    hidden.querySelector('button')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(curation.setHidden).toHaveBeenCalledWith('samtools', false);
    expect(element.querySelector('[data-hidden-item="samtools"]')).toBeNull();
  });

  it('appends the next page, and loads a tab again when it comes back to it', async () => {
    const { page, curation, fixture } = await render(undefined, (_status, cursor) =>
      of(
        cursor
          ? { catalogs, items: [suggestion('s3')], nextCursor: null }
          : { catalogs, items: [suggestion('s1'), suggestion('s2')], nextCursor: 'c1' }
      )
    );
    expect(page.cursor()).toBe('c1');
    page.more();
    expect(curation.suggestions).toHaveBeenLastCalledWith('pending', 'c1');
    expect(page.suggestions().map((s) => s.id)).toEqual(['s1', 's2', 's3']);
    expect(page.cursor()).toBeNull();

    page.start(page.suggestions()[0]);
    await page.reject(page.suggestions()[0]);
    expect(page.suggestions().map((s) => s.id)).toEqual(['s2', 's3']);
    page.show('rejected');
    fixture.detectChanges();
    expect(curation.suggestions).toHaveBeenLastCalledWith('rejected', null);
    page.show('pending');
    fixture.detectChanges();
    expect(curation.suggestions).toHaveBeenLastCalledWith('pending', null);
    expect(page.suggestions().map((s) => s.id)).toEqual(['s1', 's2']);
  });

  it('goes on with the next page when everything on this one is decided', async () => {
    const next = new Subject<CatalogSuggestionsPage>();
    const { page, fixture, element } = await render(undefined, (_status, cursor) =>
      cursor ? next : of({ catalogs, items: [suggestion('s1')], nextCursor: 'c1' })
    );
    page.start(page.suggestions()[0]);
    await page.reject(page.suggestions()[0]);
    fixture.detectChanges();
    expect(element.textContent).not.toContain('Nothing pending');
    expect(element.textContent).toContain('Loading…');
    next.next({ catalogs, items: [suggestion('s2')], nextCursor: null });
    fixture.detectChanges();
    expect(page.suggestions().map((s) => s.id)).toEqual(['s2']);
    page.start(page.suggestions()[0]);
    await page.reject(page.suggestions()[0]);
    fixture.detectChanges();
    expect(element.textContent).toContain('Nothing pending');
  });

  it('moves between the tabs with the arrow keys', async () => {
    const { page, element } = await render();
    const tab = element.querySelector<HTMLElement>('[role="tab"]')!;
    expect(element.querySelector('[role="tabpanel"]')?.getAttribute('aria-labelledby')).toBe(
      tab.id
    );
    tab.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(page.tab()).toBe('approved');
  });
});

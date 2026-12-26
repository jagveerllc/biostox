import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { CurationService } from '@/core/catalogs/curation.service';
import type { NameSuggestion, SuggestionStatus } from '@/core/catalogs/catalog.types';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { ToastService } from '@jagveerllc/platform/ui';
import { CurationNamesPageComponent } from './names.page';

const suggestion = (id: string, status: SuggestionStatus = 'pending'): NameSuggestion => ({
  id,
  kind: 'Intervention',
  name: 'SBRT "<b>x</b>"',
  means: 'Stereotactic Body Radiation Therapy',
  reason: 'Its <script>alert(1)</script> short form.',
  model: 'Vertex test-model',
  records: 42,
  status,
  createdAt: '2026-12-07T10:00:00+00:00',
  reviewedAt: status === 'pending' ? null : '2026-12-08T10:00:00+00:00',
});

async function render(fail = false) {
  const curation = {
    names: vi.fn((status: SuggestionStatus) =>
      fail
        ? throwError(() => new HttpErrorResponse({ status: 503 }))
        : of({ items: [suggestion('n1', status), suggestion('n2', status)], nextCursor: null })
    ),
    decideName: vi.fn().mockResolvedValue({}),
  };
  const toast = { success: vi.fn() };
  TestBed.configureTestingModule({
    imports: [CurationNamesPageComponent],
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
  const fixture = TestBed.createComponent(CurationNamesPageComponent);
  const element = fixture.nativeElement as HTMLElement;
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const click = async (selector: string) => {
    element.querySelector<HTMLElement>(selector)!.click();
    await settle();
  };
  await settle();
  return { curation, toast, element, click };
}

describe('Names to curate', () => {
  it('shows who would be joined with whom, as text, with a search for the name as written', async () => {
    const { element, curation } = await render();
    expect(curation.names).toHaveBeenCalledWith('pending', null);
    const card = element.querySelector('[data-name-suggestion="n1"]')!;
    expect(card.querySelector('h2')?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'SBRT "<b>x</b>" means Stereotactic Body Radiation Therapy'
    );
    expect(card.querySelector('b, script')).toBeNull();
    const link = card.querySelector<HTMLAnchorElement>('a')!;
    expect(link.textContent?.replace(/\s+/g, ' ').trim()).toBe('42 records write it this way');
    expect(new URL(link.href).searchParams.get('q')).toBe('"SBRT <b>x</b>"');
  });

  it('decides with one click, and a decision can be changed on its tab', async () => {
    const { element, curation, toast, click } = await render();
    await click('[data-name-suggestion="n1"] button');
    expect(curation.decideName).toHaveBeenCalledWith('n1', true);
    expect(toast.success).toHaveBeenCalledWith(
      expect.stringContaining('is listed as Stereotactic Body Radiation Therapy')
    );
    expect(element.querySelector('[data-name-suggestion="n1"]')).toBeNull();

    await click('[role="tab"]:nth-of-type(2)');
    expect(curation.names).toHaveBeenLastCalledWith('approved', null);
    const buttons = element.querySelectorAll('[data-name-suggestion="n1"] button');
    expect(buttons).toHaveLength(1);
    expect(buttons[0].textContent).toContain('Not the same');
    await click('[data-name-suggestion="n1"] button');
    expect(curation.decideName).toHaveBeenLastCalledWith('n1', false);
  });

  it('says when the list could not be loaded', async () => {
    const { element, click, curation } = await render(true);
    expect(element.textContent).toContain('The list could not be loaded.');
    await click('app-load-error button');
    expect(curation.names).toHaveBeenCalledTimes(2);
  });
});

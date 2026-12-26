import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { testSavedView } from '@/core/follows/follows.testing';
import type { SavedView } from '@/core/follows/follows.types';
import { testTaxonomy } from '@/core/intelligence/explore.testing';
import { ToastService } from '@jagveerllc/platform/ui';
import { SaveViewDialogComponent } from './save-view-dialog.component';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

async function render() {
  TestBed.configureTestingModule({ providers: [provideBiostox()] });
  const fixture = TestBed.createComponent(SaveViewDialogComponent);
  fixture.componentRef.setInput('slug', 'acme');
  fixture.componentRef.setInput('workspaceName', 'Acme');
  fixture.componentRef.setInput('query', testSavedView().query);
  fixture.componentRef.setInput('structures', testTaxonomy().structures);
  const saved: SavedView[] = [];
  let closed = 0;
  fixture.componentInstance.saved.subscribe((v) => saved.push(v));
  fixture.componentInstance.closed.subscribe(() => closed++);
  fixture.detectChanges();
  await fixture.whenStable();
  const element = fixture.nativeElement as HTMLElement;
  const type = async (value: string) => {
    const input = element.querySelector<HTMLInputElement>('#view-name')!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
  };
  const submit = () => element.querySelector<HTMLButtonElement>('button[type="submit"]')!;
  return {
    fixture,
    element,
    type,
    submit,
    saved,
    closed: () => closed,
    http: TestBed.inject(HttpTestingController),
  };
}

describe('Save view dialog', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('saves the current view under a name for the whole workspace', async () => {
    const { element, type, submit, saved, http, fixture } = await render();
    const toasts = TestBed.inject(ToastService);
    expect(element.querySelector('.dialog-title')?.textContent).toBe('Save & share');
    expect(element.textContent).toContain('Everyone in Acme can open it');
    expect(submit().textContent?.trim()).toBe('Save & share');
    expect(element.querySelector('#view-summary')?.textContent).toContain(
      'Body · Heart · “gene therapy”'
    );
    expect(submit().disabled).toBe(true);
    await type('  Heart trials ');
    expect(submit().disabled).toBe(false);
    submit().click();
    const post = http.expectOne({ method: 'POST', url: '/api/workspaces/acme/views' });
    expect(post.request.body).toEqual({ name: 'Heart trials', query: testSavedView().query });
    post.flush(testSavedView());
    fixture.detectChanges();
    expect(saved.map((v) => v.id)).toEqual(['view-1']);
    expect(toasts.toasts().map((t) => t.message)).toEqual(['Saved “Heart trials” to Saved views.']);
  });

  it('says in the dialog when the name is taken, without a toast, and clears it on typing', async () => {
    const { element, type, submit, saved, http, fixture } = await render();
    const toasts = TestBed.inject(ToastService);
    await type('Heart trials');
    submit().click();
    http.expectOne('/api/workspaces/acme/views').flush(
      {
        type: 'view-name-taken',
        detail: 'A saved view in this workspace already has that name.',
      },
      { status: 409, statusText: 'Conflict' }
    );
    fixture.detectChanges();
    const error = element.querySelector('#view-name-error');
    expect(error?.getAttribute('role')).toBe('alert');
    expect(error?.textContent).toContain('already has that name');
    expect(element.querySelector('#view-name')?.getAttribute('aria-invalid')).toBe('true');
    expect(saved).toEqual([]);
    expect(toasts.toasts()).toEqual([]);
    await type('Heart trials 2');
    expect(element.querySelector('#view-name-error')).toBeNull();
  });

  it('keeps personal saves private', async () => {
    const { fixture, element, submit } = await render();
    fixture.componentRef.setInput('personal', true);
    fixture.detectChanges();
    expect(element.textContent).toContain('yours alone');
    expect(submit().textContent?.trim()).toBe('Save view');
  });

  it('closes on Escape and Cancel', async () => {
    const { element, closed, fixture } = await render();
    element.ownerDocument.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(closed()).toBe(1);
    [...element.querySelectorAll('button')]
      .find((b) => b.textContent?.trim() === 'Cancel')!
      .click();
    expect(closed()).toBe(2);
  });
});

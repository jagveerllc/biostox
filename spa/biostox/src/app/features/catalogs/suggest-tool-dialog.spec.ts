import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { CatalogService } from '@/core/catalogs/catalog.service';
import { ToastService } from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { SuggestToolDialogComponent } from './suggest-tool-dialog';

async function render(suggest: () => Promise<unknown>) {
  const catalogs = { suggest: vi.fn(suggest) };
  const toast = { success: vi.fn() };
  TestBed.configureTestingModule({
    imports: [SuggestToolDialogComponent],
    providers: [
      { provide: CatalogService, useValue: catalogs },
      { provide: ToastService, useValue: toast },
      { provide: WorkspaceService, useValue: { current: signal({ slug: 'team' }) } },
    ],
  });
  const fixture = TestBed.createComponent(SuggestToolDialogComponent);
  fixture.componentRef.setInput('catalogs', [
    { id: 'datasets', name: 'Datasets', description: 'Data.' },
    { id: 'ml-models', name: 'ML Models', description: 'Models.' },
  ]);
  fixture.componentRef.setInput('catalogId', 'datasets');
  const closed = vi.fn();
  fixture.componentInstance.closed.subscribe(closed);
  fixture.detectChanges();
  await fixture.whenStable();
  return { fixture, dialog: fixture.componentInstance, catalogs, toast, closed };
}

describe('SuggestToolDialogComponent', () => {
  it('accepts only an https address on a named host, and every field', async () => {
    const { dialog } = await render(() => Promise.resolve({}));
    expect(dialog.catalog).toBe('datasets');
    dialog.name = 'Tool';
    dialog.description = 'What it does.';
    for (const url of [
      'http://tool.example.org',
      'javascript:alert(1)',
      'https://localhost',
      'tool.example.org',
    ])
      expect(((dialog.url = url), dialog.canSubmit())).toBe(false);
    dialog.url = 'https://tool.example.org/docs';
    expect(dialog.canSubmit()).toBe(true);
    dialog.description = '  ';
    expect(dialog.canSubmit()).toBe(false);
  });

  it('sends the trimmed suggestion to the workspace, thanks and closes', async () => {
    const { dialog, catalogs, toast, closed } = await render(() => Promise.resolve({}));
    dialog.name = ' Tool ';
    dialog.url = ' https://tool.example.org/ ';
    dialog.catalog = 'ml-models';
    dialog.description = ' What it does. ';
    await dialog.submit();
    expect(catalogs.suggest).toHaveBeenCalledWith('team', {
      name: 'Tool',
      url: 'https://tool.example.org/',
      catalogId: 'ml-models',
      description: 'What it does.',
    });
    expect(toast.success).toHaveBeenCalled();
    expect(closed).toHaveBeenCalled();
  });

  it('stays open after a refusal (the error toast explains it)', async () => {
    const { dialog, toast, closed } = await render(() => Promise.reject(new Error('limit')));
    dialog.name = 'Tool';
    dialog.url = 'https://tool.example.org/';
    dialog.description = 'x';
    await dialog.submit();
    expect(toast.success).not.toHaveBeenCalled();
    expect(closed).not.toHaveBeenCalled();
    expect(dialog.submitting()).toBe(false);
  });
});

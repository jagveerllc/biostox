import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { Workspace } from '@jagveerllc/platform/shell';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import { ExportPage } from './export.page';

async function render(workspace: Partial<Workspace> = {}) {
  TestBed.configureTestingModule({
    providers: [provideBiostox({ workspaces: [testTeam(workspace)] })],
  });
  const fixture = TestBed.createComponent(ExportPage);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  await settle();
  const element = fixture.nativeElement as HTMLElement;
  return { element, settle, button: element.querySelector('button') };
}

describe('ExportPage', () => {
  it('downloads a copy of the workspace', async () => {
    const { element, settle, button } = await render({ role: 'Admin' });
    const saved: string[] = [];
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:test');
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement
    ) {
      saved.push(this.download);
    });
    expect(element.textContent).toContain('what the team follows');
    expect(button!.textContent?.trim()).toBe('Download ZIP');
    button!.click();
    await settle();
    expect(button!.disabled).toBe(true);

    TestBed.inject(HttpTestingController)
      .expectOne('/api/workspaces/acme/export')
      .flush(new Blob(['PK']), {
        headers: { 'Content-Disposition': 'attachment; filename=acme-2026-12-23.zip' },
      });
    await settle();
    expect(saved).toEqual(['acme-2026-12-23.zip']);
    expect(button!.disabled).toBe(false);
    create.mockRestore();
    click.mockRestore();
  });

  it('says in a Personal workspace that the copy has what you follow', async () => {
    const { element } = await render({ kind: 'Personal', role: 'Owner' });
    expect(element.textContent).toContain('what you follow');
  });
});

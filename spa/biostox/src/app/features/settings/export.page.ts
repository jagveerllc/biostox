import { HttpClient } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { DownloadButtonComponent } from '@/shared/download-button.component';

/** Export (`/w/:slug/settings/export`): a copy of what the workspace keeps, for its Owners and Admins. */
@Component({
  selector: 'app-export-page',
  imports: [DownloadButtonComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <h1 class="page-title">Export</h1>
          <p class="page-subtitle">
            Download a copy of {{ workspaces.current()?.name }}, as files for a spreadsheet.
          </p>
        </div>
      </div>
      <section class="card">
        <p class="mb-4 text-sm text-fg-2">
          It has
          {{
            personal()
              ? 'your notes, tags, saved views and what you follow.'
              : 'notes, tags, who looks after a record, saved views and what the team follows.'
          }}
        </p>
        <app-download-button label="Download ZIP" [file]="copy" />
      </section>
    </div>
  `,
})
export class ExportPage {
  protected readonly workspaces = inject(WorkspaceService);
  private readonly http = inject(HttpClient);
  protected readonly personal = computed(() => this.workspaces.current()?.kind === 'Personal');
  protected readonly copy = () =>
    this.http.get(`/api/workspaces/${this.workspaces.current()!.slug}/export`, {
      responseType: 'blob',
      observe: 'response',
    });
}

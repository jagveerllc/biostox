import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogService } from '@/core/catalogs/catalog.service';
import type { CatalogDefinition } from '@/core/catalogs/catalog.types';
import { Dialog, ToastService } from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';

/** An https address on a named host; the server checks it too and never fetches it. */
const WEBSITE = /^https:\/\/[^\s/?#@]+\.[^\s/?#@]+(?:[/?#]\S*)?$/i;

/**
 * Suggest a tool for Catalogs. Any member can suggest (up to ten a day); a curator reviews it before it is listed.
 * Errors (the daily limit, an invalid address) are shown by the error interceptor.
 */
@Component({
  selector: 'app-suggest-tool-dialog',
  imports: [Dialog, FormsModule],
  template: `
    <app-dialog
      heading="Suggest a tool"
      detail="A curator reviews suggestions before they appear in Catalogs."
      panelClass="max-w-lg"
      [busy]="submitting()"
      (closed)="closed.emit()"
    >
      <form class="contents" (ngSubmit)="submit()">
        <div class="dialog-body">
          <div class="field">
            <label class="label" for="suggest-name">Name</label>
            <input
              id="suggest-name"
              name="name"
              class="input"
              [(ngModel)]="name"
              maxlength="200"
              required
              autocomplete="off"
            />
          </div>
          <div class="field">
            <label class="label" for="suggest-url">Website</label>
            <input
              id="suggest-url"
              name="url"
              type="url"
              class="input"
              [(ngModel)]="url"
              maxlength="2000"
              placeholder="https://"
              required
              [attr.aria-invalid]="url && !validUrl() ? 'true' : null"
              aria-describedby="suggest-url-hint"
            />
            <p id="suggest-url-hint" class="hint">The tool's official https:// address.</p>
          </div>
          <div class="field">
            <label class="label" for="suggest-catalog">Catalog</label>
            <select
              id="suggest-catalog"
              name="catalogId"
              class="select"
              [(ngModel)]="catalog"
              required
            >
              <option value="" disabled>Choose a catalog</option>
              @for (option of catalogs(); track option.id) {
                <option [value]="option.id">{{ option.name }}</option>
              }
            </select>
          </div>
          <div class="field">
            <label class="label" for="suggest-description">What it does</label>
            <textarea
              id="suggest-description"
              name="description"
              class="textarea"
              [(ngModel)]="description"
              maxlength="2000"
              rows="4"
              required
            ></textarea>
          </div>
        </div>
        <div class="dialog-footer">
          <button
            type="button"
            class="btn btn-ghost"
            [disabled]="submitting()"
            (click)="closed.emit()"
          >
            Cancel
          </button>
          <button type="submit" [disabled]="submitting() || !canSubmit()" class="btn btn-primary">
            @if (submitting()) {
              <span class="spinner spinner-sm"></span>
              Sending…
            } @else {
              Send suggestion
            }
          </button>
        </div>
      </form>
    </app-dialog>
  `,
})
export class SuggestToolDialogComponent implements OnInit {
  private readonly catalogService = inject(CatalogService);
  private readonly workspaces = inject(WorkspaceService);
  private readonly toast = inject(ToastService);

  readonly catalogs = input<readonly CatalogDefinition[]>([]);
  /** The catalog to suggest for, preselected. */
  readonly catalogId = input<string | null>(null);
  readonly closed = output<void>();
  readonly submitting = signal(false);

  name = '';
  url = '';
  catalog = '';
  description = '';

  ngOnInit(): void {
    this.catalog = this.catalogId() ?? '';
  }

  validUrl(): boolean {
    return WEBSITE.test(this.url.trim());
  }

  canSubmit(): boolean {
    return !!this.name.trim() && this.validUrl() && !!this.catalog && !!this.description.trim();
  }

  async submit(): Promise<void> {
    const slug = this.workspaces.current()?.slug;
    if (this.submitting() || !this.canSubmit() || !slug) return;
    this.submitting.set(true);
    try {
      await this.catalogService.suggest(slug, {
        name: this.name.trim(),
        url: this.url.trim(),
        catalogId: this.catalog,
        description: this.description.trim(),
      });
      this.toast.success('Thanks. A curator will review your suggestion.');
      this.submitting.set(false);
      this.closed.emit();
    } catch {
      this.submitting.set(false);
    }
  }
}

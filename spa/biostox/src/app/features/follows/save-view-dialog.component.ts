import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { DiscoveryStructure } from '@/core/intelligence/explore.types';
import { FollowsApi } from '@/core/follows/follows.api';
import type { SavedView, SavedViewQuery } from '@/core/follows/follows.types';
import { Dialog, ToastService } from '@jagveerllc/platform/ui';
import { errorMessage } from '@jagveerllc/platform/http';
import { describeView } from './saved-view-url';

const MAX_NAME = 120;

/**
 * Names Explore's current view and saves it to the workspace (`query`), or renames a saved view (`view`). The
 * dialog shows its own errors (a name already used, anything else), so nothing toasts twice.
 */
@Component({
  selector: 'app-save-view-dialog',
  imports: [Dialog, FormsModule],
  // Opened from Explore's query bar: take the page's text settings, not the bar's.
  styles: `
    :host {
      font-size: 0.875rem;
      line-height: 1.55;
      white-space: normal;
      text-align: start;
      color: var(--color-fg);
    }
  `,
  template: `
    <app-dialog
      [heading]="view() ? 'Rename view' : personal() ? 'Save view' : 'Save & share'"
      [detail]="detail()"
      panelClass="max-w-md"
      [busy]="submitting()"
      testId="save-view-dialog"
      (closed)="closed.emit()"
    >
      <form class="contents" (ngSubmit)="submit()">
        <div class="dialog-body">
          <label class="label" for="view-name">Name</label>
          <input
            id="view-name"
            name="viewName"
            type="text"
            class="input"
            placeholder="Heart failure trials"
            required
            [maxlength]="maxName"
            [ngModel]="name()"
            (ngModelChange)="name.set($event); error.set(null)"
            [attr.aria-invalid]="error() ? true : null"
            [attr.aria-describedby]="error() ? 'view-name-error view-summary' : 'view-summary'"
          />
          @if (error(); as message) {
            <p id="view-name-error" class="field-error" role="alert">{{ message }}</p>
          }
          <p id="view-summary" class="hint mt-3">
            <span class="text-fg-4">Saves</span> {{ summary() }}
          </p>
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
          <button type="submit" class="btn btn-primary" [disabled]="submitting() || !canSubmit()">
            @if (submitting()) {
              <span class="spinner spinner-sm"></span>
              Saving…
            } @else {
              {{ view() ? 'Rename' : personal() ? 'Save view' : 'Save & share' }}
            }
          </button>
        </div>
      </form>
    </app-dialog>
  `,
})
export class SaveViewDialogComponent implements OnInit {
  private readonly api = inject(FollowsApi);
  private readonly toast = inject(ToastService);

  readonly slug = input.required<string>();
  readonly workspaceName = input('this workspace');
  /** The workspace is the person's own: nobody else sees its views. */
  readonly personal = input(false);
  /** The view to save; ignored when renaming. */
  readonly query = input<SavedViewQuery | null>(null);
  /** The saved view to rename. */
  readonly view = input<SavedView | null>(null);
  readonly structures = input<readonly DiscoveryStructure[]>([]);
  readonly closed = output<void>();
  readonly saved = output<SavedView>();

  readonly maxName = MAX_NAME;
  readonly name = signal('');
  readonly error = signal<string | null>(null);
  readonly submitting = signal(false);
  protected readonly detail = computed(() => {
    if (this.personal()) return 'Saved views in your personal workspace are yours alone.';
    return this.view()
      ? `Everyone in ${this.workspaceName()} sees the new name.`
      : `Everyone in ${this.workspaceName()} can open it from Saved views and follow it.`;
  });
  readonly summary = computed(() => {
    const query = this.view()?.query ?? this.query();
    return query ? describeView(query, this.structures()) : '';
  });

  ngOnInit(): void {
    this.name.set(this.view()?.name ?? '');
  }

  canSubmit(): boolean {
    const name = this.name().trim();
    return name.length > 0 && name.length <= MAX_NAME && (!!this.view() || !!this.query());
  }

  submit(): void {
    if (this.submitting() || !this.canSubmit()) return;
    const name = this.name().trim();
    const view = this.view();
    const query = this.query();
    const request = view
      ? this.api.renameView(this.slug(), view.id, name)
      : this.api.createView(this.slug(), name, query!);
    this.submitting.set(true);
    this.error.set(null);
    request.subscribe({
      next: (saved) => {
        this.submitting.set(false);
        this.toast.success(view ? 'View renamed.' : `Saved “${saved.name}” to Saved views.`);
        this.saved.emit(saved);
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        this.error.set(
          error instanceof HttpErrorResponse
            ? errorMessage(error)
            : 'The view could not be saved. Try again.'
        );
      },
    });
  }
}

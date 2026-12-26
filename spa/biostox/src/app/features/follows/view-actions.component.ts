import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '@jagveerllc/platform/auth';
import { FollowService } from '@/core/follows/follow.service';
import type { SavedViewQuery } from '@/core/follows/follows.types';
import type { DiscoveryStructure } from '@/core/intelligence/explore.types';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { SaveViewDialogComponent } from './save-view-dialog.component';

/**
 * Explore's saved-view actions: Save view (Members and above), which names the current view in a dialog, and a
 * link to the workspace's Saved views.
 */
@Component({
  selector: 'app-explore-view-actions',
  imports: [RouterLink, SaveViewDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (follows.canSaveViews()) {
      <button
        type="button"
        class="save-view"
        data-testid="save-view"
        aria-haspopup="dialog"
        (click)="saving.set(true)"
      >
        {{ workspace()?.kind === 'Team' ? 'Save & share' : 'Save view' }}
      </button>
    }
    <a [routerLink]="['/w', slug(), 'views']">Saved views</a>
    @if (saving()) {
      <app-save-view-dialog
        [slug]="slug()"
        [workspaceName]="workspace()?.name ?? 'this workspace'"
        [personal]="workspace()?.kind === 'Personal'"
        [query]="query()"
        [structures]="structures()"
        (closed)="saving.set(false)"
        (saved)="saving.set(false)"
      />
    }
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: 14px;
    }
    a,
    .save-view {
      font-size: 11px;
      white-space: nowrap;
    }
    a {
      color: var(--accent-fg);
    }
    a:hover {
      color: var(--color-fg);
    }
    .save-view {
      padding: 5px 12px;
      border: 1px solid var(--color-line);
      border-radius: 13px;
      color: var(--color-fg);
    }
    .save-view:hover {
      border-color: var(--color-accent-line);
      background: var(--color-surface-2);
    }
  `,
})
export class ExploreViewActionsComponent {
  readonly slug = input.required<string>();
  /** The view Save view stores. */
  readonly query = input.required<SavedViewQuery>();
  readonly structures = input<readonly DiscoveryStructure[]>([]);

  readonly follows = inject(FollowService);
  private readonly workspaces = inject(WorkspaceService);
  private readonly auth = inject(AuthService);
  readonly workspace = computed(() => this.workspaces.current());
  readonly saving = linkedSignal({
    source: () => [
      this.slug(),
      this.workspace()?.id,
      this.auth.userId(),
      this.follows.canSaveViews(),
    ],
    computation: () => false,
  });
}

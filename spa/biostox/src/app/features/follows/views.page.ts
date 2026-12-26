import {
  Component,
  DOCUMENT,
  DestroyRef,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { FollowService } from '@/core/follows/follow.service';
import { AlertsApi } from '@/core/follows/alerts.api';
import type { AlertFeed } from '@/core/follows/alerts.types';
import { FollowsApi } from '@/core/follows/follows.api';
import type { SavedView } from '@/core/follows/follows.types';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { ToastService, ConfirmService, LoadErrorComponent } from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { AlertFeedCreatedComponent } from './alert-feed-created.component';
import { AlertFeedListComponent } from './alert-feed-list.component';
import { alertFeedState } from './alert-feed-state';
import { FollowButtonComponent } from './follow-button.component';
import { SaveViewDialogComponent } from './save-view-dialog.component';
import { describeView, viewQueryParams } from './saved-view-url';
import { formatRelativeDate } from '@jagveerllc/platform/i18n';

/**
 * Saved views (`/w/:slug/views`): the workspace's named Explore views. Everyone opens and follows
 * them; their creator (while a Member or above) and Admins and Owners rename and delete them. Views are saved from
 * Explore. Anyone here can make a private feed of a view for themselves (its address shown once) and revoke theirs.
 */
@Component({
  selector: 'app-saved-views-page',
  imports: [
    LoadErrorComponent,
    RouterLink,
    AlertFeedCreatedComponent,
    AlertFeedListComponent,
    FollowButtonComponent,
    SaveViewDialogComponent,
  ],
  template: `
    <div class="page">
      <div class="page-narrow">
        <div class="page-header">
          <div>
            <h1 class="page-title">Saved views</h1>
            <p class="page-subtitle">
              {{ workspaces.current()?.name }} ·
              {{
                personal() ? 'your personal workspace' : 'shared with everyone in this workspace'
              }}
            </p>
          </div>
          <a [routerLink]="['/w', slug(), 'explore']" class="btn btn-secondary">Open Explore</a>
        </div>

        @if (!follows.canSaveViews()) {
          <p class="notice notice-info mb-6" data-testid="viewer-note">
            You can open and follow these views. Members and above save views from Explore.
          </p>
        }

        @switch (load().status) {
          @case ('ready') {
            @if (views().length === 0) {
              <div class="panel empty-state" data-testid="no-views">
                <div class="empty-icon">
                  <svg
                    fill="none"
                    viewBox="0 0 24 24"
                    stroke="currentColor"
                    stroke-width="1.5"
                    aria-hidden="true"
                  >
                    <path
                      stroke-linecap="round"
                      stroke-linejoin="round"
                      d="M17.593 3.322c1.1.128 1.907 1.077 1.907 2.185V21L12 17.25 4.5 21V5.507c0-1.108.806-2.057 1.907-2.185a48.507 48.507 0 0111.186 0z"
                    />
                  </svg>
                </div>
                <p class="empty-title">No saved views yet</p>
                <p class="empty-text">
                  @if (follows.canSaveViews()) {
                    In Explore, choose Save view to keep the lens, structure, search and filters for
                    everyone here.
                  } @else {
                    When a member saves an Explore view, it appears here.
                  }
                </p>
              </div>
            } @else {
              @if (created(); as c) {
                <app-alert-feed-created
                  class="mb-4 block"
                  [name]="c.name"
                  [url]="c.url"
                  (done)="created.set(null)"
                />
              }
              <div class="card-flush">
                @for (view of views(); track view.id) {
                  <div class="list-row justify-between gap-4" data-testid="saved-view">
                    <div class="min-w-0">
                      <a
                        class="link text-sm font-medium"
                        [routerLink]="['/w', slug(), 'explore']"
                        [queryParams]="params(view)"
                        >{{ view.name }}</a
                      >
                      <p class="mt-0.5 truncate text-xs text-fg-2">{{ describe(view) }}</p>
                      <p class="text-xs text-fg-3">
                        Saved by {{ view.createdBy.name }} · {{ formatDate(view.createdAt) }}
                      </p>
                    </div>
                    <div class="flex shrink-0 items-center gap-1.5">
                      <app-follow-button kind="view" [targetId]="view.id" [label]="view.name" />
                      <button
                        type="button"
                        class="btn btn-ghost btn-sm"
                        [disabled]="creating() !== null"
                        (click)="createFeed(view)"
                        data-testid="view-feed"
                      >
                        Get feed<span class="sr-only"> of {{ view.name }}</span>
                      </button>
                      @if (view.canEdit) {
                        <button
                          type="button"
                          class="btn btn-ghost btn-sm"
                          [attr.aria-label]="'Rename ' + view.name"
                          (click)="renaming.set(view)"
                        >
                          Rename
                        </button>
                        <button
                          type="button"
                          class="btn btn-danger-subtle btn-sm"
                          [attr.aria-label]="'Delete ' + view.name"
                          [disabled]="deleting() === view.id"
                          (click)="remove(view)"
                        >
                          Delete
                        </button>
                      }
                    </div>
                  </div>
                }
              </div>
              @if (viewFeeds().length) {
                <section class="mt-8" aria-labelledby="view-feeds-heading" data-testid="view-feeds">
                  <h2 id="view-feeds-heading" class="text-sm font-semibold text-fg">
                    Your feeds of saved views
                  </h2>
                  <p class="mt-1 text-xs text-fg-3">
                    Private Atom addresses for a feed reader, yours alone. Your feed of New is on
                    New, under Get alerts.
                  </p>
                  <app-alert-feed-list
                    class="mt-2 block"
                    label="Your feeds of saved views"
                    [slug]="slug() ?? ''"
                    [feeds]="viewFeeds()"
                    (revoked)="forgetFeed($event)"
                  />
                </section>
              }
            }
          }
          @case ('error') {
            <app-load-error message="The saved views could not be loaded." (retry)="reload()" />
          }
          @default {
            <div class="flex justify-center py-12" role="status" aria-label="Loading saved views">
              <span class="spinner text-accent-fg" aria-hidden="true"></span>
            </div>
          }
        }
      </div>
    </div>

    @if (renaming(); as view) {
      <app-save-view-dialog
        [slug]="slug() ?? ''"
        [workspaceName]="workspaces.current()?.name ?? 'this workspace'"
        [personal]="personal()"
        [view]="view"
        [structures]="structures()"
        (closed)="renaming.set(null)"
        (saved)="renamed($event)"
      />
    }
  `,
})
export class SavedViewsPage {
  readonly workspaces = inject(WorkspaceService);
  readonly follows = inject(FollowService);
  private readonly api = inject(FollowsApi);
  private readonly destroy = inject(DestroyRef);
  private readonly alerts = inject(AlertsApi);
  private readonly document = inject(DOCUMENT);
  private readonly explore = inject(ExploreApi);
  private readonly confirm = inject(ConfirmService);
  private readonly toast = inject(ToastService);

  private readonly revision = signal(0);
  readonly slug = computed(() => this.follows.slug());
  private readonly scope = inject(WorkspaceService).access;
  readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const slug = this.slug();
      return scope && slug ? { slug, key: JSON.stringify([scope, this.revision()]) } : null;
    }),
    (r) => this.api.views(r.slug)
  );
  /** The caller's feeds here; a list that can't be loaded only hides them (the views still show). */
  private readonly feedsLoad = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const slug = this.slug();
      return scope && slug ? { slug, key: JSON.stringify([scope, this.revision()]) } : null;
    }),
    (r) => this.alerts.feeds(r.slug)
  );
  private readonly feedState = alertFeedState(this.feedsLoad);
  readonly viewFeeds = computed(() => this.feedState.feeds().filter((f) => f.kind === 'view'));
  /** The view whose feed is being made. */
  readonly creating = linkedSignal({ source: this.scope, computation: (): string | null => null });
  /** The feed just made, with its address: shown this once, until the workspace changes. */
  readonly created = linkedSignal<
    string | null,
    { id: string; viewId: string; name: string; url: string } | null
  >({
    source: this.scope,
    computation: () => null,
  });
  private readonly taxonomy = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const slug = this.slug();
      return scope && slug ? { slug, key: scope } : null;
    }),
    (r) => this.explore.taxonomy(r.slug)
  );
  /** The loaded views, changed in place after a rename or delete. */
  readonly views = linkedSignal(() => this.load().value ?? []);
  readonly structures = computed(() => this.taxonomy().value?.structures ?? []);
  readonly personal = computed(() => this.workspaces.current()?.kind === 'Personal');
  readonly renaming = linkedSignal({
    source: this.scope,
    computation: (): SavedView | null => null,
  });
  readonly deleting = linkedSignal({ source: this.scope, computation: (): string | null => null });
  readonly formatDate = formatRelativeDate;

  params(view: SavedView) {
    return viewQueryParams(view.query);
  }
  describe(view: SavedView): string {
    return describeView(view.query, this.structures());
  }
  reload(): void {
    this.revision.update((v) => v + 1);
  }
  renamed(view: SavedView): void {
    this.renaming.set(null);
    this.follows.renameView(view.id, view.name);
    this.views.update((list) =>
      list
        .map((v) => (v.id === view.id ? view : v))
        .sort((a, b) => a.name.localeCompare(b.name, 'en', { sensitivity: 'base' }))
    );
  }
  createFeed(view: SavedView): void {
    const slug = this.slug();
    const scope = this.scope();
    if (!slug || !scope || this.creating()) return;
    this.creating.set(view.id);
    this.alerts.createFeed(slug, 'view', view.id).subscribe({
      next: (created) => {
        if (scope !== this.scope()) return;
        this.creating.set(null);
        if (!this.views().some((v) => v.id === view.id)) return;
        this.feedState.add(created.feed);
        this.created.set({
          id: created.feed.id,
          viewId: view.id,
          name: created.feed.name,
          url: this.document.location.origin + created.path,
        });
      },
      error: () => {
        if (scope === this.scope()) this.creating.set(null);
      },
    });
  }
  forgetFeed(feed: AlertFeed): void {
    if (this.created()?.id === feed.id) this.created.set(null);
    this.feedState.remove(feed.id);
  }
  async remove(view: SavedView): Promise<void> {
    const scope = this.scope();
    const slug = this.slug();
    if (!scope || !slug) return;
    const confirmed = await this.confirm.ask({
      title: 'Delete saved view?',
      message: `“${view.name}” will be removed for everyone in ${this.workspaces.current()?.name ?? 'this workspace'}, along with everyone’s follows and feeds of it.`,
      confirmLabel: 'Delete view',
    });
    if (!confirmed || this.destroy.destroyed || scope !== this.scope()) return;
    this.deleting.set(view.id);
    this.api.deleteView(slug, view.id).subscribe({
      next: () => {
        if (scope !== this.scope()) return;
        this.deleting.set(null);
        if (this.created()?.viewId === view.id) this.created.set(null);
        this.follows.forgetView(view.id);
        this.views.update((list) => list.filter((v) => v.id !== view.id));
        // Its feeds went with it.
        this.feedState.removeView(view.id);
        this.toast.success('View deleted.');
      },
      error: () => {
        if (scope === this.scope()) this.deleting.set(null);
      },
    });
  }
}

import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CurationService } from '@/core/catalogs/curation.service';
import type {
  CatalogItem,
  CatalogSuggestion,
  SuggestionStatus,
} from '@/core/catalogs/catalog.types';
import {
  keyedLoad,
  keyedRequest,
  loadMoreWhenEmpty,
  pagedLoad,
} from '@/core/intelligence/keyed-load';
import {
  LoadErrorComponent,
  TabDirective,
  TabListDirective,
  ToastService,
} from '@jagveerllc/platform/ui';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { CurationHeaderComponent } from './curation-header.component';

const TAG = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;

interface Review {
  id: string;
  catalogId: string;
  tags: string;
  name: string;
  description: string;
  organization: string;
  license: string;
  note: string;
}

type Tab = SuggestionStatus | 'hidden';

/**
 * Curation (`/curation`, curators only): suggested tools to approve into a catalog or reject, and hidden entries to
 * show again. Suggested text is shown as text and suggested addresses as plain links; nothing here fetches them.
 */
@Component({
  selector: 'app-curation-page',
  imports: [
    CurationHeaderComponent,
    LoadErrorComponent,
    FormsModule,
    RouterLink,
    TabDirective,
    TabListDirective,
  ],
  template: `
    <div class="page page-narrow">
      <app-curation-header
        subtitle="Review the tools people suggest for Catalogs, and the entries you've hidden."
      />

      <div class="tabs mb-6" appTabList aria-label="Tools">
        @for (option of tabs; track option.id) {
          <button
            [id]="'tab-' + option.id"
            [appTab]="tab() === option.id"
            controls="tab-panel"
            class="tab"
            [class.tab-active]="tab() === option.id"
            (click)="show(option.id)"
          >
            {{ option.label }}
          </button>
        }
      </div>

      <div id="tab-panel" role="tabpanel" [attr.aria-labelledby]="'tab-' + tab()">
        @if (loading()) {
          <div class="flex justify-center py-12">
            <span role="status"
              ><span class="spinner text-accent-fg" aria-hidden="true"></span
              ><span class="sr-only">Loading</span></span
            >
          </div>
        } @else if (failed()) {
          <app-load-error message="The list could not be loaded." (retry)="retry()" />
        } @else if (tab() === 'hidden') {
          @for (item of hidden(); track item.id) {
            <article
              class="card mt-3 flex flex-wrap items-start justify-between gap-4"
              [attr.data-hidden-item]="item.id"
            >
              <div class="min-w-0 flex-1">
                <h2 class="font-display text-base font-semibold text-fg">{{ item.name }}</h2>
                <p class="mono truncate text-xs text-fg-3">{{ item.website }}</p>
                <p class="mt-2 text-sm whitespace-pre-line text-fg-2">{{ item.description }}</p>
              </div>
              <button type="button" class="btn btn-secondary btn-sm" (click)="unhide(item)">
                Show again
              </button>
            </article>
          } @empty {
            <div class="empty-state">
              <p class="empty-title">No hidden entries</p>
              <p class="empty-text">Entries you hide from Catalogs are listed here.</p>
            </div>
          }
        } @else {
          @for (suggestion of suggestions(); track suggestion.id) {
            <article class="card mt-3" [attr.data-suggestion]="suggestion.id">
              <div class="flex flex-wrap items-start justify-between gap-3">
                <div class="min-w-0 flex-1">
                  <h2 class="font-display text-base font-semibold break-words text-fg">
                    {{ suggestion.name }}
                  </h2>
                  <a
                    class="link mono text-xs break-all"
                    [href]="suggestion.url"
                    target="_blank"
                    rel="noopener noreferrer nofollow ugc"
                    >{{ suggestion.url }}</a
                  >
                </div>
                <span class="badge">{{ catalogName(suggestion.catalogId) }}</span>
              </div>
              <p class="mt-3 text-sm whitespace-pre-line break-words text-fg-2">
                {{ suggestion.description }}
              </p>
              <p class="mt-3 text-xs text-fg-3">
                Suggested {{ suggestion.createdAt.slice(0, 10) }}
                @if (suggestion.reviewedAt) {
                  · reviewed {{ suggestion.reviewedAt.slice(0, 10) }}
                }
              </p>
              @if (suggestion.status === 'approved' && suggestion.itemId) {
                <p class="mt-2 text-sm">
                  Listed as
                  <a
                    class="link"
                    [routerLink]="catalogsLink()"
                    [queryParams]="{ item: suggestion.itemId }"
                    >{{ suggestion.itemId }}</a
                  >
                </p>
              }
              @if (suggestion.status === 'rejected' && suggestion.note) {
                <p class="mt-2 text-sm whitespace-pre-line text-fg-2">
                  Note: {{ suggestion.note }}
                </p>
              }
              @if (existing()[suggestion.id]; as itemId) {
                <p class="notice notice-warning mt-3 text-sm">
                  Catalogs already lists this tool as
                  <a class="link" [routerLink]="catalogsLink()" [queryParams]="{ item: itemId }">{{
                    itemId
                  }}</a>. Reject it with a note, or change the name.
                </p>
              }

              @if (suggestion.status === 'pending') {
                @let r = review();
                @if (r && r.id === suggestion.id) {
                  <form class="mt-4 border-t border-line pt-4" (ngSubmit)="approve(suggestion)">
                    <div class="grid gap-4 sm:grid-cols-2">
                      <div>
                        <label class="label" [for]="'catalog-' + suggestion.id">Catalog</label>
                        <select
                          class="select"
                          [id]="'catalog-' + suggestion.id"
                          name="catalogId"
                          [(ngModel)]="r.catalogId"
                        >
                          @for (option of catalogs(); track option.id) {
                            <option [value]="option.id">{{ option.name }}</option>
                          }
                        </select>
                      </div>
                      <div>
                        <label class="label" [for]="'tags-' + suggestion.id">Tags</label>
                        <input
                          class="input"
                          [id]="'tags-' + suggestion.id"
                          name="tags"
                          [(ngModel)]="r.tags"
                          placeholder="genomics, sequence-analysis"
                          [attr.aria-invalid]="r.tags && !tagsValid(r) ? 'true' : null"
                          [attr.aria-describedby]="'tags-hint-' + suggestion.id"
                        />
                        <p class="hint" [id]="'tags-hint-' + suggestion.id">
                          1–12, separated by commas.
                        </p>
                      </div>
                      <div>
                        <label class="label" [for]="'name-' + suggestion.id">Name</label>
                        <input
                          class="input"
                          [id]="'name-' + suggestion.id"
                          name="name"
                          [(ngModel)]="r.name"
                          maxlength="200"
                        />
                      </div>
                      <div>
                        <label class="label" [for]="'organization-' + suggestion.id"
                          >Organization (optional)</label
                        >
                        <input
                          class="input"
                          [id]="'organization-' + suggestion.id"
                          name="organization"
                          [(ngModel)]="r.organization"
                          maxlength="200"
                        />
                      </div>
                    </div>
                    <div class="mt-4">
                      <label class="label" [for]="'description-' + suggestion.id"
                        >Description</label
                      >
                      <textarea
                        class="textarea"
                        [id]="'description-' + suggestion.id"
                        name="description"
                        [(ngModel)]="r.description"
                        maxlength="2000"
                        rows="3"
                      ></textarea>
                    </div>
                    <div class="mt-4">
                      <label class="label" [for]="'license-' + suggestion.id">
                        Licence {{ r.catalogId === 'open-source-software' ? '' : '(optional)' }}
                      </label>
                      <input
                        class="input"
                        [id]="'license-' + suggestion.id"
                        name="license"
                        [(ngModel)]="r.license"
                        maxlength="1200"
                        placeholder="MIT"
                      />
                    </div>
                    <div class="mt-4">
                      <label class="label" [for]="'note-' + suggestion.id"
                        >Note if rejected (optional)</label
                      >
                      <input
                        class="input"
                        [id]="'note-' + suggestion.id"
                        name="note"
                        [(ngModel)]="r.note"
                        maxlength="1000"
                      />
                    </div>
                    <div class="mt-4 flex flex-wrap gap-2">
                      <button
                        type="submit"
                        class="btn btn-primary"
                        [disabled]="busy() || !canApprove(r)"
                      >
                        Approve
                      </button>
                      <button
                        type="button"
                        class="btn btn-danger-subtle"
                        [disabled]="busy()"
                        (click)="reject(suggestion)"
                      >
                        Reject
                      </button>
                      <button type="button" class="btn btn-ghost" (click)="review.set(null)">
                        Cancel
                      </button>
                    </div>
                  </form>
                } @else {
                  <button
                    type="button"
                    class="btn btn-secondary btn-sm mt-4"
                    (click)="start(suggestion)"
                  >
                    Review
                  </button>
                }
              }
            </article>
          } @empty {
            @if (!cursor()) {
              <div class="empty-state">
                <p class="empty-title">Nothing {{ tab() }}</p>
                <p class="empty-text">
                  {{
                    tab() === 'pending'
                      ? 'New suggestions from any workspace appear here.'
                      : 'Reviewed suggestions appear here.'
                  }}
                </p>
              </div>
            }
          }
          @if (cursor()) {
            <div class="mt-6 flex justify-center">
              <button
                type="button"
                class="btn btn-secondary"
                [disabled]="moreStatus() === 'loading'"
                (click)="more()"
              >
                {{
                  moreStatus() === 'loading'
                    ? 'Loading…'
                    : moreStatus() === 'error'
                      ? 'Couldn’t load more. Try again'
                      : 'Show more'
                }}
              </button>
            </div>
          }
        }
      </div>
    </div>
  `,
})
export class CurationPageComponent {
  private readonly curation = inject(CurationService);
  private readonly toast = inject(ToastService);
  private readonly workspaces = inject(WorkspaceService);

  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'pending', label: 'Pending' },
    { id: 'approved', label: 'Approved' },
    { id: 'rejected', label: 'Rejected' },
    { id: 'hidden', label: 'Hidden entries' },
  ];
  readonly tab = signal<Tab>('pending');
  /** Suggestions reviewed and entries shown again on this tab, kept off it until it loads again. */
  private readonly removed = linkedSignal<Tab, ReadonlySet<string>>({
    source: this.tab,
    computation: () => new Set(),
  });
  private readonly reads = signal(0);
  private readonly queue = pagedLoad(
    keyedRequest(() => {
      const tab = this.tab();
      return tab === 'hidden' ? null : { key: `${tab} ${this.reads()}`, status: tab };
    }),
    (r, cursor) => this.curation.suggestions(r.status, cursor),
    (page) => [...page.items]
  );
  private readonly hiddenItems = keyedLoad(
    keyedRequest(() => (this.tab() === 'hidden' ? { key: `hidden ${this.reads()}` } : null)),
    () => this.curation.hidden()
  );
  private readonly status = computed(
    () => (this.tab() === 'hidden' ? this.hiddenItems() : this.queue.first()).status
  );
  readonly loading = computed(() => this.status() === 'loading');
  readonly failed = computed(() => this.status() === 'error');
  readonly suggestions = computed(() =>
    this.queue.items().filter((suggestion) => !this.removed().has(suggestion.id))
  );
  readonly hidden = computed(() =>
    (this.hiddenItems().value ?? []).filter((item) => !this.removed().has(item.id))
  );
  readonly catalogs = computed(() => this.queue.first().value?.catalogs ?? []);
  readonly cursor = this.queue.nextCursor;
  readonly moreStatus = this.queue.moreStatus;
  /** An approval, rejection or showing again is in progress. */
  readonly busy = signal(false);
  readonly review = signal<Review | null>(null);
  /** Suggestions whose approval found the tool already listed, with that entry's id. */
  readonly existing = signal<Record<string, string>>({});
  readonly catalogsLink = computed(() => {
    const slug = this.workspaces.current()?.slug ?? this.workspaces.homeSlug();
    return slug ? ['/w', slug, 'catalogs'] : ['/'];
  });

  constructor() {
    loadMoreWhenEmpty(this.queue, this.suggestions);
  }

  retry(): void {
    this.reads.update((n) => n + 1);
  }

  catalogName(id: string): string {
    return this.catalogs().find((c) => c.id === id)?.name ?? id;
  }

  show(tab: Tab): void {
    this.tab.set(tab);
    this.review.set(null);
  }

  /** The next page of the queue. A failure keeps what is shown (the error toast says why). */
  more(): void {
    this.queue.loadMore();
  }

  start(suggestion: CatalogSuggestion): void {
    this.review.set({
      id: suggestion.id,
      catalogId: suggestion.catalogId,
      tags: '',
      name: suggestion.name,
      description: suggestion.description,
      organization: '',
      license: '',
      note: '',
    });
  }

  tags(review: Review): string[] {
    return [
      ...new Set(
        review.tags
          .split(',')
          .map((tag) => tag.trim().toLowerCase().replace(/\s+/g, '-'))
          .filter(Boolean)
      ),
    ];
  }

  tagsValid(review: Review): boolean {
    const tags = this.tags(review);
    return tags.length >= 1 && tags.length <= 12 && tags.every((tag) => TAG.test(tag));
  }

  canApprove(review: Review): boolean {
    return (
      this.tagsValid(review) &&
      !!review.name.trim() &&
      !!review.description.trim() &&
      (review.catalogId !== 'open-source-software' || !!review.license.trim())
    );
  }

  async approve(suggestion: CatalogSuggestion): Promise<void> {
    const review = this.review();
    if (!review || review.id !== suggestion.id || !this.canApprove(review) || this.busy()) return;
    this.busy.set(true);
    try {
      const item = await this.curation.approve(suggestion.id, {
        catalogId: review.catalogId,
        tags: this.tags(review),
        name: review.name.trim(),
        description: review.description.trim(),
        ...(review.organization.trim() ? { organization: review.organization.trim() } : {}),
        ...(review.license.trim() ? { license: review.license.trim() } : {}),
      });
      this.toast.success(`${item.name} is now in Catalogs.`);
      this.remove(suggestion.id);
    } catch (error) {
      if (
        error instanceof HttpErrorResponse &&
        error.error?.type === 'catalog-item-exists' &&
        typeof error.error.itemId === 'string'
      ) {
        this.existing.update((all) => ({ ...all, [suggestion.id]: error.error.itemId }));
      }
    } finally {
      this.busy.set(false);
    }
  }

  async reject(suggestion: CatalogSuggestion): Promise<void> {
    const review = this.review();
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.curation.reject(suggestion.id, review?.id === suggestion.id ? review.note : '');
      this.toast.success('Suggestion rejected.');
      this.remove(suggestion.id);
    } catch {
      // The error interceptor has shown the problem.
    } finally {
      this.busy.set(false);
    }
  }

  async unhide(item: CatalogItem): Promise<void> {
    try {
      await this.curation.setHidden(item.id, false);
    } catch {
      return;
    }
    this.toast.success(`${item.name} is back in Catalogs.`);
    this.removed.update((ids) => new Set(ids).add(item.id));
  }

  private remove(id: string): void {
    this.review.set(null);
    this.removed.update((ids) => new Set(ids).add(id));
  }
}

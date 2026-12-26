import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CurationService } from '@/core/catalogs/curation.service';
import type { NameSuggestion, SuggestionStatus } from '@/core/catalogs/catalog.types';
import { keyedRequest, loadMoreWhenEmpty, pagedLoad } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import {
  LoadErrorComponent,
  TabDirective,
  TabListDirective,
  ToastService,
} from '@jagveerllc/platform/ui';
import { CurationHeaderComponent } from './curation-header.component';

/**
 * Names of drugs and conditions that a model thinks mean the same (`/curation/names`, curators only). Nothing is
 * joined before a curator agrees, and a decision can be changed later. All texts are shown as text.
 */
@Component({
  selector: 'app-curation-names-page',
  imports: [
    CurationHeaderComponent,
    LoadErrorComponent,
    RouterLink,
    TabDirective,
    TabListDirective,
  ],
  template: `
    <div class="page page-narrow">
      <app-curation-header
        subtitle="Decide whether two names mean the same drug or condition. Records of both are then listed together."
      />

      <div class="tabs mb-6" appTabList aria-label="Names">
        @for (option of tabs; track option.id) {
          <button
            [id]="'tab-' + option.id"
            [appTab]="tab() === option.id"
            controls="tab-panel"
            class="tab"
            [class.tab-active]="tab() === option.id"
            (click)="tab.set(option.id)"
          >
            {{ option.label }}
          </button>
        }
      </div>

      <div id="tab-panel" role="tabpanel" [attr.aria-labelledby]="'tab-' + tab()">
        @if (status() === 'loading') {
          <div class="flex justify-center py-12">
            <span role="status"
              ><span class="spinner text-accent-fg" aria-hidden="true"></span
              ><span class="sr-only">Loading</span></span
            >
          </div>
        } @else if (status() === 'error') {
          <app-load-error message="The list could not be loaded." (retry)="retry()" />
        } @else {
          @for (item of items(); track item.id) {
            <article class="card mt-3" [attr.data-name-suggestion]="item.id">
              <div class="flex flex-wrap items-start justify-between gap-3">
                <h2 class="min-w-0 flex-1 text-base break-words text-fg-2">
                  <strong class="font-semibold text-fg">{{ item.name }}</strong> means
                  <strong class="font-semibold text-fg">{{ item.means }}</strong>
                </h2>
                <span class="badge">{{ item.kind === 'Condition' ? 'Condition' : 'Drug' }}</span>
              </div>
              <p class="mt-2 text-sm break-words text-fg-2">{{ item.reason }}</p>
              <p class="mt-2 text-xs text-fg-3">
                <a
                  class="link"
                  [routerLink]="exploreLink()"
                  [queryParams]="{ q: quoted(item.name) }"
                  >{{ item.records }}
                  {{ item.records === 1 ? 'record writes' : 'records write' }} it this way</a
                >
                · suggested {{ item.createdAt.slice(0, 10) }} by {{ item.model }}
                @if (item.reviewedAt) {
                  · decided {{ item.reviewedAt.slice(0, 10) }}
                }
              </p>
              <div class="mt-4 flex flex-wrap gap-2">
                @if (item.status !== 'approved') {
                  <button
                    type="button"
                    class="btn btn-secondary btn-sm"
                    [disabled]="busy()"
                    (click)="decide(item, true)"
                  >
                    Same<span class="sr-only">: {{ item.name }} and {{ item.means }}</span>
                  </button>
                }
                @if (item.status !== 'rejected') {
                  <button
                    type="button"
                    class="btn btn-ghost btn-sm"
                    [disabled]="busy()"
                    (click)="decide(item, false)"
                  >
                    Not the same<span class="sr-only">: {{ item.name }} and {{ item.means }}</span>
                  </button>
                }
              </div>
            </article>
          } @empty {
            @if (!queue.nextCursor()) {
              <div class="empty-state">
                <p class="empty-title">Nothing {{ tab() }}</p>
                <p class="empty-text">
                  {{
                    tab() === 'pending'
                      ? 'New matches appear here when this server lets AI suggest them.'
                      : 'Names you decided about appear here.'
                  }}
                </p>
              </div>
            }
          }
          @if (queue.nextCursor()) {
            <div class="mt-6 flex justify-center">
              <button
                type="button"
                class="btn btn-secondary"
                [disabled]="queue.moreStatus() === 'loading'"
                (click)="queue.loadMore()"
              >
                {{
                  queue.moreStatus() === 'loading'
                    ? 'Loading…'
                    : queue.moreStatus() === 'error'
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
export class CurationNamesPageComponent {
  private readonly curation = inject(CurationService);
  private readonly toast = inject(ToastService);
  private readonly workspaces = inject(WorkspaceService);

  readonly tabs: { id: SuggestionStatus; label: string }[] = [
    { id: 'pending', label: 'Pending' },
    { id: 'approved', label: 'Same' },
    { id: 'rejected', label: 'Not the same' },
  ];
  readonly tab = signal<SuggestionStatus>('pending');
  /** Names decided on this tab, kept off it until it loads again. */
  private readonly decided = linkedSignal<SuggestionStatus, ReadonlySet<string>>({
    source: this.tab,
    computation: () => new Set(),
  });
  private readonly reads = signal(0);
  readonly queue = pagedLoad(
    keyedRequest(() => ({ key: `${this.tab()} ${this.reads()}`, status: this.tab() })),
    (r, cursor) => this.curation.names(r.status, cursor),
    (page) => [...page.items]
  );
  readonly status = computed(() => this.queue.first().status);
  readonly items = computed(() => this.queue.items().filter((i) => !this.decided().has(i.id)));
  readonly busy = signal(false);
  readonly exploreLink = computed(() => {
    const slug = this.workspaces.current()?.slug ?? this.workspaces.homeSlug();
    return slug ? ['/w', slug, 'explore'] : ['/'];
  });

  constructor() {
    loadMoreWhenEmpty(this.queue, this.items);
  }

  retry(): void {
    this.reads.update((n) => n + 1);
  }

  /** A search for the name as it is written, not for what it means. */
  quoted(name: string): string {
    return `"${name.replaceAll('"', '')}"`;
  }

  async decide(item: NameSuggestion, same: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.curation.decideName(item.id, same);
      this.toast.success(
        same
          ? `${item.name} is listed as ${item.means} within the hour.`
          : `${item.name} stays a name of its own.`
      );
      this.decided.update((ids) => new Set(ids).add(item.id));
    } catch {
      // The error interceptor has shown the problem.
    } finally {
      this.busy.set(false);
    }
  }
}

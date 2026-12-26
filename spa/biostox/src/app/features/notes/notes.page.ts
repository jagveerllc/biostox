import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { formatRelativeDate } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { keyedRequest, pagedLoad } from '@/core/intelligence/keyed-load';
import { type NotedRecord, NotesApi } from '@/core/notes/notes.api';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { kindLabel } from '../explore/development/development-text';

/**
 * Notes (`/w/:slug/notes`): the records that somebody in the workspace assigned, tagged or wrote a note about, the one
 * that changed last first. `?assignee=` (a person or `me`) and `?tag=` narrow it.
 */
@Component({
  selector: 'app-notes-page',
  imports: [LoadErrorComponent, RouterLink],
  template: `
    <div class="page">
      <div class="page-narrow">
        <div class="page-header">
          <div>
            <h1 class="page-title">Notes</h1>
            <p class="page-subtitle">
              Records with a note, a tag{{ personal() ? '' : ' or somebody who looks after them' }}
              ·
              {{ workspaces.current()?.name }}
            </p>
          </div>
        </div>
        @if (first(); as first) {
          @if (first.assignees.length || first.tags.length || assignee() || tag()) {
            <div class="filters">
              @if (!personal()) {
                <label for="notes-assignee">Assigned to</label>
                <select
                  id="notes-assignee"
                  class="select"
                  (change)="narrow({ assignee: $any($event.target).value || null })"
                >
                  <option value="" [selected]="!assignee()">Anyone or nobody</option>
                  <option value="me" [selected]="assignee() === 'me'">Me</option>
                  @for (person of first.assignees; track person.id) {
                    <option [value]="person.id" [selected]="assignee() === person.id">
                      {{ person.name }}
                    </option>
                  }
                </select>
              }
              <div class="tags" role="group" aria-label="Tags">
                @for (t of first.tags; track t.tag) {
                  <button
                    type="button"
                    class="btn btn-secondary btn-sm"
                    [attr.aria-pressed]="tag() === t.tag"
                    (click)="narrow({ tag: tag() === t.tag ? null : t.tag })"
                  >
                    {{ t.tag }} <span class="count">{{ t.count }}</span>
                  </button>
                }
              </div>
            </div>
          }
          @if (records.items().length) {
            <div class="card-flush">
              @for (record of records.items(); track record.id) {
                <div class="list-row" data-testid="noted-record">
                  <div class="min-w-0 flex-1">
                    <a
                      class="link text-sm font-medium"
                      [routerLink]="['/w', slug(), 'd', record.id]"
                      >{{ record.title }}</a
                    >
                    @if (record.last; as last) {
                      <p class="note">
                        <span class="text-fg-3"
                          >{{ last.by.name }}, {{ date(last.createdAt) }}:</span
                        >&ngsp;{{ last.text }}
                      </p>
                    }
                    <p class="text-xs text-fg-3">
                      {{ describe(record) }}
                    </p>
                  </div>
                </div>
              }
            </div>
            @if (records.nextCursor()) {
              <button
                type="button"
                class="btn btn-secondary mt-4"
                [disabled]="records.moreStatus() === 'loading'"
                (click)="records.loadMore()"
              >
                {{ records.moreStatus() === 'error' ? 'Try again' : 'Show more' }}
              </button>
            }
          } @else {
            <div class="panel empty-state">
              <p class="empty-title">
                {{ assignee() || tag() ? 'No record matches' : 'No notes yet' }}
              </p>
              <p class="empty-text">
                @if (assignee() || tag()) {
                  <button
                    type="button"
                    class="link"
                    (click)="narrow({ assignee: null, tag: null })"
                  >
                    Show every record
                  </button>
                } @else if (workspaces.canEdit()) {
                  Open a record’s page and write a note, add a tag{{
                    personal() ? '' : ' or assign it to somebody'
                  }}. It appears here.
                } @else {
                  When a member writes a note on a record’s page, the record appears here.
                }
              </p>
            </div>
          }
        } @else if (records.first().status === 'error') {
          <app-load-error message="The notes could not be loaded." (retry)="reload()" />
        } @else {
          <div class="flex justify-center py-12" role="status" aria-label="Loading notes">
            <span class="spinner text-accent-fg" aria-hidden="true"></span>
          </div>
        }
      </div>
    </div>
  `,
  styles: `
    .filters,
    .tags {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px 10px;
      font-size: 13px;
    }
    .filters {
      margin-bottom: 16px;
    }
    .select {
      width: auto;
      max-width: 240px;
    }
    .count {
      color: var(--color-fg-3);
    }
    [aria-pressed='true'] {
      border-color: var(--accent-fg);
      color: var(--accent-fg);
    }
    .note {
      margin: 2px 0;
      font-size: 13px;
      color: var(--color-fg-2);
      overflow-wrap: anywhere;
    }
    @media (forced-colors: active) {
      [aria-pressed='true'] {
        outline: 2px solid Highlight;
      }
    }
  `,
})
export class NotesPage {
  protected readonly workspaces = inject(WorkspaceService);
  private readonly api = inject(NotesApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly query = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });

  protected readonly assignee = computed(() => this.query().get('assignee'));
  protected readonly tag = computed(() => this.query().get('tag'));
  protected readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  protected readonly personal = computed(() => this.workspaces.current()?.kind === 'Personal');
  private readonly revision = signal(0);
  protected readonly records = pagedLoad(
    keyedRequest(() => {
      const scope = this.workspaces.access();
      const filter = { assignee: this.assignee(), tag: this.tag() };
      return scope && this.slug()
        ? { slug: this.slug(), filter, key: JSON.stringify([scope, filter, this.revision()]) }
        : null;
    }),
    (r, cursor) => this.api.list(r.slug, r.filter, cursor),
    (page) => page.items
  );
  protected readonly first = computed(() => this.records.first().value);
  protected readonly date = formatRelativeDate;

  protected reload(): void {
    this.revision.update((v) => v + 1);
  }

  protected narrow(filter: { assignee?: string | null; tag?: string | null }): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: filter,
      queryParamsHandling: 'merge',
    });
  }

  /** The kind, who has it, the tags and how many notes there are. */
  protected describe(record: NotedRecord): string {
    return [
      kindLabel(record.kind),
      record.assignee && !this.personal() ? `assigned to ${record.assignee.name}` : null,
      record.tags.join(', ') || null,
      record.notes ? `${record.notes} ${record.notes === 1 ? 'note' : 'notes'}` : null,
    ]
      .filter(Boolean)
      .join(' · ');
  }
}

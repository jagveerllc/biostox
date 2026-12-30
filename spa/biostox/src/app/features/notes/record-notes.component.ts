import { Component, computed, inject, input, linkedSignal, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DeviceDrafts } from '@jagveerllc/platform/auth';
import { formatRelativeDate } from '@jagveerllc/platform/i18n';
import { ConfirmService, LoadErrorComponent } from '@jagveerllc/platform/ui';
import { type Observable, tap } from 'rxjs';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { NotesApi, type RecordCard, type RecordNote } from '@/core/notes/notes.api';
import { WorkspaceService } from '@/core/workspaces/workspace.service';

/**
 * On a record's page: who in the workspace looks after it, its tags and what members noted. Viewers read it. Everything
 * is saved at once, and nobody outside the workspace sees it. A note that isn't saved yet stays on the device.
 */
@Component({
  selector: 'app-record-notes',
  imports: [LoadErrorComponent, RouterLink],
  template: `
    <h2 id="record-notes-heading">{{ personal() ? 'Your notes' : 'Your team’s notes' }}</h2>
    @if (load().status === 'error') {
      <app-load-error compact message="The notes could not be loaded." (retry)="retry()" />
    } @else if (card(); as card) {
      @if (!personal() && (card.people.length || card.assignee)) {
        <p class="line">
          @if (editable()) {
            <label for="record-assignee">Assigned to</label>
            <select
              #assignee
              id="record-assignee"
              class="select"
              [disabled]="busy()"
              (change)="assign(assignee)"
            >
              <option value="" [selected]="!card.assignee">Nobody</option>
              @for (person of assignable(); track person.id) {
                <option [value]="person.id" [selected]="person.id === card.assignee?.id">
                  {{ person.name }}
                </option>
              }
            </select>
          } @else {
            Assigned to {{ card.assignee?.name }}
          }
        </p>
      }
      @if (editable() || card.tags.length) {
        <div class="line">
          @if (card.tags.length) {
            <ul class="tags" aria-label="Tags">
              @for (tag of card.tags; track tag) {
                <li>
                  <a [routerLink]="['/w', slug(), 'notes']" [queryParams]="{ tag }">{{ tag }}</a>
                  @if (editable()) {
                    <button
                      type="button"
                      [disabled]="busy()"
                      [attr.aria-label]="'Remove tag ' + tag"
                      (click)="removeTag(tag)"
                    >
                      ×
                    </button>
                  }
                </li>
              }
            </ul>
          }
          @if (editable()) {
            <form (submit)="addTag($event)">
              <label for="record-tag" class="sr-only">Add a tag</label>
              <input
                id="record-tag"
                class="input"
                maxlength="40"
                autocomplete="off"
                placeholder="Add a tag"
                [value]="tag()"
                (input)="tag.set($any($event.target).value)"
              />
              @if (tag().trim()) {
                <button type="submit" class="btn btn-secondary btn-sm" [disabled]="busy()">
                  Add
                </button>
              }
            </form>
          }
        </div>
      }
      @for (note of card.notes; track note.id) {
        <article [attr.aria-label]="'Note by ' + note.by.name">
          <p class="by">
            {{ note.by.name }} · {{ date(note.createdAt) }}{{ note.editedAt ? ' · changed' : '' }}
          </p>
          @if (editing() === note.id) {
            <form (submit)="save($event, note)">
              <label [for]="'note-' + note.id" class="sr-only">Your note</label>
              <textarea
                [id]="'note-' + note.id"
                class="textarea"
                rows="4"
                maxlength="4000"
                [value]="changed()"
                (input)="writeChange(note, $any($event.target).value)"
              ></textarea>
              <span class="buttons">
                <button
                  type="submit"
                  class="btn btn-secondary btn-sm"
                  [disabled]="busy() || !changed().trim()"
                >
                  Save
                </button>
                <button type="button" class="btn btn-ghost btn-sm" (click)="cancel(note)">
                  Cancel
                </button>
              </span>
            </form>
          } @else {
            <p class="text">{{ note.text }}</p>
            @if (note.canEdit || note.canRemove) {
              <span class="buttons">
                @if (note.canEdit) {
                  <button
                    type="button"
                    class="link"
                    [disabled]="pending()?.noteId === note.id"
                    (click)="edit(note)"
                  >
                    Change
                  </button>
                }
                @if (note.canRemove) {
                  <button type="button" class="link" [disabled]="busy()" (click)="remove(note)">
                    Remove
                  </button>
                }
              </span>
            }
          }
        </article>
      } @empty {
        @if (!editable()) {
          <p class="hint">Nobody has written a note about this record.</p>
        }
      }
      @if (editable()) {
        <form (submit)="add($event)">
          <label for="new-note">Add a note</label>
          <textarea
            id="new-note"
            class="textarea"
            rows="3"
            maxlength="4000"
            aria-describedby="new-note-hint"
            [value]="draft()"
            (input)="writeDraft($any($event.target).value)"
          ></textarea>
          <p id="new-note-hint" class="hint">
            {{
              personal() ? 'Only you see it.' : 'Everyone in ' + workspaceName() + ' can read it.'
            }}
          </p>
          <button
            type="submit"
            class="btn btn-secondary btn-sm"
            [disabled]="busy() || !draft().trim()"
          >
            Save note
          </button>
        </form>
      }
      <p class="hint">
        <a [routerLink]="['/w', slug(), 'notes']">All records with notes →</a>
      </p>
    } @else {
      <p class="hint" role="status">Loading the notes…</p>
    }
  `,
  styleUrl: './record-notes.component.css',
  host: { role: 'region', 'aria-labelledby': 'record-notes-heading' },
})
export class RecordNotesComponent {
  private readonly api = inject(NotesApi);
  private readonly confirm = inject(ConfirmService);
  private readonly workspaces = inject(WorkspaceService);
  private readonly drafts = inject(DeviceDrafts);

  readonly slug = input.required<string>();
  /** The record's ID. */
  readonly record = input.required<string>();

  private readonly revision = signal(0);
  private readonly request = keyedRequest(() => {
    const scope = this.slug() === this.workspaces.current()?.slug ? this.workspaces.access() : null;
    const id = this.record();
    return scope
      ? { slug: this.slug(), id, key: JSON.stringify([scope, id, this.revision()]) }
      : null;
  });
  protected readonly load = keyedLoad(this.request, (r) => this.api.card(r.slug, r.id));
  protected readonly card = linkedSignal<RecordCard | null>(() => this.load().value);
  protected readonly pending = linkedSignal({
    source: this.request,
    computation: (): { noteId?: string } | null => null,
  });
  protected readonly busy = computed(() => this.pending() !== null);
  protected readonly draft = linkedSignal({
    source: this.request,
    computation: () => untracked(() => this.kept()) ?? '',
  });
  protected readonly tag = linkedSignal({ source: this.request, computation: () => '' });
  /** The note that is being changed, and its text. */
  protected readonly editing = linkedSignal({
    source: this.request,
    computation: (): string | null => null,
  });
  protected readonly changed = signal('');

  protected readonly editable = computed(() => this.workspaces.canEdit());
  protected readonly personal = computed(() => this.workspaces.current()?.kind === 'Personal');
  protected readonly workspaceName = computed(() => this.workspaces.current()?.name ?? 'this team');
  /** The members, and whoever has it although they left. */
  protected readonly assignable = computed(() => {
    const { people = [], assignee = null } = this.card() ?? {};
    return !assignee || people.some((p) => p.id === assignee.id) ? people : [...people, assignee];
  });
  protected readonly date = formatRelativeDate;

  protected retry(): void {
    this.revision.update((v) => v + 1);
  }

  protected assign(select: HTMLSelectElement): void {
    const assignee = this.card()?.assignee?.id ?? '';
    this.change(this.api.assign(this.slug(), this.record(), select.value || null), {
      failed: () => {
        select.value = assignee;
      },
    });
  }

  protected addTag(event: Event): void {
    event.preventDefault();
    const tag = this.tag();
    if (!tag.trim()) return;
    this.change(this.api.addTag(this.slug(), this.record(), tag), {
      done: () => {
        if (this.tag() === tag) this.tag.set('');
      },
    });
  }

  protected removeTag(tag: string): void {
    this.change(this.api.removeTag(this.slug(), this.record(), tag));
  }

  protected writeDraft(text: string): void {
    this.keep(this.draftName(), text, this.draft());
    this.draft.set(text);
  }

  protected add(event: Event): void {
    event.preventDefault();
    const text = this.draft();
    if (!text.trim()) return;
    const name = this.draftName();
    this.change(
      this.api.add(this.slug(), this.record(), text).pipe(tap(() => this.discard(name, text))),
      {
        done: () => {
          if (this.draft() === text) this.draft.set('');
        },
      }
    );
  }

  protected edit(note: RecordNote): void {
    this.changed.set(this.kept(note.id) ?? note.text);
    this.editing.set(note.id);
  }

  protected writeChange(note: RecordNote, text: string): void {
    // Until this note's save settles, its original text may itself be an unsaved edit.
    const unchanged = text === note.text && this.pending()?.noteId !== note.id;
    this.keep(this.draftName(note.id), unchanged ? '' : text, this.changed());
    this.changed.set(text);
  }

  protected cancel(note: RecordNote): void {
    this.discard(this.draftName(note.id), this.changed());
    this.editing.set(null);
  }

  protected save(event: Event, note: RecordNote): void {
    event.preventDefault();
    const name = this.draftName(note.id);
    const text = this.changed();
    this.change(
      this.api
        .edit(this.slug(), this.record(), note.id, text)
        .pipe(tap(() => this.discard(name, text))),
      {
        noteId: note.id,
        done: () => {
          if (this.editing() === note.id && this.changed() === text) this.editing.set(null);
        },
      }
    );
  }

  protected async remove(note: RecordNote): Promise<void> {
    const request = this.request();
    const [slug, record] = [this.slug(), this.record()];
    const sure = await this.confirm.ask({
      title: 'Remove this note?',
      message: this.personal()
        ? 'It can’t be brought back.'
        : `It is gone for everyone in ${this.workspaceName()}, and can’t be brought back.`,
      confirmLabel: 'Remove note',
    });
    if (sure && request === this.request()) this.change(this.api.remove(slug, record, note.id));
  }

  /** Of a new note, or of a change to one. */
  private draftName(note = 'new'): string {
    return `note.${this.slug()}.${this.record()}.${note}`;
  }

  private kept(note?: string): string | null {
    const text = this.drafts.read<unknown>(this.draftName(note))?.value;
    return typeof text === 'string' ? text : null;
  }

  private keep(name: string, text: string, previous: string): void {
    if (text.trim()) this.drafts.write(name, text);
    else this.discard(name, previous);
  }

  /** Another tab or a later keystroke may have replaced the draft while a save was pending. */
  private discard(name: string, text: string): void {
    if (this.drafts.read<string>(name)?.value === text) this.drafts.remove(name);
  }

  private change(
    call: Observable<RecordCard>,
    { noteId, done, failed }: { noteId?: string; done?: () => void; failed?: () => void } = {}
  ): void {
    const request = this.request();
    if (!request || this.busy()) return;
    this.pending.set({ noteId });
    call.subscribe({
      next: (card) => {
        if (request !== this.request()) return;
        this.pending.set(null);
        this.card.set(card);
        done?.();
      },
      error: () => {
        if (request !== this.request()) return;
        this.pending.set(null);
        failed?.();
      },
    });
  }
}

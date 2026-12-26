import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { inlineErrors } from '@jagveerllc/platform/http';
import type { Observable } from 'rxjs';
import type { DevelopmentKind } from '@/core/intelligence/explore.types';

export interface Person {
  id: string;
  name: string;
}

export interface RecordNote {
  id: string;
  text: string;
  by: Person;
  createdAt: string;
  editedAt: string | null;
  canEdit: boolean;
  canRemove: boolean;
}

/** What a workspace keeps about a record (docs/workspaces.md, "Notes on records"). */
export interface RecordCard {
  id: string;
  assignee: Person | null;
  tags: string[];
  /** Oldest first. */
  notes: RecordNote[];
  /** Who it can be assigned to. Empty for a Viewer. */
  people: Person[];
}

export interface NotedRecord {
  id: string;
  kind: DevelopmentKind;
  title: string;
  date: string;
  assignee: Person | null;
  tags: string[];
  notes: number;
  /** The start of the newest note. */
  last: { text: string; by: Person; createdAt: string } | null;
  updatedAt: string;
}

export interface NotedRecords {
  items: NotedRecord[];
  nextCursor: string | null;
  tags: { tag: string; count: number }[];
  assignees: Person[];
}

/** `/api/workspaces/{slug}/notes`. Every change answers with the record's card. */
@Injectable({ providedIn: 'root' })
export class NotesApi {
  private readonly http = inject(HttpClient);
  private readonly quiet = inlineErrors();

  /** `assignee` is a person's ID or `me`. */
  list(
    slug: string,
    filter: { assignee?: string | null; tag?: string | null } = {},
    cursor: string | null = null,
    limit = 50
  ): Observable<NotedRecords> {
    const params: Record<string, string | number> = { limit };
    if (filter.assignee) params['assignee'] = filter.assignee;
    if (filter.tag) params['tag'] = filter.tag;
    if (cursor) params['cursor'] = cursor;
    return this.http.get<NotedRecords>(this.url(slug), { ...this.quiet, params });
  }

  card(slug: string, id: string): Observable<RecordCard> {
    return this.http.get<RecordCard>(this.url(slug, id), this.quiet);
  }

  /** Null: nobody looks after it. */
  assign(slug: string, id: string, assigneeId: string | null): Observable<RecordCard> {
    return this.http.put<RecordCard>(this.url(slug, id, 'assignee'), { assigneeId });
  }

  addTag(slug: string, id: string, tag: string): Observable<RecordCard> {
    return this.http.post<RecordCard>(this.url(slug, id, 'tags'), { tag });
  }

  removeTag(slug: string, id: string, tag: string): Observable<RecordCard> {
    return this.http.delete<RecordCard>(this.url(slug, id, 'tags'), { params: { tag } });
  }

  add(slug: string, id: string, text: string): Observable<RecordCard> {
    return this.http.post<RecordCard>(this.url(slug, id), { text });
  }

  edit(slug: string, id: string, noteId: string, text: string): Observable<RecordCard> {
    return this.http.put<RecordCard>(this.url(slug, id, noteId), { text });
  }

  remove(slug: string, id: string, noteId: string): Observable<RecordCard> {
    return this.http.delete<RecordCard>(this.url(slug, id, noteId));
  }

  private url(slug: string, ...path: string[]): string {
    return ['/api/workspaces', slug, 'notes', ...path]
      .map((part, i) => (i ? encodeURIComponent(part) : part))
      .join('/');
  }
}

import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import { inlineErrors } from '@jagveerllc/platform/http';
import type {
  Follow,
  FollowKind,
  FollowNamesResult,
  NewCount,
  NewResult,
  SavedView,
  SavedViewQuery,
} from './follows.types';

/**
 * `/api/workspaces/{slug}/follows`, `/new` and `/views`. Follow and view changes show errors through
 * the interceptor; the badge count and the Save view dialog handle their own.
 */
@Injectable({ providedIn: 'root' })
export class FollowsApi {
  private readonly http = inject(HttpClient);
  private readonly quiet = inlineErrors();

  follows(slug: string): Observable<Follow[]> {
    return this.http.get<Follow[]>(this.url(slug, 'follows'), this.quiet);
  }

  follow(slug: string, kind: FollowKind, targetId: string, team: boolean): Observable<Follow> {
    return this.http.post<Follow>(this.url(slug, 'follows'), { kind, targetId, team });
  }

  followNames(slug: string, names: string[], team: boolean): Observable<FollowNamesResult> {
    return this.http.post<FollowNamesResult>(this.url(slug, 'follows/list'), { names, team });
  }

  unfollow(slug: string, id: string): Observable<{ id: string }> {
    return this.http.delete<{ id: string }>(this.url(slug, `follows/${encodeURIComponent(id)}`));
  }

  news(slug: string, cursor: string | null = null, limit = 50): Observable<NewResult> {
    let params = new HttpParams().set('limit', limit);
    if (cursor) params = params.set('cursor', cursor);
    return this.http.get<NewResult>(this.url(slug, 'new'), { ...this.quiet, params });
  }

  newCount(slug: string): Observable<NewCount> {
    return this.http.get<NewCount>(this.url(slug, 'new/count'), this.quiet);
  }

  /** `upTo` goes back exactly as the API wrote it: a `Date` would drop its microseconds. */
  markSeen(slug: string, upTo: string): Observable<{ seenUpTo: string }> {
    return this.http.post<{ seenUpTo: string }>(this.url(slug, 'new/seen'), { upTo }, this.quiet);
  }

  review(
    slug: string,
    id: string,
    kind: 'arrival' | 'change',
    upTo: string
  ): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(
      this.url(slug, 'new/review'),
      { id, kind, upTo },
      this.quiet
    );
  }

  views(slug: string): Observable<SavedView[]> {
    return this.http.get<SavedView[]>(this.url(slug, 'views'), this.quiet);
  }

  createView(slug: string, name: string, query: SavedViewQuery): Observable<SavedView> {
    return this.http.post<SavedView>(this.url(slug, 'views'), { name, query }, this.quiet);
  }

  /** Renames the view; its query stays as it is. */
  renameView(slug: string, id: string, name: string): Observable<SavedView> {
    return this.http.put<SavedView>(
      this.url(slug, `views/${encodeURIComponent(id)}`),
      { name },
      this.quiet
    );
  }

  deleteView(slug: string, id: string): Observable<{ id: string }> {
    return this.http.delete<{ id: string }>(this.url(slug, `views/${encodeURIComponent(id)}`));
  }

  private url(slug: string, path: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/${path}`;
  }
}

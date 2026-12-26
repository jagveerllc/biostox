import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import { inlineErrors } from '@jagveerllc/platform/http';
import type { AlertFeed, AlertFeedKind, CreatedAlertFeed } from './alerts.types';

/**
 * `/api/workspaces/{slug}/feeds`: the caller's own feeds. Loads show their own errors; changes go through the
 * interceptor.
 */
@Injectable({ providedIn: 'root' })
export class AlertsApi {
  private readonly http = inject(HttpClient);
  private readonly quiet = inlineErrors();

  feeds(slug: string): Observable<AlertFeed[]> {
    return this.http.get<AlertFeed[]>(this.url(slug, 'feeds'), this.quiet);
  }

  createFeed(
    slug: string,
    kind: AlertFeedKind,
    viewId: string | null = null
  ): Observable<CreatedAlertFeed> {
    return this.http.post<CreatedAlertFeed>(this.url(slug, 'feeds'), { kind, viewId });
  }

  revokeFeed(slug: string, id: string): Observable<{ id: string }> {
    return this.http.delete<{ id: string }>(this.url(slug, `feeds/${encodeURIComponent(id)}`));
  }

  private url(slug: string, path: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/${path}`;
  }
}

import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { type Observable, firstValueFrom } from 'rxjs';
import type {
  CatalogApproval,
  CatalogItem,
  CatalogSuggestion,
  CatalogSuggestionsPage,
  NameSuggestion,
  NameSuggestionsPage,
  SuggestionStatus,
} from './catalog.types';
import { inlineErrors } from '@jagveerllc/platform/http';

/**
 * Catalog curation (`/api/curation/...`): whether the signed-in person curates (`catalogCurator` in
 * `GET /api/me`), the suggestion queues, and hiding entries. Instance-wide, not per workspace. The page shows a
 * failed list, the error interceptor any other error.
 */
@Injectable({ providedIn: 'root' })
export class CurationService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/curation';
  private readonly curator = signal(false);
  private loaded: Promise<boolean> | null = null;

  readonly isCurator = this.curator.asReadonly();

  /** Check existing grants again when entering curation after an operator cutover. */
  ensureLoaded(recheck = false): Promise<boolean> {
    if (recheck && this.curator()) {
      this.curator.set(false);
      this.loaded = null;
    }
    this.loaded ??= firstValueFrom(
      this.http.get<{ catalogCurator: boolean }>('/api/me', inlineErrors())
    ).then(
      (me) => {
        this.curator.set(me.catalogCurator === true);
        return this.curator();
      },
      () => {
        this.loaded = null;
        return false;
      }
    );
    return this.loaded;
  }

  suggestions(
    status: SuggestionStatus,
    cursor: string | null = null
  ): Observable<CatalogSuggestionsPage> {
    let params = new HttpParams().set('status', status);
    if (cursor) params = params.set('cursor', cursor);
    return this.http.get<CatalogSuggestionsPage>(`${this.base}/suggestions`, {
      params,
      ...inlineErrors(),
    });
  }

  approve(id: string, approval: CatalogApproval): Promise<CatalogItem> {
    return firstValueFrom(
      this.http.post<CatalogItem>(
        `${this.base}/suggestions/${encodeURIComponent(id)}/approve`,
        approval
      )
    );
  }

  reject(id: string, note: string): Promise<CatalogSuggestion> {
    return firstValueFrom(
      this.http.post<CatalogSuggestion>(
        `${this.base}/suggestions/${encodeURIComponent(id)}/reject`,
        {
          note: note.trim() || null,
        }
      )
    );
  }

  /** Matches between names of drugs or conditions that a model suggested. */
  names(status: SuggestionStatus, cursor: string | null = null): Observable<NameSuggestionsPage> {
    let params = new HttpParams().set('status', status);
    if (cursor) params = params.set('cursor', cursor);
    return this.http.get<NameSuggestionsPage>(`${this.base}/names`, { params, ...inlineErrors() });
  }

  /** Decides about a match. A later decision replaces an earlier one. */
  decideName(id: string, approve: boolean): Promise<NameSuggestion> {
    return firstValueFrom(
      this.http.post<NameSuggestion>(
        `${this.base}/names/${encodeURIComponent(id)}/${approve ? 'approve' : 'reject'}`,
        null
      )
    );
  }

  hidden(): Observable<CatalogItem[]> {
    return this.http.get<CatalogItem[]>(`${this.base}/items/hidden`, inlineErrors());
  }

  setHidden(id: string, hidden: boolean): Promise<CatalogItem> {
    return firstValueFrom(
      this.http.post<CatalogItem>(
        `${this.base}/items/${encodeURIComponent(id)}/${hidden ? 'hide' : 'unhide'}`,
        null
      )
    );
  }
}

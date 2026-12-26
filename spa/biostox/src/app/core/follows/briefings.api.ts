import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { inlineErrors } from '@jagveerllc/platform/http';
import type { Observable } from 'rxjs';

/** The workspace's next briefing (docs/workspaces.md, "Briefings"). */
export interface Briefing {
  /** Null while the workspace posts none. */
  nextAt: string | null;
  /** What a member says at the top of it. `by` is null for somebody without a name. */
  comment: { text: string; by: string | null } | null;
}

/** `/api/workspaces/{slug}/briefing`. Where briefings go is `/channel`, which `<app-channel-card>` calls itself. */
@Injectable({ providedIn: 'root' })
export class BriefingsApi {
  private readonly http = inject(HttpClient);
  private readonly quiet = inlineErrors();

  briefing(slug: string): Observable<Briefing> {
    return this.http.get<Briefing>(this.url(slug), this.quiet);
  }

  /** An empty text takes the comment away. */
  comment(slug: string, text: string): Observable<Briefing> {
    return this.http.put<Briefing>(`${this.url(slug)}/comment`, { text });
  }

  private url(slug: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/briefing`;
  }
}

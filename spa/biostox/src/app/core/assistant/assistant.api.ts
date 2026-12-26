import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { EventStreams, inlineErrors } from '@jagveerllc/platform/http';
import type { Page } from '@jagveerllc/platform/lists';
import type {
  AssistantContext,
  AssistantEvent,
  AssistantRun,
  AssistantThread,
  AssistantThreadDetail,
  AssistantTurnStarted,
} from './assistant.types';

/**
 * Ask's routes. Asking shows its errors (402, 403, 429, 503) through the error interceptor; reads that
 * the panel retries on its own are quiet.
 */
@Injectable({ providedIn: 'root' })
export class AssistantApi {
  private readonly http = inject(HttpClient);
  private readonly streams = inject(EventStreams);
  private readonly quiet = inlineErrors();

  ask(
    slug: string,
    question: string,
    context: AssistantContext | null,
    threadId: string | null,
    model: string | null = null
  ): Observable<AssistantTurnStarted> {
    return this.http.post<AssistantTurnStarted>(this.url(slug, 'turns'), {
      question,
      ...(context ? { context } : {}),
      ...(threadId ? { threadId } : {}),
      ...(model ? { model } : {}),
    });
  }

  run(slug: string, runId: string): Observable<AssistantRun> {
    return this.http.get<AssistantRun>(
      this.url(slug, `runs/${encodeURIComponent(runId)}`),
      this.quiet
    );
  }

  cancel(slug: string, runId: string): Observable<AssistantRun> {
    return this.http.post<AssistantRun>(
      this.url(slug, `runs/${encodeURIComponent(runId)}/cancel`),
      null
    );
  }

  threads(slug: string, cursor?: string): Observable<Page<AssistantThread>> {
    return this.http.get<Page<AssistantThread>>(this.url(slug, 'threads'), {
      ...this.quiet,
      params: cursor ? { cursor } : {},
    });
  }

  thread(slug: string, threadId: string): Observable<AssistantThreadDetail> {
    return this.http.get<AssistantThreadDetail>(
      this.url(slug, `threads/${encodeURIComponent(threadId)}`),
      this.quiet
    );
  }

  /** The turn's events until `done`. It fails when the stream can't be read: the caller reads the turn instead. */
  stream(slug: string, runId: string): Observable<AssistantEvent> {
    return this.streams.follow(this.url(slug, `runs/${encodeURIComponent(runId)}/stream`));
  }

  private url(slug: string, path: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/assistant/${path}`;
  }
}

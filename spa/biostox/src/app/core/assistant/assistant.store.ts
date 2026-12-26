import { Injectable, computed, inject, signal } from '@angular/core';
import type { AssistantSource, AssistantTurn } from '@jagveerllc/platform/assistant';
import { pagedList } from '@jagveerllc/platform/lists';
import { type Subscription, firstValueFrom } from 'rxjs';
import { AssistantApi } from './assistant.api';
import type {
  AssistantCitation,
  AssistantContext,
  AssistantRun,
  AssistantThread,
} from './assistant.types';

/** One question in the conversation, as the shared panel shows it, with what Biostox adds to it. */
export interface AskTurn extends AssistantTurn {
  id: number;
  /** The server's id for it, once it has one. */
  runId: string | null;
  /** Where the question was asked. */
  context: AssistantContext | null;
  citations: readonly AssistantCitation[];
}

/** How long to wait between reads of a turn when its stream isn't available. */
const POLL_MS = 1000;

/**
 * The person's Ask conversation in the current workspace: its turns, the thread they belong to, the
 * turn being answered, and the earlier ones. One for the app, so the conversation outlives the panel:
 * closing it, or going from Explore to a development's page and back, keeps the same thread and a running turn's
 * steps. Another workspace starts over.
 */
@Injectable({ providedIn: 'root' })
export class AskStore {
  private readonly api = inject(AssistantApi);

  readonly slug = signal<string | null>(null);
  /** The question being written; it stays when the panel closes, and comes back when asking it is refused. */
  readonly draft = signal('');
  readonly threadId = signal<string | null>(null);
  readonly turns = signal<AskTurn[]>([]);
  /** The person's earlier conversations. */
  readonly saved = pagedList<AssistantThread>({
    fetch: (cursor) => firstValueFrom(this.api.threads(this.slug()!, cursor)),
    noun: ['conversation', 'conversations'],
  });
  /** A thread is being opened. */
  readonly opening = signal(false);

  private readonly running = computed(() => this.turns().find((t) => t.state === 'running'));

  private readonly subscriptions = new Map<number, Subscription>();
  private readonly timers = new Set<ReturnType<typeof setTimeout>>();
  private ids = 0;
  /** Bumped when the conversation starts over: answers for the one before are dropped. */
  private generation = 0;
  /** Stop was pressed while the question was being sent: the turn is stopped as soon as the server names it. */
  private stopWhenStarted = false;

  /** Follows the current workspace; another one starts a new conversation. */
  attach(slug: string): void {
    if (this.slug() === slug) return;
    this.forget();
    this.slug.set(slug);
    this.threadId.set(null);
    this.turns.set([]);
    this.saved.clear();
    this.draft.set('');
  }

  /** Asks in the current thread (a new one when there is none), with `model` or the server's default. */
  ask(question: string, context: AssistantContext | null, model: string | null = null): void {
    const slug = this.slug();
    if (!slug || this.running()) return;
    const turn: AskTurn = {
      id: ++this.ids,
      question,
      state: 'running',
      runId: null,
      context,
      citations: [],
    };
    const generation = this.generation;
    this.turns.update((turns) => [...turns, turn]);
    this.api.ask(slug, question, context, this.threadId(), model).subscribe({
      next: ({ runId, threadId }) => {
        if (generation !== this.generation) return;
        this.threadId.set(threadId);
        this.patch(turn.id, { runId });
        this.follow(turn.id, slug, runId);
        if (this.stopWhenStarted) {
          this.stopWhenStarted = false;
          this.cancel(slug, runId);
        }
      },
      // The error interceptor says why (402, 403, 429, 503); the question goes back into the box.
      error: () => {
        if (generation !== this.generation) return;
        this.stopWhenStarted = false;
        this.turns.update((turns) => turns.filter((t) => t.id !== turn.id));
        this.draft.update((draft) => draft || question);
      },
    });
  }

  /**
   * Stops the turn being answered; its stream then ends it as stopped. Pressed while the question is still being
   * sent, it stops the turn once the server has named it.
   */
  stop(): void {
    const slug = this.slug();
    if (!slug) return;
    const turn = this.running();
    if (turn?.runId) this.cancel(slug, turn.runId);
    else if (turn) this.stopWhenStarted = true;
  }

  /** Starts a new conversation; turns still running go on on the server. */
  newConversation(): void {
    this.forget();
    this.threadId.set(null);
    this.turns.set([]);
  }

  /** Opens an earlier thread: its turns, and the next question continues it. */
  openThread(threadId: string): void {
    const slug = this.slug();
    if (!slug) return;
    this.forget();
    const generation = this.generation;
    this.opening.set(true);
    this.api.thread(slug, threadId).subscribe({
      next: (thread) => {
        if (generation !== this.generation) return;
        this.opening.set(false);
        this.threadId.set(thread.id);
        this.turns.set(
          thread.turns.map((run) => ({
            id: ++this.ids,
            question: run.question,
            runId: run.id,
            ...answered(slug, run),
          }))
        );
        for (const turn of this.turns()) {
          if (turn.state === 'running') this.follow(turn.id, slug, turn.runId!, turn.steps!.length);
        }
      },
      error: () => {
        if (generation === this.generation) this.opening.set(false);
      },
    });
  }

  private follow(id: number, slug: string, runId: string, restoredSteps = 0): void {
    // Streams start at step zero even when the thread already included part of the log.
    let step = 0;
    const subscription = this.api.stream(slug, runId).subscribe({
      next: (event) => {
        if (event.event === 'step' && step++ >= restoredSteps)
          this.turns.update((turns) =>
            turns.map((t) => (t.id === id ? { ...t, steps: [...(t.steps ?? []), event.data] } : t))
          );
        if (event.event === 'done') this.load(id, slug, runId);
      },
      // No stream (a proxy that buffers, a dropped connection): read the turn until it ends.
      error: () => this.later(() => this.load(id, slug, runId)),
    });
    this.subscriptions.set(id, subscription);
  }

  private load(id: number, slug: string, runId: string, attempt = 0): void {
    const generation = this.generation;
    this.api.run(slug, runId).subscribe({
      next: (run) => {
        if (generation !== this.generation) return;
        this.patch(id, answered(slug, run));
        if (run.status === 'Running') this.later(() => this.load(id, slug, runId));
      },
      error: () => {
        if (generation !== this.generation) return;
        if (attempt < 3) this.later(() => this.load(id, slug, runId, attempt + 1));
        else
          this.patch(id, {
            state: 'failed',
            error: 'This answer couldn’t be read. Open the conversation again later.',
          });
      },
    });
  }

  private cancel(slug: string, runId: string): void {
    this.api.cancel(slug, runId).subscribe({ error: () => undefined });
  }

  private later(action: () => void): void {
    const timer = setTimeout(() => {
      this.timers.delete(timer);
      action();
    }, POLL_MS);
    this.timers.add(timer);
  }

  /** Stops following every turn (they go on on the server) and drops what's still on its way. */
  private forget(): void {
    this.generation++;
    for (const subscription of this.subscriptions.values()) subscription.unsubscribe();
    this.subscriptions.clear();
    for (const timer of this.timers) clearTimeout(timer);
    this.timers.clear();
    this.stopWhenStarted = false;
    this.opening.set(false);
  }

  private patch(id: number, change: Partial<AskTurn>): void {
    this.turns.update((turns) => turns.map((t) => (t.id === id ? { ...t, ...change } : t)));
  }
}

const STATES = {
  Running: 'running',
  Succeeded: 'done',
  Failed: 'failed',
  Cancelled: 'stopped',
} as const;

/** What a turn shows of the server's run. */
function answered(slug: string, run: AssistantRun) {
  return {
    state: STATES[run.status],
    steps: run.stepLog,
    answer: run.answer,
    context: run.context,
    citations: run.citations,
    sources: run.citations.map((citation) => source(slug, citation)),
    error: run.error,
  };
}

/** A citation opens the record's page or the Catalogs entry, by the id the server checked. */
function source(
  slug: string,
  { id, kind, title, quote, verified }: AssistantCitation
): AssistantSource {
  const page =
    kind === 'catalog'
      ? { link: ['/w', slug, 'catalogs'], queryParams: { item: id } }
      : { link: ['/w', slug, 'd', id] };
  return { label: title, ...page, quote, unverified: !verified };
}

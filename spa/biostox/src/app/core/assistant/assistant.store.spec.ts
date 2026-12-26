import { TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import type { Page } from '@jagveerllc/platform/lists';
import { AssistantApi } from './assistant.api';
import { AskStore } from './assistant.store';
import type {
  AssistantContext,
  AssistantEvent,
  AssistantRun,
  AssistantThread,
  AssistantThreadDetail,
  AssistantTurnStarted,
} from './assistant.types';

function run(overrides: Partial<AssistantRun> = {}): AssistantRun {
  return {
    id: 'run-1',
    threadId: 'thread-1',
    status: 'Succeeded',
    question: 'What is new?',
    context: {},
    answer: 'Two studies started [1].',
    citations: [],
    steps: 1,
    stepLog: [{ tool: 'search_developments', label: 'Searching developments' }],
    error: null,
    createdAt: '2026-12-07T10:00:00Z',
    completedAt: '2026-12-07T10:00:05Z',
    ...overrides,
  };
}

const STEP = { tool: 'search_developments', label: 'Searching developments' };
const OTHER_STEP = { tool: 'get_development', label: 'Reading a development' };

/** Answers each call when the test says so: every call gets its own subject. */
class FakeApi {
  asks: {
    slug: string;
    question: string;
    context: AssistantContext | null;
    threadId: string | null;
    reply: Subject<AssistantTurnStarted>;
  }[] = [];
  streams: { slug: string; runId: string; events: Subject<AssistantEvent> }[] = [];
  runs: { slug: string; runId: string; reply: Subject<AssistantRun> }[] = [];
  cancelled: { slug: string; runId: string }[] = [];
  cancelFails = false;
  threadLists: { slug: string; reply: Subject<Page<AssistantThread>> }[] = [];
  threadReads: { slug: string; threadId: string; reply: Subject<AssistantThreadDetail> }[] = [];

  ask(
    slug: string,
    question: string,
    context: AssistantContext | null,
    threadId: string | null
  ): Observable<AssistantTurnStarted> {
    const reply = new Subject<AssistantTurnStarted>();
    this.asks.push({ slug, question, context, threadId, reply });
    return reply;
  }
  stream(slug: string, runId: string): Observable<AssistantEvent> {
    const events = new Subject<AssistantEvent>();
    this.streams.push({ slug, runId, events });
    return events;
  }
  run(slug: string, runId: string): Observable<AssistantRun> {
    const reply = new Subject<AssistantRun>();
    this.runs.push({ slug, runId, reply });
    return reply;
  }
  cancel(slug: string, runId: string): Observable<AssistantRun> {
    this.cancelled.push({ slug, runId });
    return this.cancelFails
      ? throwError(() => new Error('409'))
      : of(run({ id: runId, status: 'Cancelled' }));
  }
  threads(slug: string): Observable<Page<AssistantThread>> {
    const reply = new Subject<Page<AssistantThread>>();
    this.threadLists.push({ slug, reply });
    return reply;
  }
  thread(slug: string, threadId: string): Observable<AssistantThreadDetail> {
    const reply = new Subject<AssistantThreadDetail>();
    this.threadReads.push({ slug, threadId, reply });
    return reply;
  }
}

/** Answers like HttpClient: one value, then complete. */
function answer<T>(subject: Subject<T>, value: T): void {
  subject.next(value);
  subject.complete();
}

function setup(slug: string | null = 'acme') {
  const api = new FakeApi();
  TestBed.configureTestingModule({ providers: [{ provide: AssistantApi, useValue: api }] });
  const store = TestBed.inject(AskStore);
  if (slug) store.attach(slug);
  /** Asks a question, then answers it with the run's id. */
  const ask = (question: string, runId = 'run-1', threadId = 'thread-1') => {
    store.ask(question, null);
    answer(api.asks.at(-1)!.reply, { runId, threadId });
    return api.streams.at(-1)!;
  };
  return { api, store, ask };
}

const answering = (store: AskStore) => store.turns().some((turn) => turn.state === 'running');

describe('AskStore', () => {
  afterEach(() => vi.useRealTimers());

  it('asks with the context, then follows the turn until it is done', () => {
    const { api, store } = setup();
    const context: AssistantContext = { filters: { q: 'heart' }, itemId: 'ctg-1' };
    store.ask('What is new?', context);

    expect(api.asks.map((a) => [a.slug, a.question, a.context, a.threadId])).toEqual([
      ['acme', 'What is new?', context, null],
    ]);
    expect(store.turns()).toEqual([
      { id: 1, question: 'What is new?', state: 'running', runId: null, context, citations: [] },
    ]);

    answer(api.asks[0]!.reply, { runId: 'run-1', threadId: 'thread-1' });
    expect(store.threadId()).toBe('thread-1');
    expect(store.turns()[0]!.runId).toBe('run-1');
    expect(answering(store)).toBe(true);
    expect(api.streams.map((s) => [s.slug, s.runId])).toEqual([['acme', 'run-1']]);

    const { events } = api.streams[0]!;
    events.next({ event: 'step', data: STEP });
    events.next({ event: 'step', data: OTHER_STEP });
    events.next({ event: 'answer', data: { text: 'Two studies', citations: [] } });
    expect(store.turns()[0]!.steps).toEqual([STEP, OTHER_STEP]);
    expect(api.runs).toHaveLength(0);

    events.next({ event: 'done', data: { status: 'Succeeded' } });
    expect(api.runs.map((r) => [r.slug, r.runId])).toEqual([['acme', 'run-1']]);
    const study = {
      number: 1,
      id: 'ctg-1',
      title: 'A Heart Study',
      quote: 'Heart',
      verified: true,
    };
    const tool = { number: 2, id: 'tool-1', title: 'BLAST', quote: 'aligns', verified: false };
    const citations = [
      { ...study, kind: 'development' as const },
      { ...tool, kind: 'catalog' as const },
    ];
    answer(api.runs[0]!.reply, run({ stepLog: [STEP, OTHER_STEP], citations, context }));
    expect(store.turns()[0]).toMatchObject({
      state: 'done',
      answer: 'Two studies started [1].',
      steps: [STEP, OTHER_STEP],
      citations,
      sources: [
        { label: 'A Heart Study', link: ['/w', 'acme', 'd', 'ctg-1'], unverified: false },
        {
          label: 'BLAST',
          link: ['/w', 'acme', 'catalogs'],
          queryParams: { item: 'tool-1' },
          quote: 'aligns',
          unverified: true,
        },
      ],
    });
  });

  it('asks nothing without a workspace, or while a turn is running', () => {
    const { api, store } = setup(null);
    store.ask('Anything?', null);
    expect(api.asks).toHaveLength(0);

    store.attach('acme');
    store.ask('First?', null);
    store.ask('Second?', null);
    expect(api.asks.map((a) => a.question)).toEqual(['First?']);

    answer(api.asks[0]!.reply, { runId: 'run-1', threadId: 'thread-1' });
    store.ask('Second?', null);
    expect(api.asks).toHaveLength(1);
    expect(store.turns()).toHaveLength(1);
  });

  it('continues the thread with the next question', () => {
    const { api, store, ask } = setup();
    const { events } = ask('First?');
    events.next({ event: 'done', data: { status: 'Succeeded' } });
    answer(api.runs[0]!.reply, run());

    ask('Second?', 'run-2');
    expect(api.asks[1]!.threadId).toBe('thread-1');
    expect(store.turns().map((t) => [t.question, t.runId])).toEqual([
      ['First?', 'run-1'],
      ['Second?', 'run-2'],
    ]);
  });

  it('drops the turn and puts the question back when asking is refused', () => {
    const { api, store } = setup();
    store.ask('Refused?', null);
    api.asks[0]!.reply.error(new Error('429'));

    expect(store.turns()).toEqual([]);
    expect(store.draft()).toBe('Refused?');
    expect(answering(store)).toBe(false);
    expect(api.streams).toHaveLength(0);

    store.ask('Again?', null);
    expect(api.asks).toHaveLength(2);
  });

  it('reads the turn every second when the stream fails, until it ends', () => {
    vi.useFakeTimers();
    const { api, store, ask } = setup();
    const { events } = ask('Slow?');
    events.error(new Error('stream refused'));
    expect(api.runs).toHaveLength(0);

    vi.advanceTimersByTime(1000);
    expect(api.runs).toHaveLength(1);
    answer(api.runs[0]!.reply, run({ status: 'Running', stepLog: [STEP], answer: null }));
    expect(store.turns()[0]!.steps).toEqual([STEP]);
    expect(answering(store)).toBe(true);

    vi.advanceTimersByTime(999);
    expect(api.runs).toHaveLength(1);
    vi.advanceTimersByTime(1);
    expect(api.runs).toHaveLength(2);
    const done = run({ stepLog: [STEP, OTHER_STEP] });
    answer(api.runs[1]!.reply, done);
    expect(store.turns()[0]!.answer).toBe(done.answer);
    expect(store.turns()[0]!.steps).toEqual([STEP, OTHER_STEP]);
    expect(answering(store)).toBe(false);

    vi.advanceTimersByTime(5000);
    expect(api.runs).toHaveLength(2);
  });

  it('retries a failed read three times, then says the answer couldn’t be read', () => {
    vi.useFakeTimers();
    const { api, store, ask } = setup();
    ask('Lost?').events.next({ event: 'done', data: { status: 'Succeeded' } });
    for (let attempt = 0; attempt < 4; attempt++) {
      expect(api.runs).toHaveLength(attempt + 1);
      expect(answering(store)).toBe(true);
      api.runs[attempt]!.reply.error(new Error('503'));
      vi.advanceTimersByTime(1000);
    }
    expect(api.runs).toHaveLength(4);
    expect(store.turns()[0]).toMatchObject({
      state: 'failed',
      error: expect.stringContaining('couldn’t be read'),
    });

    // It doesn't stop the next question.
    store.ask('Next?', null);
    expect(api.asks).toHaveLength(2);
  });

  it('starts counting failed reads again after the turn answers that it is still running', () => {
    vi.useFakeTimers();
    const { api, store, ask } = setup();
    ask('Flaky?').events.next({ event: 'done', data: { status: 'Running' } });
    api.runs[0]!.reply.error(new Error('503'));
    vi.advanceTimersByTime(1000);
    api.runs[1]!.reply.error(new Error('503'));
    vi.advanceTimersByTime(1000);
    answer(api.runs[2]!.reply, run({ status: 'Running', answer: null }));
    for (let i = 3; i < 6; i++) {
      vi.advanceTimersByTime(1000);
      api.runs[i]!.reply.error(new Error('503'));
    }
    expect(answering(store)).toBe(true);
    vi.advanceTimersByTime(1000);
    answer(api.runs[6]!.reply, run());
    expect(store.turns()[0]!.state).toBe('done');
  });

  it('stops the running turn, and says nothing when stopping fails', () => {
    const { api, store, ask } = setup();
    store.stop();
    expect(api.cancelled).toEqual([]);

    const { events } = ask('Stop me?');
    api.cancelFails = true;
    store.stop();
    expect(api.cancelled).toEqual([{ slug: 'acme', runId: 'run-1' }]);

    events.next({ event: 'done', data: { status: 'Cancelled' } });
    answer(api.runs[0]!.reply, run({ status: 'Cancelled', answer: null }));
    expect(answering(store)).toBe(false);
    store.stop();
    expect(api.cancelled).toHaveLength(1);
  });

  it('stops a turn that was asked but not yet started as soon as the server names it', () => {
    const { api, store } = setup();
    store.ask('Never mind?', null);
    expect(answering(store)).toBe(true);
    store.stop();
    expect(api.cancelled).toEqual([]);

    answer(api.asks[0]!.reply, { runId: 'run-1', threadId: 'thread-1' });
    expect(api.cancelled).toEqual([{ slug: 'acme', runId: 'run-1' }]);

    // The next question isn't stopped.
    api.streams[0]!.events.next({ event: 'done', data: { status: 'Cancelled' } });
    answer(api.runs[0]!.reply, run({ status: 'Cancelled' }));
    store.ask('And now?', null);
    answer(api.asks[1]!.reply, { runId: 'run-2', threadId: 'thread-1' });
    expect(api.cancelled).toHaveLength(1);
  });

  it('forgets a stop pressed for a question that was refused', () => {
    const { api, store } = setup();
    store.ask('Refused?', null);
    store.stop();
    api.asks[0]!.reply.error(new Error('429'));

    store.ask('Again?', null);
    answer(api.asks[1]!.reply, { runId: 'run-2', threadId: 'thread-1' });
    expect(api.cancelled).toEqual([]);
  });

  it('starts a new conversation, leaving running turns to the server and dropping their late answers', () => {
    vi.useFakeTimers();
    const { api, store, ask } = setup();
    const { events } = ask('First?');
    events.error(new Error('stream refused'));
    store.draft.set('Unsent draft');

    store.newConversation();
    expect(store.turns()).toEqual([]);
    expect(store.threadId()).toBeNull();
    expect(answering(store)).toBe(false);
    expect(store.draft()).toBe('Unsent draft');

    // The scheduled read was cancelled with the conversation.
    vi.advanceTimersByTime(5000);
    expect(api.runs).toHaveLength(0);

    store.ask('Fresh?', null);
    expect(api.asks[1]!.threadId).toBeNull();
  });

  it('stops following a stream when the conversation starts over', () => {
    const { api, store, ask } = setup();
    const { events } = ask('First?');
    expect(events.observed).toBe(true);
    store.newConversation();
    expect(events.observed).toBe(false);
    expect(api.cancelled).toEqual([]);
  });

  it('drops a reply to a question asked before the conversation started over', () => {
    const { api, store } = setup();
    store.ask('Slow to start?', null);
    store.stop();
    store.newConversation();
    expect(answering(store)).toBe(false);

    answer(api.asks[0]!.reply, { runId: 'run-1', threadId: 'thread-1' });
    expect(store.turns()).toEqual([]);
    expect(store.threadId()).toBeNull();
    expect(api.streams).toHaveLength(0);

    // The stop went with the conversation it was pressed in.
    store.ask('Again?', null);
    answer(api.asks[1]!.reply, { runId: 'run-2', threadId: 'thread-2' });
    expect(api.cancelled).toEqual([]);
  });

  it('drops a read that answers after the conversation started over', () => {
    const { api, store, ask } = setup();
    ask('First?').events.next({ event: 'done', data: { status: 'Succeeded' } });
    store.newConversation();
    answer(api.runs[0]!.reply, run());
    expect(store.turns()).toEqual([]);
  });

  it('starts over in another workspace and stays put in the same one', () => {
    const { api, store, ask } = setup();
    ask('First?');
    store.draft.set('Half-written');

    store.attach('acme');
    expect(store.turns()).toHaveLength(1);
    expect(store.draft()).toBe('Half-written');

    store.attach('globex');
    expect(store.slug()).toBe('globex');
    expect(store.turns()).toEqual([]);
    expect(store.threadId()).toBeNull();
    expect(store.draft()).toBe('');
    expect(api.streams[0]!.events.observed).toBe(false);

    store.ask('Here?', null);
    expect(api.asks.at(-1)).toMatchObject({ slug: 'globex', threadId: null });
  });

  it('drops a list of conversations that answers after another workspace was attached', async () => {
    const { api, store } = setup();
    const loading = store.saved.load();
    store.attach('globex');
    answer(api.threadLists[0]!.reply, {
      items: [
        {
          id: 't',
          title: 'Old',
          createdAt: '2026-12-01T10:00:00Z',
          updatedAt: '2026-12-01T10:00:00Z',
        },
      ],
      nextCursor: null,
    });
    await loading;
    expect(store.saved.items()).toEqual([]);
  });

  it('opens an earlier thread, follows its running turn, and continues it', () => {
    const { api, store, ask } = setup();
    ask('Current?');
    store.openThread('thread-9');
    expect(store.opening()).toBe(true);
    expect(api.streams[0]!.events.observed).toBe(false);
    expect(api.threadReads.map((t) => [t.slug, t.threadId])).toEqual([['acme', 'thread-9']]);

    const finished = run({ id: 'run-8', threadId: 'thread-9', question: 'Gene therapy?' });
    const running = run({
      id: 'run-9',
      threadId: 'thread-9',
      question: 'And in Boston?',
      status: 'Running',
      answer: null,
      stepLog: [STEP],
    });
    answer(api.threadReads[0]!.reply, {
      id: 'thread-9',
      title: 'Gene therapy?',
      createdAt: '2026-12-01T10:00:00Z',
      updatedAt: '2026-12-01T10:05:00Z',
      turns: [finished, running],
    });

    expect(store.opening()).toBe(false);
    expect(store.threadId()).toBe('thread-9');
    expect(store.turns().map((t) => [t.question, t.runId, t.state, t.steps])).toEqual([
      ['Gene therapy?', 'run-8', 'done', finished.stepLog],
      ['And in Boston?', 'run-9', 'running', [STEP]],
    ]);
    expect(new Set(store.turns().map((t) => t.id)).size).toBe(2);
    expect(answering(store)).toBe(true);
    expect(api.streams.map((s) => s.runId)).toEqual(['run-1', 'run-9']);

    api.streams[1]!.events.next({ event: 'step', data: STEP });
    api.streams[1]!.events.next({ event: 'step', data: OTHER_STEP });
    expect(store.turns()[1]!.steps).toEqual([STEP, OTHER_STEP]);
    api.streams[1]!.events.next({ event: 'done', data: { status: 'Succeeded' } });
    answer(api.runs[0]!.reply, { ...running, status: 'Succeeded', answer: 'Yes.' });
    expect(answering(store)).toBe(false);

    store.ask('More?', null);
    expect(api.asks.at(-1)!.threadId).toBe('thread-9');
  });

  it('keeps the conversation it had when a thread cannot be opened', () => {
    const { api, store } = setup();
    store.openThread('thread-9');
    api.threadReads[0]!.reply.error(new Error('404'));
    expect(store.opening()).toBe(false);
    expect(store.threadId()).toBeNull();
  });

  it('drops a thread that opens after the conversation started over', () => {
    const { api, store } = setup();
    store.openThread('thread-9');
    store.newConversation();
    expect(store.opening()).toBe(false);
    answer(api.threadReads[0]!.reply, {
      id: 'thread-9',
      title: 'Gene therapy?',
      createdAt: '2026-12-01T10:00:00Z',
      updatedAt: '2026-12-01T10:05:00Z',
      turns: [run({ threadId: 'thread-9' })],
    });
    expect(store.turns()).toEqual([]);
    expect(store.threadId()).toBeNull();
  });
});

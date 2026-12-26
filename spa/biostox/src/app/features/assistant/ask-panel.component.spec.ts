import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, Subject, of, throwError } from 'rxjs';
import type { Page } from '@jagveerllc/platform/lists';
import { AssistantApi } from '@/core/assistant/assistant.api';
import { AskStore } from '@/core/assistant/assistant.store';
import type {
  AssistantContext,
  AssistantEvent,
  AssistantRun,
  AssistantThread,
  AssistantThreadDetail,
  AssistantTurnStarted,
} from '@/core/assistant/assistant.types';
import { type AiModel, AiModelChoice } from '@jagveerllc/platform/shell';
import { provideBiostox, testModel, testTeam } from '@/core/workspaces/workspace.testing';
import { ExploreState } from '@/core/intelligence/explore.state';
import { AskPanelComponent } from './ask-panel.component';

const HOSTILE =
  'Read [this](https://evil.example/steal) ![x](https://evil.example/p.png) <img src=x onerror="window.hacked=1"> <a href="javascript:alert(1)">here</a> [1][2]';

function run(overrides: Partial<AssistantRun> = {}): AssistantRun {
  return {
    id: 'run-1',
    threadId: 'thread-1',
    status: 'Succeeded',
    question: 'What is new?',
    context: {},
    answer: 'Two studies started [1].\n\n- One in Boston [2]',
    citations: [
      {
        number: 1,
        id: 'ctg-nct1',
        kind: 'development',
        title: 'A Heart Study',
        quote: 'A Heart Study',
        verified: true,
      },
      {
        number: 2,
        id: 'tool-1',
        kind: 'catalog',
        title: 'BLAST',
        quote: 'aligns sequences',
        verified: false,
      },
    ],
    steps: 1,
    stepLog: [{ tool: 'search_developments', label: 'Searching developments' }],
    error: null,
    createdAt: '2026-12-07T10:00:00Z',
    completedAt: '2026-12-07T10:00:05Z',
    ...overrides,
  };
}

class FakeApi {
  asked: {
    slug: string;
    question: string;
    context: AssistantContext | null;
    threadId: string | null;
    model?: string;
  }[] = [];
  cancelled: string[] = [];
  started = new Subject<AssistantTurnStarted>();
  events = new Subject<AssistantEvent>();
  result: AssistantRun = run();
  threadsList: AssistantThread[] = [];
  detail: AssistantThreadDetail | null = null;

  ask(
    slug: string,
    question: string,
    context: AssistantContext | null,
    threadId: string | null,
    model: string | null = null
  ): Observable<AssistantTurnStarted> {
    this.asked.push({ slug, question, context, threadId, ...(model ? { model } : {}) });
    return this.started;
  }
  stream(): Observable<AssistantEvent> {
    return this.events;
  }
  run(): Observable<AssistantRun> {
    return of(this.result);
  }
  cancel(_slug: string, runId: string): Observable<AssistantRun> {
    this.cancelled.push(runId);
    return of(run({ status: 'Cancelled' }));
  }
  threads(): Observable<Page<AssistantThread>> {
    return of({ items: this.threadsList, nextCursor: null });
  }
  thread(): Observable<AssistantThreadDetail> {
    return this.detail ? of(this.detail) : throwError(() => new Error('404'));
  }
}

async function render(
  options: {
    assistant?: boolean;
    ai?: boolean;
    canEdit?: boolean;
    context?: AssistantContext | null;
    structures?: { id: string; lens: string }[];
    models?: AiModel[];
  } = {}
) {
  const api = new FakeApi();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: '**', children: [] }]),
      provideBiostox({
        config: { customization: { features: { assistant: options.assistant ?? true } } },
        settings: { ai: { models: options.models ?? [testModel()] } },
        workspaces: [
          testTeam({
            role: options.canEdit === false ? 'Viewer' : 'Owner',
            ...(options.ai === false
              ? { entitlements: { ...testTeam().entitlements, features: [] } }
              : {}),
          }),
        ],
      }),
      { provide: AssistantApi, useValue: api },
      ...(options.structures
        ? [{ provide: ExploreState, useValue: { structures: () => options.structures } }]
        : []),
    ],
  });
  const fixture = TestBed.createComponent(AskPanelComponent);
  fixture.componentRef.setInput('slug', 'acme');
  fixture.componentRef.setInput('context', options.context ?? { itemId: 'ctg-nct1' });
  fixture.componentRef.setInput('contextLabel', 'About: A Heart Study');
  fixture.detectChanges();
  await fixture.whenStable();
  let closed = 0;
  fixture.componentInstance.closed.subscribe(() => closed++);
  const element = fixture.nativeElement as HTMLElement;
  const ask = async (question: string) => {
    const box = element.querySelector('textarea')!;
    box.value = question;
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    element.querySelector<HTMLButtonElement>('[data-testid="assistant-send"]')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
  };
  return { fixture, element, api, ask, store: TestBed.inject(AskStore), closed: () => closed };
}

const testIds = (element: HTMLElement, id: string) => [
  ...element.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`),
];

const MODELS: AiModel[] = [
  { id: 'gemini-helium', name: 'Gemini Helium', usageMultiplier: 1, default: true },
  { id: 'gemini-4-neon', name: 'Gemini 4 Neon', usageMultiplier: 2, default: false },
  { id: 'gemini-4-carbon', name: 'Gemini 4 Carbon', usageMultiplier: 2.5, default: false },
];

describe('Ask panel', () => {
  afterEach(() => {
    TestBed.inject(AskStore).newConversation();
    localStorage.clear();
  });

  it('asks with the context, streams the steps, then shows the answer and its sources', async () => {
    const { fixture, element, api, ask, closed } = await render();
    expect(element.querySelector('[data-testid="ask-context"]')?.textContent).toContain(
      'About: A Heart Study'
    );

    await ask('What is new?');
    expect(api.asked).toEqual([
      { slug: 'acme', question: 'What is new?', context: { itemId: 'ctg-nct1' }, threadId: null },
    ]);
    api.started.next({ runId: 'run-1', threadId: 'thread-1' });
    fixture.detectChanges();
    expect(testIds(element, 'assistant-stop')).toHaveLength(1);

    api.events.next({
      event: 'step',
      data: { tool: 'search_developments', label: 'Searching developments' },
    });
    fixture.detectChanges();
    expect(testIds(element, 'assistant-steps')[0]!.textContent).toContain('Searching developments');

    api.events.next({ event: 'done', data: { status: 'Succeeded' } });
    fixture.detectChanges();
    const answer = testIds(element, 'assistant-answer')[0]!;
    expect(answer.querySelector('p')?.textContent).toBe('Two studies started [1].');
    expect(answer.querySelector('ul li')?.textContent).toBe('One in Boston [2]');
    const [development, catalog] = testIds(element, 'assistant-sources')[0]!.querySelectorAll('li');
    expect(development!.textContent).toContain('A Heart Study');
    expect(development!.textContent).not.toContain('Quote not found');
    expect(catalog!.querySelector('a')!.getAttribute('href')).toBe('/w/acme/catalogs?item=tool-1');
    expect(catalog!.textContent).toContain('Quote not found');
    expect(catalog!.textContent).toContain('aligns sequences');
    expect(closed()).toBe(0);
    const link = development!.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/w/acme/d/ctg-nct1');
    link.click();
    await fixture.whenStable();
    expect(closed(), 'the panel would cover the record it opened').toBe(1);
    link.click();
    await fixture.whenStable();
    expect(closed(), 'also when that record is open already').toBe(2);
  });

  it('offers editable context-specific questions without sending until requested', async () => {
    const { element, api, fixture, store } = await render({
      context: { filters: { company: 'AZN' } },
    });
    const prompt = testIds(element, 'assistant-suggestion')[0]!;
    expect(prompt.textContent).toContain('AZN');
    prompt.click();
    fixture.detectChanges();
    expect(store.draft()).toBe(prompt.textContent?.trim());
    expect(api.asked).toHaveLength(0);
    expect(document.activeElement).toBe(element.querySelector('textarea'));
  });

  it('reopens a cited record with the filters from the answer, independent of answer text', async () => {
    const { fixture, element, api, ask } = await render();
    api.result = run({
      answer: HOSTILE,
      context: { filters: { domains: ['tools'], company: 'TEST', since: '90d' } },
    });
    await ask('Open the evidence');
    api.started.next({ runId: 'run-1', threadId: 'thread-1' });
    api.events.next({ event: 'done', data: { status: 'Succeeded' } });
    fixture.detectChanges();
    const links = testIds(element, 'ask-explore');
    expect(links).toHaveLength(1);
    expect(links[0].getAttribute('href')).toBe(
      '/w/acme/explore?lens=markets&domains=tools&company=TEST&item=ctg-nct1&since=90d'
    );
  });

  it("opens a cited record in its structure's lens on Explore, else in Network", async () => {
    for (const [structures, lens] of [
      [[{ id: 'heart', lens: 'body' }], 'body'],
      [undefined, 'network'],
    ] as const) {
      TestBed.resetTestingModule();
      const { fixture, element, api, ask } = await render({
        structures: structures ? [...structures] : undefined,
      });
      api.result = run({ context: { filters: { structure: 'heart' } } });
      await ask('Open the evidence');
      api.started.next({ runId: 'run-1', threadId: 'thread-1' });
      api.events.next({ event: 'done', data: { status: 'Succeeded' } });
      fixture.detectChanges();
      const href = testIds(element, 'ask-explore')[0].getAttribute('href')!;
      expect(new URL(href, 'http://x').searchParams.get('lens')).toBe(
        lens === 'body' ? null : lens
      );
      expect(new URL(href, 'http://x').searchParams.get('structure')).toBe('heart');
    }
  });

  it('makes no links, images or markup of what the model wrote', async () => {
    const { fixture, element, api, ask } = await render();
    api.result = run({ answer: HOSTILE, citations: [] });
    await ask('Hi');
    api.started.next({ runId: 'run-1', threadId: 'thread-1' });
    api.events.next({ event: 'done', data: { status: 'Succeeded' } });
    fixture.detectChanges();

    const answer = testIds(element, 'assistant-answer')[0]!;
    expect(answer.textContent).toContain('<img src=x');
    expect(answer.querySelectorAll('a, img, script, iframe')).toHaveLength(0);
    expect((window as unknown as { hacked?: number }).hacked).toBeUndefined();
  });

  it('continues the thread, stops a running turn, and shows a failure', async () => {
    const { fixture, element, api, ask } = await render();
    await ask('First?');
    api.started.next({ runId: 'run-1', threadId: 'thread-1' });
    api.events.next({ event: 'done', data: { status: 'Succeeded' } });
    fixture.detectChanges();

    api.started = new Subject();
    api.events = new Subject();
    await ask('Second?');
    expect(api.asked[1]!.threadId).toBe('thread-1');
    api.started.next({ runId: 'run-2', threadId: 'thread-1' });
    fixture.detectChanges();
    testIds(element, 'assistant-stop')[0]!.click();
    expect(api.cancelled).toEqual(['run-2']);

    api.result = run({
      id: 'run-2',
      status: 'Failed',
      answer: null,
      citations: [],
      error: 'The assistant took too long and stopped.',
    });
    api.events.next({ event: 'done', data: { status: 'Failed' } });
    fixture.detectChanges();
    expect(testIds(element, 'assistant-turn')[1]!.textContent).toContain('took too long');
    expect(testIds(element, 'assistant-turn')).toHaveLength(2);

    api.started = new Subject();
    testIds(element, 'assistant-retry')[0]!.click();
    expect(api.asked[2]).toMatchObject({ question: 'Second?', threadId: 'thread-1' });
  });

  it('keeps the question when asking is refused', async () => {
    const { fixture, element, api, ask } = await render();
    await ask('Refused?');
    api.started.error(new Error('429'));
    fixture.detectChanges();
    expect(testIds(element, 'assistant-turn')).toHaveLength(0);
    expect(
      element.querySelector<HTMLTextAreaElement>('[data-testid="assistant-input"]')!.value
    ).toBe('Refused?');
  });

  it('lists earlier conversations and opens one', async () => {
    const { fixture, element, api } = await render();
    api.threadsList = [
      {
        id: 'thread-9',
        title: 'Gene therapy?',
        createdAt: '2026-12-01T10:00:00Z',
        updatedAt: '2026-12-01T10:00:00Z',
      },
    ];
    api.detail = {
      ...api.threadsList[0]!,
      turns: [run({ id: 'run-9', threadId: 'thread-9', question: 'Gene therapy?' })],
    };
    testIds(element, 'ask-threads-toggle')[0]!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const thread = testIds(element, 'conversation')[0]!;
    expect(thread.textContent).toContain('Gene therapy?');
    thread.click();
    fixture.detectChanges();
    expect(testIds(element, 'ask-threads')).toHaveLength(0);
    expect(testIds(element, 'assistant-turn')[0]!.textContent).toContain('Gene therapy?');
    expect(testIds(element, 'assistant-answer')).toHaveLength(1);
  });

  it('explains why Viewers and plans without AI can’t ask', async () => {
    const viewer = await render({ canEdit: false });
    expect(testIds(viewer.element, 'ask-viewer')[0]!.textContent).toContain(
      'Members, Admins and Owners'
    );
    expect(testIds(viewer.element, 'assistant-input')).toHaveLength(0);
    TestBed.resetTestingModule();

    const plan = await render({ ai: false });
    expect(testIds(plan.element, 'ask-not-in-plan')[0]!.textContent).toContain('aren’t included');
    TestBed.resetTestingModule();

    const off = await render({ assistant: false });
    expect(testIds(off.element, 'ask-off')).toHaveLength(1);
  });

  it('shows no model picker when the server offers one model', async () => {
    const { element, api, ask } = await render();
    expect(testIds(element, 'ai-model')).toHaveLength(0);
    await ask('What is new?');
    expect(api.asked[0]).not.toHaveProperty('model');
  });

  it('asks with the model picked, and sends none for the default', async () => {
    const { fixture, element, api, ask } = await render({ models: MODELS });
    const select = element.querySelector<HTMLSelectElement>('[data-testid="ai-model"]')!;
    expect(select.labels![0].textContent).toContain('Model');
    expect([...select.options].map((o) => o.textContent?.trim())).toEqual([
      'Gemini Helium',
      'Gemini 4 Neon (2x usage)',
      'Gemini 4 Carbon (2.5x usage)',
    ]);
    expect(select.value).toBe('gemini-helium');

    select.value = 'gemini-4-neon';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(TestBed.inject(AiModelChoice).selected()).toBe('gemini-4-neon');
    await ask('What is new?');
    expect(api.asked.at(-1)).toEqual(expect.objectContaining({ model: 'gemini-4-neon' }));
    api.started.next({ runId: 'run-1', threadId: 'thread-1' });
    api.events.next({ event: 'done', data: { status: 'Succeeded' } });
    fixture.detectChanges();
    await fixture.whenStable();

    select.value = 'gemini-helium';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    await ask('And now?');
    expect(api.asked.at(-1)).not.toHaveProperty('model');
  });

  it('closes on Escape, the close button and the backdrop', async () => {
    const { element, closed } = await render();
    element
      .querySelector('textarea')!
      .dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    element.querySelector<HTMLButtonElement>('.close')!.click();
    element.querySelector<HTMLElement>('.backdrop')!.click();
    expect(closed()).toBe(3);
  });
});

import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AssistantApi } from './assistant.api';
import { provideBiostox } from '@/core/workspaces/workspace.testing';

function setup() {
  TestBed.configureTestingModule({ providers: [provideBiostox()] });
  return { api: TestBed.inject(AssistantApi), http: TestBed.inject(HttpTestingController) };
}

describe('AssistantApi', () => {
  it('asks with the question, context and thread', () => {
    const { api, http } = setup();
    let started: unknown;
    api
      .ask('acme', 'What is new?', { itemId: 'ctg-1' }, 'thread-1')
      .subscribe((s) => (started = s));
    const request = http.expectOne('/api/workspaces/acme/assistant/turns');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      question: 'What is new?',
      context: { itemId: 'ctg-1' },
      threadId: 'thread-1',
    });
    request.flush({ runId: 'run-1', threadId: 'thread-1' });
    expect(started).toEqual({ runId: 'run-1', threadId: 'thread-1' });
    http.verify();
  });

  it('asks with a chosen model, and without one for the default', () => {
    const { api, http } = setup();
    api.ask('acme', 'What is new?', null, null, 'gemini-4-neon').subscribe();
    api.ask('acme', 'And now?', null, null, null).subscribe();
    const [chosen, plain] = http.match('/api/workspaces/acme/assistant/turns');
    expect(chosen!.request.body).toEqual({ question: 'What is new?', model: 'gemini-4-neon' });
    expect(plain!.request.body).toEqual({ question: 'And now?' });
    http.verify();
  });

  it('follows a turn until its last event', () => {
    const { api, http } = setup();
    const seen: string[] = [];
    let complete = false;
    api
      .stream('acme', 'run-1')
      .subscribe({ next: ({ event }) => seen.push(event), complete: () => (complete = true) });
    http
      .expectOne('/api/workspaces/acme/assistant/runs/run-1/stream')
      .flush(
        'event: step\ndata: {"tool":"search_developments","label":"Searching developments"}\n\n' +
          'event: answer\ndata: {"text":"Done [1].","citations":[]}\n\n' +
          'event: done\ndata: {"status":"Succeeded"}\n\n' +
          'event: end\ndata: {}\n\n'
      );

    expect(seen).toEqual(['step', 'answer', 'done']);
    expect(complete).toBe(true);
    http.verify();
  });
});

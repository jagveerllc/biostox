import {
  EnvironmentInjector,
  createEnvironmentInjector,
  runInInjectionContext,
  signal,
} from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject, type Observable } from 'rxjs';
import { keyedLoad, keyedRequest, pagedLoad } from './keyed-load';

interface Request {
  key: string;
  q: string;
}

interface Page {
  items: string[];
  nextCursor: string | null;
}

/** A fetch whose every call is answered (or failed) by the test. */
class Calls<T> {
  readonly made: { request: Request; cursor: string | null; reply: Subject<T> }[] = [];
  readonly fetch = (request: Request, cursor: string | null = null): Observable<T> => {
    const reply = new Subject<T>();
    this.made.push({ request, cursor, reply });
    return reply;
  };
  last() {
    return this.made.at(-1)!;
  }
  answer(value: T, call = this.last()) {
    call.reply.next(value);
    call.reply.complete();
  }
}

const request = (q: string): Request => ({ key: `q=${q}`, q });

/** Runs `fn` in an injection context of its own, so a test can destroy it. */
function inContext<T>(fn: () => T): { value: T; destroy: () => void } {
  const injector = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
  return { value: runInInjectionContext(injector, fn), destroy: () => injector.destroy() };
}

describe('keyedLoad', () => {
  it('is idle without a request and asks for nothing', () => {
    const calls = new Calls<string>();
    const { value: load } = inContext(() => keyedLoad(signal<Request | null>(null), calls.fetch));
    TestBed.tick();
    expect(load()).toEqual({ key: null, status: 'idle', value: null, error: null });
    expect(calls.made).toHaveLength(0);
  });

  it('reads as loading at once, then ready with the answer for its key', () => {
    const calls = new Calls<string>();
    const req = signal<Request | null>(request('heart'));
    const { value: load } = inContext(() => keyedLoad(req, calls.fetch));
    expect(load()).toEqual({ key: 'q=heart', status: 'loading', value: null, error: null });

    TestBed.tick();
    expect(calls.made.map((c) => c.request)).toEqual([request('heart')]);
    expect(load().status).toBe('loading');
    calls.answer('two studies');
    expect(load()).toEqual({ key: 'q=heart', status: 'ready', value: 'two studies', error: null });
  });

  it('never shows an earlier answer: a new key reads as loading and cancels the old load', () => {
    const calls = new Calls<string>();
    const req = signal<Request | null>(request('heart'));
    const { value: load } = inContext(() => keyedLoad(req, calls.fetch));
    TestBed.tick();
    calls.answer('heart answer');

    req.set(request('lung'));
    // Before the new load has even started, the old value is gone.
    expect(load()).toEqual({ key: 'q=lung', status: 'loading', value: null, error: null });
    TestBed.tick();
    const lung = calls.last();
    expect(lung.request.q).toBe('lung');

    req.set(request('liver'));
    TestBed.tick();
    expect(lung.reply.observed).toBe(false);
    lung.reply.next('late lung answer');
    expect(load()).toEqual({ key: 'q=liver', status: 'loading', value: null, error: null });
    calls.answer('liver answer');
    expect(load().value).toBe('liver answer');
  });

  it('reads a failure as an error for its key, and loads again for the next key', () => {
    const calls = new Calls<string>();
    const req = signal<Request | null>(request('heart'));
    const { value: load } = inContext(() => keyedLoad(req, calls.fetch));
    TestBed.tick();
    const failure = new Error('500');
    calls.last().reply.error(failure);
    expect(load()).toEqual({ key: 'q=heart', status: 'error', value: null, error: failure });

    req.set(request('lung'));
    TestBed.tick();
    calls.answer('lung answer');
    expect(load().status).toBe('ready');
  });

  it('goes back to idle when the request goes away', () => {
    const calls = new Calls<string>();
    const req = signal<Request | null>(request('heart'));
    const { value: load } = inContext(() => keyedLoad(req, calls.fetch));
    TestBed.tick();
    const heart = calls.last();
    req.set(null);
    expect(load().status).toBe('idle');
    TestBed.tick();
    expect(heart.reply.observed).toBe(false);
    expect(calls.made).toHaveLength(1);
  });

  it('stops loading with its injection context', () => {
    const calls = new Calls<string>();
    const req = signal<Request | null>(request('heart'));
    const { value: load, destroy } = inContext(() => keyedLoad(req, calls.fetch));
    TestBed.tick();
    const heart = calls.last();
    destroy();
    expect(heart.reply.observed).toBe(false);
    req.set(request('lung'));
    TestBed.tick();
    expect(calls.made).toHaveLength(1);
    expect(load().status).toBe('loading');
  });
});

describe('keyedRequest', () => {
  it('changes only when the key does, so an equal request loads once', () => {
    const calls = new Calls<string>();
    const q = signal('heart');
    const page = signal(1);
    const { value } = inContext(() => {
      // The key leaves out the page: a page change alone is the same request.
      const req = keyedRequest(() => ({ key: `q=${q()}`, q: `${q()}#${page()}` }));
      return { req, load: keyedLoad(req, calls.fetch) };
    });
    TestBed.tick();
    expect(calls.made).toHaveLength(1);
    const first = value.req();

    page.set(2);
    TestBed.tick();
    expect(value.req()).toBe(first);
    expect(calls.made).toHaveLength(1);

    q.set('lung');
    TestBed.tick();
    expect(value.req()?.q).toBe('lung#2');
    expect(calls.made).toHaveLength(2);
  });

  it('can be empty', () => {
    const { value: req } = inContext(() => keyedRequest<Request>(() => null));
    expect(req()).toBeNull();
  });
});

describe('pagedLoad', () => {
  function setup(initial: Request | null = request('heart')) {
    const calls = new Calls<Page>();
    const req = signal<Request | null>(initial);
    const { value: paged, destroy } = inContext(() =>
      pagedLoad(req, calls.fetch, (page: Page) => page.items)
    );
    TestBed.tick();
    return { calls, req, paged, destroy };
  }

  it('loads the first page, then appends each next page with its cursor', () => {
    const { calls, paged } = setup();
    expect(paged.first().status).toBe('loading');
    expect(paged.items()).toEqual([]);
    expect(paged.nextCursor()).toBeNull();
    expect(calls.last().cursor).toBeNull();

    calls.answer({ items: ['a', 'b'], nextCursor: 'c1' });
    expect(paged.first().status).toBe('ready');
    expect(paged.items()).toEqual(['a', 'b']);
    expect(paged.nextCursor()).toBe('c1');
    expect(paged.moreStatus()).toBe('idle');

    paged.loadMore();
    expect(paged.moreStatus()).toBe('loading');
    expect(calls.last().cursor).toBe('c1');
    expect(calls.last().request).toEqual(request('heart'));
    // Asking again while a page is on its way does nothing.
    paged.loadMore();
    expect(calls.made).toHaveLength(2);

    calls.answer({ items: ['c', 'd'], nextCursor: 'c2' });
    expect(paged.items()).toEqual(['a', 'b', 'c', 'd']);
    expect(paged.nextCursor()).toBe('c2');
    expect(paged.moreStatus()).toBe('idle');

    paged.loadMore();
    calls.answer({ items: ['e'], nextCursor: null });
    expect(paged.items()).toEqual(['a', 'b', 'c', 'd', 'e']);
    expect(paged.nextCursor()).toBeNull();

    paged.loadMore();
    expect(calls.made).toHaveLength(3);
  });

  it('asks for no more before the first page, or when it is the only page', () => {
    const { calls, paged } = setup();
    paged.loadMore();
    expect(calls.made).toHaveLength(1);
    calls.answer({ items: ['a'], nextCursor: null });
    paged.loadMore();
    expect(calls.made).toHaveLength(1);
    expect(paged.moreStatus()).toBe('idle');
  });

  it('keeps what it has when a next page fails, and asks for the same page again', () => {
    const { calls, paged } = setup();
    calls.answer({ items: ['a'], nextCursor: 'c1' });
    paged.loadMore();
    calls.last().reply.error(new Error('503'));
    expect(paged.moreStatus()).toBe('error');
    expect(paged.items()).toEqual(['a']);
    expect(paged.nextCursor()).toBe('c1');
    expect(paged.first().status).toBe('ready');

    paged.loadMore();
    expect(calls.last().cursor).toBe('c1');
    expect(paged.moreStatus()).toBe('loading');
    calls.answer({ items: ['b'], nextCursor: null });
    expect(paged.items()).toEqual(['a', 'b']);
    expect(paged.moreStatus()).toBe('idle');
  });

  it('starts over for a new request and drops a page for the earlier one', () => {
    const { calls, paged, req } = setup();
    calls.answer({ items: ['a'], nextCursor: 'c1' });
    paged.loadMore();
    const late = calls.last();

    req.set(request('lung'));
    expect(paged.items()).toEqual([]);
    expect(paged.moreStatus()).toBe('idle');
    TestBed.tick();
    const lung = calls.last();
    expect([lung.request.q, lung.cursor]).toEqual(['lung', null]);
    calls.answer({ items: ['x'], nextCursor: 'k1' }, lung);

    late.reply.next({ items: ['b'], nextCursor: 'c2' });
    expect(paged.items()).toEqual(['x']);
    expect(paged.nextCursor()).toBe('k1');
    expect(paged.moreStatus()).toBe('idle');
  });

  it('starts over when the request comes back to an earlier one', () => {
    const { calls, paged, req } = setup();
    calls.answer({ items: ['a', 'b'], nextCursor: 'c1' });
    paged.loadMore();
    calls.answer({ items: ['c', 'd'], nextCursor: 'c2' });
    expect(paged.items()).toEqual(['a', 'b', 'c', 'd']);

    req.set(request('lung'));
    TestBed.tick();
    calls.answer({ items: ['x'], nextCursor: null });

    // Back to the first request: its first page is read again, and what was loaded after the old first page
    // doesn't follow the new one (new records may have pushed some of the old first page onto the second).
    req.set(request('heart'));
    expect(paged.items()).toEqual([]);
    TestBed.tick();
    calls.answer({ items: ['new', 'a'], nextCursor: 'n1' });
    expect(paged.items()).toEqual(['new', 'a']);
    expect(paged.nextCursor()).toBe('n1');
    expect(paged.moreStatus()).toBe('idle');

    paged.loadMore();
    expect(calls.last().cursor).toBe('n1');
    calls.answer({ items: ['b', 'c'], nextCursor: null });
    expect(paged.items()).toEqual(['new', 'a', 'b', 'c']);
  });

  it('drops a next page that answers after the request came back to the one that asked for it', () => {
    const { calls, paged, req } = setup();
    calls.answer({ items: ['a'], nextCursor: 'c1' });
    paged.loadMore();
    const late = calls.last();

    req.set(request('lung'));
    TestBed.tick();
    req.set(request('heart'));
    TestBed.tick();
    calls.answer({ items: ['new', 'a'], nextCursor: 'n1' });

    late.reply.next({ items: ['b'], nextCursor: 'c2' });
    expect(paged.items()).toEqual(['new', 'a']);
    expect(paged.nextCursor()).toBe('n1');
    expect(paged.moreStatus()).toBe('idle');
  });

  it('is empty without a request', () => {
    const { calls, paged } = setup(null);
    expect(paged.first().status).toBe('idle');
    expect(paged.items()).toEqual([]);
    paged.loadMore();
    expect(calls.made).toHaveLength(0);
  });
});

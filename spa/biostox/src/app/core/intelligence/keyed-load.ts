import { type Signal, computed, effect, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { type Observable, Subject, catchError, map, of, startWith, switchMap } from 'rxjs';

export type LoadStatus = 'idle' | 'loading' | 'ready' | 'error';

export interface Loaded<T> {
  key: string | null;
  status: LoadStatus;
  value: T | null;
  error: unknown;
}

const IDLE: Loaded<never> = { key: null, status: 'idle', value: null, error: null };

/**
 * Loads `fetch(request)` whenever the request's key changes, cancelling the previous load, and reads as loading
 * until the response for the current key arrives (a stale response never shows). A null request is idle. Call it
 * in an injection context; it stops with that context.
 */
export function keyedLoad<R extends { key: string }, T>(
  request: Signal<R | null>,
  fetch: (request: R) => Observable<T>
): Signal<Loaded<T>> {
  const load = signal<Loaded<T>>(IDLE);
  toObservable(request)
    .pipe(
      switchMap((r) =>
        !r
          ? of<Loaded<T>>(IDLE)
          : fetch(r).pipe(
              map((value): Loaded<T> => ({ key: r.key, status: 'ready', value, error: null })),
              catchError((error: unknown) =>
                of<Loaded<T>>({ key: r.key, status: 'error', value: null, error })
              ),
              startWith<Loaded<T>>({ key: r.key, status: 'loading', value: null, error: null })
            )
      ),
      takeUntilDestroyed()
    )
    .subscribe((value) => load.set(value));
  return computed(() => {
    const r = request();
    if (!r) return IDLE;
    const current = load();
    return current.key === r.key
      ? current
      : { key: r.key, status: 'loading', value: null, error: null };
  });
}

/** A computed request that only changes when its key does, so an equal request doesn't load again. */
export function keyedRequest<R extends { key: string }>(fn: () => R | null): Signal<R | null> {
  return computed(fn, { equal: (a, b) => a?.key === b?.key });
}

export interface Paged<P, I> {
  /** The first page's load: its status is the list's. */
  readonly first: Signal<Loaded<P>>;
  /** The first page's items and every page loaded after it, for the current request. */
  readonly items: Signal<I[]>;
  readonly nextCursor: Signal<string | null>;
  /** The last "load more": idle, loading or error (ready reads as idle). */
  readonly moreStatus: Signal<'idle' | 'loading' | 'error'>;
  loadMore(): void;
}

/**
 * A cursor-paged list: the first page loads with {@link keyedLoad}; {@link Paged.loadMore} appends the next page.
 * A new request starts over, and a page for an earlier request is dropped. Pages continue the first page they were
 * loaded after, so coming back to an earlier request (whose first page is read again) starts over too.
 */
export function pagedLoad<R extends { key: string }, P extends { nextCursor: string | null }, I>(
  request: Signal<R | null>,
  fetch: (request: R, cursor: string | null) => Observable<P>,
  itemsOf: (page: P) => I[]
): Paged<P, I> {
  const first = keyedLoad(request, (r) => fetch(r, null));
  const more = signal<{
    /** The first page these pages continue (that load's own object). */
    base: P | null;
    items: I[];
    nextCursor: string | null;
    status: 'idle' | 'loading' | 'error';
  }>({ base: null, items: [], nextCursor: null, status: 'idle' });
  const pages = new Subject<{ request: R; base: P; cursor: string }>();
  pages
    .pipe(
      switchMap(({ request: r, base, cursor }) =>
        fetch(r, cursor).pipe(
          map((page) => ({ base, page, failed: false })),
          catchError(() => of({ base, page: null, failed: true }))
        )
      ),
      takeUntilDestroyed()
    )
    .subscribe(({ base, page, failed }) => {
      if (first().value !== base || more().base !== base) return;
      more.update((m) =>
        failed || !page
          ? { ...m, status: 'error' }
          : {
              base,
              items: [...m.items, ...itemsOf(page)],
              nextCursor: page.nextCursor,
              status: 'idle',
            }
      );
    });
  const current = computed(() => {
    const f = first();
    const m = more();
    return f.status === 'ready' && f.value !== null && m.base === f.value ? m : null;
  });
  const nextCursor = computed(() => {
    const f = first();
    if (f.status !== 'ready' || !f.value) return null;
    return current()?.nextCursor ?? (current() ? null : f.value.nextCursor);
  });
  return {
    first,
    items: computed(() => {
      const f = first();
      return f.value ? [...itemsOf(f.value), ...(current()?.items ?? [])] : [];
    }),
    nextCursor,
    moreStatus: computed(() => current()?.status ?? 'idle'),
    loadMore: () => {
      const r = request();
      const base = first().value;
      const cursor = nextCursor();
      if (!r || !base || !cursor || current()?.status === 'loading') return;
      more.set({
        base,
        items: current()?.items ?? [],
        nextCursor: cursor,
        status: 'loading',
      });
      pages.next({ request: r, base, cursor });
    },
  };
}

/**
 * For a list that people work through: loads the next page when they took everything that was loaded off it (`shown` is
 * empty). After a page that failed it waits for {@link Paged.loadMore}. Call it in an injection context.
 */
export function loadMoreWhenEmpty<P, I>(pages: Paged<P, I>, shown: Signal<readonly I[]>): void {
  effect(() => {
    if (!shown().length && pages.nextCursor() && pages.moreStatus() === 'idle')
      untracked(() => pages.loadMore());
  });
}

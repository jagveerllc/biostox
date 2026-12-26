import { computed, linkedSignal, type Signal } from '@angular/core';
import type { AlertFeed } from '@/core/follows/alerts.types';
import type { Loaded } from '@/core/intelligence/keyed-load';

type Change = (feeds: AlertFeed[]) => AlertFeed[];

/** Changes that complete before the list arrives must also apply to that list, in completion order. */
export function alertFeedState(load: Signal<Loaded<AlertFeed[]>>) {
  // Each request key includes the account and workspace. Never carry changes across requests.
  const key = computed(() => load().key);
  const pending = linkedSignal({ source: key, computation: (): Change[] => [] });
  const feeds = linkedSignal(() => {
    const list = load();
    return pending().reduce((items, change) => change(items), list.value ?? []);
  });

  function apply(change: Change): void {
    if (load().status === 'loading') pending.update((changes) => [...changes, change]);
    else feeds.update(change);
  }
  return {
    feeds,
    add: (feed: AlertFeed) => apply((list) => [feed, ...list.filter((f) => f.id !== feed.id)]),
    remove: (id: string) => apply((list) => list.filter((f) => f.id !== id)),
    removeView: (id: string) => apply((list) => list.filter((f) => f.viewId !== id)),
  };
}

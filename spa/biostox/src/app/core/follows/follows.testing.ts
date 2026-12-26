/** Test helpers for follows and saved views. Not imported by application code. */
import { type Provider, computed, signal } from '@angular/core';
import { FollowService } from './follow.service';
import type { Follow, FollowKind, NewItem, SavedView } from './follows.types';

/**
 * A `FollowService` without HTTP, for pages that show Follow buttons or the New badge: `follows` holds what is
 * followed, `toggled` records each toggle, `newCount` is the badge's count, and saving views and changing the list
 * of `team` are allowed unless `canSaveViews` says otherwise.
 */
export function provideTestFollows(
  options: {
    follows?: Follow[];
    canSaveViews?: boolean;
    slug?: string;
    newCount?: number;
    team?: string | null;
  } = {}
): Provider & { toggled: string[] } {
  const follows = signal(options.follows ?? []);
  const toggled: string[] = [];
  const service: Partial<FollowService> = {
    slug: signal(options.slug ?? 'acme'),
    canSaveViews: signal(options.canSaveViews ?? true),
    team: signal(options.team ?? null),
    canChangeTeam: signal(!!options.team && (options.canSaveViews ?? true)),
    follows: computed(() => follows()),
    status: signal('ready' as const),
    newCount: signal(options.newCount ?? 0),
    ensureLoaded: () => undefined,
    find: (kind: FollowKind, targetId: string, team = false) =>
      follows().find((f) => f.kind === kind && f.targetId === targetId && f.team === team) ?? null,
    isPending: () => false,
    toggle: (kind: FollowKind, targetId: string, team = false) => {
      toggled.push(`${team ? 'team:' : ''}${kind}:${targetId}`);
    },
    unfollow: (follow: Follow) => {
      toggled.push(`${follow.kind}:${follow.targetId}`);
      follows.update((list) => list.filter((f) => f.id !== follow.id));
    },
    forgetView: () => undefined,
    renameView: () => undefined,
    refreshCount: () => undefined,
    watchNewCount: () => undefined,
  };
  return Object.assign({ provide: FollowService, useValue: service }, { toggled });
}

export function testFollow(overrides: Partial<Follow> = {}): Follow {
  return {
    id: 'follow-1',
    kind: 'structure',
    targetId: 'heart',
    label: 'Heart',
    createdAt: '2026-12-01T10:00:00Z',
    team: false,
    ...overrides,
  };
}

export function testNewItem(overrides: Partial<NewItem> = {}): NewItem {
  return {
    id: 'ctg-nct0000001',
    kind: 'ClinicalStudy',
    title: 'A new study',
    date: '2026-12-01',
    publisher: 'ClinicalTrials.gov',
    summary: 'Registry record.',
    domains: ['biopharma'],
    structureIds: ['heart'],
    placeCount: 1,
    companies: [],
    enriched: false,
    firstSeenAt: '2026-12-06T09:30:00.123456+00:00',
    followIds: ['follow-1'],
    ...overrides,
  };
}

export function testSavedView(overrides: Partial<SavedView> = {}): SavedView {
  return {
    id: 'view-1',
    name: 'Heart trials',
    query: {
      lens: 'body',
      structure: 'heart',
      q: 'gene therapy',
      domains: ['biopharma'],
      kinds: [],
      company: null,
      subject: null,
      place: null,
      since: 'all',
    },
    createdBy: { id: 'user-1', name: 'Bob' },
    createdAt: '2026-12-01T10:00:00Z',
    updatedAt: '2026-12-01T10:00:00Z',
    canEdit: true,
    ...overrides,
  };
}

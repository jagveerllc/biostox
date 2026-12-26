/** Follows, New and saved views. Every text is as the API gave it: render it as text. */
import type { DevelopmentChange, ExploreCard, ExploreSince } from '../intelligence/explore.types';

/** What a follow points at; `development` watches one record, so New lists its changes. */
export type FollowKind =
  'structure' | 'subject' | 'company' | 'domain' | 'view' | 'program' | 'development';

/** A follow of the caller's in the workspace, or of the list their team shares. `label` is the target's name when it was followed. */
export interface Follow {
  id: string;
  kind: FollowKind;
  targetId: string;
  label: string;
  createdAt: string;
  /** On the team's list, not the person's own. */
  team: boolean;
}

/** Something to follow, before it is followed. */
export type FollowTarget = Pick<Follow, 'kind' | 'targetId' | 'label'>;

/** `POST …/follows/list`: what the list follows now, and the names that matched nothing with the closest that exist. */
export interface FollowNamesResult {
  followed: Follow[];
  unmatched: { name: string; suggestions: FollowTarget[] }[];
}

export interface NewGroup {
  followId: string;
  kind: FollowKind;
  label: string;
  count: number;
}

/** An Explore card, when it was first seen, and the follows it matches. */
export interface NewItem extends ExploreCard {
  firstSeenAt: string;
  followIds: string[];
}

/**
 * A development whose tracked facts (a study's status, phases, enrollment, completion dates or results; an award's
 * amount or end date; a preprint's version or journal DOI) changed in New's window, and that matches a follow or is
 * watched: the Explore card, its newest change's time, the follows it matches and its changes, newest first.
 */
export interface NewChange extends ExploreCard {
  latestAt: string;
  followIds: string[];
  changes: DevelopmentChange[];
}

/**
 * `GET …/new`. `since` is where the window starts (the marker, the last 7 days before the first visit, at most a
 * year back); `groups` comes with the first page only. `countsFrom` is null when `total` and the groups count the
 * whole window; otherwise they count what arrived from then on and more may match before it. A page can hold fewer
 * items than asked for, even none, and still have a `nextCursor`.
 */
export interface NewResult {
  seenUpTo: string | null;
  since: string;
  total: number;
  groups: NewGroup[] | null;
  items: NewItem[];
  nextCursor: string | null;
  countsFrom: string | null;
  /** Upper bound of this read, including entries still on other pages. Preserve all timestamp digits. */
  snapshotAt?: string | null;
  nextChangesCursor?: string | null;
  /** Up to 50 changed records on the first page and each changes page. */
  changes?: NewChange[] | null;
}

export interface NewCount {
  count: number;
  seenUpTo: string | null;
}

/** A saved view's Explore state, the lens as the URL names it (`production` for the Production lens). */
export interface SavedViewQuery {
  lens: string;
  structure: string | null;
  q: string | null;
  domains: string[];
  /** Record kinds (absent in views saved before kinds existed). */
  kinds?: string[];
  study?: string[];
  company: string | null;
  subject: string | null;
  /** Absent in views saved before it existed. */
  with?: string | null;
  place: string | null;
  since: ExploreSince;
}

export interface SavedView {
  id: string;
  name: string;
  query: SavedViewQuery;
  createdBy: { id: string; name: string };
  createdAt: string;
  updatedAt: string;
  /** The caller may rename or delete it (its creator while a Member or above, or an Admin or Owner). */
  canEdit: boolean;
}

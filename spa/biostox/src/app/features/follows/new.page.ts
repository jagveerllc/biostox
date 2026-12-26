import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { type Observable, map, of } from 'rxjs';
import { RouterLink } from '@angular/router';
import { FollowService } from '@/core/follows/follow.service';
import { FollowsApi } from '@/core/follows/follows.api';
import type { Follow, FollowKind, NewChange, NewItem } from '@/core/follows/follows.types';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { keyedLoad, keyedRequest, pagedLoad } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { changeParts, kindLabel, withoutCaveats } from '../explore/development/development-text';
import { AlertsPanelComponent } from './alerts-panel.component';
import { BriefingPanelComponent } from './briefing-panel.component';
import { followLink } from './saved-view-url';
import { RegionNumberPipe, formatDate, formatNumber } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';

/** How many New entries a page holds. */
export const NEW_PAGE = 50;
/** How many changed records show before "Show all". */
export const CHANGES_SHOWN = 5;

const KIND_LABELS: Readonly<Record<FollowKind, string>> = {
  structure: 'Structure',
  subject: 'Subject',
  company: 'Company',
  program: 'Program',
  domain: 'Domain',
  view: 'Saved view',
  development: 'Watching',
};
const KIND_ORDER: readonly FollowKind[] = [
  'structure',
  'subject',
  'company',
  'program',
  'domain',
  'view',
  'development',
];

/** A private review queue. Reading, navigating and paging never advance the workspace marker. */
@Component({
  selector: 'app-new-page',
  imports: [
    LoadErrorComponent,
    RegionNumberPipe,
    RouterLink,
    AlertsPanelComponent,
    BriefingPanelComponent,
  ],
  templateUrl: './new.page.html',
  styleUrl: './new.page.css',
})
export class NewPage {
  private readonly api = inject(FollowsApi);
  private readonly explore = inject(ExploreApi);
  private readonly workspaces = inject(WorkspaceService);
  readonly follows = inject(FollowService);
  readonly kindLabel = kindLabel;
  readonly withoutCaveats = withoutCaveats;
  readonly kindLabels = KIND_LABELS;

  private readonly revision = signal(0);
  readonly slug = computed(() => this.follows.slug());
  private readonly scope = inject(WorkspaceService).access;
  private readonly results = pagedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const slug = this.slug();
      return scope && slug ? { slug, key: JSON.stringify([scope, this.revision()]) } : null;
    }),
    (r, cursor) => this.api.news(r.slug, cursor, NEW_PAGE),
    (page) => page.items
  );
  private readonly taxonomy = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const slug = this.slug();
      return scope && slug ? { slug, key: scope } : null;
    }),
    (r) => this.explore.taxonomy(r.slug)
  );

  readonly status = computed(() => this.results.first().status);
  readonly result = computed(() => this.results.first().value);
  private readonly reviewed = signal<ReadonlySet<string>>(new Set());
  readonly saving = signal(false);
  readonly reviewError = signal(false);
  private readonly changedPages = pagedLoad(
    keyedRequest(() => {
      const first = this.results.first();
      const slug = this.slug();
      return first.key && first.value && slug ? { key: first.key, slug, base: first.value } : null;
    }),
    (r, cursor) =>
      (cursor ? this.api.news(r.slug, cursor) : of(r.base)).pipe(
        map((page) => ({ items: page.changes ?? [], nextCursor: page.nextChangesCursor ?? null }))
      ),
    (page) => page.items
  );
  readonly items = computed(() =>
    this.results.items().filter((i) => !this.reviewed().has('arrival:' + i.id))
  );
  readonly hasMore = computed(() => this.results.nextCursor() !== null);
  readonly moreStatus = this.results.moreStatus;
  private readonly reviewedArrivals = computed(() =>
    this.results
      .items()
      .filter(
        (i) =>
          this.reviewed().has('arrival:' + i.id) &&
          (!this.result()?.countsFrom ||
            Date.parse(i.firstSeenAt) >= Date.parse(this.result()!.countsFrom!))
      )
  );
  readonly total = computed(() =>
    Math.max(0, (this.result()?.total ?? 0) - this.reviewedArrivals().length)
  );
  readonly groups = computed(() =>
    (this.result()?.groups ?? [])
      .map((g) => ({
        ...g,
        count:
          g.count - this.reviewedArrivals().filter((i) => i.followIds.includes(g.followId)).length,
      }))
      .filter((g) => g.count > 0)
  );
  readonly changes = computed(() =>
    this.changedPages.items().filter((i) => !this.reviewed().has('change:' + i.id))
  );
  readonly moreChanges = computed(() => this.changedPages.nextCursor() !== null);
  readonly changesStatus = this.changedPages.moreStatus;
  readonly changesExpanded = signal(false);
  readonly shownChanges = computed(() =>
    this.changesExpanded() ? this.changes() : this.changes().slice(0, CHANGES_SHOWN)
  );
  readonly changesShown = CHANGES_SHOWN;
  /** The follow whose entries are shown; null shows all. */
  readonly selected = signal<string | null>(null);
  readonly shown = computed(() => {
    const selected = this.selected();
    return selected ? this.items().filter((i) => i.followIds.includes(selected)) : this.items();
  });
  /** `+` after a count when the counts cover only the newest part of the window (more may match before it). */
  readonly plus = computed(() => (this.result()?.countsFrom ? '+' : ''));
  /** Where the counts start, when they don't cover the whole window. */
  readonly countsFrom = computed(() => {
    const from = this.result()?.countsFrom;
    return from ? formatDate(from, 'monthDayTime') : null;
  });
  readonly showing = computed(() => {
    const shown = formatNumber(this.shown().length);
    return this.selected()
      ? `Showing ${shown} of the ${formatNumber(this.items().length)} loaded`
      : `Showing ${shown} of ${formatNumber(this.total())}${this.plus()}`;
  });
  /** Follow labels by id, from the follows and this page's groups (a follow removed since still has a name). */
  private readonly labels = computed(() => {
    const labels = new Map(this.groups().map((g) => [g.followId, g.label]));
    for (const f of this.follows.follows()) labels.set(f.id, f.label);
    return labels;
  });
  private readonly watched = computed(
    () =>
      new Set(
        this.follows
          .follows()
          .filter((f) => f.kind === 'development')
          .map((f) => f.id)
      )
  );
  /** The person's own follows, and in a team the list it shares. */
  readonly lists = computed(() => {
    const follows = [...this.follows.follows()].sort(
      (a, b) =>
        KIND_ORDER.indexOf(a.kind) - KIND_ORDER.indexOf(b.kind) ||
        a.label.localeCompare(b.label, 'en', { sensitivity: 'base' })
    );
    const own = { id: 'following', title: 'Following', team: false, canChange: true };
    const shared = {
      id: 'team-following',
      title: `${this.follows.team()} follows`,
      team: true,
      canChange: this.follows.canChangeTeam(),
    };
    return (this.follows.team() ? [own, shared] : [own]).map((list) => ({
      ...list,
      follows: follows.filter((f) => f.team === list.team),
    }));
  });
  readonly window = computed(() => {
    const result = this.result();
    if (!result) return '';
    if (!result.seenUpTo) return 'Arrived in the last 7 days.';
    if (result.since !== result.seenUpTo)
      return 'Arrived in the last year. Anything older is in Explore.';
    return `Arrived since ${formatDate(result.seenUpTo, 'monthDayTime')}, your last full review.`;
  });

  constructor() {
    effect(() => this.follows.ensureLoaded());
    effect(() => {
      this.results.first();
      untracked(() => {
        this.selected.set(null);
        this.reviewed.set(new Set());
        this.saving.set(false);
        this.reviewError.set(false);
        this.changesExpanded.set(false);
      });
    });
  }

  loadChanges(): void {
    this.changesExpanded.set(true);
    this.changedPages.loadMore();
  }

  review(item?: NewItem | NewChange): void {
    const slug = this.slug();
    const base = this.result();
    if (!slug || !base || this.saving()) return;
    const changed = item && 'latestAt' in item;
    const upTo = item ? (changed ? item.latestAt : item.firstSeenAt) : base.snapshotAt;
    if (!upTo) return;
    const kind = changed ? 'change' : 'arrival';
    const request: Observable<unknown> = item
      ? this.api.review(slug, item.id, kind, upTo)
      : this.api.markSeen(slug, upTo);
    this.saving.set(true);
    this.reviewError.set(false);
    // Not tied to the page: leaving it must not cancel the review.
    request.subscribe({
      next: () => {
        if (this.result() !== base) return;
        this.saving.set(false);
        this.follows.refreshCount();
        if (!item) {
          this.retry();
          return;
        }
        this.reviewed.update((keys) => new Set(keys).add(kind + ':' + item.id));
        if (this.selected() && !this.groups().some((group) => group.followId === this.selected()))
          this.selected.set(null);
      },
      error: () => {
        if (this.result() !== base) return;
        this.saving.set(false);
        this.reviewError.set(true);
      },
    });
  }

  select(followId: string | null): void {
    this.selected.set(this.selected() === followId ? null : followId);
  }
  loadMore(): void {
    this.results.loadMore();
  }
  retry(): void {
    this.revision.update((v) => v + 1);
  }
  unfollow(follow: Follow): void {
    this.follows.unfollow(follow);
  }
  showAllChanges(): void {
    this.changesExpanded.set(true);
  }
  /** A changed record's changes, as its page shows its facts. */
  changeLines(change: NewChange) {
    return change.changes.map((c) => changeParts(c.field, c.before, c.after));
  }
  changedAt(change: NewChange): string {
    return formatDate(change.latestAt, 'monthDayTime');
  }
  matched(item: NewItem | NewChange): string[] {
    const labels = this.labels();
    const watched = this.watched();
    // A watch is named by the record itself, which the card already shows.
    return item.followIds
      .map((id) => (watched.has(id) ? 'Watching' : labels.get(id)))
      .filter((l): l is string => !!l);
  }
  link(follow: Follow) {
    return followLink(this.slug() ?? '', follow, this.taxonomy().value?.structures ?? []);
  }
  firstSeen(item: NewItem): string {
    return formatDate(item.firstSeenAt, 'monthDayTime');
  }
}

import {
  DOCUMENT,
  DestroyRef,
  Injectable,
  computed,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import {
  type Observable,
  Subject,
  catchError,
  filter,
  fromEvent,
  interval,
  map,
  of,
  switchMap,
  tap,
} from 'rxjs';
import { AuthService } from '@jagveerllc/platform/auth';
import type { LoadStatus } from '../intelligence/keyed-load';
import { WorkspaceService } from '../workspaces/workspace.service';
import { FollowsApi } from './follows.api';
import type { Follow, FollowKind, FollowNamesResult } from './follows.types';

/** How often the New badge refreshes while the tab is visible. */
export const NEW_COUNT_INTERVAL_MS = 5 * 60 * 1000;

/** A person and their team can both follow something: one key for each. */
const key = (kind: FollowKind, targetId: string, team: boolean) =>
  `${team ? 'team' : 'own'}:${kind}:${targetId}`;

type FollowChange = (list: Follow[]) => Follow[];

/** Keep in-flight reads and mutations attached to the person and workspace that started them. */
class FollowSession {
  readonly follows = signal<Follow[]>([]);
  readonly pending = signal<ReadonlySet<string>>(new Set());
  readonly count = signal(0);
  readonly status = signal<LoadStatus>('idle');
  duringLoad: FollowChange[] | null = null;

  constructor(readonly slug: string) {}

  update(change: FollowChange): void {
    // A list read may have started before this edit committed. Replay it over that snapshot as well.
    this.duringLoad?.push(change);
    this.follows.update(change);
  }

  setPending(follow: string, pending: boolean): void {
    this.pending.update((keys) => {
      const next = new Set(keys);
      if (pending) next.add(follow);
      else next.delete(follow);
      return next;
    });
  }
}

/**
 * The caller's follows in the current workspace and those of the list their team shares, shared by every Follow button (loaded once per workspace), and the
 * New badge's count. Both belong to one workspace: switching workspaces drops them, and a late answer for another
 * workspace is ignored.
 */
@Injectable({ providedIn: 'root' })
export class FollowService {
  private readonly api = inject(FollowsApi);
  private readonly auth = inject(AuthService);
  private readonly workspaces = inject(WorkspaceService);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  private readonly session = computed(
    () => {
      const user = this.auth.userId();
      const workspace = this.workspaces.current();
      return user && workspace?.entitlements.included
        ? { user, id: workspace.id, slug: workspace.slug }
        : null;
    },
    { equal: (a, b) => a?.user === b?.user && a?.id === b?.id && a?.slug === b?.slug }
  );
  private readonly current = computed(() => {
    const session = this.session();
    return session ? new FollowSession(session.slug) : null;
  });
  /** The current workspace's slug, while it includes Biostox. */
  readonly slug = computed(() => this.current()?.slug ?? null);
  /** Members and above save views to the workspace. */
  readonly canSaveViews = computed(() => this.workspaces.canEdit());
  /** The team, when the current workspace is one. A Personal workspace has no list to share. */
  readonly team = computed(() => {
    const workspace = this.workspaces.current();
    return workspace?.kind === 'Team' ? workspace.name : null;
  });
  /** Members and above change the team's list. */
  readonly canChangeTeam = computed(() => this.team() !== null && this.workspaces.canEdit());
  /** Everything New matches for the person: their own follows and the team's. */
  readonly follows = computed(() => this.current()?.follows() ?? []);
  /** An empty {@link follows} means that they follow nothing only once this is `ready`. */
  readonly status = computed(() => this.current()?.status() ?? 'idle');
  private readonly byTarget = computed(
    () => new Map(this.follows().map((f) => [key(f.kind, f.targetId, f.team), f]))
  );

  /** Developments New would show (the API stops counting at 100). */
  readonly newCount = computed(() => this.current()?.count() ?? 0);
  private readonly countRequests = new Subject<FollowSession>();
  private lastCount = 0;
  private watching = false;

  constructor() {
    this.countRequests
      .pipe(
        switchMap((session) =>
          this.api.newCount(session.slug).pipe(
            map((r) => ({ session, count: r.count })),
            catchError(() => of(null))
          )
        ),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((result) => {
        if (result) result.session.count.set(result.count);
      });
  }

  /**
   * Loads the current workspace's follows unless they are loaded or loading. In an effect it runs again for another
   * workspace only: a load that failed waits for the next page or for Try again.
   */
  ensureLoaded(): void {
    const session = this.current();
    if (session) untracked(() => this.load(session));
  }

  private load(session: FollowSession): void {
    if (session.status() === 'ready' || session.duringLoad) return;
    const changes: FollowChange[] = [];
    session.duringLoad = changes;
    session.status.set('loading');
    this.api.follows(session.slug).subscribe({
      next: (follows) => {
        session.duringLoad = null;
        session.status.set('ready');
        session.follows.set(changes.reduce((list, change) => change(list), follows));
      },
      error: () => {
        session.duringLoad = null;
        session.status.set('error');
      },
    });
  }

  /** The person's own follow of the target, or the team's. */
  find(kind: FollowKind, targetId: string, team = false): Follow | null {
    return this.byTarget().get(key(kind, targetId, team)) ?? null;
  }

  isPending(kind: FollowKind, targetId: string, team = false): boolean {
    return (
      this.current()
        ?.pending()
        .has(key(kind, targetId, team)) ?? false
    );
  }

  /** Follows the target, or unfollows it when it is followed, for the person or the team. Errors are the interceptor's to show. */
  toggle(kind: FollowKind, targetId: string, team = false): void {
    const existing = this.find(kind, targetId, team);
    if (existing) {
      this.unfollow(existing);
      return;
    }
    const session = this.current();
    if (!session || this.isPending(kind, targetId, team)) return;
    const pending = key(kind, targetId, team);
    session.setPending(pending, true);
    this.api.follow(session.slug, kind, targetId, team).subscribe({
      next: (follow) => {
        session.setPending(pending, false);
        session.update((list) => [follow, ...list.filter((f) => f.id !== follow.id)]);
        if (session === this.current()) this.refreshCount();
      },
      error: () => session.setPending(pending, false),
    });
  }

  /**
   * Follows what the names mean, for the person or the team, and answers with that and the names that mean nothing; null when it failed, which the
   * interceptor has shown.
   */
  followNames(names: string[], team: boolean): Observable<FollowNamesResult | null> {
    const session = this.current();
    if (!session) return of(null);
    return this.api.followNames(session.slug, names, team).pipe(
      tap(({ followed }) => {
        const ids = new Set(followed.map((f) => f.id));
        session.update((list) => [...followed, ...list.filter((f) => !ids.has(f.id))]);
        if (session === this.current()) this.refreshCount();
      }),
      catchError(() => of(null))
    );
  }

  unfollow(follow: Follow): void {
    const session = this.current();
    if (!session || this.isPending(follow.kind, follow.targetId, follow.team)) return;
    const pending = key(follow.kind, follow.targetId, follow.team);
    session.setPending(pending, true);
    this.api.unfollow(session.slug, follow.id).subscribe({
      next: () => {
        session.setPending(pending, false);
        session.update((list) => list.filter((f) => f.id !== follow.id));
        if (session === this.current()) this.refreshCount();
      },
      error: () => session.setPending(pending, false),
    });
  }

  /** A saved view was deleted: its follows went with it. */
  forgetView(viewId: string): void {
    const session = this.current();
    session?.update((list) => list.filter((f) => !(f.kind === 'view' && f.targetId === viewId)));
  }

  /** A saved view was renamed: its follows carry the new name. */
  renameView(viewId: string, name: string): void {
    const session = this.current();
    session?.update((list) =>
      list.map((f) => (f.kind === 'view' && f.targetId === viewId ? { ...f, label: name } : f))
    );
  }

  refreshCount(): void {
    const session = this.current();
    if (!session) return;
    this.lastCount = Date.now();
    this.countRequests.next(session);
  }

  /**
   * Keeps the badge current: on every navigation, every 5 minutes while the tab is visible, and when the tab comes
   * back after that long. Idempotent; the menu starts it.
   */
  watchNewCount(): void {
    if (this.watching) return;
    this.watching = true;
    const visible = () => this.document.visibilityState !== 'hidden';
    const untilDestroyed = takeUntilDestroyed(this.destroyRef);
    this.router.events
      .pipe(
        filter((e) => e instanceof NavigationEnd),
        untilDestroyed
      )
      .subscribe(() => this.refreshCount());
    interval(NEW_COUNT_INTERVAL_MS)
      .pipe(filter(visible), untilDestroyed)
      .subscribe(() => this.refreshCount());
    fromEvent(this.document, 'visibilitychange')
      .pipe(
        filter(() => visible() && Date.now() - this.lastCount >= NEW_COUNT_INTERVAL_MS),
        untilDestroyed
      )
      .subscribe(() => this.refreshCount());
    this.refreshCount();
  }
}

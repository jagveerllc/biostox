import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { forkJoin, map } from 'rxjs';
import { FollowService } from '@/core/follows/follow.service';
import { FollowsApi } from '@/core/follows/follows.api';
import { TodayTrends } from './today-trends';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { NO_FILTERS, WINDOWS, type ExploreSince } from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { NotesApi } from '@/core/notes/notes.api';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { factLabel, formatDay, fullDate, kindLabel } from '../explore/development/development-text';
import { MarketsApi, recordOf, usualStudies } from '../explore/markets/markets.api';
import { milestone, soonestFirst } from '../explore/markets/pipeline-text';
import { FollowSetupComponent } from '../follows/follow-setup.component';
import { viewQueryParams } from '../follows/saved-view-url';
import { RegionNumberPipe, formatDate } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';

/** How many dates the next 90 days show. */
const DUE_SHOWN = 5;

@Component({
  selector: 'app-today',
  imports: [FollowSetupComponent, LoadErrorComponent, RegionNumberPipe, RouterLink, TodayTrends],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './today.page.html',
  styleUrl: './today.page.css',
})
export class TodayPage {
  private readonly ws = inject(WorkspaceService);
  private readonly api = inject(FollowsApi);
  private readonly follows = inject(FollowService);
  private readonly explore = inject(ExploreApi);
  private readonly notes = inject(NotesApi);
  private readonly markets = inject(MarketsApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  readonly formatDay = formatDay;
  readonly fullDate = fullDate;
  readonly kindLabel = kindLabel;
  readonly params = viewQueryParams;
  readonly day = formatDate(new Date(), { weekday: 'long', month: 'long', day: 'numeric' });
  readonly windows = WINDOWS;
  readonly since = signal<ExploreSince>('30d');
  readonly slug = computed(() => this.ws.current()?.slug ?? '');
  readonly workspaceName = computed(() => this.ws.current()?.name);
  readonly summary = [
    { id: null, label: 'All records', lens: 'globe' },
    { id: 'ClinicalStudy', label: 'Clinical studies', lens: 'body' },
    { id: 'ResearchAward', label: 'Research awards', lens: 'globe' },
    { id: 'Approval', label: 'Approvals', lens: 'markets' },
  ] as const;
  constructor() {
    effect(() => this.follows.ensureLoaded());
  }

  reload() {
    this.follows.ensureLoaded();
    this.refresh.update((n) => n + 1);
  }
  readonly followsFailed = computed(() => this.follows.status() === 'error');
  readonly followsAny = computed(() => this.follows.follows().length > 0);
  /** `?choose=team` or `?choose=me`: a link to choosing what the team or the person follows. */
  readonly choose = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('choose'))));
  /** Someone who follows nothing chooses first, and goes on choosing until they say they are done. */
  readonly choosing = linkedSignal<{ slug: string; open: boolean }, boolean>({
    source: () => ({
      slug: this.slug(),
      open: !!this.choose() || (this.follows.status() === 'ready' && !this.followsAny()),
    }),
    computation: ({ slug, open }, previous) =>
      open || (previous?.source.slug === slug && previous.value),
  });
  readonly teamFollows = computed(() => this.follows.follows().some((f) => f.team));
  /** The next 90 days of what they follow; of everything while that is nothing. */
  readonly watching = linkedSignal(() => this.followsAny());
  readonly refresh = signal(0);
  private readonly access = inject(WorkspaceService).access;
  private readonly request = keyedRequest(() => {
    const access = this.access();
    const slug = this.ws.current()?.slug;
    return access && slug ? { slug, key: JSON.stringify([access, this.refresh()]) } : null;
  });
  readonly inbox = keyedLoad(this.request, (r) => this.api.news(r.slug, null, 5));
  readonly views = keyedLoad(this.request, (r) => this.api.views(r.slug));
  /** What the person looks after in this team. The section is only there when there is something. */
  readonly assigned = keyedLoad(
    keyedRequest(() => (this.ws.current()?.kind === 'Team' ? this.request() : null)),
    (r) => this.notes.list(r.slug, { assignee: 'me' }, null, 5)
  );
  readonly updates = computed(() => {
    const news = this.inbox().value;
    return [
      ...(news?.changes ?? []).map((x) => ({
        id: x.id,
        title: x.title,
        tag: x.changes[0] ? factLabel(x.changes[0].field) : 'Change',
        at: x.latestAt,
      })),
      ...(news?.items ?? []).map((x) => ({
        id: x.id,
        title: x.title,
        tag: 'New',
        at: x.firstSeenAt,
      })),
    ]
      .sort((a, b) => b.at.localeCompare(a.at))
      .filter((v, i, a) => a.findIndex((o) => o.id === v.id) === i)
      .slice(0, 5);
  });
  readonly upcoming = keyedLoad(
    keyedRequest(() => {
      const base = this.request();
      const known = this.follows.status() === 'ready' || this.follows.status() === 'error';
      return base && known
        ? { ...base, key: base.key + this.watching(), following: this.watching() }
        : null;
    }),
    (r) => {
      const options = { days: 90, following: r.following, limit: DUE_SHOWN };
      return forkJoin([
        this.markets.readouts(r.slug, { study: usualStudies(r.following) }, options),
        this.markets.readouts(r.slug, {}, { ...options, list: 'FdaDates' }),
      ]).pipe(
        map((lists) =>
          soonestFirst(lists.flatMap((l) => l.items).map(recordOf))
            .slice(0, DUE_SHOWN)
            .map((record) => ({ id: record.id, title: record.title, due: milestone(record) }))
        )
      );
    }
  );
  readonly overview = keyedLoad(
    keyedRequest(() => {
      const base = this.request();
      return base ? { ...base, key: base.key + this.since(), since: this.since() } : null;
    }),
    (r) => {
      return this.explore.query(r.slug, { ...NO_FILTERS, since: r.since }, {}, null, 1);
    }
  );
  chosen() {
    this.choosing.set(false);
    if (this.choose())
      void this.router.navigate([], {
        queryParams: { choose: null },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    this.reload();
  }
}

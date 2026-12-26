import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, type ParamMap, type Params, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { ATLAS_DOMAINS } from '@/core/intelligence/atlas.types';
import { ExploreApi } from '@/core/intelligence/explore.api';
import {
  STUDY_FILTERS,
  canonicalStudy,
  type DiscoveryStructure,
} from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest, pagedLoad } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { formatDay, fullDate, relativeDay } from '../development/development-text';
import { readExploreUrl } from '../explore-url';
import { AlertsPanelComponent } from '@/features/follows/alerts-panel.component';
import { StudyScopeComponent, readStudy, studyLine, studyParams } from '../study-scope.component';
import {
  MarketsApi,
  recordOf,
  usualStudies,
  type Readout,
  type ReadoutFilters,
  type ReadoutList,
} from './markets.api';
import { FdaDateRowComponent } from './fda-date-row.component';
import { milestone } from './pipeline-text';
import { StudyRowComponent } from './study-row.component';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';

/** The windows Calendar offers, in days; 90 is the default and stays out of the URL. */
export const CALENDAR_WINDOWS = [
  { days: 30, label: '30 days' },
  { days: 90, label: '90 days' },
  { days: 365, label: 'A year' },
] as const;
export const DEFAULT_CALENDAR_DAYS = 90;
const UNDER_WAY: readonly ReadoutList[] = ['Upcoming', 'Overdue'];

/** The lists of Calendar and what it says about each; the first is the default and stays out of the URL. */
export const CALENDAR_LISTS: readonly {
  id: ReadoutList;
  /** `list` in the URL. */
  param: string | null;
  label: string;
  /** What it lists: studies, unless it says otherwise. */
  noun?: readonly [one: string, many: string];
  /** After "12 studies": what they have in common, up to the window's days. */
  summary: string;
  /** With nothing to list. */
  empty: string;
  note: string;
}[] = [
  {
    id: 'Upcoming',
    param: null,
    label: 'Coming up',
    summary: 'due',
    empty: 'Nothing is due in this window',
    note: 'Most dates are the sponsor’s estimate and move.',
  },
  {
    id: 'FdaDates',
    param: 'fda',
    label: 'FDA dates',
    noun: ['FDA date', 'FDA dates'],
    summary: 'from',
    empty: 'No FDA date is known in this window',
    note: 'The FDA doesn’t publish when it is to decide. These are the target dates that companies gave in SEC filings, so a decision is missing here when its company named no day, and the FDA can decide sooner or later. Meetings of its advisory committees are from its notices in the Federal Register.',
  },
  {
    id: 'Overdue',
    param: 'overdue',
    label: 'Overdue',
    summary: 'under way past their estimated date,',
    empty: 'Nothing is overdue in this window',
    note: 'The estimated date has passed, and the sponsor has neither moved it nor said that it was reached. Sponsors have 30 days to update a date, and some take longer.',
  },
  {
    id: 'AwaitingResults',
    param: 'waiting',
    label: 'Waiting for results',
    summary: 'without posted results that reached their date',
    empty: 'Nothing is waiting for results in this window',
    note: 'The registry has no results for these yet. A sponsor may have announced some elsewhere: a study’s page lists its publications.',
  },
  {
    id: 'Stopped',
    param: 'stopped',
    label: 'Stopped',
    summary: 'seen to stop',
    empty: 'Nothing was seen to stop in this window',
    note: 'Terminated, suspended or withdrawn, with the sponsor’s reason when it gave one. The date is the day the change was seen here, so what stopped before that isn’t in the list.',
  },
];

/** What Calendar keeps in its URL: Explore's filters (read the way Explore reads them), `list`, `within` and `following`. */
export interface CalendarUrlState {
  list: ReadoutList;
  filters: ReadoutFilters;
  days: number;
  following: boolean;
}

export function readCalendarUrl(params: ParamMap): CalendarUrlState {
  const explore = readExploreUrl(params);
  const within = Number(params.get('within'));
  const following = params.get('following') === '1';
  const list = params.get('list');
  return {
    list: (CALENDAR_LISTS.find((l) => l.param === list) ?? CALENDAR_LISTS[0]).id,
    filters: {
      structure: explore.structure,
      q: explore.q || null,
      domains: explore.domains,
      study: readStudy(params, usualStudies(following)),
      company: explore.company,
      subject: explore.subject,
      place: explore.place,
    },
    days: CALENDAR_WINDOWS.some((w) => w.days === within) ? within : DEFAULT_CALENDAR_DAYS,
    following,
  };
}

/** The filters from a link ("“kinase” · AZN · Biopharma"), or null when there are none. The page shows its own. */
export function describeReadoutFilters(
  filters: ReadoutFilters,
  structures: readonly DiscoveryStructure[] = []
): string | null {
  const parts: string[] = [];
  if (filters.structure)
    parts.push(structures.find((s) => s.id === filters.structure)?.label ?? 'One structure');
  if (filters.q) parts.push(`“${filters.q}”`);
  if (filters.domains?.length)
    parts.push(
      filters.domains.map((d) => ATLAS_DOMAINS.find((x) => x.id === d)?.label ?? d).join(', ')
    );
  if (filters.company) parts.push(filters.company);
  if (filters.subject) parts.push('one subject');
  if (filters.place) parts.push('one place');
  return parts.length ? parts.join(' · ') : null;
}

export interface ReadoutMonth {
  /** `2027-03`. */
  month: string;
  label: string;
  items: Readout[];
}

/** The date a record is listed at: when a study was seen to stop, else when it is or was due. */
function dateOf(item: Readout): string {
  return item.stoppedAt ?? milestone(recordOf(item))?.date ?? '';
}

/** Records grouped by the month they are listed at, in the order they come. */
export function readoutMonths(items: readonly Readout[]): ReadoutMonth[] {
  const months = new Map<string, Readout[]>();
  for (const item of items) {
    const month = dateOf(item).slice(0, 7);
    months.set(month, [...(months.get(month) ?? []), item]);
  }
  return [...months].map(([month, list]) => ({
    month,
    label: month ? fullDate(month) : 'Date not given',
    items: list,
  }));
}

/**
 * Calendar, `/w/:slug/calendar`: the clinical studies due to reach their primary completion (else completion) within a
 * window, those that are overdue, wait for results or stopped, and the FDA's decisions and meetings ahead, across every
 * company, narrowed by Explore's filters or by what the person follows.
 */
@Component({
  selector: 'app-calendar-page',
  imports: [
    AlertsPanelComponent,
    FdaDateRowComponent,
    LoadErrorComponent,
    NgTemplateOutlet,
    RegionNumberPipe,
    RouterLink,
    StudyRowComponent,
    StudyScopeComponent,
  ],
  templateUrl: './calendar.page.html',
  styleUrl: './calendar.page.css',
})
export class CalendarPage {
  private readonly api = inject(MarketsApi);
  private readonly explore = inject(ExploreApi);
  private readonly workspaces = inject(WorkspaceService);
  readonly state = toSignal(inject(ActivatedRoute).queryParamMap.pipe(map(readCalendarUrl)), {
    requireSync: true,
  });
  private readonly revision = signal(0);
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  private readonly scope = inject(WorkspaceService).access;
  private readonly request = keyedRequest(() => {
    const scope = this.scope();
    const state = this.state();
    return scope
      ? { slug: this.slug(), state, key: JSON.stringify([scope, state, this.revision()]) }
      : null;
  });
  private readonly pages = pagedLoad(
    this.request,
    (r, cursor) =>
      this.api.readouts(
        r.slug,
        r.state.list === 'FdaDates' ? { ...r.state.filters, study: [] } : r.state.filters,
        {
          list: r.state.list,
          following: r.state.following,
          days: r.state.days,
          cursor,
        }
      ),
    (page) => page.items
  );
  readonly load = this.pages.first;
  readonly items = this.pages.items;
  readonly hasMore = computed(() => this.pages.nextCursor() !== null);
  readonly moreStatus = this.pages.moreStatus;
  private readonly taxonomy = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      return scope && this.state().filters.structure
        ? { slug: this.slug(), key: JSON.stringify(scope) }
        : null;
    }),
    (r) => this.explore.taxonomy(r.slug)
  );

  readonly windows = CALENDAR_WINDOWS;
  readonly lists = CALENDAR_LISTS;
  readonly list = computed(() => CALENDAR_LISTS.find((l) => l.id === this.state().list)!);
  readonly ofStudies = computed(() => this.state().list !== 'FdaDates');
  readonly ahead = computed(() => this.state().list === 'Upcoming' || !this.ofStudies());
  readonly result = computed(() => this.load().value);
  readonly months = computed(() => readoutMonths(this.items()));
  readonly study = computed(() => canonicalStudy(this.state().filters.study ?? []));
  readonly usual = computed(() => usualStudies(this.state().following));
  readonly everyStudy = computed(() => studyParams([], this.usual()));
  /** The list says how far a study is and that its results are to come, except for the kinds of studies under way. */
  readonly without = computed(() =>
    STUDY_FILTERS.filter(
      ({ id, group }) =>
        group === 'Results' ||
        (group === 'Status' &&
          (!UNDER_WAY.includes(this.state().list) || id === 'Completed' || id === 'Stopped'))
    ).map((f) => f.id)
  );
  /** The study filters chosen beyond the usual choices, or null. */
  readonly studyLine = computed(() => (this.ofStudies() ? studyLine(this.study()) : null));
  readonly filterLine = computed(() =>
    describeReadoutFilters(this.state().filters, this.taxonomy().value?.structures ?? [])
  );
  readonly followsNothing = computed(() => this.result()?.followCount === 0);
  /** A filter the store doesn't know (400 `explore-filter`, a structure or subject from an old link). */
  readonly filterRejected = computed(() => {
    const error = this.load().error;
    return error instanceof HttpErrorResponse && error.status === 400;
  });
  readonly recordOf = recordOf;
  readonly milestone = milestone;

  /** Query parameters for a change of window or following, keeping the filters. */
  params(change: { days?: number; following?: boolean }): Params {
    const days = change.days ?? this.state().days;
    const following = change.following ?? this.state().following;
    return {
      within: days === DEFAULT_CALENDAR_DAYS ? null : days,
      following: following ? 1 : null,
    };
  }

  /** The page's own parameters without the filters from a link, for "Clear filters". */
  unfiltered(): Params {
    return {
      list: this.list().param,
      within: this.state().days === DEFAULT_CALENDAR_DAYS ? null : this.state().days,
      following: this.state().following ? 1 : null,
    };
  }

  loadMore(): void {
    this.pages.loadMore();
  }

  day(value: string): string {
    return formatDay(value) ?? value;
  }

  full(value: string): string {
    return fullDate(value);
  }

  relative(value: string): string | null {
    return relativeDay(value);
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

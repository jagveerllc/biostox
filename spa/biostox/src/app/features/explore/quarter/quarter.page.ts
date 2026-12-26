import {
  Component,
  type ElementRef,
  computed,
  inject,
  linkedSignal,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, type Params, RouterLink } from '@angular/router';
import { RegionNumberPipe, formatNumber } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { APP_CONFIG } from '@/core/config';
import { ExploreApi } from '@/core/intelligence/explore.api';
import {
  DEVELOPMENT_KINDS,
  type ExploreFilters,
  type FundingAmount,
  NO_FILTERS,
  type QuarterListKind,
  type QuarterReview,
  type StudyFilter,
} from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { quarterLabel, quarterOn, readQuarter } from '@/core/intelligence/quarter';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { DownloadButtonComponent } from '@/shared/download-button.component';
import { formatDay } from '../development/development-text';
import { exploreQueryParams, readExploreUrl, topicParams } from '../explore-url';
import { compactUsd } from '../funding/usd';
import { studyLabel } from '../study-filters.component';
import { TopicFormComponent } from '../topic-form.component';
import { copyElement } from './copy-element';

/** How many quarters there are to choose from, the running one first. */
const SHOWN = 4;

const LISTS: Record<QuarterListKind, string> = {
  Approvals: 'FDA approvals',
  Results: 'Posted results',
  Completed: 'Reached their main completion date',
  Stopped: 'Stopped early',
  Phase3: 'New phase 3 studies',
};

/**
 * What changed for a topic in a quarter against the quarter before, `/w/:slug/quarter?q=lupus&since=2026q3`: the numbers and
 * the main records behind them, to copy into a slide. Without `since`, the quarter that runs now.
 */
@Component({
  selector: 'app-quarter-page',
  imports: [
    DownloadButtonComponent,
    LoadErrorComponent,
    RegionNumberPipe,
    RouterLink,
    TopicFormComponent,
  ],
  templateUrl: './quarter.page.html',
  styleUrls: ['../entity-page.css', './quarter.page.css'],
})
export class QuarterPage {
  private readonly api = inject(ExploreApi);
  protected readonly appName = inject(APP_CONFIG).app.name;
  private readonly workspaces = inject(WorkspaceService);
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  private readonly revision = signal(0);
  private readonly summary = viewChild<ElementRef<HTMLElement>>('summary');

  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  readonly quarter = computed(
    () => readQuarter(this.params().get('since')) ?? quarterOn(new Date())
  );
  readonly title = computed(() => quarterLabel(this.quarter()));
  readonly filters = computed<ExploreFilters>(() => {
    return { ...readExploreUrl(this.params()), kinds: [], since: this.quarter() };
  });
  readonly quarters = computed(() => {
    const recent = Array.from({ length: SHOWN }, (_, back) => quarterOn(new Date(), back));
    const chosen = this.quarter();
    return [...recent, ...(recent.includes(chosen) ? [] : [chosen])].map((id) => ({
      id,
      label: quarterLabel(id),
    }));
  });
  readonly all = computed(() => {
    const { q, since } = this.filters();
    return topicParams({ ...NO_FILTERS, q, since });
  });

  private readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.workspaces.access();
      const [slug, filters] = [this.slug(), this.filters()];
      return scope && slug
        ? { slug, filters, key: JSON.stringify([scope, filters, this.revision()]) }
        : null;
    }),
    (r) => this.api.quarter(r.slug, r.filters)
  );
  readonly status = computed(() => this.load().status);
  /** The last review stays, dimmed, while another choice loads. */
  readonly review = linkedSignal<QuarterReview | null, QuarterReview | null>({
    source: () => this.load().value,
    computation: (value, previous) => value ?? previous?.value ?? null,
  });
  readonly days = computed(() => {
    const review = this.review();
    return review
      ? Math.round((Date.parse(review.through) - Date.parse(review.from)) / 86_400_000) + 1
      : 0;
  });
  readonly rows = computed(() =>
    (this.review()?.counts ?? [])
      .filter((count) => !count.id.startsWith('Phase') || count.now || count.before)
      .map((count) => ({
        ...count,
        phase: count.id.startsWith('Phase'),
        change:
          count.before === null
            ? null
            : formatNumber(count.now - count.before, { signDisplay: 'exceptZero' }),
        explore: this.explore(count.id),
      }))
  );
  readonly dollars = computed(() => {
    const review = this.review();
    if (!review) return [];
    const { dollars, dollarsBefore } = review;
    return [
      { label: 'NIH, for one year of each award', now: dollars.nih, before: dollarsBefore.nih },
      { label: 'NSF, estimated for the whole award', now: dollars.nsf, before: dollarsBefore.nsf },
    ].filter((sum) => sum.now.usd !== null || sum.before.usd !== null);
  });
  /** The subjects and the listed company that every record names. */
  readonly names = computed(() => {
    const { company } = this.filters();
    return [...(company ? [company] : []), ...(this.review()?.subjects ?? [])];
  });
  /** Whether anything happened in either quarter. */
  readonly empty = computed(() => this.rows().every((row) => !row.now && !row.before));
  readonly lists = LISTS;
  readonly copied = signal<boolean | null>(null);
  readonly csv = () => this.api.exportQuarter(this.slug(), this.filters());

  /** What a count or a list counts, in Explore, where Explore can find it: by a kind or a phase. */
  explore(id: string): Params | null {
    const kind = DEVELOPMENT_KINDS.find((k) => k.id === (id === 'Approvals' ? 'Approval' : id))?.id;
    if (!kind && !id.startsWith('Phase')) return null;
    const filters = this.filters();
    return exploreQueryParams({
      ...filters,
      since: this.quarter(),
      kinds: [kind ?? 'ClinicalStudy'],
      study: kind ? filters.study : [...filters.study, id as StudyFilter],
      lens: 'network',
      item: null,
      sort: 'best',
      all: false,
    });
  }

  phases(phases: readonly StudyFilter[]): string {
    return phases.map(studyLabel).join(' and ');
  }

  usd(amount: FundingAmount): string {
    return amount.usd === null ? 'not given' : compactUsd(amount.usd);
  }

  day(value: string): string {
    return formatDay(value) ?? value;
  }

  async copy(): Promise<void> {
    const summary = this.summary()?.nativeElement;
    if (summary) this.copied.set(await copyElement(summary));
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

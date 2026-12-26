import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, type Params, RouterLink } from '@angular/router';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { ExploreApi } from '@/core/intelligence/explore.api';
import type {
  ExploreFilters,
  Funding,
  FundingAmount,
  FundingSort,
} from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { DownloadButtonComponent } from '@/shared/download-button.component';
import { formatDay } from '../development/development-text';
import { exploreQueryParams } from '../explore-url';
import { compactUsd } from './usd';

/** What puts an organization first, and how the URL (`rank`) says it. */
const RANKS: readonly { id: FundingSort; param: string | null; label: string }[] = [
  { id: 'Awards', param: null, label: 'Most awards' },
  { id: 'Nih', param: 'nih', label: 'NIH dollars' },
  { id: 'Nsf', param: 'nsf', label: 'NSF dollars' },
];

/** The rows shown before "Show all", and the most the page asks for. */
export const FUNDING_SHOWN = 10;
export const FUNDING_ROWS = 200;

/**
 * Who is funded for a topic: the research awards that the filters find as a table with a row for each organization, or
 * only their sum for one organization's own page. An award count opens its awards in Explore, a name its own page.
 */
@Component({
  selector: 'app-funding',
  imports: [DownloadButtonComponent, LoadErrorComponent, RegionNumberPipe, RouterLink],
  templateUrl: './funding.component.html',
  styleUrl: './funding.component.css',
  host: { '[class.empty]': 'empty()' },
})
export class FundingComponent {
  private readonly api = inject(ExploreApi);
  private readonly scope = inject(WorkspaceService).access;
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  private readonly revision = signal(0);

  readonly slug = input.required<string>();
  readonly filters = input.required<ExploreFilters>();
  /** Without the table: what one organization got. */
  readonly sumOnly = input(false);

  readonly ranks = RANKS;
  readonly rank = computed(
    () => RANKS.find((rank) => rank.param === this.params().get('rank')) ?? RANKS[0]
  );
  private readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const [slug, filters, sort] = [this.slug(), this.filters(), this.rank().id];
      const limit = this.sumOnly() ? 1 : FUNDING_ROWS;
      return scope
        ? {
            ...{ slug, filters, sort, limit },
            key: JSON.stringify([scope, filters, sort, limit, this.revision()]),
          }
        : null;
    }),
    (r) => this.api.funding(r.slug, r.filters, r.sort, r.limit)
  );
  readonly status = computed(() => this.load().status);
  /** The last table stays, dimmed, while another choice loads. */
  readonly funding = linkedSignal<Funding | null, Funding | null>({
    source: () => this.load().value,
    computation: (value, previous) => value ?? previous?.value ?? null,
  });
  /** Nothing to show yet, or no award at all: a page can hide its section then (the class `empty`). */
  readonly empty = computed(() => this.status() !== 'error' && !this.funding()?.awards);
  readonly all = linkedSignal({ source: this.filters, computation: () => false });
  readonly shown = computed(() => {
    const rows = this.funding()?.rows ?? [];
    return this.all() ? rows : rows.slice(0, FUNDING_SHOWN);
  });
  readonly sums = computed(() => {
    const funding = this.funding();
    return funding
      ? [
          { agency: 'NIH', means: 'for one year of each award', ...funding.nih },
          { agency: 'NSF', means: 'estimated for the whole of each award', ...funding.nsf },
        ].filter((sum) => sum.awards)
      : [];
  });
  /** Every organization, not only those the page has. */
  readonly csv = () => this.api.exportFunding(this.slug(), this.filters(), this.rank().id);

  /** The awards, or one organization's, in Explore. */
  awards(organization?: string): Params {
    return exploreQueryParams({
      ...this.filters(),
      ...(organization ? { subject: organization } : {}),
      kinds: ['ResearchAward'],
      lens: 'network',
      item: null,
      sort: 'best',
      all: false,
    });
  }

  usd(amount: FundingAmount): string {
    return amount.usd === null ? 'not given' : compactUsd(amount.usd);
  }

  /** How many of the awards the dollars leave out. */
  partial(amount: FundingAmount): string | null {
    return amount.usd !== null && amount.reported < amount.awards
      ? `${amount.reported} of ${amount.awards} give an amount`
      : null;
  }

  day(value: string): string {
    return formatDay(value) ?? value;
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

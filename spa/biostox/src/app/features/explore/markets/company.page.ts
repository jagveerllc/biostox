import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { APP_CONFIG } from '@/core/config';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { DEVELOPMENT_KINDS } from '@/core/intelligence/explore.types';
import { PageTitle } from '@jagveerllc/platform/shell';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { AskLauncherComponent } from '../../assistant/ask-launcher.component';
import { FollowButtonComponent } from '../../follows/follow-button.component';
import {
  changeParts,
  kindLabel,
  formatDay,
  fullDate,
  safeUrl,
} from '../development/development-text';
import { formatAsOf, formatPercent, formatPrice } from './market-format';
import { MarketPriceChartComponent } from './market-price-chart.component';
import { CompanyFactsApi } from './company-facts.api';
import { CompanyFactsComponent } from './company-facts.component';
import { LandscapeComponent } from '../subject/landscape.component';
import { IexCreditComponent } from './iex-credit.component';
import { MarketsApi } from './markets.api';
import { FdaDateRowComponent } from './fda-date-row.component';
import { milestone, soonestFirst, stageGroups } from './pipeline-text';
import { StudyRowComponent } from './study-row.component';
import { RegionNumberPipe, formatDate } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { isNotFound } from '@jagveerllc/platform/http';

/** The studies a stage shows before "Show all". */
export const STAGE_SHOWN = 8;

/**
 * A company's own page, `/w/:slug/c/:symbol`: its listing and (with market data) its quote and closes, how many of
 * its records are of each kind, the active studies and the FDA's dates due within a year, what it tests in which phase,
 * its clinical studies by stage and the latest changes to its records. Everything links into Explore or to the records' own pages.
 */
@Component({
  selector: 'app-company-page',
  imports: [
    LoadErrorComponent,
    RegionNumberPipe,
    RouterLink,
    FdaDateRowComponent,
    StudyRowComponent,
    LandscapeComponent,
    AskLauncherComponent,
    FollowButtonComponent,
    MarketPriceChartComponent,
    CompanyFactsComponent,
    IexCreditComponent,
  ],
  templateUrl: './company.page.html',
  styleUrls: ['../entity-page.css', './company.page.css'],
})
export class CompanyPage {
  readonly symbol = toSignal(
    inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('symbol') ?? '')),
    { initialValue: '' }
  );
  private readonly api = inject(MarketsApi);
  private readonly workspaces = inject(WorkspaceService);
  readonly marketData = inject(APP_CONFIG).settings.marketData;
  private readonly revision = signal(0);
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  private readonly scope = inject(WorkspaceService).access;
  private readonly request = keyedRequest(() => {
    const scope = this.scope();
    const symbol = this.symbol();
    return scope && symbol
      ? { slug: this.slug(), symbol, key: JSON.stringify([scope, symbol, this.revision()]) }
      : null;
  });
  private readonly factsApi = inject(CompanyFactsApi);
  readonly fundamentals = keyedLoad(this.request, (r) => this.factsApi.get(r.slug, r.symbol));
  readonly periods = [1, 3, 6] as const;
  readonly period = signal<1 | 3 | 6>(6);
  readonly showEvents = signal(true);
  readonly detail = keyedLoad(this.request, (r) => this.api.detail(r.slug, r.symbol, '6M'));
  readonly pipelineLoad = keyedLoad(this.request, (r) => this.api.pipeline(r.slug, r.symbol));

  readonly issuer = computed(() => this.detail().value?.issuer ?? null);
  /** The price when no provider gives a quote. */
  readonly lastClose = computed(() => this.detail().value?.bars?.at(-1) ?? null);
  readonly pipeline = computed(() => this.pipelineLoad().value);
  readonly status = computed(() => {
    const [detail, pipeline] = [this.detail().status, this.pipelineLoad().status];
    if (detail === 'error' || pipeline === 'error') return 'error';
    return detail === 'ready' && pipeline === 'ready' ? 'ready' : 'loading';
  });
  readonly notFound = computed(() =>
    [this.detail().error, this.pipelineLoad().error].some(isNotFound)
  );
  readonly kinds = computed(() =>
    (this.pipeline()?.kinds ?? []).map((k) => ({
      ...k,
      label: (k.count === 1
        ? kindLabel(k.kind)
        : (DEVELOPMENT_KINDS.find((d) => d.id === k.kind)?.label ?? k.kind)
      ).toLowerCase(),
    }))
  );
  /** What is due within a year, soonest first. */
  readonly ahead = computed(() => {
    const { upcoming = [], fdaDates = [] } = this.pipeline() ?? {};
    return soonestFirst([...upcoming, ...fdaDates]).map((record) => ({
      id: record.id,
      due: milestone(record),
      ...('due' in record ? { study: null, fdaDate: record } : { study: record, fdaDate: null }),
    }));
  });
  readonly groups = computed(() => stageGroups(this.pipeline()?.studies ?? []));
  /** The largest stage, for the bars' widths. */
  readonly largest = computed(() => Math.max(1, ...this.groups().map((g) => g.studies.length)));
  /** Stages showing every study. */
  readonly expanded = signal<ReadonlySet<string>>(new Set());
  readonly shown = STAGE_SHOWN;
  readonly sourceUrl = computed(() => safeUrl(this.issuer()?.identitySourceUrl));

  readonly changeParts = changeParts;
  readonly price = formatPrice;
  readonly percent = formatPercent;
  readonly asOf = formatAsOf;
  readonly tradingDay = formatDate;

  constructor() {
    const title = inject(PageTitle);
    effect(() => {
      const issuer = this.issuer();
      if (issuer) title.set(`${issuer.symbol} · ${issuer.name}`);
      else if (this.notFound()) title.set('Company not found');
    });
  }

  day(value: string | null): string {
    return value ? (formatDay(value) ?? value) : '';
  }

  full(value: string): string {
    return fullDate(value);
  }

  toggle(stage: string): void {
    this.expanded.update((set) => {
      const next = new Set(set);
      if (!next.delete(stage)) next.add(stage);
      return next;
    });
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

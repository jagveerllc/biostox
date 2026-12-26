import { Component, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { isNotFound } from '@jagveerllc/platform/http';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { PageTitle } from '@jagveerllc/platform/shell';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { map } from 'rxjs';
import { APP_CONFIG } from '@/core/config';
import { ExploreApi } from '@/core/intelligence/explore.api';
import {
  DEVELOPMENT_KINDS,
  type LandscapeRows,
  NO_FILTERS,
  SUBJECT_KINDS,
  type SubjectKind,
} from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { AskLauncherComponent } from '../../assistant/ask-launcher.component';
import { FollowButtonComponent } from '../../follows/follow-button.component';
import { formatDay, fullDate, kindLabel, safeUrl } from '../development/development-text';
import { IndicationsComponent } from '../indications.component';
import { FundingComponent } from '../funding/funding.component';
import { shortDetail } from '../markets/company-facts.api';
import { COMPANY_DRUG_TRIALS, MarketsApi } from '../markets/markets.api';
import { milestone } from '../markets/pipeline-text';
import { TrialsWithResultsComponent } from '../results/trials-with-results.component';
import { StudyRowComponent } from '../markets/study-row.component';
import { LandscapeComponent } from './landscape.component';

/** The other names the page lists, the labels and expiry dates before "Show all", the studies due next and the newest records. */
const NAMES_SHOWN = 12;
const LABELS_SHOWN = 2;
const EXPIRIES_SHOWN = 5;
const DUE_SHOWN = 5;
const NEWEST_SHOWN = 8;

/** What a subject's studies are counted by, the usual choice first, and what that table says. */
const LANDSCAPES: Readonly<Record<SubjectKind, { title: string; rows: readonly LandscapeRows[] }>> =
  {
    Condition: { title: 'Who is testing what', rows: ['Organization', 'Intervention'] },
    Intervention: { title: 'What it is tested for', rows: ['Condition', 'Organization'] },
    Organization: { title: 'What it is testing', rows: ['Intervention', 'Condition'] },
    Product: { title: 'What it is tested for', rows: ['Condition', 'Organization'] },
    Technology: { title: 'Who studies it', rows: ['Organization', 'Condition'] },
    Other: { title: 'Who studies it', rows: ['Organization', 'Condition'] },
  };

/**
 * The page of a drug, condition, organization or other subject, `/w/:slug/s/:id`: its names, its records by kind, what
 * an approved drug's label says it is for and which of its patents and exclusivities expire, who
 * studies what in which phase, its trials with posted results to compare, its studies due within a year, who gets
 * research awards for it and its newest records. Everything links into Explore or to other pages.
 */
@Component({
  selector: 'app-subject-page',
  imports: [
    AskLauncherComponent,
    FollowButtonComponent,
    FundingComponent,
    IndicationsComponent,
    LandscapeComponent,
    LoadErrorComponent,
    RegionNumberPipe,
    RouterLink,
    StudyRowComponent,
    TrialsWithResultsComponent,
  ],
  templateUrl: './subject.page.html',
  styleUrls: ['../entity-page.css', './subject.page.css'],
})
export class SubjectPage {
  private readonly api = inject(ExploreApi);
  protected readonly appName = inject(APP_CONFIG).app.name;
  private readonly markets = inject(MarketsApi);
  private readonly workspaces = inject(WorkspaceService);
  private readonly id = toSignal(
    inject(ActivatedRoute).paramMap.pipe(map((params) => params.get('id') ?? '')),
    { requireSync: true }
  );
  private readonly revision = signal(0);
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  private readonly scope = this.workspaces.access;

  readonly load = keyedLoad(
    this.request(() => this.id()),
    (r) => this.api.subject(r.slug, r.id)
  );
  readonly subject = computed(() => this.load().value);
  readonly notFound = computed(() => isNotFound(this.load().error));
  readonly kind = computed(() => SUBJECT_KINDS[this.subject()?.kind ?? 'Other']);
  readonly names = computed(() => {
    const names = this.subject()?.alsoCalled ?? [];
    return { shown: names.slice(0, NAMES_SHOWN).join(', '), more: names.length - NAMES_SHOWN };
  });
  readonly kinds = computed(() =>
    DEVELOPMENT_KINDS.flatMap(({ id, label }) => {
      const count = this.subject()?.kinds[id] ?? 0;
      return count
        ? [{ id, count, label: (count === 1 ? kindLabel(id) : label).toLowerCase() }]
        : [];
    })
  );
  readonly allLabels = linkedSignal({ source: this.subject, computation: () => false });
  readonly labels = computed(() => {
    const labels = this.subject()?.labels ?? [];
    return labels
      .slice(0, this.allLabels() ? undefined : LABELS_SHOWN)
      .map((label) => ({ ...label, url: safeUrl(label.url) }));
  });
  readonly allExpiries = linkedSignal({ source: this.subject, computation: () => false });
  readonly expiries = computed(() =>
    (this.subject()?.expiries?.items ?? []).slice(
      0,
      this.allExpiries() ? undefined : EXPIRIES_SHOWN
    )
  );
  readonly shortDetail = shortDetail;
  readonly landscape = computed(() => LANDSCAPES[this.subject()?.kind ?? 'Other']);
  /** An organization's own studies all count, a hospital's too. Elsewhere the usual ones are companies' drug trials. */
  readonly usual = computed(() =>
    this.subject()?.kind === 'Organization' ? [] : COMPANY_DRUG_TRIALS
  );

  /** An organization's own awards. They name no drug or condition, so theirs are found by the name. */
  readonly awards = computed(() => {
    const { id = '', kind, label = '' } = this.subject() ?? {};
    return { ...NO_FILTERS, ...(kind === 'Organization' ? { subject: id } : { q: label }) };
  });

  /** Its studies due next, and its newest records. */
  private readonly known = this.request(() => this.subject()?.id ?? '');
  private readonly calendar = keyedLoad(this.known, (r) =>
    this.markets.readouts(
      r.slug,
      { subject: r.id, study: this.usual() },
      { days: 365, limit: DUE_SHOWN }
    )
  );
  readonly due = computed(() =>
    (this.calendar().value?.items ?? []).flatMap(({ study }) =>
      study ? [{ study, due: milestone(study) }] : []
    )
  );
  readonly dueTotal = computed(() => this.calendar().value?.total ?? 0);
  readonly newest = keyedLoad(this.known, (r) =>
    this.api.query(r.slug, { ...NO_FILTERS, subject: r.id }, {}, null, NEWEST_SHOWN)
  );
  readonly withResults = computed(() => this.newest().value?.facets?.study.ResultsPosted ?? 0);
  readonly kindLabel = kindLabel;

  constructor() {
    const title = inject(PageTitle);
    effect(() => {
      const subject = this.subject();
      if (subject) title.set(subject.label);
      else if (this.notFound()) title.set('Not found');
    });
  }

  day(value: string): string {
    return formatDay(value) ?? value;
  }

  full(value: string): string {
    return fullDate(value);
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }

  private request(of: () => string) {
    return keyedRequest(() => {
      const scope = this.scope();
      const id = of();
      return scope && id
        ? { slug: this.slug(), id, key: JSON.stringify([scope, id, this.revision()]) }
        : null;
    });
  }
}

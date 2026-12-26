import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, type Params, RouterLink } from '@angular/router';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { ExploreApi } from '@/core/intelligence/explore.api';
import {
  type ExploreFilters,
  type Landscape,
  type LandscapeRows,
  NO_FILTERS,
  STUDY_FILTERS,
  type StudyFilter,
  type StudyPhase,
} from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { DownloadButtonComponent } from '@/shared/download-button.component';
import { exploreQueryParams } from '../explore-url';
import { StudyScopeComponent, readStudy, studyLine, studyParams } from '../study-scope.component';

const PHASES = STUDY_FILTERS.filter((f) => f.group === 'Phase') as readonly {
  id: StudyPhase;
  label: string;
}[];
const PHASE_IDS: readonly StudyFilter[] = PHASES.map((p) => p.id);

/** What the rows can be, and how the URL (`by`) and the page say it. */
const ROWS: readonly { id: LandscapeRows; param: string; label: string; one: string }[] = [
  { id: 'Organization', param: 'organizations', label: 'Organizations', one: 'organization' },
  { id: 'Intervention', param: 'treatments', label: 'Treatments', one: 'treatment' },
  { id: 'Condition', param: 'conditions', label: 'Conditions', one: 'condition' },
];

/** The rows shown before "Show all", and the most the page asks for. */
export const LANDSCAPE_SHOWN = 15;
export const LANDSCAPE_ROWS = 200;

/** The darkest shade of a cell, in percent of the accent: its number stays readable on it. */
const DARKEST = 34;

/**
 * Who studies what, and how far along: the clinical studies of a subject or a company as a table with a row for each
 * organization, treatment or condition they name and a column for each phase. A cell opens its studies in Explore, a
 * row its subject's own page.
 */
@Component({
  selector: 'app-landscape',
  imports: [
    DownloadButtonComponent,
    LoadErrorComponent,
    RegionNumberPipe,
    RouterLink,
    StudyScopeComponent,
  ],
  templateUrl: './landscape.component.html',
  styleUrl: './landscape.component.css',
})
export class LandscapeComponent {
  private readonly api = inject(ExploreApi);
  private readonly scope = inject(WorkspaceService).access;
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  private readonly revision = signal(0);

  readonly slug = input.required<string>();
  /** Whose studies: the subject or the company they all name. */
  readonly of = input.required<Partial<Pick<ExploreFilters, 'subject' | 'company'>>>();
  readonly name = input.required<string>();
  /** What the rows can be, the usual choice first. */
  readonly choices = input.required<readonly LandscapeRows[]>();
  /** The studies counted unless the URL says otherwise. */
  readonly usual = input.required<readonly StudyFilter[]>();

  readonly phases = PHASES;
  readonly phaseIds = PHASE_IDS;
  readonly study = computed(() =>
    readStudy(this.params(), this.usual()).filter((id) => !PHASE_IDS.includes(id))
  );
  readonly studyLine = computed(() => studyLine(this.study()));
  readonly everyStudy = computed(() => studyParams([], this.usual()));
  readonly rows = computed(() => {
    const choices = this.choices();
    const asked = ROWS.find((r) => r.param === this.params().get('by'));
    return asked && choices.includes(asked.id) ? asked : ROWS.find((r) => r.id === choices[0])!;
  });
  readonly tabs = computed(() =>
    this.choices().map((id, i) => {
      const { param, label } = ROWS.find((r) => r.id === id)!;
      return { id, label, params: { by: i ? param : null } };
    })
  );
  private readonly filters = computed<ExploreFilters>(() => ({
    ...NO_FILTERS,
    ...this.of(),
    study: this.study(),
  }));

  private readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const [slug, filters, rows] = [this.slug(), this.filters(), this.rows().id];
      return scope
        ? { slug, filters, rows, key: JSON.stringify([scope, filters, rows, this.revision()]) }
        : null;
    }),
    (r) => this.api.landscape(r.slug, r.filters, r.rows, LANDSCAPE_ROWS)
  );
  readonly status = computed(() => this.load().status);
  /** The last table stays, dimmed, while another choice loads. */
  readonly landscape = linkedSignal<Landscape | null, Landscape | null>({
    source: () => this.load().value,
    computation: (value, previous) => value ?? previous?.value ?? null,
  });
  readonly all = linkedSignal({ source: this.rows, computation: () => false });
  readonly shown = computed(() => {
    const rows = this.landscape()?.rows ?? [];
    return this.all() ? rows : rows.slice(0, LANDSCAPE_SHOWN);
  });
  /** Company drug trials all have a phase: no empty column then. */
  readonly noPhase = computed(() => this.shown().some((row) => row.noPhase));
  private readonly largest = computed(() =>
    Math.max(
      1,
      ...this.shown().flatMap((row) => PHASE_IDS.map((id) => row.phases[id as StudyPhase]))
    )
  );
  /** Every row, not only those the page has. */
  readonly csv = () => this.api.exportLandscape(this.slug(), this.filters(), this.rows().id);

  /** A shade by the number of studies. By its root, so that a few studies still tell from none beside hundreds. */
  shade(count: number): string {
    return `${Math.round(Math.sqrt(count / this.largest()) * DARKEST)}%`;
  }

  /** The studies of a row, or of a cell with its phase, in Explore. */
  studies(id: string, phase?: StudyPhase): Params {
    const study = phase ? [phase, ...this.study()] : this.study();
    return exploreQueryParams({
      ...this.filters(),
      ...(this.of().subject ? { with: id } : { subject: id }),
      study,
      kinds: study.length ? [] : ['ClinicalStudy'],
      lens: 'network',
      item: null,
      sort: 'best',
      all: false,
    });
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

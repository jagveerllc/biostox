import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { isNotFound } from '@jagveerllc/platform/http';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { catchError, forkJoin, map, of, throwError } from 'rxjs';
import { APP_CONFIG } from '@/core/config';
import { ExploreApi } from '@/core/intelligence/explore.api';
import type { ExploreDevelopment } from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { factLabel, factRows } from '../development/development-text';
import { TrialResultsComponent } from '../results/trial-results.component';
import { postedResults, registryResultsUrl } from '../results/trial-results';
import { MAX_COMPARED, comparedIds, studyId } from './compare-url';

/** The facts that the studies are compared by, in the order of the rows. */
const COMPARED_FACTS = [
  'phases',
  'status',
  'whyStopped',
  'enrollment',
  'sponsor',
  'conditions',
  'interventions',
  'arms',
  'allocation',
  'masking',
  'sex',
  'minimumAge',
  'maximumAge',
  'startDate',
  'primaryCompletionDate',
  'resultsFirstPostedDate',
];

/**
 * Two to four clinical studies side by side, `/w/:slug/compare?records=a,b`: who each was for, what it tested and the
 * results its sponsor posted. The studies are in the address, so the page can be shared.
 */
@Component({
  selector: 'app-compare-page',
  imports: [LoadErrorComponent, RouterLink, TrialResultsComponent],
  templateUrl: './compare.page.html',
  styleUrls: ['../entity-page.css', './compare.page.css'],
})
export class ComparePage {
  private readonly api = inject(ExploreApi);
  protected readonly appName = inject(APP_CONFIG).app.name;
  private readonly router = inject(Router);
  private readonly workspaces = inject(WorkspaceService);
  readonly ids = toSignal(
    inject(ActivatedRoute).queryParamMap.pipe(map((params) => comparedIds(params.get('records')))),
    { requireSync: true }
  );
  private readonly revision = signal(0);
  private readonly scope = this.workspaces.access;
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  readonly max = MAX_COMPARED;

  readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const ids = this.ids();
      return scope && ids.length
        ? { slug: this.slug(), ids, key: JSON.stringify([scope, ids, this.revision()]) }
        : null;
    }),
    (r) => forkJoin(r.ids.map((id) => this.study(r.slug, id)))
  );
  readonly studies = computed(() =>
    (this.load().value ?? [])
      .filter((item): item is ExploreDevelopment => item?.kind === 'ClinicalStudy')
      .map((item) => ({
        id: item.id,
        title: item.title,
        number: item.id.replace(/^ctg-/, '').toUpperCase(),
        facts: new Map(factRows(item.facts).map(({ key, value }) => [key, value])),
        results: postedResults(item),
        posted: item.facts?.['hasResults'] === true,
        registryUrl: registryResultsUrl(item),
        without: this.ids()
          .filter((id) => id !== item.id)
          .join(','),
      }))
  );
  /** The numbers in the address that aren't a study here. */
  readonly unknown = computed(() =>
    this.load().status === 'ready'
      ? this.ids()
          .filter((id) => !this.studies().some((study) => study.id === id))
          .map((id) => id.replace(/^ctg-/, '').toUpperCase())
      : []
  );
  readonly rows = computed(() =>
    [
      ...COMPARED_FACTS,
      // What a study without results is to measure; the results say it for the others.
      ...(this.studies().every(({ results }) => results) ? [] : ['primaryOutcomes']),
    ]
      .map((key) => ({
        key,
        label: factLabel(key),
        values: this.studies().map(({ facts }) => facts.get(key) ?? null),
      }))
      .filter(({ values }) => values.some((value) => value !== null))
  );
  readonly full = computed(() => this.ids().length >= MAX_COMPARED);
  readonly number = signal('');
  readonly rejected = signal<string | null>(null);

  constructor() {
    effect(() => {
      this.ids();
      this.number.set('');
      this.rejected.set(null);
    });
  }

  add(event: Event): void {
    event.preventDefault();
    const id = studyId(this.number());
    if (!id) this.rejected.set('Enter a number such as NCT01234567.');
    else if (this.ids().includes(id)) this.rejected.set('That trial is here already.');
    else
      void this.router.navigate(['/w', this.slug(), 'compare'], {
        queryParams: { records: [...this.ids(), id].join(',') },
      });
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }

  private study(slug: string, id: string) {
    return this.api
      .development(slug, id)
      .pipe(catchError((error) => (isNotFound(error) ? of(null) : throwError(() => error))));
  }
}

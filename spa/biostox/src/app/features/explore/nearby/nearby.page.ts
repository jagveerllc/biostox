import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { ExploreApi } from '@/core/intelligence/explore.api';
import {
  type ExploreFilters,
  type NearbyTrials,
  NO_FILTERS,
  type StudyPlace,
} from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { formatDay } from '../development/development-text';
import { readExploreUrl, topicParams } from '../explore-url';
import { studyLabel } from '../study-filters.component';
import { TopicFormComponent } from '../topic-form.component';
import { distance, whoCanJoin } from './nearby-text';

const DISTANCES = [25, 50, 100, 250];
const DEFAULT_WITHIN = 50;
/** As many as the API gives at once. */
const TAKE = 100;
/** How many show at first. */
const SHOWN = 20;

/**
 * The trials that recruit near a city, `/w/:slug/nearby?q=lupus&place=42.3601,-71.0589&within=50`, for people looking for one:
 * the nearest first, with who can join and the registry's page. The rest of the address is Explore's own filters.
 */
@Component({
  selector: 'app-nearby-page',
  imports: [LoadErrorComponent, RegionNumberPipe, RouterLink, TopicFormComponent],
  templateUrl: './nearby.page.html',
  styleUrls: ['../entity-page.css', './nearby.page.css'],
})
export class NearbyPage {
  private readonly api = inject(ExploreApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly workspaces = inject(WorkspaceService);
  private readonly params = toSignal(this.route.queryParamMap, { requireSync: true });
  private readonly revision = signal(0);

  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  /** The topic. The place is the page's own, and the rest of what narrows Explore doesn't apply. */
  readonly filters = computed<ExploreFilters>(() => {
    return { ...readExploreUrl(this.params()), kinds: [], since: NO_FILTERS.since, place: null };
  });
  readonly place = computed(() => readExploreUrl(this.params()).place);
  readonly within = computed(() => {
    const within = Number(this.params().get('within'));
    return DISTANCES.includes(within) ? within : DEFAULT_WITHIN;
  });
  readonly distances = DISTANCES.map((km) => ({ km, param: km === DEFAULT_WITHIN ? null : km }));
  readonly all = computed(() => ({
    ...topicParams({ ...NO_FILTERS, q: this.filters().q, place: this.place() }),
    within: this.params().get('within'),
  }));

  private readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.workspaces.access();
      const [slug, place, within] = [this.slug(), this.place(), this.within()];
      if (!scope || !slug || !place) return null;
      const filters = { ...this.filters(), place };
      return {
        slug,
        filters,
        within,
        key: JSON.stringify([scope, filters, within, this.revision()]),
      };
    }),
    (r) => this.api.nearby(r.slug, r.filters, r.within, TAKE)
  );
  readonly status = computed(() => this.load().status);
  /** The last list stays, dimmed, while another choice loads. */
  readonly found = linkedSignal<NearbyTrials | null, NearbyTrials | null>({
    source: () => (this.place() ? this.load().value : null),
    computation: (value, previous) => value ?? (this.place() ? (previous?.value ?? null) : null),
  });
  readonly every = linkedSignal({ source: this.found, computation: () => false });
  readonly shown = computed(() => {
    const items = this.found()?.items ?? [];
    return this.every() ? items : items.slice(0, SHOWN);
  });

  /** What is in the city field: the chosen place's name until another is typed. */
  readonly city = linkedSignal(() => (this.place() ? (this.found()?.place.label ?? '') : ''));
  /** What was asked for. Another press of Find asks again, also for the same city. */
  private readonly asked = signal<{ text: string; time: number } | null>(null);
  private readonly search = keyedLoad(
    keyedRequest(() => {
      const [slug, asked] = [this.slug(), this.asked()];
      return slug && asked ? { slug, text: asked.text, key: JSON.stringify([slug, asked]) } : null;
    }),
    (r) => this.api.studyPlaces(r.slug, r.text)
  );
  readonly choices = computed(() => this.search());

  readonly distance = distance;
  readonly whoCanJoin = whoCanJoin;

  find(event: Event): void {
    event.preventDefault();
    const text = this.city().trim();
    this.asked.update((asked) => (text ? { text, time: (asked?.time ?? 0) + 1 } : null));
  }

  choose(place: StudyPlace): void {
    this.asked.set(null);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { place: place.key },
      queryParamsHandling: 'merge',
    });
  }

  phases(trial: NearbyTrials['items'][number]): string {
    return trial.phases.map(studyLabel).join(' and ');
  }

  day(value: string): string {
    return formatDay(value) ?? value;
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

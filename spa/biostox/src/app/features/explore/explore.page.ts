import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  viewChild,
} from '@angular/core';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { FollowService } from '@/core/follows/follow.service';
import { ExploreState } from '@/core/intelligence/explore.state';
import { type DiscoveryLensId, LENSES } from '@/core/intelligence/explore.types';
import { ExploreCoverageComponent } from './coverage-note.component';
import { placeSites } from './discovery-geography';
import { ExploreFiltersComponent } from './explore-filters.component';
import { ExploreHeaderComponent } from './explore-header.component';
import { ExploreJourneysComponent } from './journeys/explore-journeys.component';
import { ExploreLayout } from './explore-layout';
import { ExploreMetrics } from './explore-metrics';
import { ExploreMetricsComponent } from './explore-metrics.component';
import { ExploreResultsComponent } from './explore-results.component';
import { ExploreView } from './explore-view';
import { AtlasGlobeComponent } from './globe/atlas-globe.component';
import { GlobePlacesComponent } from './globe/globe-places.component';
import { GlobeUnmappedComponent } from './globe/globe-unmapped.component';
import { LensPickerComponent } from './lens-picker.component';
import { LensStatusComponent } from './lens-status.component';
import { DiscoveryMarketsComponent } from './markets/discovery-markets.component';
import { ModelLensComponent } from './model/model-lens.component';
import { MODEL_LENSES } from './model/model-lenses';
import type { ModelLensId } from './model/model.types';
import { DiscoveryNetworkComponent } from './network/discovery-network.component';

/** Explore: one result set across every lens, filtered, counted and paged by the server. */
@Component({
  selector: 'app-explore-page',
  imports: [
    AtlasGlobeComponent,
    DiscoveryMarketsComponent,
    DiscoveryNetworkComponent,
    ExploreCoverageComponent,
    ExploreFiltersComponent,
    ExploreHeaderComponent,
    ExploreJourneysComponent,
    ExploreMetricsComponent,
    ExploreResultsComponent,
    GlobePlacesComponent,
    GlobeUnmappedComponent,
    LensPickerComponent,
    LensStatusComponent,
    ModelLensComponent,
    RegionNumberPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ExploreState, ExploreLayout, ExploreView, ExploreMetrics],
  host: { '(document:keydown.escape)': 'onEscape($event)' },
  templateUrl: './explore.page.html',
  styleUrl: './explore.page.css',
})
export class ExplorePage {
  readonly data = inject(ExploreState);
  readonly layout = inject(ExploreLayout);
  readonly view = inject(ExploreView);
  protected readonly metrics = inject(ExploreMetrics);
  private readonly follows = inject(FollowService);
  private readonly visualWorkspace = viewChild<ElementRef<HTMLElement>>('visualWorkspace');

  protected readonly lenses = LENSES;
  protected readonly lensAccent: Record<DiscoveryLensId, string> = {
    markets: '#50e5bc',
    network: '#82d4ee',
    globe: '#6ee3ff',
    body: '#39e1cc',
    cell: '#aeafff',
    ecosystem: '#a5dc74',
    bioprocess: '#55e4bd',
    industry: '#ffc181',
    consumer: '#ffb49c',
    laboratory: '#83d7f9',
  };
  /** The open lens if it is a model. A list, so that each model gets a component of its own. */
  protected readonly model = computed(() =>
    [this.data.lens()].filter((lens): lens is ModelLensId => lens in MODEL_LENSES)
  );
  protected readonly followingCompanies = computed(() =>
    this.follows
      .follows()
      .filter((f) => f.kind === 'company')
      .map((f) => f.targetId)
  );
  readonly sites = computed(() =>
    placeSites(this.data.places()?.cells ?? [], this.data.currentFilters().domains)
  );

  constructor() {
    effect(() => {
      if (this.data.lens() === 'markets') this.follows.ensureLoaded();
    });
    // Another lens, or another set of subjects, starts at its top.
    effect(() => {
      if (this.data.lens() === 'network') this.data.currentFilters();
      const workspace = this.visualWorkspace();
      if (workspace) workspace.nativeElement.scrollTop = 0;
    });
  }

  protected onEscape(event: Event): void {
    const dialog =
      event.target instanceof Element && event.target.closest('[role="dialog"],dialog');
    if (!event.defaultPrevented && !dialog) this.layout.back();
  }
}

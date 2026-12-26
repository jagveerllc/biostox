import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ATLAS_DOMAINS } from '@/core/intelligence/atlas.types';
import { ExploreState } from '@/core/intelligence/explore.state';
import { DEVELOPMENT_KINDS, WINDOWS, windowLabel } from '@/core/intelligence/explore.types';
import { quarterLabel, readQuarter } from '@/core/intelligence/quarter';
import { FollowButtonComponent } from '../follows/follow-button.component';
import { savedViewQuery } from '../follows/saved-view-url';
import { ExploreViewActionsComponent } from '../follows/view-actions.component';
import { ExploreLayout } from './explore-layout';
import { ExploreView } from './explore-view';
import { StudyFiltersComponent, studyLabel } from './study-filters.component';

/** What narrows Explore's results: the chosen filters, the time window, and the panel with all the others. */
@Component({
  selector: 'app-explore-filters',
  imports: [ExploreViewActionsComponent, FollowButtonComponent, StudyFiltersComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[attr.data-panel]': 'layout.panel()',
    '[hidden]': 'layout.compact() ? layout.immersive() : !layout.visible().filters',
  },
  templateUrl: './explore-filters.component.html',
  styleUrl: './explore-filters.component.css',
})
export class ExploreFiltersComponent {
  protected readonly data = inject(ExploreState);
  protected readonly layout = inject(ExploreLayout);
  protected readonly view = inject(ExploreView);
  protected readonly domains = ATLAS_DOMAINS;
  protected readonly kinds = DEVELOPMENT_KINDS;
  /** Widest first, and the quarter that a link opened. */
  protected readonly windows = computed(() => {
    const quarter = readQuarter(this.data.currentFilters().since);
    return [
      ...[...WINDOWS].reverse(),
      ...(quarter ? [{ id: quarter, label: quarterLabel(quarter) }] : []),
    ];
  });
  protected readonly studyLabel = studyLabel;
  private readonly expanded = signal(false);
  protected readonly open = computed(() =>
    this.layout.compact() ? this.layout.panel() === 'filters' : this.expanded()
  );
  protected readonly sinceLabel = computed(() => windowLabel(this.data.currentFilters().since));
  protected readonly activeDomains = computed(() =>
    this.domains.filter((domain) => this.data.currentFilters().domains.includes(domain.id))
  );
  protected readonly activeKinds = computed(() =>
    this.kinds.filter((kind) => this.data.currentFilters().kinds.includes(kind.id))
  );
  /** How many of the panel's filters are chosen. */
  protected readonly chosen = computed(() => {
    const { domains, kinds, study } = this.data.currentFilters();
    return domains.length + kinds.length + study.length;
  });
  /** What Save view stores: the view as the URL records it, without the open item. */
  protected readonly savedQuery = computed(() => savedViewQuery(this.view.url()));

  protected toggle(): void {
    this.expanded.update((expanded) => !expanded);
  }
}

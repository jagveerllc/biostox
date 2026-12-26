import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ExploreState } from '@/core/intelligence/explore.state';
import { exploreAskContext } from '../assistant/ask-context';
import { AskLauncherComponent } from '../assistant/ask-launcher.component';
import { ExploreLayout } from './explore-layout';
import { ExploreView } from './explore-view';
import { freshnessLine } from './freshness';
import { LENS_PATHS } from './lens-picker.component';
import { MODEL_LENSES } from './model/model-lenses';
import { SourcesDrawerComponent } from './sources/sources-drawer.component';

/** Explore's title, search, Ask and panel switches. On a phone, a bar that opens them one at a time. */
@Component({
  selector: 'app-explore-header',
  imports: [FormsModule, AskLauncherComponent, SourcesDrawerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[attr.data-panel]': 'layout.panel()',
    '[class.immersive]': 'layout.immersive()',
    '[class.hide-search]': '!layout.compact() && !layout.visible().filters',
  },
  templateUrl: './explore-header.component.html',
  styleUrls: ['./explore-header.component.css', './explore-header.mobile.css'],
})
export class ExploreHeaderComponent {
  protected readonly data = inject(ExploreState);
  protected readonly layout = inject(ExploreLayout);
  protected readonly view = inject(ExploreView);
  protected readonly lensPaths = LENS_PATHS;
  protected readonly sourcesOpen = signal(false);
  protected readonly hasGuide = computed(() => this.data.lens() in MODEL_LENSES);
  protected readonly freshness = computed(() => {
    const freshness = this.data.freshness();
    return freshness ? freshnessLine(freshness) : null;
  });
  protected readonly askContext = computed(() =>
    exploreAskContext(this.data.currentFilters(), this.data.selectedItemId())
  );
  protected readonly askLabel = computed(() => {
    const title = this.view.itemTitle();
    return title
      ? `About: ${title}`
      : this.data.filtered()
        ? `Using this view · ${this.view.heading()}`
        : 'Using the filters on this page';
  });

  protected toggleJourneys(): void {
    this.layout.panel.set(null);
    if (this.view.journeysOpen()) this.view.finishJourney(true);
    else this.view.journeysOpen.set(true);
  }
}

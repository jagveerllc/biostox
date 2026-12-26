import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  type ExploreFilters,
  NO_FILTERS,
  WINDOWS,
  windowLabel,
} from '@/core/intelligence/explore.types';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { readExploreUrl } from '../explore-url';
import { TopicFormComponent } from '../topic-form.component';
import { fundingParams } from './funding-url';
import { FundingComponent } from './funding.component';

/**
 * Who is funded for a topic, `/w/:slug/funding?q=lupus`: the research awards by organization. It takes Explore's own
 * filters from the address, so a search there continues here.
 */
@Component({
  selector: 'app-funding-page',
  imports: [FundingComponent, RouterLink, TopicFormComponent],
  templateUrl: './funding.page.html',
  styleUrls: ['../entity-page.css', './funding.page.css'],
})
export class FundingPage {
  private readonly workspaces = inject(WorkspaceService);
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  readonly filters = computed<ExploreFilters>(() => {
    return { ...readExploreUrl(this.params()), kinds: [], study: [] };
  });
  /** The time windows, and the quarter that a link opened. */
  readonly windows = computed(() => {
    const { since } = this.filters();
    const ids = WINDOWS.map((window) => window.id);
    return [...ids, ...(ids.includes(since) ? [] : [since])].map((id) => ({
      id,
      label: windowLabel(id),
      param: id === NO_FILTERS.since ? null : id,
    }));
  });
  readonly all = computed(() => {
    const { q, since } = this.filters();
    return fundingParams({ ...NO_FILTERS, q, since });
  });
}

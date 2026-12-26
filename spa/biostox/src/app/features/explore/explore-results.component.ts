import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  untracked,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { ExploreState } from '@/core/intelligence/explore.state';
import { type ExploreQueryResult, NO_FILTERS } from '@/core/intelligence/explore.types';
import { readQuarter } from '@/core/intelligence/quarter';
import { DevelopmentDetailComponent } from './development/development-detail.component';
import { kindLabel } from './development/development-text';
import { topicParams } from './explore-url';
import { fundingParams } from './funding/funding-url';
import { DownloadButtonComponent } from '@/shared/download-button.component';
import { ExploreLayout } from './explore-layout';
import { ExploreView } from './explore-view';
import { ExploreResultListComponent } from './result-list.component';

/** The most rows one CSV holds (the API's limit). */
const EXPORT_MAX_ROWS = 5000;

/** Beside the lens: the results, or the record that is open. */
@Component({
  selector: 'aside[appExploreResults]',
  imports: [
    DownloadButtonComponent,
    DevelopmentDetailComponent,
    ExploreResultListComponent,
    LoadErrorComponent,
    RegionNumberPipe,
    RouterLink,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { id: 'discovery-results', tabindex: '-1', 'aria-label': 'Developments and evidence' },
  templateUrl: './explore-results.component.html',
  styleUrl: './explore-results.component.css',
})
export class ExploreResultsComponent {
  private readonly api = inject(ExploreApi);
  protected readonly data = inject(ExploreState);
  protected readonly layout = inject(ExploreLayout);
  protected readonly view = inject(ExploreView);
  protected readonly kindLabel = kindLabel;
  protected readonly orders = [
    { id: 'best', label: 'Best match' },
    { id: 'newest', label: 'Newest' },
  ] as const;
  protected readonly maxRows = EXPORT_MAX_ROWS;
  /** The listed results as CSV, newest first. */
  protected readonly csv = () =>
    this.api.exportCsv(
      this.data.slug()!,
      this.data.currentFilters(),
      this.data.listLens() ?? undefined
    );
  /** The address of the page that adds the listed awards up by organization, when only awards are listed. */
  protected readonly funding = computed(() => {
    const filters = this.data.currentFilters();
    return filters.kinds.join() === 'ResearchAward' ? fundingParams(filters) : null;
  });
  /** The address of the page about what changed for these filters in a quarter: the listed one, else the running one. */
  protected readonly quarter = computed(() => {
    const filters = this.data.currentFilters();
    return topicParams({ ...filters, since: readQuarter(filters.since) ?? NO_FILTERS.since });
  });
  /** "Pembrolizumab and Lung Cancer". */
  protected namesText(names: string[]): string {
    return new Intl.ListFormat('en', { type: 'conjunction' }).format(names);
  }
  /** What narrows the results in this lens, or how they were matched. */
  protected readonly note = computed(() => {
    if (!this.view.placed()) return '';
    const filters = this.data.currentFilters();
    switch (this.data.lens()) {
      case 'network':
        return filters.subject
          ? `Developments naming ${filters.with ? 'both' : 'this subject'}. Select one to read the source evidence.`
          : 'Choose a subject to find its developments and shared connections.';
      case 'markets':
        return filters.company
          ? 'Developments linked to this company. Select one to read the source evidence.'
          : 'Choose a company to narrow these results.';
      case 'globe':
        return filters.place
          ? 'Developments at this place. Select one to read the source evidence.'
          : 'Choose a place on the globe to narrow these results.';
      default:
        return this.data.queryStructure()
          ? 'Matched through source-supported associations.'
          : 'Choose a structure in the atlas to narrow these results.';
    }
  });

  private readonly panel = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);
  private readonly list = viewChild(ExploreResultListComponent);
  /** Where the open record's card was, to come back to. */
  private origin: {
    id: string;
    result: ExploreQueryResult;
    top: number;
    scrollTop: number;
    width: number;
  } | null = null;

  constructor() {
    // Runs before the list gives way to the record, so the card is still where the person left it.
    effect(() => {
      const result = this.data.result();
      const item = this.data.selectedItemId();
      // Another first page, also of another workspace, has other cards.
      if (this.origin?.result !== result) this.origin = null;
      if (item) untracked(() => this.remember(item, result));
      if (item || !this.origin) this.panel.scrollTop = 0;
      else if (this.view.returning() === null && (!this.layout.compact() || this.layout.reading()))
        this.comeBack();
    });
  }

  private remember(id: string, result: ExploreQueryResult | null): void {
    const card = this.list()?.buttonFor(id);
    if (!card || !result) return;
    this.origin = {
      id,
      result,
      top: card.getBoundingClientRect().top,
      scrollTop: this.panel.scrollTop,
      width: window.innerWidth,
    };
  }

  private comeBack(): void {
    const origin = this.origin!;
    afterNextRender(
      () => {
        if (origin !== this.origin || this.data.selectedItemId()) return;
        this.origin = null;
        const card = this.list()?.buttonFor(origin.id);
        if (!card) return;
        card.focus({ preventScroll: true });
        if (window.innerWidth !== origin.width) {
          card.scrollIntoView?.({ block: 'center' });
          return;
        }
        // A desktop list can scroll independently of the document. Phones scroll just the page.
        this.panel.scrollTop = origin.scrollTop;
        const offset = card.getBoundingClientRect().top - origin.top;
        if (Math.abs(offset) >= 1) window.scrollBy(0, offset);
      },
      { injector: this.injector }
    );
  }
}

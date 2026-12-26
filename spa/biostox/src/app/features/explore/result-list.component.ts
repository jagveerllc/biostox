import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  output,
  viewChildren,
} from '@angular/core';
import { ExploreState } from '@/core/intelligence/explore.state';
import type { ExploreCard } from '@/core/intelligence/explore.types';
import { kindLabel, withoutCaveats } from './development/development-text';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

/** Explore's result cards with Show more, under the results heading. */
@Component({
  selector: 'app-explore-result-list',
  imports: [RegionNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ul class="result-list">
      @for (item of data.items(); track item.id; let i = $index) {
        <!-- The card is one target, but its button holds only the title: a control is named by its
             visible text (WCAG 2.5.3), and the rest of the card describes it. -->
        <li class="result-card" [attr.data-kind]="item.kind" data-testid="discovery-result">
          <span class="result-date" aria-hidden="true"
            >{{ item.date }}<span>{{ item.publisher }}</span></span
          ><strong
            ><button
              type="button"
              class="result-open"
              #openButton
              [attr.aria-describedby]="'result-' + i + '-about result-' + i + '-summary'"
              (click)="opened.emit(item)"
            >
              {{ item.title }}
            </button></strong
          ><span class="match-reason" [id]="'result-' + i + '-summary'">{{
            withoutCaveats(item.summary)
          }}</span
          ><span class="result-footer" aria-hidden="true"
            ><b>{{ kindLabel(item.kind) }}</b
            ><span>Read evidence →</span></span
          ><span class="sr-only" [id]="'result-' + i + '-about'"
            >{{ kindLabel(item.kind) }}, {{ item.date }}, {{ item.publisher }}.</span
          >
        </li>
      }
    </ul>
    @if (data.items().length) {
      <div class="more">
        <p role="status">
          Showing {{ data.items().length | regionNumber }} of
          {{ data.total() | regionNumber }}
        </p>
        @if (data.hasMore()) {
          <button
            type="button"
            data-testid="load-more"
            [disabled]="data.moreStatus() === 'loading'"
            (click)="data.loadMore()"
          >
            {{
              data.moreStatus() === 'loading'
                ? 'Loading…'
                : data.moreStatus() === 'error'
                  ? 'Couldn’t load more. Try again'
                  : 'Show more developments'
            }}
          </button>
        }
      </div>
    }
  `,
  styleUrl: './result-list.component.css',
})
export class ExploreResultListComponent {
  readonly data = inject(ExploreState);
  readonly opened = output<ExploreCard>();
  private readonly buttons = viewChildren<ElementRef<HTMLButtonElement>>('openButton');

  buttonFor(id: string): HTMLButtonElement | undefined {
    const index = this.data.items().findIndex((item) => item.id === id);
    return this.buttons()[index]?.nativeElement;
  }

  readonly kindLabel = kindLabel;
  readonly withoutCaveats = withoutCaveats;
}

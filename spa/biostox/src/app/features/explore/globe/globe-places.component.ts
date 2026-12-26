import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ExploreState } from '@/core/intelligence/explore.state';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

/** Under the Globe lens: the open area's places to filter by, else what the dots show. */
@Component({
  selector: 'app-globe-places',
  imports: [RegionNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (openCell(); as cell) {
      <div class="cell-places" role="group" aria-label="Places in this area">
        <p>
          <strong>{{ cell.label }}</strong> area ·
          @if (data.cellStatus() === 'loading') {
            <span role="status">loading places…</span>
          } @else if (data.cellStatus() === 'error') {
            <span role="alert">its places could not be loaded.</span>
          } @else {
            choose a place
          }
        </p>
        @if (data.cellStatus() === 'ready') {
          <ul class="bx-chips">
            @for (place of data.cellPlaces(); track place.key) {
              <li>
                <button
                  type="button"
                  [attr.aria-pressed]="data.currentFilters().place === place.key"
                  (click)="data.selectPlace(place.key)"
                >
                  {{ place.label }}<span>{{ place.count | regionNumber }}</span>
                </button>
              </li>
            }
          </ul>
        }
        <button
          type="button"
          class="close-cell"
          (click)="data.openCellKey.set(null)"
          aria-label="Close places"
        >
          ×
        </button>
      </div>
    } @else if (siteCount()) {
      <p class="view-note">
        <span class="sr-only md:not-sr-only">
          {{ data.places()?.located }} located
          {{ data.places()?.located === 1 ? 'development' : 'developments' }} at {{ siteCount() }}
          {{ siteCount() === 1 ? 'place' : 'places' }}.
        </span>
        Select a dot to see records for sites within about 10 km. Each record explains how the
        location was used and how precise it is.
      </p>
    }
  `,
  styleUrl: './globe-places.component.css',
})
export class GlobePlacesComponent {
  readonly data = inject(ExploreState);
  /** How many dots the globe shows. */
  readonly siteCount = input(0);
  readonly openCell = computed(
    () => this.data.places()?.cells.find((c) => c.key === this.data.openCellKey()) ?? null
  );
}

import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import type { CatalogSummary } from '@/core/catalogs/catalog.types';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

export interface CatalogFacet {
  id: string;
  label: string;
  count: number;
}

/** Catalogs' side panel: all catalogs, and the chosen catalog's tags with their counts. */
@Component({
  selector: 'app-catalog-filters',
  imports: [RegionNumberPipe],
  template: `
    <button
      type="button"
      class="all-catalogs"
      [attr.aria-pressed]="allSelected()"
      (click)="catalogChosen.emit(null)"
    >
      <span>All catalogs</span><span>{{ entries() | regionNumber }}</span>
    </button>
    <div class="filter-heading">
      <h2>Filter by tags</h2>
      @if (selectedTags().length) {
        @if (catalog(); as catalog) {
          <button type="button" class="text-button" (click)="catalogChosen.emit(catalog.id)">
            Reset tags
          </button>
        }
      }
    </div>
    @if (catalog(); as catalog) {
      <p class="filter-note">Within {{ catalog.name }}. Matches every selected tag.</p>
      <fieldset>
        <legend class="sr-only">{{ catalog.name }} tags</legend>
        @for (tag of facets(); track tag.id) {
          <label class="tag-option" [class.is-selected]="selectedTags().includes(tag.id)">
            <input
              type="checkbox"
              [checked]="selectedTags().includes(tag.id)"
              [attr.data-tag]="tag.id"
              (change)="tagToggled.emit(tag.id)"
            />
            <span>{{ tag.label }}</span><small>{{ tag.count | regionNumber }}</small>
          </label>
        } @empty {
          <p class="filter-note">No tags match this search.</p>
        }
      </fieldset>
    } @else {
      <p class="filter-note">
        Choose a catalog above to explore its specific applications and capabilities.
      </p>
      <div class="filter-example">
        <span aria-hidden="true">↳</span> Structure prediction<br />in ML models
      </div>
    }
  `,
  styleUrl: './catalog-filters.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatalogFiltersComponent {
  readonly entries = input.required<number>();
  /** Whether no catalog was asked for (All catalogs is pressed). */
  readonly allSelected = input.required<boolean>();
  readonly catalog = input<CatalogSummary | null>(null);
  readonly facets = input<readonly CatalogFacet[]>([]);
  readonly selectedTags = input<readonly string[]>([]);
  readonly catalogChosen = output<string | null>();
  readonly tagToggled = output<string>();
}

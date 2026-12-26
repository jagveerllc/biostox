import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import type { CatalogSummary } from '@/core/catalogs/catalog.types';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

const ICONS: Record<string, string> = {
  'ml-models': 'M8 4h8l4 8-4 8H8l-4-8 4-8Zm0 0 4 8 4-8M4 12h16M8 20l4-8 4 8',
  'open-source-software': 'm8 6-6 6 6 6m8-12 6 6-6 6m-3-15-2 18',
  'commercial-software': 'M3 4h18v16H3V4Zm0 5h18M7 6.5h.01M10 6.5h.01M7 13h4m-4 3h10',
  instruments: 'M8 3h6v4H8V3Zm3 4v7m-4 0h8m-9 7h14M16 9a6 6 0 0 1-2 12M8 17v4',
  companies: 'M4 21V9h7v12M11 21V3h9v18M7 12h1m-1 4h1m6-9h3m-3 4h3m-3 4h3M2 21h20',
  datasets: 'M3 5c0-4 18-4 18 0s-18 4-18 0Zm0 0v14c0 4 18 4 18 0V5M3 12c0 4 18 4 18 0',
};

/** Catalogs' row of catalog cards: choosing one filters the directory to it. */
@Component({
  selector: 'app-catalog-grid',
  imports: [RegionNumberPipe],
  template: `
    <nav aria-label="Browse catalogs">
      @for (catalog of catalogs(); track catalog.id) {
        <button
          type="button"
          class="catalog-card"
          [attr.data-catalog]="catalog.id"
          [attr.aria-pressed]="activeId() === catalog.id"
          (click)="chosen.emit(catalog.id)"
        >
          <span class="catalog-card-top">
            <svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icon(catalog.id)" /></svg>
            <span class="catalog-count">{{ catalog.count | regionNumber }}</span>
          </span>
          <strong>{{ catalog.name }}</strong>
          <span class="catalog-description">{{ catalog.description }}</span>
          <span class="catalog-arrow" aria-hidden="true">→</span>
        </button>
      }
    </nav>
  `,
  styleUrl: './catalog-grid.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatalogGridComponent {
  readonly catalogs = input.required<readonly CatalogSummary[]>();
  readonly activeId = input<string | null>(null);
  readonly chosen = output<string>();

  icon(id: string): string {
    return ICONS[id] ?? ICONS['datasets'];
  }
}

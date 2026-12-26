import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import type { CatalogItem } from '@/core/catalogs/catalog.types';

@Component({
  selector: 'app-catalog-item-card',
  template: `
    <article class="item-card" [class.is-open]="selected()" [attr.data-item]="item().id">
      <div class="item-topline">
        <span class="item-symbol" aria-hidden="true">{{
          item().name.slice(0, 2).toUpperCase()
        }}</span>
        <span>{{ item().organization || catalogLabel() }}</span>
      </div>
      <h3>
        <button type="button" (click)="openEntry.emit($event)">
          {{ item().name }}<span aria-hidden="true">→</span>
        </button>
      </h3>
      <p class="description">{{ item().description }}</p>
      @if (item().enrichment) {
        <small>AI-enriched · Source details available</small>
      }
      <div class="tag-list card-tags">
        @for (label of tagLabels(); track $index) {
          <span>{{ label }}</span>
        }
      </div>
      <div class="item-footer">
        <span>{{
          item().memberships.length === 1 ? catalogLabel() : item().memberships.length + ' catalogs'
        }}</span>
        <!-- Named by its text, which starts with what it shows (WCAG 2.5.3). -->
        <button type="button" (click)="openEntry.emit($event)">
          View details<span class="sr-only"> for {{ item().name }}</span>
          <span aria-hidden="true">→</span>
        </button>
      </div>
    </article>
  `,
  styleUrl: './catalog-item-card.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatalogItemCardComponent {
  readonly item = input.required<CatalogItem>();
  /** The display labels of the tags to show. */
  readonly tagLabels = input<readonly string[]>([]);
  readonly catalogLabel = input('');
  readonly selected = input(false);
  readonly openEntry = output<Event>();
}

import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  effect,
  input,
  output,
  viewChild,
} from '@angular/core';
import {
  linkRel,
  slugLabel,
  type CatalogDefinition,
  type CatalogItem,
} from '@/core/catalogs/catalog.types';

@Component({
  selector: 'app-catalog-item-detail',
  templateUrl: './catalog-item-detail.component.html',
  styleUrl: './catalog-item-detail.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatalogItemDetailComponent {
  readonly entry = input.required<CatalogItem>();
  readonly catalogs = input<readonly CatalogDefinition[]>([]);
  /** Curators can hide the entry from every workspace. */
  readonly curator = input(false);
  readonly catalogSelected = output<string>();
  readonly hidden = output<void>();
  readonly closed = output<void>();
  readonly linkRel = linkRel;
  private readonly panel = viewChild<ElementRef<HTMLElement>>('detailPanel');

  constructor() {
    effect(() => {
      const panel = this.panel();
      this.entry();
      if (panel) queueMicrotask(() => panel.nativeElement.focus());
    });
  }

  catalogName(id: string): string {
    return this.catalogs().find((catalog) => catalog.id === id)?.name ?? slugLabel(id);
  }

  isModel(): boolean {
    return this.entry().memberships.some((membership) => membership.catalogId === 'ml-models');
  }
}

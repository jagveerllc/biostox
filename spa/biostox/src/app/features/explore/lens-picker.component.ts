import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import type { DiscoveryLensId } from '@/core/intelligence/explore.types';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

/** Line icons for the lens switcher. The active label and count remain real text. */
export const LENS_PATHS: Record<DiscoveryLensId, string> = {
  markets: 'M3 3v18h18M7 15l4-5 4 3 6-8m-5 0h5v5',
  globe: 'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0Zm-20 0h20M12 2c-5 4-5 16 0 20 5-4 5-16 0-20Z',
  network:
    'M15 5a3 3 0 1 1-6 0 3 3 0 1 1 6 0ZM8 18a3 3 0 1 1-6 0 3 3 0 1 1 6 0Zm14 0a3 3 0 1 1-6 0 3 3 0 1 1 6 0ZM6.5 15l4-7m3 0 4 7M8 18h8',
  body: 'M2 12h5l2-5 4 10 2-5h7M3 9C2 4 8 1 12 6c4-5 10-2 9 3M5 15l7 6 7-6',
  cell: 'M21 9c3 8-4 14-12 12S0 10 5 5s13-4 16 4Zm-7 2a4 4 0 1 1-8 0 4 4 0 1 1 8 0Zm3-2h.1M16 16h.1M9 18h.1',
  ecosystem: 'M4 20l11-11m-9 9C-2 5 13 5 20 3c0 12-3 19-14 15Zm5-5v-3m-3 6h5',
  bioprocess: 'M8 3h8m-4 0v10m-3 0h6M6 9h12m-12 6h12M6 6h12v13H6Zm2 13v3m8-3v3M3 11h3m12 1h3v5',
  industry: 'M3 21V4h4v9l7-5v5l7-5v13Zm4-4h1m3 0h1m3 0h1',
  consumer: 'M2 11 12 3l10 8m-17-2v12h14V9m-10 5h6v7H9Z',
  laboratory:
    'M9 3h6m-5 0v7L3.5 19a1.5 1.5 0 0 0 1.3 2h14.4a1.5 1.5 0 0 0 1.3-2L14 10V3M7 15h10m-5 3h.1',
};

@Component({
  selector: 'nav[appLensPicker]',
  imports: [RegionNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @for (tab of lenses(); track tab.id) {
      @let count = counts()?.[tab.id] ?? 0;
      @let shown = count | regionNumber;
      <button
        type="button"
        [attr.aria-pressed]="selected() === tab.id"
        [attr.aria-label]="tab.label + ', ' + shown + (count === 1 ? ' result' : ' results')"
        aria-description="Count of matching records shown in this view"
        [title]="shown + (count === 1 ? ' result appears in ' : ' results appear in ') + tab.label"
        (click)="picked.emit(tab.id)"
      >
        <svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="paths[tab.id]" /></svg>
        {{ tab.label }} <span class="lens-count">{{ shown }}</span>
      </button>
    }
  `,
  styleUrl: './lens-picker.component.css',
})
export class LensPickerComponent {
  readonly paths = LENS_PATHS;
  readonly lenses = input.required<readonly { id: DiscoveryLensId; label: string }[]>();
  readonly counts = input<Partial<Record<DiscoveryLensId, number>>>();
  readonly selected = input.required<DiscoveryLensId>();
  readonly picked = output<DiscoveryLensId>();
}

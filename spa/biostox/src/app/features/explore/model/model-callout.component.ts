import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/** Keep the button in a stable margin slot while the model rotates underneath it. */
@Component({
  selector: 'app-model-callout',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.active]': 'selected() || hovered()' },
  template: `
    <svg aria-hidden="true">
      <line
        [attr.x1]="slot().left ? '15%' : '85%'"
        [attr.y1]="slot().top + '%'"
        [attr.x2]="anchor().x + '%'"
        [attr.y2]="anchor().y + '%'"
      />
      <circle [attr.cx]="anchor().x + '%'" [attr.cy]="anchor().y + '%'" r="3" />
    </svg>
    <button
      class="scene-label"
      type="button"
      [attr.aria-pressed]="selected()"
      [style.top.%]="slot().top"
      [style.left.%]="slot().left ? 15 : 85"
      (click)="picked.emit()"
    >
      <ng-content />
    </button>
  `,
  styleUrl: './model-callout.component.css',
})
export class ModelCalloutComponent {
  readonly anchor = input.required<{ x: number; y: number }>();
  readonly slot = input.required<{ left: boolean; top: number }>();
  readonly selected = input.required<boolean>();
  readonly hovered = input.required<boolean>();
  readonly picked = output<void>();
}

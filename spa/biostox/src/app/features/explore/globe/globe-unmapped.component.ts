import { ChangeDetectionStrategy, Component, output } from '@angular/core';

/** Over the Globe lens when none of the results supplies a location. */
@Component({
  selector: 'app-globe-unmapped',
  host: { class: 'dark-area' },
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="eyebrow">LOCATION COVERAGE</span>
    <h2>No supplied locations for these results</h2>
    <p>
      Your developments remain in the results panel. A regulatory announcement is not a trial or
      manufacturing site.
    </p>
    <button type="button" (click)="networkRequested.emit()">Explore their relationships →</button>
  `,
  styles: `
    :host {
      position: absolute;
      top: 34px;
      left: 24px;
      max-width: 350px;
      padding: 20px;
      background: var(--color-surface);
      border: 1px solid var(--color-line);
      border-radius: 6px;
    }
    h2 {
      font: 500 20px/1.4 var(--font-display);
      margin: 10px 0;
    }
    p {
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
    button {
      margin-top: 15px;
      color: var(--accent-fg);
      font-size: 12px;
    }
  `,
})
export class GlobeUnmappedComponent {
  readonly networkRequested = output();
}

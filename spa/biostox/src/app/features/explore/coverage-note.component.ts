import { ChangeDetectionStrategy, Component } from '@angular/core';

/** Explore's footer: where the records come from and what they don't establish. */
@Component({
  selector: 'app-explore-coverage',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span>PUBLIC RECORDS</span>
    <p>Explore public study records, research awards and announcements by topic.</p>
    <details>
      <summary>About these records</summary>
      <p>
        Structure associations describe the stated role and context. They do not establish efficacy,
        delivery, commercial performance or comprehensive coverage. Each record links to its source.
      </p>
    </details>
  `,
  styles: `
    :host {
      display: flex;
      gap: 18px;
      align-items: start;
      border-top: 1px solid var(--color-line);
      padding: 18px 30px;
      color: var(--color-fg-3);
      font-size: 11px;
      line-height: 1.7;
    }
    span {
      font: 9px var(--font-mono);
      white-space: nowrap;
      padding-top: 4px;
      color: var(--color-fg-3);
    }
    :host > p {
      max-width: 750px;
    }
    details {
      margin-left: auto;
      max-width: 420px;
    }
    summary {
      cursor: pointer;
      white-space: nowrap;
    }
    details p {
      margin-top: 10px;
    }
    @media (max-width: 850px) {
      :host {
        gap: 6px;
        padding: 12px 16px;
        flex-direction: column;
        font-size: 12px;
      }
      span {
        display: none;
      }
      details {
        margin-left: 0;
      }
      summary {
        padding-block: 6px;
      }
    }
  `,
})
export class ExploreCoverageComponent {}

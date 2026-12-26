import { Component, computed, input } from '@angular/core';

/**
 * What prices from IEX's files are, with the credit that IEX's terms ask for word by word wherever they are shown.
 * Nothing for prices from another provider.
 */
@Component({
  selector: 'app-iex-credit',
  template: `
    @if (shown()) {
      <p>
        IEX is one of the U.S. stock exchanges. Its price is the day’s last trade there, which can
        differ from the official close. Prices from the SEC are closing prices and don’t cover every
        day. None are adjusted for stock splits. Data provided for free by IEX. By accessing or
        using IEX Historical Data, you agree to the
        <a href="https://www.iex.io/legal/hist-data-terms" target="_blank" rel="noopener noreferrer"
          >IEX Historical Data Terms of Use</a
        >.
      </p>
    }
  `,
  styles: `
    p {
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
    a {
      text-decoration: underline;
    }
  `,
})
export class IexCreditComponent {
  /** Who the prices came from, such as `IEX and SEC`. */
  readonly providers = input.required<readonly (string | null | undefined)[]>();
  readonly shown = computed(() => this.providers().some((p) => p?.split(' and ').includes('IEX')));
}

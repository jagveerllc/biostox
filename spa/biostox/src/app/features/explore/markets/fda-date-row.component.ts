import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatDay } from '../development/development-text';
import type { FdaDate } from './markets.api';

/**
 * One date of the FDA's in a list (a company's page, Calendar): its title linking to its page, and who says so.
 * Content after it (companies, follows) is projected. The title is source text, shown as text.
 */
@Component({
  selector: 'app-fda-date-row',
  imports: [RouterLink],
  template: `
    <a [routerLink]="['/w', slug(), 'd', date().id]">{{ date().title }}</a>
    <p>{{ source() }}</p>
    @if (date().dateChanged) {
      <p class="moved">The FDA has moved this meeting. Its notice has the new date.</p>
    }
    <ng-content />
  `,
  styles: `
    :host {
      display: block;
      flex: 1 1 auto;
      min-width: 0;
    }
    a {
      font-size: 13px;
      line-height: 1.5;
      color: var(--color-fg);
    }
    p {
      margin-top: 4px;
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
    .moved {
      color: var(--color-fg);
    }
  `,
})
export class FdaDateRowComponent {
  readonly date = input.required<FdaDate>();
  readonly slug = input.required<string>();

  readonly source = computed(() => {
    const { event, eventDate } = this.date();
    const day = formatDay(eventDate) ?? eventDate;
    return event === 'DECISION'
      ? `The company said so in an SEC filing of ${day}`
      : `Announced in the Federal Register on ${day}`;
  });
}

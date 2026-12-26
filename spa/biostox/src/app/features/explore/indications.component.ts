import { Component, computed, input, linkedSignal } from '@angular/core';

/** The lines shown before "Show all". A label for many cancers has forty. */
const LINES_SHOWN = 6;

/** What a drug's FDA label says it is for: the sentence that introduces its list, then the list. */
@Component({
  selector: 'app-indications',
  template: `
    @if (text().intro; as intro) {
      <p>{{ intro }}</p>
    }
    @if (text().list.length) {
      <ul>
        @for (line of shown(); track $index) {
          <li>{{ line }}</li>
        }
      </ul>
    }
    @if (shown().length < text().list.length) {
      <button type="button" (click)="all.set(true)">Show all {{ text().list.length }}</button>
    }
  `,
  styles: `
    :host {
      display: block;
      max-width: 720px;
      font-size: 13px;
      line-height: 1.7;
      color: var(--color-fg-2);
      overflow-wrap: anywhere;
    }
    ul {
      display: grid;
      gap: 4px;
      margin-top: 4px;
      padding-left: 18px;
      list-style: disc;
    }
    button {
      margin-top: 8px;
      font-size: 12px;
      color: var(--accent-fg);
      text-decoration: underline;
      text-underline-offset: 3px;
    }
  `,
})
export class IndicationsComponent {
  readonly lines = input.required<readonly string[]>();
  readonly all = linkedSignal({ source: this.lines, computation: () => false });
  readonly text = computed(() => {
    const [first = '', ...rest] = this.lines();
    return !rest.length || /\bindicated\b/i.test(first)
      ? { intro: first, list: rest }
      : { intro: '', list: this.lines() };
  });
  readonly shown = computed(() =>
    this.all() || this.text().list.length <= LINES_SHOWN + 1
      ? this.text().list
      : this.text().list.slice(0, LINES_SHOWN)
  );
}

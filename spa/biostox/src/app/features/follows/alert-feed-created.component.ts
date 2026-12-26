import { Component, input, output } from '@angular/core';
import { CopyField } from '@jagveerllc/platform/ui';

/** A feed's address, the one time it is shown: to copy into a feed reader, with what having it allows. */
@Component({
  selector: 'app-alert-feed-created',
  imports: [CopyField],
  template: `
    <div class="rounded-lg border border-line bg-surface-2 p-3" data-testid="feed-created">
      <app-copy-field [label]="'Private address of ' + name()" [text]="url()" testId="feed" />
      <p class="hint">
        Copy it now: it won’t be shown again. Anyone who has this address can read the feed, so keep
        it private, and revoke it if it leaks.
      </p>
      <button type="button" class="btn btn-ghost btn-sm mt-2" (click)="done.emit()">Done</button>
    </div>
  `,
})
export class AlertFeedCreatedComponent {
  readonly name = input.required<string>();
  readonly url = input.required<string>();
  readonly done = output();
}

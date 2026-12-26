import { Component, inject, input, signal } from '@angular/core';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import type { AssistantContext } from '@/core/assistant/assistant.types';
import { AskPanelComponent } from './ask-panel.component';

/**
 * The Ask button and the panel it opens, for a page that offers Ask (Explore, a development's page). Nothing shows
 * where the server doesn't run Ask (`features.assistant`); a plan without `ai` or a Viewer get the panel's
 * explanation.
 */
@Component({
  selector: 'app-ask',
  imports: [AskPanelComponent],
  template: `
    @if (available) {
      <button
        type="button"
        class="ask-toggle"
        aria-haspopup="dialog"
        (click)="open.set(true)"
        data-testid="ask-open"
      >
        {{ label() }}
      </button>
      @if (open()) {
        <app-ask-panel
          [slug]="slug()"
          [context]="context()"
          [contextLabel]="contextLabel()"
          (closed)="open.set(false)"
        />
      }
    }
  `,
  styles: `
    :host {
      display: contents;
    }
    .ask-toggle {
      flex: none;
      border: 1px solid var(--color-accent-line);
      border-radius: 5px;
      padding: 9px 18px;
      font: inherit;
      font-size: 12px;
      font-weight: 600;
      color: var(--color-fg);
      background: var(--color-accent-soft);
    }
    .ask-toggle:hover {
      background: var(--color-accent-soft);
    }
  `,
})
export class AskLauncherComponent {
  readonly slug = input.required<string>();
  readonly context = input<AssistantContext | null>(null);
  readonly contextLabel = input<string | null>(null);
  readonly label = input('Ask');
  readonly available = inject(WorkspaceService).askEnabled;
  readonly open = signal(false);
}

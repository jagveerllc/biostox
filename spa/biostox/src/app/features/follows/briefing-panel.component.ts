import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatDate } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent, ToastService } from '@jagveerllc/platform/ui';
import { type Briefing, BriefingsApi } from '@/core/follows/briefings.api';
import { FollowService } from '@/core/follows/follow.service';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';

/**
 * On New: when the workspace's next briefing is posted, and what a member wants to say in it. Owners and Admins set
 * briefings up on their own page. For everybody else a workspace without any shows nothing.
 */
@Component({
  selector: 'app-briefing-panel',
  imports: [LoadErrorComponent, RouterLink],
  template: `
    @if (load().status === 'error') {
      <app-load-error
        compact
        class="briefing"
        message="The next briefing could not be loaded."
        (retry)="retry()"
      />
    } @else if (briefing(); as next) {
      @if (next.nextAt || workspaces.canManage()) {
        <section class="briefing" aria-labelledby="briefing-heading" data-testid="briefing">
          <h2 id="briefing-heading">Briefings</h2>
          @if (next.nextAt) {
            <p class="lead" data-testid="briefing-next">
              What is new in {{ list() }} is posted to a chat next on {{ when(next.nextAt) }}. When
              nothing is new, nothing is posted.
            </p>
            @if (workspaces.canEdit()) {
              <form class="mt-3" (submit)="save($event)">
                <label for="briefing-comment" class="label">Your comment at the top</label>
                <textarea
                  id="briefing-comment"
                  class="textarea"
                  rows="3"
                  maxlength="500"
                  aria-describedby="briefing-comment-hint"
                  data-testid="briefing-comment"
                  [value]="text()"
                  (input)="text.set($any($event.target).value)"
                ></textarea>
                <p id="briefing-comment-hint" class="hint">
                  @if (next.comment?.by; as by) {
                    By {{ by }}.
                  }
                  Only the next briefing has it.
                </p>
                <button
                  type="submit"
                  class="btn btn-secondary btn-sm mt-3"
                  data-testid="briefing-save"
                  [disabled]="saving() || text().trim() === (next.comment?.text ?? '')"
                >
                  {{ saving() ? 'Saving…' : 'Save comment' }}
                </button>
              </form>
            } @else if (next.comment; as comment) {
              <p class="lead">{{ comment.by ?? 'Somebody' }} says: {{ comment.text }}</p>
            }
          } @else {
            <p class="lead">
              Post what is new in {{ list() }} to a chat in Slack or Teams, every weekday or every
              Monday.
            </p>
          }
          @if (workspaces.canManage()) {
            <a
              class="link mt-3 inline-block text-xs"
              [routerLink]="['/w', slug(), 'settings', 'briefings']"
              data-testid="briefing-setup"
              >{{ next.nextAt ? 'Change where and when' : 'Set up briefings' }}</a
            >
          }
        </section>
      }
    }
  `,
  styles: `
    :host {
      display: block;
    }
    .briefing {
      display: block;
      padding: 22px;
      border-top: 1px solid var(--color-line);
    }
    h2 {
      font: 10px var(--font-mono);
      letter-spacing: 0.13em;
      text-transform: uppercase;
      color: var(--color-fg-3);
    }
    .lead {
      margin-top: 10px;
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
  `,
})
export class BriefingPanelComponent {
  private readonly api = inject(BriefingsApi);
  private readonly toasts = inject(ToastService);
  private readonly follows = inject(FollowService);
  protected readonly workspaces = inject(WorkspaceService);

  readonly slug = input.required<string>();

  private readonly revision = signal(0);
  private readonly request = keyedRequest(() => {
    const scope = this.slug() === this.workspaces.current()?.slug ? this.workspaces.access() : null;
    return scope ? { slug: this.slug(), key: JSON.stringify([scope, this.revision()]) } : null;
  });
  protected readonly load = keyedLoad(this.request, (r) => this.api.briefing(r.slug));
  protected readonly briefing = linkedSignal<Briefing | null>(() => this.load().value);
  protected readonly text = linkedSignal(() => this.briefing()?.comment?.text ?? '');
  protected readonly saving = linkedSignal({ source: this.request, computation: () => false });
  protected readonly list = computed(() =>
    this.follows.team() ? 'the team’s list' : 'what you follow'
  );

  protected when(at: string): string {
    return formatDate(at, {
      weekday: 'long',
      month: 'long',
      day: 'numeric',
      hour: 'numeric',
      minute: '2-digit',
    });
  }

  protected retry(): void {
    this.revision.update((v) => v + 1);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const request = this.request();
    if (!request || this.saving()) return;
    this.saving.set(true);
    this.api.comment(request.slug, this.text()).subscribe({
      next: (briefing) => {
        if (request !== this.request()) return;
        this.saving.set(false);
        this.briefing.set(briefing);
        this.toasts.success(briefing.comment ? 'The next briefing starts with it.' : 'Removed.');
      },
      error: () => {
        if (request === this.request()) this.saving.set(false);
      },
    });
  }
}

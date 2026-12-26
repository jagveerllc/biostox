import {
  ChangeDetectionStrategy,
  booleanAttribute,
  Component,
  computed,
  effect,
  inject,
  input,
} from '@angular/core';
import { FollowService } from '@/core/follows/follow.service';
import type { FollowKind } from '@/core/follows/follows.types';

/**
 * Follows a structure, subject, company, domain or saved view, for New, or watches a development
 * (`kind="development"`: New lists its changes). The accessible name begins with the visible state and
 * `aria-pressed` reports whether the subscription is active. `compact` shows the icon only, for chips and lists. It
 * follows for the person, which anyone who can read the workspace may, or with `team` for the list the team shares.
 */
@Component({
  selector: 'app-follow-button',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'follow-button' },
  template: `
    <button
      type="button"
      [class.on]="following()"
      [class.compact]="compact()"
      [attr.aria-pressed]="following()"
      [attr.aria-label]="caption() + ' ' + name()"
      [attr.aria-busy]="pending() || null"
      [title]="title()"
      data-testid="follow-button"
      (click)="toggle($event)"
    >
      <svg viewBox="0 0 20 20" aria-hidden="true">
        @if (watch()) {
          <path
            d="M1.8 10s3-5.6 8.2-5.6 8.2 5.6 8.2 5.6-3 5.6-8.2 5.6S1.8 10 1.8 10z"
            fill="none"
            stroke="currentColor"
            stroke-width="1.4"
            stroke-linejoin="round"
          />
          <circle
            cx="10"
            cy="10"
            r="2.6"
            [attr.fill]="following() ? 'currentColor' : 'none'"
            stroke="currentColor"
            stroke-width="1.4"
          />
        } @else {
          <path
            d="M10 2.6l2.2 4.6 5 .7-3.6 3.5.9 5-4.5-2.4-4.5 2.4.9-5L2.8 7.9l5-.7z"
            [attr.fill]="following() ? 'currentColor' : 'none'"
            stroke="currentColor"
            stroke-width="1.4"
            stroke-linejoin="round"
          />
        }
      </svg>
      @if (!compact()) {
        <span>{{ caption() }}</span>
      }
    </button>
  `,
  styles: `
    :host {
      display: inline-flex;
      vertical-align: middle;
    }
    button {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      height: 26px;
      padding: 0 10px 0 8px;
      border: 1px solid var(--color-line);
      border-radius: 13px;
      background: transparent;
      color: var(--accent-fg);
      font: 500 11px/1 var(--font-sans);
      white-space: nowrap;
      transition:
        background-color 0.15s,
        border-color 0.15s,
        color 0.15s;
    }
    button:hover {
      border-color: var(--color-accent-line);
      color: var(--color-fg);
    }
    button.on {
      background: var(--color-accent-soft);
      border-color: var(--color-accent-line);
      color: var(--color-fg);
    }
    button.compact {
      width: 26px;
      padding: 0;
      justify-content: center;
    }
    button[aria-busy='true'] {
      opacity: 0.6;
      cursor: progress;
    }
    svg {
      width: 13px;
      height: 13px;
      flex: none;
    }
  `,
})
export class FollowButtonComponent {
  readonly kind = input.required<FollowKind>();
  readonly targetId = input.required<string>();
  /** The target's name, for the button's accessible name and tooltip. */
  readonly label = input.required<string>();
  readonly compact = input(false, { transform: booleanAttribute });
  /** Follow for the team rather than for the person. */
  readonly team = input(false);

  private readonly follows = inject(FollowService);
  /** A development is watched: the button says Watch, with an eye. */
  readonly watch = computed(() => this.kind() === 'development');
  readonly following = computed(
    () => this.follows.find(this.kind(), this.targetId(), this.team()) !== null
  );
  readonly name = computed(() => (this.team() ? `${this.label()} for the team` : this.label()));
  readonly title = computed(() => {
    const name = this.name();
    if (this.watch())
      return this.following()
        ? `Watching ${name}: its changes show in New · select to stop`
        : `Watch ${name}: its changes show in New`;
    if (this.following()) return `Following ${name} in New · select to unfollow`;
    return !this.team() && this.follows.find(this.kind(), this.targetId(), true)
      ? `Your team follows ${name}, so it is in New · select to follow it yourself too`
      : `Follow ${name} in New`;
  });
  readonly caption = computed(() => {
    if (this.following() && !this.compact()) return this.watch() ? 'Watching' : 'Following';
    return this.watch() ? 'Watch' : 'Follow';
  });
  readonly pending = computed(() =>
    this.follows.isPending(this.kind(), this.targetId(), this.team())
  );

  constructor() {
    effect(() => this.follows.ensureLoaded());
  }

  toggle(event: Event): void {
    event.stopPropagation();
    this.follows.toggle(this.kind(), this.targetId(), this.team());
  }
}

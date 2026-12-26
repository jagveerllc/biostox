import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { AlertsApi } from '@/core/follows/alerts.api';
import type { AlertFeed } from '@/core/follows/alerts.types';
import { ToastService, ConfirmService } from '@jagveerllc/platform/ui';
import { formatRelativeDate } from '@jagveerllc/platform/i18n';

/**
 * The caller's feeds, each by what it lists and the first characters of its address, with when it was made and
 * last read, and Revoke (after a confirmation). The address itself was shown once, when the feed was made.
 */
@Component({
  selector: 'app-alert-feed-list',
  template: `
    <ul class="grid gap-1" [attr.aria-label]="label()">
      @for (feed of feeds(); track feed.id) {
        <li
          class="flex items-center justify-between gap-3 border-b border-line py-2 last:border-b-0"
          data-testid="alert-feed"
        >
          <div class="min-w-0">
            <p class="truncate text-sm text-fg">
              @if (feed.kind === 'view') {
                <span class="text-fg-3">Saved view ·</span>
              }
              {{ feed.name }}
            </p>
            <p class="text-xs text-fg-3">
              <span class="mono">{{ feed.prefix }}…</span> · made {{ date(feed.createdAt) }} ·
              {{ feed.lastReadAt ? 'read ' + date(feed.lastReadAt) : 'not read yet' }}
            </p>
          </div>
          <button
            type="button"
            class="btn btn-ghost btn-sm shrink-0"
            [disabled]="revoking() === feed.id"
            (click)="revoke(feed)"
            data-testid="alert-feed-revoke"
          >
            Revoke<span class="sr-only"> the feed of {{ feed.name }} ({{ feed.prefix }}…)</span>
          </button>
        </li>
      }
    </ul>
  `,
})
export class AlertFeedListComponent {
  private readonly api = inject(AlertsApi);
  private readonly destroy = inject(DestroyRef);
  private readonly confirm = inject(ConfirmService);
  private readonly toast = inject(ToastService);

  readonly slug = input.required<string>();
  readonly feeds = input.required<readonly AlertFeed[]>();
  readonly label = input('Your feeds');
  /** A feed was revoked: its address answers 404 from now on. */
  readonly revoked = output<AlertFeed>();

  readonly revoking = signal<string | null>(null);

  date(iso: string): string {
    return formatRelativeDate(iso);
  }

  async revoke(feed: AlertFeed): Promise<void> {
    const slug = this.slug();
    const confirmed = await this.confirm.ask({
      title: 'Revoke this feed?',
      message: `The address of the feed of “${feed.name}” (${feed.prefix}…) stops working at once, in every reader that uses it.`,
      confirmLabel: 'Revoke',
    });
    if (
      !confirmed ||
      this.destroy.destroyed ||
      slug !== this.slug() ||
      !this.feeds().some((f) => f.id === feed.id)
    )
      return;
    this.revoking.set(feed.id);
    this.api.revokeFeed(slug, feed.id).subscribe({
      next: () => {
        if (this.destroy.destroyed || slug !== this.slug()) return;
        this.revoking.set(null);
        this.revoked.emit(feed);
        this.toast.success('Feed revoked.');
      },
      error: () => this.revoking.set(null),
    });
  }
}

import { Component, DOCUMENT, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { AlertsApi } from '@/core/follows/alerts.api';
import type { AlertFeed } from '@/core/follows/alerts.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { AlertFeedCreatedComponent } from './alert-feed-created.component';
import { AlertFeedListComponent } from './alert-feed-list.component';
import { alertFeedState } from './alert-feed-state';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';

const TEXTS = {
  new: {
    heading: 'Get alerts',
    show: 'Set up alerts',
    hide: 'Hide alerts',
    hint: 'A private Atom address of New for a feed reader, Slack or an email-to-RSS service. Saved views get theirs on Saved views.',
    create: 'Make a feed of New',
  },
  calendar: {
    heading: 'In your calendar app',
    show: 'Set up',
    hide: 'Hide',
    hint: 'A private address with the studies you follow or watch that are due within a year. In your calendar app, add a calendar from a web address and paste it. When a date moves, your calendar follows.',
    create: 'Make a calendar address',
  },
} as const;

/**
 * The person's private feeds in this workspace: Get alerts, on New, with email summaries, which people turn on in
 * Accounts, and every feed they have; or, on Calendar, the addresses for a calendar app. Make one, see its address once,
 * revoke any of them. It is closed until opened, so the page loads nothing more for it.
 */
@Component({
  selector: 'app-alerts-panel',
  imports: [LoadErrorComponent, AlertFeedCreatedComponent, AlertFeedListComponent],
  template: `
    @if (scope()) {
      <section class="alerts" aria-labelledby="alerts-heading" data-testid="alerts">
        <h2 id="alerts-heading">{{ texts().heading }}</h2>
        @if (kind() === 'new') {
          <p class="lead">
            Follow New in a feed reader, or
            <a class="link" [href]="workspaces.accountUrl('email')" data-testid="alerts-email"
              >get a summary by email</a
            >
            every day or every week.
          </p>
        } @else {
          <p class="lead">
            See when what you follow is due in Google Calendar, Outlook or Apple Calendar.
          </p>
        }
        <button
          type="button"
          class="btn btn-secondary btn-sm mt-3"
          aria-controls="alerts-body"
          [attr.aria-expanded]="open()"
          (click)="open.set(!open())"
          data-testid="alerts-toggle"
        >
          {{ open() ? texts().hide : texts().show }}
        </button>

        @if (open()) {
          <div id="alerts-body" class="body">
            <p class="hint">{{ texts().hint }}</p>
            @if (created(); as c) {
              <app-alert-feed-created
                class="mt-3 block"
                [name]="c.name"
                [url]="c.url"
                (done)="created.set(null)"
              />
            } @else {
              <button
                type="button"
                class="btn btn-secondary btn-sm mt-3"
                [disabled]="creating()"
                (click)="createFeed()"
                data-testid="feed-create"
              >
                {{ creating() ? 'Making the address…' : texts().create }}
              </button>
            }
            @switch (feedsLoad().status) {
              @case ('ready') {
                @if (feeds().length) {
                  <app-alert-feed-list
                    class="mt-3 block"
                    [slug]="slug()"
                    [feeds]="feeds()"
                    (revoked)="forget($event)"
                  />
                } @else if (kind() === 'new') {
                  <p class="hint">You have no feeds in this workspace yet.</p>
                }
              }
              @case ('error') {
                <app-load-error
                  compact
                  message="Your feeds could not be loaded."
                  (retry)="retry()"
                />
              }
              @default {
                <p class="hint" role="status">Loading your feeds…</p>
              }
            }
          </div>
        }
      </section>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    .alerts {
      padding: 22px var(--alerts-inset, 22px);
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
    .body {
      margin-top: 8px;
    }
  `,
})
export class AlertsPanelComponent {
  private readonly api = inject(AlertsApi);
  private readonly document = inject(DOCUMENT);
  protected readonly workspaces = inject(WorkspaceService);

  readonly slug = input.required<string>();
  readonly kind = input<'new' | 'calendar'>('new');
  readonly texts = computed(() => TEXTS[this.kind()]);

  readonly open = signal(false);
  private readonly revision = signal(0);
  readonly scope = computed(() =>
    this.slug() === this.workspaces.current()?.slug ? this.workspaces.access() : null
  );
  private readonly request = keyedRequest(() => {
    const scope = this.scope();
    return scope && this.open()
      ? { slug: this.slug(), key: JSON.stringify([scope, this.revision()]) }
      : null;
  });
  readonly feedsLoad = keyedLoad(this.request, (r) => this.api.feeds(r.slug));
  private readonly feedState = alertFeedState(this.feedsLoad);
  readonly feeds = computed(() =>
    this.feedState.feeds().filter((f) => this.kind() === 'new' || f.kind === 'calendar')
  );
  readonly creating = linkedSignal({ source: this.scope, computation: () => false });
  /** The personal address belongs only to the account and workspace that created it. */
  readonly created = linkedSignal({
    source: this.scope,
    computation: (): { id: string; name: string; url: string } | null => null,
  });

  retry(): void {
    this.revision.update((v) => v + 1);
  }

  createFeed(): void {
    const scope = this.scope();
    if (!scope || this.creating()) return;
    this.creating.set(true);
    const slug = this.slug();
    this.api.createFeed(slug, this.kind()).subscribe({
      next: (created) => {
        if (scope !== this.scope()) return;
        this.creating.set(false);
        this.feedState.add(created.feed);
        this.created.set({
          id: created.feed.id,
          name: created.feed.name,
          url: this.document.location.origin + created.path,
        });
      },
      error: () => {
        if (scope === this.scope()) this.creating.set(false);
      },
    });
  }

  forget(feed: AlertFeed): void {
    if (this.created()?.id === feed.id) this.created.set(null);
    this.feedState.remove(feed.id);
  }
}

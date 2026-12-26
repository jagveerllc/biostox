import { Component, computed, inject, input, output, signal } from '@angular/core';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { DialogFocusDirective, LoadErrorComponent } from '@jagveerllc/platform/ui';
import {
  type SourceHealth,
  relativeTime,
  sourceError,
  sourceHealth,
  sourceStatus,
  sourceUnit,
} from '../freshness';
import { safeUrl } from '../development/development-text';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

/**
 * The Sources drawer: every source Explore's records come from, its last update, counts, schedule,
 * terms, and in plain words whether it is failing. Opened from the freshness line; Escape or the backdrop closes it.
 */
@Component({
  selector: 'app-sources-drawer',
  imports: [LoadErrorComponent, RegionNumberPipe, DialogFocusDirective],
  templateUrl: './sources-drawer.component.html',
  styleUrl: './sources-drawer.component.css',
  host: { class: 'bx-drawer' },
})
export class SourcesDrawerComponent {
  readonly slug = input.required<string>();
  readonly closed = output<void>();
  private readonly api = inject(ExploreApi);
  private readonly revision = signal(0);
  readonly load = keyedLoad(
    keyedRequest(() => ({
      slug: this.slug(),
      key: JSON.stringify([this.slug(), this.revision()]),
    })),
    (r) => this.api.sources(r.slug)
  );
  readonly healthLabels: Record<SourceHealth, string> = {
    bundled: 'Bundled',
    off: 'Off',
    failing: 'Failing',
    waiting: 'Waiting',
    ok: 'Up to date',
  };
  private readonly now = Date.now();
  readonly sources = computed(() =>
    (this.load().value ?? []).map((source) => ({
      ...source,
      health:
        source.trialCoverage?.historyError || source.trialCoverage?.refreshError
          ? ('failing' as const)
          : sourceHealth(source),
      refreshed: source.trialCoverage?.refreshCompletedAt
        ? relativeTime(source.trialCoverage.refreshCompletedAt, this.now)
        : null,
      status: sourceStatus(source, this.now),
      error: sourceError(source),
      unit: sourceUnit(source),
      next: source.nextRunAt ? relativeTime(source.nextRunAt, this.now) : null,
      termsUrl: termsLink(source.terms),
    }))
  );
  /**
   * The sources whose terms are open. Buttons, not `<details>`: the dialog's focus trap counts buttons and links,
   * so Tab stays in the drawer.
   */
  readonly openTerms = signal<ReadonlySet<string>>(new Set());

  toggleTerms(key: string): void {
    this.openTerms.update((open) => {
      const next = new Set(open);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }
  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

/** The first https link in a source's terms, shown as its own link; the terms stay text. */
function termsLink(terms: string): string | null {
  const match = /https:\/\/[^\s)]+[^\s).,;]/.exec(terms);
  return match ? safeUrl(match[0]) : null;
}

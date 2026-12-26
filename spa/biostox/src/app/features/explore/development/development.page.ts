import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { PageTitle } from '@jagveerllc/platform/shell';
import { AskLauncherComponent } from '../../assistant/ask-launcher.component';
import { RecordNotesComponent } from '../../notes/record-notes.component';
import { DevelopmentDetailComponent } from './development-detail.component';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { isNotFound } from '@jagveerllc/platform/http';

/**
 * A development's own page, `/w/:slug/d/:id`: the same content as Explore's aside, with links into
 * Explore for its structures, subjects, places and companies, and to related records.
 */
@Component({
  selector: 'app-development-page',
  imports: [
    LoadErrorComponent,
    RouterLink,
    DevelopmentDetailComponent,
    AskLauncherComponent,
    RecordNotesComponent,
  ],
  template: `
    <div class="development-page bx-surface" data-testid="development-page">
      <nav class="crumbs" aria-label="Development">
        <a [routerLink]="['/w', slug(), 'explore']">← Explore</a>
        @if (item(); as item) {
          <span class="crumb-actions">
            <a [routerLink]="['/w', slug(), 'explore']" [queryParams]="{ item: item.id }"
              >Open in Explore →</a
            >
            <app-ask
              [slug]="slug()"
              [context]="{ itemId: item.id }"
              [contextLabel]="'About: ' + item.title"
              label="Ask about this"
            />
          </span>
        }
      </nav>
      @switch (load().status) {
        @case ('ready') {
          <article>
            <app-development-detail
              [item]="item()!"
              [structures]="structures()"
              [slug]="slug()"
              mode="page"
            />
          </article>
          <app-record-notes [slug]="slug()" [record]="item()!.id" />
        }
        @case ('error') {
          @if (notFound()) {
            <div class="message" role="alert">
              <h1>This development isn’t available</h1>
              <p>It may have been removed from its source, or the link is mistyped.</p>
              <a [routerLink]="['/w', slug(), 'explore']">Explore developments →</a>
            </div>
          } @else {
            <app-load-error message="The development could not be loaded." (retry)="retry()" />
          }
        }
        @default {
          <p class="message" role="status">Loading the development…</p>
        }
      }
    </div>
  `,
  styles: `
    :host {
      display: block;
    }
    .development-page {
      padding: 28px 32px 60px;
    }
    .crumbs,
    article,
    .message {
      max-width: 820px;
      margin: 0 auto;
    }
    .crumbs {
      display: flex;
      justify-content: space-between;
      gap: 16px;
      margin-bottom: 26px;
      font-size: 12px;
    }
    .crumb-actions {
      display: flex;
      align-items: center;
      gap: 16px;
    }
    .crumbs a,
    .message a {
      color: var(--accent-fg);
      font: inherit;
      cursor: pointer;
    }
    .message {
      font-size: 13px;
      color: var(--color-fg-3);
      line-height: 1.8;
    }
    .message h1 {
      font: 500 24px/1.4 var(--font-display);
      color: var(--color-fg);
      margin-bottom: 8px;
    }
    .message a {
      display: inline-block;
      margin-top: 16px;
    }
    @media (max-width: 480px) {
      .development-page {
        padding: 18px;
      }
    }
  `,
})
export class DevelopmentPage {
  readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('id') ?? '')), {
    initialValue: '',
  });
  private readonly api = inject(ExploreApi);
  private readonly workspaces = inject(WorkspaceService);
  private readonly revision = signal(0);
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  private readonly scope = inject(WorkspaceService).access;
  readonly load = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      const id = this.id();
      return scope && id
        ? { slug: this.slug(), id, key: JSON.stringify([scope, id, this.revision()]) }
        : null;
    }),
    (r) => this.api.development(r.slug, r.id)
  );
  private readonly taxonomy = keyedLoad(
    keyedRequest(() => {
      const scope = this.scope();
      return scope ? { slug: this.slug(), key: scope } : null;
    }),
    (r) => this.api.taxonomy(r.slug)
  );
  readonly item = computed(() => this.load().value);
  readonly structures = computed(() => this.taxonomy().value?.structures ?? []);
  readonly notFound = computed(() => {
    const error = this.load().error;
    return isNotFound(error);
  });

  constructor() {
    const title = inject(PageTitle);
    // The route names the page "Development" until its record loads; then the tab carries the record's title.
    effect(() => {
      const item = this.item();
      if (item) title.set(item.title);
      else if (this.notFound()) title.set('Development not found');
    });
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

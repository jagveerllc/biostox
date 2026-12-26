import { Component, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { FollowService } from '@/core/follows/follow.service';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { PageTitle } from '@jagveerllc/platform/shell';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { FollowButtonComponent } from '../follows/follow-button.component';
import { formatDay, safeUrl } from '../explore/development/development-text';
import { phasesLabel } from '../explore/markets/pipeline-text';
import type { OrganizationIdentity } from '@/core/intelligence/explore.types';
import { ProgramsApi } from './programs.api';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { isNotFound } from '@jagveerllc/platform/http';

@Component({
  selector: 'app-programs-page',
  imports: [LoadErrorComponent, RouterLink, FollowButtonComponent],
  templateUrl: './programs.page.html',
  styleUrl: './programs.page.css',
})
export class ProgramsPage {
  private readonly api = inject(ProgramsApi);
  private readonly workspaces = inject(WorkspaceService);
  private readonly follows = inject(FollowService);
  private readonly revision = signal(0);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly id = toSignal(this.route.paramMap.pipe(map((p) => p.get('programId') ?? '')), {
    initialValue: '',
  });
  /** The filters live in the address, so Back and a shared link keep them. */
  private readonly query = toSignal(this.route.queryParamMap, { requireSync: true });
  readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  private readonly access = inject(WorkspaceService).access;
  private readonly request = keyedRequest(() => {
    const access = this.access();
    const id = this.id();
    return access
      ? { slug: this.slug(), id, key: JSON.stringify([access, id, this.revision()]) }
      : null;
  });

  readonly list = keyedLoad(
    computed(() => (this.id() ? null : this.request())),
    ({ slug }) => this.api.list(slug)
  );
  readonly detail = keyedLoad(
    computed(() => (this.id() ? this.request() : null)),
    ({ slug, id }) => this.api.detail(slug, id)
  );
  readonly status = computed(() => (this.id() ? this.detail() : this.list()).status);
  readonly missing = computed(() => {
    const error = this.detail().error;
    return isNotFound(error);
  });
  readonly categories = computed(() =>
    [...new Set(this.list().value?.map((p) => p.category))].sort()
  );
  readonly search = linkedSignal(() => this.query().get('q') ?? '');
  readonly category = computed(() => this.query().get('category') ?? '');
  readonly followingOnly = computed(() => this.query().get('following') === '1');
  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return (this.list().value ?? []).filter(
      (p) =>
        (!this.followingOnly() ||
          this.follows.find('program', p.id) ||
          this.follows.find('program', p.id, true)) &&
        (!this.category() || p.category === this.category()) &&
        (!q ||
          [p.name, ...p.aliases, ...p.applications, ...p.organizations].some((s) =>
            s.toLowerCase().includes(q)
          ))
    );
  });
  readonly application = computed(() => this.query().get('application') ?? '');
  readonly timeline = computed(() =>
    (this.detail().value?.timeline ?? []).filter(
      (e) => !this.application() || e.application === this.application()
    )
  );
  readonly organizations = computed(() => {
    const parties = new Map<
      string,
      { name: string; roles: string[]; identity: OrganizationIdentity | null }
    >();
    for (const event of this.detail().value?.timeline ?? []) {
      for (const { name, role, identity } of event.parties) {
        const key = identity?.id ?? name;
        const entry = parties.get(key) ?? {
          name: identity?.relationship === 'spelling' ? identity.name : name,
          roles: [] as string[],
          identity,
        };
        if (!entry.roles.includes(role)) entry.roles.push(role);
        parties.set(key, entry);
      }
    }
    return [...parties.values()];
  });
  readonly researchQuery = computed(() =>
    encodeURIComponent('"' + (this.detail().value?.program.name ?? '') + '"')
  );
  readonly safeUrl = safeUrl;
  readonly phasesLabel = phasesLabel;

  constructor() {
    const title = inject(PageTitle);
    effect(() => {
      const item = this.detail().value;
      if (item) title.set(item.program.name);
      else if (this.missing()) title.set('Program not found');
    });
    effect(() => this.follows.ensureLoaded());
  }

  day(date: string | null): string {
    return date ? (formatDay(date) ?? date) : 'Date unknown';
  }

  sourceLabel(publisher: string, url: string): string {
    const nct = /^https:\/\/clinicaltrials\.gov\/study\/(NCT\d{8})/i.exec(url)?.[1];
    return nct ? `${publisher} · ${nct}` : publisher;
  }

  searchFor(text: string): void {
    this.search.set(text);
    this.filter({ q: text || null });
  }

  filter(queryParams: Record<string, string | null>): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams,
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  reset(): void {
    this.filter({ q: null, category: null, following: null });
  }

  retry(): void {
    this.revision.update((v) => v + 1);
  }
}

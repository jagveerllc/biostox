import { Injectable, computed, inject, signal } from '@angular/core';
import { formatNumber } from '@jagveerllc/platform/i18n';
import { type PaletteGroup, type PaletteSource, rankBy } from '@jagveerllc/platform/palette';
import { forkJoin } from 'rxjs';
import { CatalogService } from '@/core/catalogs/catalog.service';
import type { CatalogPage } from '@/core/catalogs/catalog.types';
import { FollowsApi } from '@/core/follows/follows.api';
import type { SavedView } from '@/core/follows/follows.types';
import { ExploreApi } from '@/core/intelligence/explore.api';
import {
  type ExploreQueryResult,
  type ExploreSubjectsResult,
  NO_FILTERS,
  SUBJECT_KINDS,
} from '@/core/intelligence/explore.types';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { type MarketCompany, MarketsApi } from '@/features/explore/markets/markets.api';
import { viewQueryParams } from '@/features/follows/saved-view-url';
import { type ProgramSummary, ProgramsApi } from '@/features/programs/programs.api';

/** What the server found for a text: whom and what records name, Catalogs entries and the newest records with it. */
interface Found {
  subjects: ExploreSubjectsResult;
  tools: CatalogPage;
  records: ExploreQueryResult;
}

/** The lists that are searched here in the page. */
interface Lists {
  slug: string;
  companies: MarketCompany[];
  programs: ProgramSummary[];
  views: SavedView[];
}

const SHOWN = 5;

/** The pages that the app bar has no place for, with words that people may type for them. */
const PAGES = [
  { path: 'new', label: 'New', words: 'follows followed unread alerts' },
  { path: 'views', label: 'Saved views', words: 'searches' },
  { path: 'notes', label: 'Notes', words: 'tags assigned' },
  { path: 'compare', label: 'Compare trials', words: 'side by side results' },
  { path: 'funding', label: 'Funding', words: 'grants awards nih nsf' },
  { path: 'nearby', label: 'Trials recruiting near a place', words: 'nearby sites map' },
  { path: 'quarter', label: 'Quarter in review', words: 'what changed' },
];

/**
 * What the search box (Ctrl+K) finds besides the app bar's pages, the workspaces and the settings: the other pages, listed companies by name or ticker, drugs and
 * conditions by any of their names, programs, Catalogs entries, saved views and records.
 */
@Injectable({ providedIn: 'root' })
export class Search implements PaletteSource<Found> {
  private readonly explore = inject(ExploreApi);
  private readonly markets = inject(MarketsApi);
  private readonly programs = inject(ProgramsApi);
  private readonly follows = inject(FollowsApi);
  private readonly catalogs = inject(CatalogService);
  private readonly workspaces = inject(WorkspaceService);

  private readonly loaded = signal<Lists | null>(null);
  private readonly slug = computed(() => this.workspaces.current()?.slug ?? '');
  /** Never another workspace's. */
  private readonly lists = computed(() =>
    this.loaded()?.slug === this.slug() ? this.loaded() : null
  );

  opened(): void {
    const slug = this.slug();
    if (!slug || this.lists()) return;
    forkJoin({
      companies: this.markets.companies(slug),
      programs: this.programs.list(slug),
      views: this.follows.views(slug),
    }).subscribe({
      next: (lists) => this.loaded.set({ slug, ...lists }),
      // Records and subjects are still found; the next opening asks again.
      error: () => undefined,
    });
  }

  find(query: string) {
    const slug = this.slug();
    return {
      subjects: this.explore.subjects(slug, NO_FILTERS, { search: query, limit: SHOWN }),
      tools: this.catalogs.find(slug, query),
      records: this.explore.query(slug, { ...NO_FILTERS, q: query }, {}, null, SHOWN),
    };
  }

  groups(query: string, found: Partial<Found> | null): readonly PaletteGroup[] {
    const slug = this.slug();
    if (!slug) return [];
    const { companies = [], programs = [], views = [] } = this.lists() ?? {};
    const explore = ['/w', slug, 'explore'];
    const saved: PaletteGroup = {
      name: 'Saved views',
      items: rankBy(views, (view) => view.name, query)
        .slice(0, SHOWN)
        .map((view) => ({
          key: `view:${view.id}`,
          label: view.name,
          link: explore,
          queryParams: viewQueryParams(view.query),
        })),
    };
    if (!query) return [saved];
    const { subjects: named, tools, records } = found ?? {};
    const subjects = named?.items ?? [];
    return [
      {
        name: 'More pages',
        items: rankBy(PAGES, (page) => `${page.label} ${page.words}`, query).map((page) => ({
          key: `page:${page.path}`,
          label: page.label,
          link: ['/w', slug, page.path],
        })),
      },
      {
        name: 'Companies',
        items: rankBy(companies, (company) => `${company.symbol} ${company.name}`, query)
          .slice(0, SHOWN)
          .map((company) => ({
            key: `company:${company.symbol}`,
            label: company.name,
            detail: company.symbol,
            link: ['/w', slug, 'c', company.symbol],
          })),
      },
      {
        name: 'Treatments, conditions and organizations',
        items: [
          ...subjects.map((subject) => ({
            key: `subject:${subject.id}`,
            label: subject.label,
            detail: `${SUBJECT_KINDS[subject.kind]} · ${formatNumber(subject.count)}`,
            link: ['/w', slug, 's', subject.id],
          })),
          ...(subjects.length ? [] : (records?.closestNames ?? [])).map((name) => ({
            key: `subject:${name.id}`,
            label: name.label,
            detail: 'Did you mean this?',
            link: ['/w', slug, 's', name.id],
          })),
        ],
      },
      {
        name: 'Programs',
        items: rankBy(programs, (program) => [program.name, ...program.aliases].join(' '), query)
          .slice(0, SHOWN)
          .map((program) => ({
            key: `program:${program.id}`,
            label: program.name,
            detail: program.category,
            link: ['/w', slug, 'programs', program.id],
          })),
      },
      {
        name: 'Catalogs',
        items: (tools?.items ?? []).slice(0, SHOWN).map((tool) => ({
          key: `tool:${tool.id}`,
          label: tool.name,
          detail: tools?.catalogs?.find((c) => c.id === tool.memberships[0]?.catalogId)?.name,
          link: ['/w', slug, 'catalogs'],
          queryParams: { item: tool.id },
        })),
      },
      saved,
      {
        name: 'Records',
        items: [
          ...(records?.items ?? []).map((record) => ({
            key: `record:${record.id}`,
            label: record.title,
            detail: record.date,
            link: ['/w', slug, 'd', record.id],
          })),
          {
            key: 'explore',
            label: `Search Explore for “${query}”`,
            link: explore,
            queryParams: { q: query },
          },
          {
            key: 'funding',
            label: `Who gets research funding for “${query}”`,
            link: ['/w', slug, 'funding'],
            queryParams: { q: query },
          },
          {
            key: 'nearby',
            label: `Trials recruiting near a place for “${query}”`,
            link: ['/w', slug, 'nearby'],
            queryParams: { q: query },
          },
          {
            key: 'quarter',
            label: `What changed this quarter for “${query}”`,
            link: ['/w', slug, 'quarter'],
            queryParams: { q: query },
          },
        ],
      },
    ];
  }
}

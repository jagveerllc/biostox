import { OrganizationLinkComponent } from '../organization-link.component';
import { ConnectionMapComponent } from './connection-map.component';
import { ExploreMetrics } from '../explore-metrics';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  linkedSignal,
  output,
} from '@angular/core';
import {
  type ExploreDevelopment,
  type ExploreSubject,
  SUBJECT_KINDS,
  type SubjectKind,
} from '@/core/intelligence/explore.types';
import { RouterLink } from '@angular/router';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

/** How long typing in the subject search waits before it asks the server. */
export const SUBJECT_SEARCH_DEBOUNCE_MS = 250;

export interface SubjectDirectory {
  status: 'idle' | 'loading' | 'ready' | 'error';
  items: ExploreSubject[];
  total: number;
  kindCounts: Partial<Record<SubjectKind, number>>;
  hasMore: boolean;
  moreStatus: 'idle' | 'loading' | 'error';
}

const KINDS: { kind: SubjectKind; label: string }[] = [
  { kind: 'Organization', label: 'Organizations' },
  { kind: 'Intervention', label: 'Treatments' },
  { kind: 'Condition', label: 'Conditions' },
  { kind: 'Product', label: 'Products' },
  { kind: 'Technology', label: 'Technology' },
  { kind: 'Other', label: 'Other subjects' },
];

/**
 * Network: subjects named by the results (organizations, treatments, conditions, …), counted by the server
 * (`subjects`). A selected subject narrows the results and lists the subjects its developments also
 * name; selecting one of those moves the focus to it.
 */
@Component({
  selector: 'app-discovery-network',
  imports: [RegionNumberPipe, RouterLink, ConnectionMapComponent, OrganizationLinkComponent],
  templateUrl: './discovery-network.component.html',
  styleUrl: './discovery-network.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiscoveryNetworkComponent {
  readonly directory = input<SubjectDirectory>({
    status: 'idle',
    items: [],
    total: 0,
    kindCounts: {},
    hasMore: false,
    moreStatus: 'idle',
  });
  readonly subject = input<ExploreSubject | null>(null);
  readonly connections = input<ExploreSubject[]>([]);
  readonly connectionsLoading = input(false);
  readonly item = input<ExploreDevelopment | null>(null);
  readonly focusedIdentity = computed(() => {
    const focus = this.subject();
    if (focus?.kind !== 'Organization') return null;
    return focus.identity ?? this.item()?.subjects.find((s) => s.id === focus.id)?.identity;
  });
  /** Developments in the results (the subject's, when one is selected). */
  readonly total = input(0);
  readonly search = input('');
  readonly kind = input<SubjectKind | null>(null);
  readonly subjectSelected = output<string | null>();
  readonly searchChanged = output<string>();
  readonly kindChanged = output<SubjectKind | null>();
  readonly moreRequested = output<void>();
  readonly resultsRequested = output<void>();
  readonly slug = input('');
  readonly kinds = KINDS;
  readonly kindNames = SUBJECT_KINDS;
  readonly metrics = inject(ExploreMetrics, { optional: true });
  readonly query = linkedSignal(() => this.search());
  readonly allCount = computed(() =>
    Object.values(this.directory().kindCounts).reduce((sum, n) => sum + (n ?? 0), 0)
  );
  /** The ring covers every subject matching the search, even when just one kind is selected. */
  readonly segments = computed(() => {
    const total = this.allCount();
    let offset = 0;
    return KINDS.map(({ kind }) => {
      const share = total ? (this.count(kind) / total) * 100 : 0;
      const segment = { kind, offset, share };
      offset += share;
      return segment;
    });
  });
  /** The open item's subjects, one card per subject with every relation it has. */
  readonly itemSubjects = computed(() => {
    const subjects = new Map<
      string,
      { id: string; label: string; kind: SubjectKind; relations: string[] }
    >();
    for (const s of this.item()?.subjects ?? []) {
      const entry = subjects.get(s.id) ?? {
        id: s.id,
        label: s.means ?? s.label,
        kind: s.kind,
        relations: [],
      };
      if (!entry.relations.includes(s.relation)) entry.relations.push(s.relation);
      subjects.set(s.id, entry);
    }
    return [...subjects.values()];
  });
  private timer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.clearTimer());
  }

  count(kind: SubjectKind): number {
    return this.directory().kindCounts[kind] ?? 0;
  }
  type(value: string): void {
    this.query.set(value);
    this.clearTimer();
    this.timer = setTimeout(() => this.searchChanged.emit(value), SUBJECT_SEARCH_DEBOUNCE_MS);
  }
  resetSearch(): void {
    this.clearTimer();
    this.query.set('');
    this.searchChanged.emit('');
    this.kindChanged.emit(null);
  }
  private clearTimer(): void {
    if (this.timer !== null) clearTimeout(this.timer);
    this.timer = null;
  }
}

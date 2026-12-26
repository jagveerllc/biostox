import { convertToParamMap, type Params } from '@angular/router';
import { ATLAS_DOMAINS } from '@/core/intelligence/atlas.types';
import {
  DEVELOPMENT_KINDS,
  LENSES,
  windowLabel,
  type DiscoveryStructure,
} from '@/core/intelligence/explore.types';
import type { Follow, SavedViewQuery } from '@/core/follows/follows.types';
import {
  type ExploreUrlState,
  exploreQueryParams,
  lensParam,
  readExploreUrl,
} from '../explore/explore-url';
import { studyLabel } from '../explore/study-filters.component';

/** What Save view stores for Explore's current state: everything in its URL except the open item. */
export function savedViewQuery(state: ExploreUrlState): SavedViewQuery {
  return {
    lens: lensParam(state.lens),
    structure: state.structure,
    q: state.q || null,
    domains: state.domains,
    kinds: state.kinds,
    study: state.study,
    company: state.company,
    subject: state.subject,
    with: state.with,
    place: state.place,
    since: state.since,
  };
}

/** Explore's query parameters for a saved view, read the way Explore reads its URL (unknown values dropped). */
export function viewQueryParams(query: SavedViewQuery): Params {
  const raw: Params = {
    lens: query.lens,
    since: query.since,
    ...(query.structure ? { structure: query.structure } : {}),
    ...(query.q ? { q: query.q } : {}),
    ...(query.domains.length ? { domains: query.domains.join(',') } : {}),
    ...(query.kinds?.length ? { kinds: query.kinds.join(',') } : {}),
    ...(query.study?.length ? { study: query.study.join(',') } : {}),
    ...(query.company ? { company: query.company } : {}),
    ...(query.subject ? { subject: query.subject } : {}),
    ...(query.with ? { with: query.with } : {}),
    ...(query.place ? { place: query.place } : {}),
  };
  const params = exploreQueryParams(readExploreUrl(convertToParamMap(raw)));
  return Object.fromEntries(Object.entries(params).filter(([, value]) => value !== null));
}

/** A one-line description of a saved view: lens, structure, search, domains, kinds, studies, company and time window. */
export function describeView(
  query: SavedViewQuery,
  structures: readonly DiscoveryStructure[] = []
): string {
  const parts = [LENSES.find((lens) => lensParam(lens.id) === query.lens)?.label ?? query.lens];
  if (query.structure)
    parts.push(structures.find((s) => s.id === query.structure)?.label ?? query.structure);
  if (query.q) parts.push(`“${query.q}”`);
  if (query.domains.length)
    parts.push(
      query.domains.map((d) => ATLAS_DOMAINS.find((x) => x.id === d)?.label ?? d).join(', ')
    );
  if (query.kinds?.length)
    parts.push(
      query.kinds.map((k) => DEVELOPMENT_KINDS.find((x) => x.id === k)?.label ?? k).join(', ')
    );
  if (query.study?.length) parts.push(query.study.map(studyLabel).join(', '));
  if (query.company) parts.push(query.company);
  if (query.subject) parts.push(query.with ? 'two subjects' : 'one subject');
  if (query.place) parts.push('one place');
  parts.push(windowLabel(query.since));
  return parts.join(' · ');
}

/**
 * Where a follow opens: on the page of its subject, company, program or watched development, else in Explore over all
 * time (its default), with its structure in its lens or its domain as a filter. A view opens on the Saved views page,
 * which knows its query.
 */
export function followLink(
  slug: string,
  follow: Follow,
  structures: readonly DiscoveryStructure[] = []
): { commands: string[]; queryParams: Params } {
  const explore = ['/w', slug, 'explore'];
  switch (follow.kind) {
    case 'structure': {
      const lens = structures.find((s) => s.id === follow.targetId)?.lens;
      return {
        commands: explore,
        queryParams: {
          ...(lens && lens !== 'body' ? { lens: lensParam(lens) } : {}),
          structure: follow.targetId,
        },
      };
    }
    case 'subject':
      return { commands: ['/w', slug, 's', follow.targetId], queryParams: {} };
    case 'company':
      return { commands: ['/w', slug, 'c', follow.targetId], queryParams: {} };
    case 'domain':
      return { commands: explore, queryParams: { domains: follow.targetId, list: 'all' } };
    case 'program':
      return { commands: ['/w', slug, 'programs', follow.targetId], queryParams: {} };
    case 'development':
      return { commands: ['/w', slug, 'd', follow.targetId], queryParams: {} };
    default:
      return { commands: ['/w', slug, 'views'], queryParams: {} };
  }
}

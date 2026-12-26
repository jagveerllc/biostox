import type { ParamMap, Params } from '@angular/router';
import { ATLAS_DOMAINS } from '@/core/intelligence/atlas.types';
import {
  DEFAULT_LENS,
  DEFAULT_SINCE,
  EXPLORE_SINCE,
  canonicalKinds,
  canonicalStudy,
  type DiscoveryLensId,
  type ExploreFilters,
  type ExploreSort,
} from '@/core/intelligence/explore.types';
import { readQuarter } from '@/core/intelligence/quarter';

/** What Explore keeps in its URL. Everything else on the page is derived or local. */
export interface ExploreUrlState extends ExploreFilters {
  lens: DiscoveryLensId;
  item: string | null;
  /** The order of a search's results. */
  sort: ExploreSort;
  /** The list holds every match, not only the lens's own (`list=all`). */
  all: boolean;
}

/** The lens names in the URL. Production is `bioprocess` inside the app and in the collection. */
const LENS_PARAMS: Record<DiscoveryLensId, string> = {
  markets: 'markets',
  globe: 'globe',
  network: 'network',
  body: 'body',
  cell: 'cell',
  ecosystem: 'ecosystem',
  bioprocess: 'production',
  industry: 'industry',
  consumer: 'consumer',
  laboratory: 'laboratory',
};
/** A lens as the URL names it (`production` for the app's `bioprocess`). */
export function lensParam(id: DiscoveryLensId): string {
  return LENS_PARAMS[id];
}
const COMPANY = /^[A-Z0-9][A-Z0-9.-]{0,11}$/;
const PLACE = /^(-?\d{1,2}(?:\.\d+)?),(-?\d{1,3}(?:\.\d+)?)$/;

/** Reads the URL. Malformed or unknown values are dropped; ids are checked against the data later. */
export function readExploreUrl(params: ParamMap): ExploreUrlState {
  const lensParam = params.get('lens');
  const lens = (Object.keys(LENS_PARAMS) as DiscoveryLensId[]).find(
    (id) => LENS_PARAMS[id] === lensParam
  );
  const domains = new Set((params.get('domains') ?? '').split(','));
  const company = params.get('company');
  return {
    lens: lens ?? DEFAULT_LENS,
    structure: id(params.get('structure')),
    q: (params.get('q') ?? '').trim().slice(0, 200),
    domains: ATLAS_DOMAINS.map((domain) => domain.id).filter((domain) => domains.has(domain)),
    kinds: canonicalKinds((params.get('kinds') ?? '').split(',')),
    study: canonicalStudy((params.get('study') ?? '').split(',')),
    company: company && COMPANY.test(company) ? company : null,
    subject: id(params.get('subject')),
    with: params.get('subject') ? id(params.get('with')) : null,
    place: placeKey(params.get('place')),
    item: id(params.get('item')),
    since:
      EXPLORE_SINCE.find((since) => since === params.get('since')) ??
      readQuarter(params.get('since')) ??
      DEFAULT_SINCE,
    sort: params.get('sort') === 'newest' ? 'newest' : 'best',
    all: params.get('list') === 'all',
  };
}

/** Every Explore parameter, null when empty or the default, for `queryParamsHandling: 'merge'`. */
export function exploreQueryParams(state: ExploreUrlState): Params {
  return {
    lens: state.lens === DEFAULT_LENS ? null : LENS_PARAMS[state.lens],
    structure: state.structure,
    q: state.q || null,
    domains: canonicalDomains(state.domains).join(',') || null,
    kinds: canonicalKinds(state.kinds).join(',') || null,
    study: canonicalStudy(state.study).join(',') || null,
    company: state.company,
    subject: state.subject,
    with: state.with,
    place: state.place,
    item: state.item,
    since: state.since === DEFAULT_SINCE ? null : state.since,
    sort: state.q && state.sort === 'newest' ? 'newest' : null,
    list: state.all ? 'all' : null,
  };
}

/** The address of a page that takes Explore's filters but has kinds of its own. */
export function topicParams(filters: ExploreFilters): Params {
  return exploreQueryParams({
    ...filters,
    kinds: [],
    lens: DEFAULT_LENS,
    item: null,
    sort: 'best',
    all: false,
  });
}

/** Equal for two states that produce the same URL. */
export function exploreUrlKey(state: ExploreUrlState): string {
  return JSON.stringify(exploreQueryParams(state));
}

/** A place's key as the store writes it: `lat,lon` rounded half away from zero to exactly 4 decimal places. */
export function locationKey(latitude: number, longitude: number): string {
  return `${round(latitude)},${round(longitude)}`;
}

function placeKey(value: string | null): string | null {
  const match = value ? PLACE.exec(value) : null;
  if (!match) return null;
  const [latitude, longitude] = [Number(match[1]), Number(match[2])];
  return Math.abs(latitude) <= 90 && Math.abs(longitude) <= 180
    ? locationKey(latitude, longitude)
    : null;
}

function round(value: number): string {
  const rounded = (Math.sign(value) * Math.round(Math.abs(value) * 1e4)) / 1e4;
  return (rounded || 0).toFixed(4);
}

function id(value: string | null): string | null {
  const trimmed = value?.trim();
  return trimmed && trimmed.length <= 200 ? trimmed : null;
}

function canonicalDomains(domains: readonly string[]): string[] {
  return ATLAS_DOMAINS.map((domain) => domain.id).filter((domain) => domains.includes(domain));
}

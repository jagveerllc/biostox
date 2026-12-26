export interface CatalogDefinition {
  readonly id: string;
  readonly name: string;
  readonly description: string;
}

/** A catalog with the number of visible entries in it (search and tags don't change it). */
export interface CatalogSummary extends CatalogDefinition {
  readonly count: number;
}

/** A tag (the slug that filters and goes in the URL) with its display label from the API ("RNA biology"). */
export interface CatalogTagCount {
  readonly tag: string;
  readonly count: number;
  readonly label: string;
}

export interface CatalogMembership {
  readonly catalogId: string;
  readonly tags: readonly string[];
  /** Each tag's display label, in the same order as `tags`. */
  readonly tagLabels: readonly string[];
}

export interface CatalogSource {
  readonly title: string;
  readonly url: string;
  readonly accessedOn: string;
}

/** Where an entry came from. `suggestion` entries were proposed by users and approved by a curator. */
export type CatalogOrigin = 'curated' | 'biodev' | 'biotools' | 'suggestion';

/** One record per resource, with independently scoped tags in each catalog; the first membership is primary. */
export interface CatalogItem {
  readonly id: string;
  readonly name: string;
  readonly description: string;
  readonly website: string;
  readonly organization: string | null;
  readonly license: string | null;
  readonly origin: CatalogOrigin;
  readonly memberships: readonly CatalogMembership[];
  readonly sources: readonly CatalogSource[];
  readonly enrichment?: {
    readonly provider: string;
    readonly model: string;
    readonly promptVersion: string;
    readonly processedAt: string;
  } | null;
  /** Set for curators only. */
  readonly hidden?: boolean | null;
}

/** `GET /api/workspaces/{slug}/catalogs`: the counts come with the first page (no cursor) only. */
export interface CatalogPage {
  readonly catalogs: readonly CatalogSummary[] | null;
  readonly tags: readonly CatalogTagCount[] | null;
  readonly entries: number | null;
  readonly updatedAt: string | null;
  readonly items: readonly CatalogItem[];
  readonly total: number;
  readonly nextCursor: string | null;
}

/** The Catalogs URL state the API filters by. */
export interface CatalogQuery {
  readonly catalog: string | null;
  readonly q: string;
  readonly tags: readonly string[];
}

export type SuggestionStatus = 'pending' | 'approved' | 'rejected';

export interface NewCatalogSuggestion {
  readonly name: string;
  readonly url: string;
  readonly catalogId: string;
  readonly description: string;
}

/** A suggestion as its submitter and curators see it; it names neither the person nor the workspace. */
export interface CatalogSuggestion extends NewCatalogSuggestion {
  readonly id: string;
  readonly status: SuggestionStatus;
  readonly createdAt: string;
  readonly reviewedAt: string | null;
  readonly note: string | null;
  readonly itemId: string | null;
}

export interface CatalogSuggestionsPage {
  /** Every catalog a suggestion can go into. */
  readonly catalogs: readonly { readonly id: string; readonly name: string }[];
  readonly items: readonly CatalogSuggestion[];
  readonly nextCursor: string | null;
}

/** A name that records write, and the drug or condition a model thinks it means. */
export interface NameSuggestion {
  readonly id: string;
  readonly kind: 'Condition' | 'Intervention';
  readonly name: string;
  readonly means: string;
  readonly reason: string;
  readonly model: string;
  /** How many records write the name. */
  readonly records: number;
  readonly status: SuggestionStatus;
  readonly createdAt: string;
  readonly reviewedAt: string | null;
}

export interface NameSuggestionsPage {
  readonly items: readonly NameSuggestion[];
  readonly nextCursor: string | null;
}

export interface CatalogApproval {
  readonly catalogId: string;
  readonly tags: readonly string[];
  readonly name?: string;
  readonly description?: string;
  readonly organization?: string;
  readonly license?: string;
}

/** `rel` for links to an entry's website and sources: user-suggested links get `nofollow ugc`. */
export function linkRel(item: Pick<CatalogItem, 'origin'>): string {
  return item.origin === 'suggestion' ? 'noopener noreferrer nofollow ugc' : 'noopener noreferrer';
}

/**
 * A slug as words with a capital first letter, as the API labels a tag that has no label of its own. Only a fallback:
 * for a selected tag the API hasn't labelled yet and an unknown catalog id; shown tags use the API's labels.
 */
export function slugLabel(slug: string): string {
  const label = slug.replaceAll('-', ' ');
  return label.charAt(0).toUpperCase() + label.slice(1);
}

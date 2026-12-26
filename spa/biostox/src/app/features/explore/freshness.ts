import type { ExploreFreshness, ExploreSource } from '@/core/intelligence/explore.types';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

/** "just now", "5 min ago", "2 h ago", "3 days ago", or for a future time "in 3 h". Null for a bad date. */
export function relativeTime(iso: string, now = Date.now()): string | null {
  const time = Date.parse(iso);
  if (Number.isNaN(time)) return null;
  const delta = now - time;
  const span = Math.abs(delta);
  if (span < MINUTE) return delta >= 0 ? 'just now' : 'in a minute';
  const text =
    span < HOUR
      ? `${Math.round(span / MINUTE)} min`
      : span < DAY
        ? `${Math.round(span / HOUR)} h`
        : `${Math.round(span / DAY)} ${Math.round(span / DAY) === 1 ? 'day' : 'days'}`;
  return delta >= 0 ? `${text} ago` : `in ${text}`;
}

/** Explore's freshness line: "Updated 2 h ago · 4 sources", and how many fail. */
export function freshnessLine(freshness: ExploreFreshness, now = Date.now()): string {
  if (freshness.sources === 0) return 'Bundled collection · no live sources';
  const updated = freshness.updatedAt ? relativeTime(freshness.updatedAt, now) : null;
  return [
    updated ? `Updated ${updated}` : 'Not updated yet',
    `${freshness.sources} ${freshness.sources === 1 ? 'source' : 'sources'}`,
    ...(freshness.failing ? [`${freshness.failing} failing`] : []),
  ].join(' · ');
}

export type SourceHealth = 'bundled' | 'off' | 'failing' | 'waiting' | 'ok';

/** The bundled collection's source key: it ships with the release and never syncs. */
const BUNDLED = 'curated';

export function sourceHealth(source: ExploreSource): SourceHealth {
  if (source.key === BUNDLED) return 'bundled';
  if (!source.enabled) return 'off';
  if (source.lastError) return 'failing';
  return source.lastSuccessAt ? 'ok' : 'waiting';
}

/** Sources that fill Catalogs rather than Explore (bio.tools). */
const CATALOG_SOURCES: ReadonlySet<string> = new Set(['biotools']);

/** What a source's count counts, singular and plural. */
export function sourceUnit(source: ExploreSource): [string, string] {
  if (CATALOG_SOURCES.has(source.key)) return ['tool in Catalogs', 'tools in Catalogs'];
  // PubMed adds journal articles to stored studies, never records of its own.
  if (source.key === 'pubmed') return ['article on a study', 'articles on studies'];
  return ['development', 'developments'];
}

/** A source's error at its last check: what happened in words, and the short code when there is one. */
export function sourceError(
  source: ExploreSource
): { message: string; code: string | null } | null {
  if (!source.lastError) return null;
  // Older servers send "code: message" in one string; with a separate code, only that code is a prefix.
  const prefixed = /^([a-z0-9]+(?:-[a-z0-9]+)*): (.+)$/s.exec(source.lastError);
  const strip = !!prefixed && (!source.code || source.code === prefixed[1]);
  return {
    message: strip ? prefixed[2] : source.lastError,
    code: source.code ?? (strip ? prefixed[1] : null),
  };
}

/** One source's state in plain words, for the Sources drawer. */
export function sourceStatus(source: ExploreSource, now = Date.now()): string {
  const when = (iso: string | null) => (iso ? relativeTime(iso, now) : null);
  switch (sourceHealth(source)) {
    case 'bundled':
      return 'Bundled with this release; it doesn’t update on its own.';
    case 'off':
      return 'Turned off on this instance.';
    case 'failing': {
      const attempt = when(source.lastAttemptAt);
      const success = when(source.lastSuccessAt);
      return [
        `The last check failed${attempt ? ` ${attempt}` : ''}.`,
        success ? `Last updated ${success}.` : 'It has not updated yet.',
        'Other sources keep updating.',
      ].join(' ');
    }
    case 'waiting':
      return 'Waiting for its first update.';
    default:
      return `Updated ${when(source.lastSuccessAt)}.`;
  }
}

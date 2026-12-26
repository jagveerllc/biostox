// The Biostox API as one person (docs/api.md), for setting up and checking what the browser does.
import { lastChange, userToken } from './accounts.ts';
import { APP } from './env.ts';

export type Result<T = unknown> = { status: number; json: T; text: string; headers: Headers };

export type Workspace = {
  id: string;
  slug: string;
  name: string;
  kind: 'Personal' | 'Team';
  role: string;
  externalId?: string | null;
  entitlements?: { included: boolean; tier: string; features: string[] };
};
export type ExploreResult = {
  total: number;
  items: { id: string; kind: string; title: string; date: string }[];
  nextCursor: string | null;
  facets: { lenses: Record<string, number>; kinds: Record<string, number> } | null;
  freshness: { updatedAt: string | null; sources: number; failing: number };
};
/** A page of Catalogs entries; the counts come with the first page only. */
export type CatalogPage = {
  catalogs: { id: string; name: string; count: number }[] | null;
  entries: number | null;
  items: { id: string; name: string; memberships: { catalogId: string; tags: string[]; tagLabels: string[] }[] }[];
  total: number;
  nextCursor: string | null;
};
export type Problem = { type: string; status: number; title?: string };

/** One person's API client. A token is used for a minute, or until a membership or a plan changes. */
export class Api {
  private token = '';
  private fetchedAt = 0;

  readonly username: string;

  constructor(username: string) {
    this.username = username;
  }

  private async auth(): Promise<string> {
    if (this.fetchedAt < Math.max(Date.now() - 60_000, lastChange())) {
      this.token = await userToken(this.username);
      this.fetchedAt = Date.now();
    }
    return this.token;
  }

  /** Any request under /api; never throws on an HTTP error. */
  async call<T = unknown>(method: string, path: string, body?: unknown): Promise<Result<T>> {
    const headers: Record<string, string> = { Authorization: `Bearer ${await this.auth()}` };
    let payload: string | undefined;
    if (body !== undefined) {
      headers['Content-Type'] = 'application/json';
      payload = JSON.stringify(body);
    }
    const res = await fetch(`${APP}/api${path}`, { method, headers, body: payload, redirect: 'manual' });
    const text = await res.text();
    let json: unknown = null;
    try {
      json = JSON.parse(text);
    } catch {
      /* not JSON */
    }
    return { status: res.status, json: json as T, text, headers: res.headers };
  }

  /** A request that must succeed (2xx); returns the JSON body. */
  async ok<T = unknown>(method: string, path: string, body?: unknown): Promise<T> {
    const r = await this.call<T>(method, path, body);
    if (r.status < 200 || r.status >= 300) throw new Error(`${this.username}: ${method} ${path} → ${r.status} ${r.text.slice(0, 500)}`);
    return r.json;
  }

  get = <T = unknown>(path: string) => this.ok<T>('GET', path);
  post = <T = unknown>(path: string, body?: unknown) => this.ok<T>('POST', path, body);

  workspaces = () => this.get<Workspace[]>('/workspaces');

  /** The Explore query. The request rejects unknown members, so only known ones go in. */
  explore = (
    slug: string,
    body: {
      q?: string;
      structure?: string;
      domains?: string[];
      kinds?: string[];
      study?: string[];
      company?: string;
      subject?: string;
      place?: string;
      since?: string;
      limit?: number;
    } = {}
  ) =>
    this.call<ExploreResult>('POST', `/workspaces/${slug}/explore/query`, body);

  /** The organizations, treatments and conditions that records name. */
  subjects = (slug: string, body: { q?: string; kind?: string }) =>
    this.post<{ items: { id: string; label: string }[] }>(`/workspaces/${slug}/explore/subjects`, body);

  /** A page of Catalogs entries; `query` is the query string (`catalog=ml-models&tags=…`). */
  catalogs = (slug: string, query = '') =>
    this.call<CatalogPage>('GET', `/workspaces/${slug}/catalogs${query ? `?${query}` : ''}`);
}

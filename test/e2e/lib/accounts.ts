// What people do in Accounts, through its stand-in's test API (README.md in @jagveerllc/platform's test-accounts).
import { ACCOUNTS } from './env.ts';

export type Role = 'viewer' | 'member' | 'admin' | 'owner';
type Person = { username: string; workspaces: { slug: string; kind: 'personal' | 'team' }[] };
export type Team = { id: string; slug: string; name: string };

/** The catalog curator: compose.e2e.yaml lists the subject of this username in Catalogs:Curators. */
export const CURATOR = 'cora';

/** One request to the test API that must succeed. */
export async function accounts<T = unknown>(method: string, path: string, body?: object): Promise<T> {
  const res = await fetch(`${ACCOUNTS}/test${path}`, {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: body && JSON.stringify(body),
  });
  const text = await res.text();
  if (!res.ok) throw new Error(`Accounts: ${method} ${path} → ${res.status} ${text}`);
  return (text ? JSON.parse(text) : null) as T;
}

let changedAt = 0;
/** When this process last changed a membership or a plan. Tokens from before it are out of date. */
export const lastChange = () => changedAt;

/** A change of someone's workspaces. The app compares tokens by the second, so the next token has to be in a new one. */
async function change<T>(method: string, path: string, body?: object): Promise<T> {
  const result = await accounts<T>(method, path, body);
  await new Promise((resolve) => setTimeout(resolve, 1_000 - (Date.now() % 1_000)));
  changedAt = Date.now();
  return result;
}

/** The person with this username, new or known. Returns the slug of their Personal workspace. */
export async function ensurePerson(username: string): Promise<string> {
  const { workspaces } = await accounts<Person>('POST', '/people', { username });
  return workspaces.find((w) => w.kind === 'personal')!.slug;
}

/** A new team, so its follows, New markers, views and API keys start empty. Someone else owns it. */
export async function newTeam(name: string, members: Record<string, Role>): Promise<Team> {
  for (const username of ['olga', ...Object.keys(members)]) await ensurePerson(username);
  const slug = `${name.toLowerCase().replaceAll(' ', '-')}-${Date.now().toString(36)}`;
  return change<Team>('POST', '/teams', { name, slug, owner: 'olga', members });
}

export const setRole = (team: Team, username: string, role: Role) =>
  change('PUT', `/workspaces/${team.id}/members/${username}`, { role });
export const removeMember = (team: Team, username: string) =>
  change('DELETE', `/workspaces/${team.id}/members/${username}`);
/** Changes what the team's plan includes. */
export const changePlan = (team: Team, plan: { features?: string[]; included?: boolean }) =>
  change('PATCH', `/workspaces/${team.id}`, plan);

/** An access token for the person, as their browser would get it now. */
export async function userToken(username: string): Promise<string> {
  return (await accounts<{ access_token: string }>('POST', `/people/${username}/tokens`)).access_token;
}

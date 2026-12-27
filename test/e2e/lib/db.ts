// SQL against the stack's PostgreSQL, and its web server's log. The stack is found from APP itself: the compose project of the container that
// publishes APP's port (else COMPOSE_PROJECT_NAME), and that project's services, so neither COMPOSE_FILE nor
// COMPOSE_PROJECT_NAME has to be exported.
import { execFileSync } from 'node:child_process';
import { APP } from './env.ts';

const containers = new Map<string, string>();

function docker(args: string[]): string {
  return execFileSync('docker', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
}

const firstLine = (text: string) => text.split('\n')[0]?.trim() ?? '';

/** The compose project serving APP. */
export function composeProject(): string {
  const url = new URL(APP);
  const port = url.port || (url.protocol === 'https:' ? '443' : '80');
  let project = '';
  try {
    project = firstLine(docker(['ps', '--filter', `publish=${port}`, '--format', '{{.Label "com.docker.compose.project"}}']));
  } catch {
    /* no docker here: fall back to the environment */
  }
  project ||= process.env['COMPOSE_PROJECT_NAME'] ?? '';
  if (!project) throw new Error(`No compose container publishes port ${port} (APP=${APP}) and COMPOSE_PROJECT_NAME isn't set.`);
  return project;
}

function container(service: string): string {
  const known = containers.get(service);
  if (known) return known;
  const project = composeProject();
  const name = firstLine(
    docker([
      'ps',
      '--filter',
      `label=com.docker.compose.project=${project}`,
      '--filter',
      `label=com.docker.compose.service=${service}`,
      '--format',
      '{{.Names}}',
    ])
  );
  if (!name) throw new Error(`The compose project ${project} has no running ${service} service.`);
  containers.set(service, name);
  return name;
}

/** What nginx logged in the last two minutes. */
export function webServerLog(): string {
  return docker(['logs', '--since', '2m', container('frontend')]);
}

/** Runs one statement as the app's database user and returns psql's unaligned output. */
export function sql(statement: string): string {
  return docker(['exec', '-i', container('postgres'), 'psql', '-U', 'biostox', '-d', 'biostox', '-v', 'ON_ERROR_STOP=1', '-At', '-c', statement]);
}

/**
 * Stored records from the sources whose rule links the worker hasn't yet brought up to the newest classification
 * revision: the bundled ones, on a new stack, until its first ingestion pass has reclassified them.
 */
export function pendingReclassification(): number {
  return Number(
    sql(
      `SELECT count(*) FROM "Developments" WHERE "SourceKey" <> 'curated' ` +
        `AND "ClassificationRevision" < (SELECT max("ClassificationRevision") FROM "Developments")`
    )
  );
}

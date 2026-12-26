// Runs once before every project: waits for the worker's first passes over the stubs (each live source tried,
// bio.tools' entries in Catalogs, the bundled records reclassified, market data cached, a
// decision date and a meeting of the FDA's read), so no scenario counts records
// while they are still arriving.
import { ensurePerson } from './accounts.ts';
import { Api } from './api.ts';
import { pendingReclassification } from './db.ts';

/** How long the first passes may take on a new stack. */
const INGESTION_MS = Number(process.env['E2E_INGESTION_MS'] ?? 240_000);

export type SourceStatus = { key: string; label: string; enabled: boolean; lastAttemptAt: string | null; lastSuccessAt: string | null; lastError: string | null };

export default async function globalSetup(): Promise<void> {
  const slug = await ensurePerson('demo');
  const demo = new Api('demo');
  const deadline = Date.now() + INGESTION_MS;
  for (;;) {
    const live = (await demo.get<SourceStatus[]>(`/workspaces/${slug}/explore/sources`)).filter((s) => s.enabled && s.key !== 'curated');
    const waiting = live.filter((s) => !s.lastAttemptAt).map((s) => s.label);
    if ((await demo.call('GET', `/workspaces/${slug}/catalogs/items/biotools-prodigy`)).status !== 200) waiting.push('bio.tools');
    if (!(await demo.get<{ bars: unknown[] | null }>(`/workspaces/${slug}/markets/ABBV`)).bars?.length) waiting.push('market data');
    if ((await demo.post<{ total: number }>(`/workspaces/${slug}/explore/readouts`, { list: 'FdaDates' })).total < 2) waiting.push('the FDA’s dates');
    if (pendingReclassification() > 0) waiting.push('reclassification');
    if (waiting.length === 0) return;
    if (Date.now() > deadline)
      throw new Error(
        `The worker hasn't finished its first pass over the stubs in ${INGESTION_MS / 1000} s (waiting for: ` +
          `${waiting.join(', ')}). Check the worker and stub-sources logs.`
      );
    await new Promise((resolve) => setTimeout(resolve, 2_000));
  }
}

// Ask with the stub model (compose.e2e.yaml), through the API and in the browser:
// - through the API: 202 with a run and a thread, the stub searches developments then answers citing the first one by
//   its title, the run holds the verified citation, the stream replays step, answer, done, and the stub saw exactly
//   two assistant_step calls;
// - in the browser: Ask on Explore streams the step, shows the answer and its source, and the source opens the
//   development's page;
// - the model choice (compose.e2e.yaml offers e2e-biostox-large, 2x usage): /api/config lists both models, a turn that
//   names the large one reaches the stub with it and counts twice its tokens in Accounts, an unknown model is 400, and the Model
//   menu sends the choice and remembers it.
import { expect, test } from '@playwright/test';
import { accounts, ensurePerson } from '../../lib/accounts.ts';
import { Api } from '../../lib/api.ts';
import { APP, OUT, STUB_MODEL } from '../../lib/env.ts';
import { signIn } from '../../lib/session.ts';

test.describe.configure({ mode: 'serial' });

type Citation = { number: number; id: string; kind: string; title: string; quote: string; verified: boolean };
type Run = {
  id: string;
  threadId: string;
  status: 'Running' | 'Succeeded' | 'Failed' | 'Cancelled';
  answer: string | null;
  citations: Citation[];
  stepLog: { tool: string; label: string }[];
};
type StubCall = { seq: number; schema: string | null; model: string };
type AiModel = { id: string; name: string; usageMultiplier: number; default: boolean };
const LARGE = 'e2e-biostox-large';

const demo = new Api('demo');
let slug = '';

async function stubCalls(since = 0): Promise<StubCall[]> {
  const res = await fetch(`${STUB_MODEL}/_calls?schema=assistant_step&since=${since}`);
  expect(res.ok, `the stub model's call log at ${STUB_MODEL}`).toBe(true);
  return (await res.json()) as StubCall[];
}

async function finished(runId: string): Promise<Run> {
  const read = () => demo.ok<Run>('GET', `/workspaces/${slug}/assistant/runs/${runId}`);
  await expect.poll(async () => (await read()).status, { timeout: 30_000 }).not.toBe('Running');
  return read();
}

test.beforeAll(async () => {
  slug = await ensurePerson('demo');
});

test('ask through the API: the stub searches, then answers with a verified citation', async () => {
  const before = (await stubCalls()).at(-1)?.seq ?? 0;

  const started = await demo.call<{ runId: string; threadId: string }>('POST', `/workspaces/${slug}/assistant/turns`, {
    question: 'What is the newest development?',
  });
  expect(started.status).toBe(202);
  const run = await finished(started.json.runId);

  expect(run.status).toBe('Succeeded');
  expect(run.threadId).toBe(started.json.threadId);
  expect(run.answer).toBe('Answered by the stub model [1].');
  expect(run.stepLog.map((s) => s.tool)).toEqual(['search_developments']);
  expect(run.citations).toEqual([expect.objectContaining({ number: 1, kind: 'development', verified: true })]);
  const [citation] = run.citations;
  expect(citation!.title).toContain(citation!.quote);
  expect((await demo.call('GET', `/workspaces/${slug}/explore/developments/${citation!.id}`)).status).toBe(200);
  expect(await stubCalls(before)).toHaveLength(2);

  const stream = await demo.call('GET', `/workspaces/${slug}/assistant/runs/${run.id}/stream`);
  const events = stream.text
    .split('\n')
    .filter((line) => line.startsWith('event: '))
    .map((line) => line.slice(7));
  expect(events).toEqual(['step', 'answer', 'done', 'end']);
});

test('Ask on Explore: the answer and a source that opens the development', async ({ browser }) => {
  const { page, context } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` });
  await page.getByTestId('ask-open').click();
  const panel = page.getByTestId('ask-panel');
  await expect(panel).toBeVisible();

  await panel.getByTestId('assistant-input').fill('What is the newest development?');
  await panel.getByTestId('assistant-send').click();

  await expect(panel.getByTestId('assistant-answer').last()).toHaveText('Answered by the stub model [1].', { timeout: 30_000 });
  await expect(panel.getByTestId('assistant-steps').last()).toContainText('Searching developments');
  const sources = panel.getByTestId('assistant-sources').last();
  await expect(sources).not.toContainText('Quote not found');
  const source = sources.getByRole('link').first();
  const title = (await source.textContent())?.trim() ?? '';
  expect(title.length).toBeGreaterThan(0);
  await page.screenshot({ path: `${OUT}ask-answer.png` });

  await source.click();
  await expect(page).toHaveURL(new RegExp(`/w/${slug}/d/[^/?]+$`));
  await expect(page.getByTestId('development-page').locator('h1')).toContainText(title.slice(0, 40));
  await context.close();
});

/** The ai_tokens charged so far: what Accounts was told each model call used. */
async function aiTokens(): Promise<number> {
  const usage = await accounts<{ state: string; used: number }[]>('GET', '/usage');
  return usage.filter((u) => u.state === 'committed').reduce((sum, u) => sum + u.used, 0);
}

test('a chosen model answers, and counts twice its tokens; an unknown one is refused', async () => {
  const config = (await (await fetch(`${APP}/api/config`)).json()) as { settings: { ai: { models: AiModel[] } } };
  expect(config.settings.ai.models).toEqual([
    { id: 'e2e-biostox', name: 'E2e Biostox', usageMultiplier: 1, default: true },
    { id: LARGE, name: 'E2E Large', usageMultiplier: 2, default: false },
  ]);
  const before = (await stubCalls()).at(-1)?.seq ?? 0;
  const used = await aiTokens();

  const started = await demo.call<{ runId: string }>('POST', `/workspaces/${slug}/assistant/turns`, {
    question: 'What is the newest development?',
    model: LARGE,
  });
  expect(started.status).toBe(202);
  expect((await finished(started.json.runId)).status).toBe('Succeeded');

  expect((await stubCalls(before)).map((c) => c.model)).toEqual([LARGE, LARGE]);
  // Two calls of 1,000 prompt and 200 output tokens, twice.
  await expect.poll(aiTokens).toBe(used + 4_800);

  const refused = await demo.call('POST', `/workspaces/${slug}/assistant/turns`, { question: 'Hi', model: 'gpt-unknown' });
  expect(refused.status).toBe(400);
  expect(refused.text).toContain('model');
});

test('the Model menu sends the model picked and remembers it', async ({ browser }) => {
  const { page, context } = await signIn(browser, 'demo', { path: `/w/${slug}/explore` });
  await page.getByTestId('ask-open').click();
  const panel = page.getByTestId('ask-panel');
  const menu = panel.getByLabel('Model');
  await expect(menu).toHaveValue('e2e-biostox');
  await expect(menu.locator('option')).toHaveText(['E2e Biostox', 'E2E Large (2x usage)']);
  await menu.selectOption(LARGE);
  const before = (await stubCalls()).at(-1)?.seq ?? 0;

  await panel.getByTestId('assistant-input').fill('What is the newest development?');
  await panel.getByTestId('assistant-send').click();
  await expect(panel.getByTestId('assistant-answer').last()).toHaveText('Answered by the stub model [1].', { timeout: 30_000 });
  expect((await stubCalls(before)).map((c) => c.model)).toEqual([LARGE, LARGE]);
  await page.screenshot({ path: `${OUT}ask-model.png` });

  await page.reload();
  await page.getByTestId('ask-open').click();
  await expect(page.getByTestId('ask-panel').getByLabel('Model')).toHaveValue(LARGE);
  await context.close();
});

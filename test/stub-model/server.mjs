// @ts-check
// The end-to-end stub model, for tests only: never shipped, no dependencies. It answers
// OpenAI-compatible chat completions as the backend's `openai` provider sends them (Ai:BaseUrl
// http://<host>:<port>/v1, Ai:Model e2e-biostox, Ai:Models e2e-biostox-large), and reads Ask's prompt markup.
//
//   POST /v1/chat/completions   (also /chat/completions)
//     model other than e2e-biostox or       404 model_not_found
//       e2e-biostox-large                   (the two answer alike; the call log says which one was asked)
//     response_format json_schema
//       named assistant_step                Ask's steps, read from the markup outside CDATA: without a
//                                           <tool_result name="search_developments"> yet,
//                                           {kind: tool, tool: search_developments, args: {since: all, limit: 5}};
//                                           then {kind: answer, answer: "Answered by the stub model [1].", citations:
//                                           [{id, quote}]} citing the first development of that result, its title cut at
//                                           a word to at most 120 characters as the quote. No development in it: an
//                                           answer "The stub model found nothing to cite." without citations
//       named subject_names                 the worker's question what names mean: the first name in it means
//                                           Dexamethasone, whatever it is, so that a curator has something to refuse
//       any other name                      {} (no other caller asks for JSON in the end-to-end stack)
//     anything else                         plain text "Stub reply #<n>."
//     usage                                 1,000 prompt + 200 completion tokens, every time
//   GET  /v1/models                         the two models
//   GET  /_calls[?schema=&since=]           the calls so far, oldest first (filters: schema name, seq)
//   GET  /health                            200 {"status": "ok"}
//
// Environment: STUB_HOST (127.0.0.1; the prompts in /_calls hold source text), PORT (8080).
import http from 'node:http';
import { pathToFileURL } from 'node:url';

/**
 * @typedef {{ seq: number, at: string, model: string, schema: string | null, prompt: string, content: string }} Call
 * @typedef {{ status?: number }} StatusError
 */

export const MODEL = 'e2e-biostox';
/** The second model the end-to-end stack offers (Ai:Models), to check that Ask's choice reaches the provider. */
export const LARGE_MODEL = 'e2e-biostox-large';
const MODELS = [MODEL, LARGE_MODEL];
export const ASSISTANT_SCHEMA = 'assistant_step';
export const NAMES_SCHEMA = 'subject_names';
export const NAMES_ANSWER = { answers: [{ n: 1, betterNames: ['Dexamethasone'], reason: 'The stub model says so.' }] };
export const USAGE = Object.freeze({ prompt_tokens: 1000, completion_tokens: 200, total_tokens: 1200 });
export const ANSWER = 'Answered by the stub model [1].';
export const NOTHING = 'The stub model found nothing to cite.';
export const MAX_QUOTE = 120;
const MAX_BODY = 8 * 1024 * 1024;
const CDATA_OPEN = '<![CDATA[';
const CDATA_CLOSE = ']]>';

/**
 * The prompt with every CDATA section blanked out (same length, so positions match): the markup the backend wrote.
 * A `]]>` in content is split across two sections by the backend, and each section is blanked whole.
 * @param {string} prompt
 */
export function markupOf(prompt) {
  return prompt.replace(/<!\[CDATA\[[\s\S]*?\]\]>/g, (section) => ' '.repeat(section.length));
}

/**
 * The content of the first CDATA element at or after `from`, with consecutive sections joined.
 * @param {string} text
 */
export function cdataContent(text, from = 0) {
  let at = text.indexOf(CDATA_OPEN, from);
  if (at < 0) return '';
  let content = '';
  while (text.startsWith(CDATA_OPEN, at)) {
    const start = at + CDATA_OPEN.length;
    const end = text.indexOf(CDATA_CLOSE, start);
    if (end < 0) return content + text.slice(start);
    content += text.slice(start, end);
    at = end + CDATA_CLOSE.length;
  }
  return content;
}

/**
 * The first development of a search_developments result (C16's Markdown: `1. **Title** · Kind · date · publisher ·
 * id \`id\``).
 * @param {string} result
 * @returns {{ id: string, title: string } | null}
 */
export function firstCard(result) {
  const match = /^1\. \*\*(.+?)\*\* · .*? · id `([^`]+)`/m.exec(result);
  return match ? { id: match[2] ?? '', title: match[1] ?? '' } : null;
}

/**
 * A quote from a title: the whole title when it is short, else cut at a word to at most 120 characters.
 * @param {string} title
 */
export function quoteOf(title) {
  const text = title.replace(/…$/, '').trim();
  if (text.length <= MAX_QUOTE) return text;
  const cut = text.lastIndexOf(' ', MAX_QUOTE);
  return text.slice(0, cut > 8 ? cut : MAX_QUOTE);
}

/**
 * Ask's next step for a prompt.
 * @param {string} prompt
 */
export function assistantStep(prompt) {
  const markup = markupOf(prompt);
  const at = markup.indexOf('<tool_result name="search_developments"');
  if (at < 0) return { kind: 'tool', tool: 'search_developments', args: { since: 'all', limit: 5 } };
  const card = firstCard(cdataContent(prompt, at));
  if (!card) return { kind: 'answer', answer: NOTHING, citations: [] };
  return { kind: 'answer', answer: ANSWER, citations: [{ id: card.id, quote: quoteOf(card.title) }] };
}

/**
 * The text of a chat message (a string, or OpenAI content parts).
 * @param {unknown} content
 */
function messageText(content) {
  if (typeof content === 'string') return content;
  if (Array.isArray(content)) return content.map((part) => (typeof part?.text === 'string' ? part.text : '')).join('');
  return '';
}

/** A stub model with its own call log. `handle` serves one request. */
export function createStubModel() {
  /** @type {Call[]} */
  const calls = [];
  let plain = 0;
  let seq = 0;

  /** @param {http.ServerResponse} res @param {number} status @param {unknown} body */
  const send = (res, status, body) => {
    res.writeHead(status, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(body));
  };
  /** @param {http.ServerResponse} res @param {number} status @param {string} message @param {string} code */
  const error = (res, status, message, code) => send(res, status, { error: { message, type: 'invalid_request_error', param: null, code } });

  /** @param {http.IncomingMessage} req @returns {Promise<string>} */
  const read = (req) =>
    new Promise((resolve, reject) => {
      /** @type {Buffer[]} */
      const chunks = [];
      let size = 0;
      req.on('data', (/** @type {Buffer} */ chunk) => {
        size += chunk.length;
        if (size > MAX_BODY) {
          reject(Object.assign(new Error('The request body is too large.'), { status: 413 }));
          req.destroy();
        } else chunks.push(chunk);
      });
      req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
      req.on('error', reject);
    });

  /** @param {any} body */
  function complete(body) {
    const prompt = /** @type {any[]} */ (body.messages ?? [])
      .filter((m) => m?.role === 'user')
      .map((m) => messageText(m.content))
      .join('\n');
    const format = body.response_format;
    const schema = format?.type === 'json_schema' ? (format.json_schema?.name ?? '') : null;
    const content =
      schema === ASSISTANT_SCHEMA
        ? JSON.stringify(assistantStep(prompt))
        : schema === NAMES_SCHEMA
          ? JSON.stringify(NAMES_ANSWER)
          : schema !== null
            ? '{}'
            : `Stub reply #${++plain}.`;
    calls.push({ seq: ++seq, at: new Date().toISOString(), model: body.model, schema, prompt, content });
    return {
      id: `chatcmpl-stub-${seq}`,
      object: 'chat.completion',
      created: Math.floor(Date.now() / 1000),
      model: body.model,
      choices: [{ index: 0, message: { role: 'assistant', content, refusal: null }, finish_reason: 'stop' }],
      usage: { ...USAGE },
    };
  }

  /** @param {http.IncomingMessage} req @param {http.ServerResponse} res */
  async function handle(req, res) {
    const url = new URL(req.url ?? '/', 'http://stub');
    const path = url.pathname;
    if (req.method === 'GET' && path === '/health') return send(res, 200, { status: 'ok' });
    if (req.method === 'GET' && path === '/_calls') {
      const schema = url.searchParams.get('schema');
      const since = Number(url.searchParams.get('since') ?? 0);
      return send(res, 200, calls.filter((c) => c.seq > since && (schema === null || c.schema === schema)));
    }
    if (req.method === 'GET' && (path === '/v1/models' || path === '/models'))
      return send(res, 200, { object: 'list', data: MODELS.map((id) => ({ id, object: 'model', created: 0, owned_by: 'biostox-e2e' })) });
    if (path !== '/v1/chat/completions' && path !== '/chat/completions') return error(res, 404, `No route ${path}.`, 'not_found');
    if (req.method !== 'POST') return error(res, 405, 'Use POST.', 'method_not_allowed');

    /** @type {any} */
    let body;
    try {
      body = JSON.parse(await read(req));
    } catch (e) {
      const status = /** @type {StatusError} */ (e).status;
      return status ? error(res, status, /** @type {Error} */ (e).message, 'too_large') : error(res, 400, 'The body is not JSON.', 'invalid_json');
    }
    if (body === null || typeof body !== 'object' || Array.isArray(body)) return error(res, 400, 'The body is not a JSON object.', 'invalid_json');
    if (!MODELS.includes(body.model))
      return error(res, 404, `The model \`${body.model}\` does not exist; use ${MODELS.join(' or ')}.`, 'model_not_found');
    if (!Array.isArray(body.messages) || body.messages.length === 0) return error(res, 400, 'messages is required.', 'invalid_messages');
    if (body.stream === true) return error(res, 400, 'The stub model does not stream.', 'stream_unsupported');
    return send(res, 200, complete(body));
  }

  return { handle, calls };
}

/**
 * Starts the server; resolves once it listens.
 * @returns {Promise<{ server: http.Server, handle: (req: http.IncomingMessage, res: http.ServerResponse) => Promise<void>, calls: Call[] }>}
 */
export function startStubModel(port = Number(process.env.PORT ?? 8080), host = process.env.STUB_HOST || '127.0.0.1') {
  const stub = createStubModel();
  const server = http.createServer((req, res) => {
    stub.handle(req, res).catch((e) => {
      if (!res.headersSent) res.writeHead(500, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ error: { message: String(e instanceof Error ? e.message : e), type: 'server_error', code: 'internal' } }));
    });
  });
  return new Promise((resolve) => server.listen(port, host, () => resolve({ server, ...stub })));
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const { server } = await startStubModel();
  const address = server.address();
  console.log(`stub model ${MODEL} on :${typeof address === 'object' && address ? address.port : ''}`);
  const stop = () => server.close(() => process.exit(0));
  process.on('SIGTERM', stop);
  process.on('SIGINT', stop);
}

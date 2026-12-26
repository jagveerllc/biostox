// The MCP server at /mcp (docs/agents.md), as an MCP client reaches it through the frontend's nginx.
import { APP } from './env.ts';

export type JsonRpc = { result?: Record<string, unknown>; error?: { message: string } };
export type ToolResult = {
  isError?: boolean;
  structuredContent: Record<string, unknown> & { total?: number; items?: { id: string; title?: string }[] };
  content: { text: string }[];
};

/** One JSON-RPC message posted to /mcp as an MCP client sends it; the answer comes as JSON or one SSE event. */
export async function mcp(bearer: string, method: string, params: object = {}): Promise<{ status: number; message: JsonRpc | null; headers: Headers }> {
  const res = await fetch(`${APP}/mcp`, {
    method: 'POST',
    headers: { Authorization: `Bearer ${bearer}`, 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream' },
    body: JSON.stringify({ jsonrpc: '2.0', id: 1, method, params }),
  });
  const text = await res.text();
  const body = (res.headers.get('content-type') ?? '').startsWith('text/event-stream')
    ? text
        .split('\n')
        .filter((line) => line.startsWith('data:'))
        .map((line) => line.slice(5).trim())
        .join('\n')
    : text;
  let message: JsonRpc | null = null;
  try {
    message = JSON.parse(body) as JsonRpc;
  } catch {
    /* a refusal's problem body, or nothing */
  }
  return { status: res.status, message, headers: res.headers };
}

/** A tools/call that must answer 200; returns the tool's result. */
export async function callTool(bearer: string, name: string, args: object): Promise<ToolResult> {
  const called = await mcp(bearer, 'tools/call', { name, arguments: args });
  if (called.status !== 200) throw new Error(`tools/call ${name} → ${called.status}`);
  return called.message?.result as ToolResult;
}

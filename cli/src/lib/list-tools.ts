// The editor's AI tools: MCP `tools/list` on the server, cached in `<project>/.ai-game-dev/tools.json` so the list
// (and each tool's input schema and behaviour hints) is available while the editor is closed. Library-safe: no console
// output, no exit.

import * as fs from 'fs';
import * as path from 'path';
import { ensureAiGameDevGitignore, networkFailureReason, serverErrorText } from '@baizor/gamedev-cli-core';
import { CALLER_DEADLINE_ONLY } from '../utils/long-call.js';
import { isLegalRefusal } from '../utils/legal-refusal.js';
import { withoutToken } from '../utils/probe.js';
import { SKILL_FAMILIES } from '../utils/skills.js';

const HINT_KEYS = ['readOnlyHint', 'destructiveHint', 'idempotentHint', 'openWorldHint'] as const;

/** The MCP behaviour hints a tool declares in `tools/list` `annotations`; a hint it does not declare is absent. */
export type ToolAnnotations = Partial<Record<(typeof HINT_KEYS)[number], boolean>>;

export interface ToolInfo {
  name: string;
  title?: string;
  description: string;
  inputSchema?: { type?: string; properties?: Record<string, { type?: string | string[]; description?: string }>; required?: string[] };
  /** Behaviour hints from MCP `tools/list`; absent when the tool declares none or the list is the built-in one. */
  annotations?: ToolAnnotations;
}

/** The boolean behaviour hints of a `tools/list` entry's `annotations`, or undefined when it has none. */
export function pickAnnotations(annotations: unknown): ToolAnnotations | undefined {
  if (typeof annotations !== 'object' || annotations === null) return undefined;
  const picked: ToolAnnotations = {};
  for (const key of HINT_KEYS) {
    const value = (annotations as Record<string, unknown>)[key];
    if (typeof value === 'boolean') picked[key] = value;
  }
  return Object.keys(picked).length > 0 ? picked : undefined;
}

/**
 * One word for what a tool does to the project, from its hints: `read-only`, `destructive` (may delete or overwrite),
 * `modifies` (changes the project, never destroys), or undefined when it declares neither `readOnlyHint` nor
 * `destructiveHint`. As in the MCP spec, a tool that is not read-only is destructive unless it says `destructiveHint: false`.
 */
export function behaviourLabel(annotations: ToolAnnotations | undefined): string | undefined {
  if (annotations?.readOnlyHint === undefined && annotations?.destructiveHint === undefined) return undefined;
  if (annotations.readOnlyHint === true) return 'read-only';
  return annotations.destructiveHint === false ? 'modifies' : 'destructive';
}

/** A `tools/list` entry (or a cached one) as a ToolInfo: only the boolean hints of its `annotations` are kept. */
function toToolInfo(t: ToolInfo & { annotations?: unknown }): ToolInfo {
  const { annotations, ...rest } = t;
  const hints = pickAnnotations(annotations);
  return hints ? { ...rest, annotations: hints } : rest;
}

export type ListToolsResult =
  | { kind: 'success'; tools: ToolInfo[] }
  /**
   * `unreachable`: nothing answers (refused, DNS): an editor may be started, or the offline list shown; `dropped`: a
   * server took the request and dropped the connection (exit 7 UNREACHABLE, like run-tool); `legal-refusal`: the account
   * must accept the new Terms first, `message` is the server's whole text.
   */
  | { kind: 'failure'; reason: 'unreachable' | 'dropped' | 'timeout' | 'legal-refusal' | 'protocol'; message: string; /** The server's HTTP error status. */ httpStatus?: number };

/** The MCP endpoint of a server base URL (`http://localhost:N` → `/mcp`; a cloud hub URL already ends in `/mcp`). */
export function mcpEndpoint(baseUrl: string): string {
  const url = baseUrl.replace(/\/+$/, '');
  return /\/mcp(\/p\/[^/]+)?$/.test(url) ? url : `${url}/mcp`;
}

/** JSON-RPC responses in a Streamable-HTTP body: plain JSON, or SSE `data:` lines. */
export function parseMcpBody(text: string): Array<{ id?: unknown; result?: unknown; error?: { message?: string } }> {
  const trimmed = text.trim();
  if (trimmed.startsWith('{') || trimmed.startsWith('[')) {
    const v = JSON.parse(trimmed) as unknown;
    return (Array.isArray(v) ? v : [v]) as Array<{ id?: unknown; result?: unknown; error?: { message?: string } }>;
  }
  const out: Array<{ id?: unknown; result?: unknown; error?: { message?: string } }> = [];
  for (const line of trimmed.split(/\r?\n/)) {
    if (!line.startsWith('data:')) continue;
    try {
      out.push(JSON.parse(line.slice(5).trim()));
    } catch {
      // keep-alive or partial line
    }
  }
  return out;
}

function jsonOrText(text: string): unknown {
  try { return JSON.parse(text); } catch { return text; }
}

/** `initialize` → `notifications/initialized` → `tools/list` (all pages) → session DELETE. */
export async function listToolsLive(
  baseUrl: string,
  token: string | undefined,
  timeoutMs = 15_000,
  fetchImpl: typeof fetch = globalThis.fetch,
): Promise<ListToolsResult> {
  const endpoint = mcpEndpoint(baseUrl);
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  let session: string | undefined;
  let httpStatus: number | undefined;
  let legalRefusal: string | undefined;
  const headers = (): Record<string, string> => ({
    'Content-Type': 'application/json',
    Accept: 'application/json, text/event-stream',
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
    ...(session ? { 'Mcp-Session-Id': session } : {}),
  });
  const rpc = async (id: number | undefined, method: string, params?: unknown) => {
    const res = await fetchImpl(endpoint, {
      method: 'POST',
      headers: headers(),
      body: JSON.stringify({ jsonrpc: '2.0', ...(id !== undefined ? { id } : {}), method, ...(params !== undefined ? { params } : {}) }),
      signal: controller.signal,
      ...CALLER_DEADLINE_ONLY,
    });
    session = res.headers.get('mcp-session-id') ?? session;
    const text = await res.text();
    if (!res.ok) {
      httpStatus = res.status;
      const refusal = serverErrorText(jsonOrText(text));
      if (isLegalRefusal(res.status, refusal)) legalRefusal = refusal;
    }
    if (!res.ok) throw new Error(`HTTP ${res.status} from ${endpoint}${text ? `: ${withoutToken(text, token).slice(0, 200)}` : ''}`);
    if (id === undefined) return undefined;
    const reply = parseMcpBody(text).find((m) => m.id === id);
    if (!reply) throw new Error(`no reply to ${method} from ${endpoint}`);
    if (reply.error) throw new Error(`${method} failed: ${reply.error.message ?? 'error'}`);
    return reply.result as Record<string, unknown>;
  };
  try {
    await rpc(1, 'initialize', { protocolVersion: '2025-03-26', capabilities: {}, clientInfo: { name: 'godot-cli', version: '1' } });
    await rpc(undefined, 'notifications/initialized');
    const tools: ToolInfo[] = [];
    let cursor: string | undefined;
    for (let page = 0, id = 2; page < 50; page++, id++) {
      const result = await rpc(id, 'tools/list', cursor ? { cursor } : {});
      for (const t of (result?.tools as ToolInfo[] | undefined) ?? []) tools.push(toToolInfo(t));
      cursor = typeof result?.nextCursor === 'string' ? result.nextCursor : undefined;
      if (!cursor) break;
    }
    return { kind: 'success', tools: tools.sort((a, b) => a.name.localeCompare(b.name)) };
  } catch (err) {
    const e = err as Error;
    if (legalRefusal !== undefined) return { kind: 'failure', reason: 'legal-refusal', message: withoutToken(legalRefusal, token), httpStatus };
    if (e.name === 'AbortError') return { kind: 'failure', reason: 'timeout', message: `No answer from ${endpoint} within ${timeoutMs} ms.` };
    // The shared transport classification, as in run-tool: a dropped connection is not "nothing answers".
    const why = networkFailureReason(err);
    if (why === 'connection-reset') {
      return { kind: 'failure', reason: 'dropped', message: `${endpoint} dropped the connection before the tool list arrived.` };
    }
    if (why !== undefined) return { kind: 'failure', reason: 'unreachable', message: `Nothing answers at ${endpoint}.` };
    return { kind: 'failure', reason: 'protocol', message: withoutToken(e.message, token), ...(httpStatus !== undefined ? { httpStatus } : {}) };
  } finally {
    clearTimeout(timer);
    if (session) void fetchImpl(endpoint, { method: 'DELETE', headers: headers() }).catch(() => undefined);
  }
}

export interface ToolsCache {
  fetchedAt: string;
  url: string;
  tools: ToolInfo[];
}

export function toolsCachePath(projectPath: string): string {
  return path.join(projectPath, '.ai-game-dev', 'tools.json');
}

export function readToolsCache(projectPath: string): ToolsCache | undefined {
  try {
    const cache = JSON.parse(fs.readFileSync(toolsCachePath(projectPath), 'utf-8')) as ToolsCache;
    // A cache written before the hints were kept holds the raw `annotations` (title included).
    return Array.isArray(cache.tools) ? { ...cache, tools: cache.tools.map(toToolInfo) } : undefined;
  } catch {
    return undefined;
  }
}

/** Write the cache and keep it out of version control (`.ai-game-dev/.gitignore`). Best effort. */
export function writeToolsCache(projectPath: string, url: string, tools: ToolInfo[]): void {
  try {
    const dir = path.dirname(toolsCachePath(projectPath));
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(toolsCachePath(projectPath), JSON.stringify({ fetchedAt: new Date().toISOString(), url, tools }, null, 2));
    ensureAiGameDevGitignore(projectPath, ['tools.json']);
  } catch {
    // the cache is a convenience
  }
}

/** The tool list the CLI knows without an editor (the addon's tool families; no input schemas). */
export function offlineTools(): ToolInfo[] {
  return SKILL_FAMILIES.flatMap((f) => f.tools.map((t) => ({ name: t.name, description: t.description }))).sort((a, b) => a.name.localeCompare(b.name));
}

function placeholder(type: string | string[] | undefined, name: string): unknown {
  const t = Array.isArray(type) ? type.find((x) => x !== 'null') : type;
  if (t === 'integer' || t === 'number') return 0;
  if (t === 'boolean') return false;
  if (t === 'array') return [];
  if (t === 'object') return {};
  return `<${name}>`;
}

/** `godot-cli run-tool <name> --input '{…required args…}'` from the tool's input schema. */
export function exampleCall(tool: ToolInfo): string {
  const props = tool.inputSchema?.properties ?? {};
  const required = tool.inputSchema?.required ?? [];
  const input: Record<string, unknown> = {};
  for (const key of required) input[key] = placeholder(props[key]?.type, key);
  return `godot-cli run-tool ${tool.name} --input '${JSON.stringify(input)}'`;
}

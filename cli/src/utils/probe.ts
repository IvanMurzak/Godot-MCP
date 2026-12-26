import { classifyHttpFailure, describeErrorWithCause, networkFailureReason, serverErrorText } from '@baizor/gamedev-cli-core';
import { verbose } from './ui.js';
import type { EnvelopeError } from './output.js';
import { ExitCode, type ExitCodeValue } from './exit-codes.js';
import { renewSignInCommand } from './editor-connection.js';
import { isLocalhostUrl } from './project-marker.js';

export const PING_ENDPOINT = '/api/system-tools/ping';

export interface ProbeSuccess {
  ok: true;
  baseUrl: string;
  data: unknown;
}

/**
 * Why the ping got no `pong`. Every state but `unreachable` means the server answered.
 * `no-editor`: the server is fine, no Godot editor is connected to it. `sign-in-refused`: 401 / 403.
 * `server-error`: any other HTTP error (a busy server, a proxy, a wrong URL).
 */
export type ProbeFailureState = 'unreachable' | 'no-editor' | 'sign-in-refused' | 'server-error';

export interface ProbeFailure {
  ok: false;
  baseUrl: string;
  state: ProbeFailureState;
  /** Short cause: `HTTP 503`, `connection refused`, `timed out`. */
  reason: string;
  /** The status of the server's answer (absent when `unreachable`). */
  httpStatus?: number;
  /** The server's own error text, when it sent one. */
  serverText?: string;
}

export type ProbeResult = ProbeSuccess | ProbeFailure;

/**
 * Probe a Godot-MCP server's ping endpoint (`<base>/api/system-tools/ping`).
 * Returns a structured result. The `ping` tool is registered by the
 * `Tool_Ping` family (pure-managed, no editor required), so a connected
 * plugin responds `{ "structured": { "result": "pong" } }`.
 *
 * `ping` is a SYSTEM tool (`ToolType = McpToolType.System`, matching Unity-MCP
 * per the owner ruling of 2026-07-25), and `McpPluginBuilder` partitions tools
 * by `ToolType` into two DISJOINT registries — so it is reachable ONLY on the
 * `/api/system-tools/` surface, never on `/api/tools/`. Both surfaces return the
 * same `{ status, structured }` envelope, so only the route differs.
 */
export async function probe(
  baseUrl: string,
  headers: Record<string, string>,
  timeoutMs: number,
): Promise<ProbeResult> {
  const endpoint = `${baseUrl}${PING_ENDPOINT}`;
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);

  try {
    const response = await fetch(endpoint, {
      method: 'POST',
      headers,
      body: '{}',
      signal: controller.signal,
    });

    const text = await response.text();
    if (response.ok) {
      let data: unknown;
      try { data = JSON.parse(text); } catch { data = text; }
      return { ok: true, baseUrl, data };
    }

    const failure = httpFailure(baseUrl, response.status, text);
    verbose(`[${baseUrl}] ${failure.reason} — ${failure.state}`);
    return failure;
  } catch (err) {
    const reason = transportReason(err);
    verbose(`[${baseUrl}] probe failed: ${reason}`);
    return { ok: false, baseUrl, state: 'unreachable', reason };
  } finally {
    clearTimeout(timer);
  }
}

function httpFailure(baseUrl: string, httpStatus: number, body: string): ProbeFailure {
  let data: unknown;
  try { data = JSON.parse(body); } catch { data = body; }
  const serverText = serverErrorText(data);
  // By the server's text, not the status: a proxy or an overloaded server also answers 503. The shared contract knows
  // the texts of every server version; it calls each 502 UNREACHABLE too, so the text is classified as a 503.
  const noEditor = httpStatus !== 422 && classifyHttpFailure(503, serverText).code === 'UNREACHABLE';
  const state = noEditor ? 'no-editor' : httpStatus === 401 || httpStatus === 403 ? 'sign-in-refused' : 'server-error';
  return { ok: false, baseUrl, state, reason: `HTTP ${httpStatus}`, httpStatus, ...(serverText ? { serverText } : {}) };
}

const NETWORK_REASON_TEXT = {
  'connection-refused': 'connection refused',
  'connection-reset': 'connection reset',
  'network-error': 'host not found or unreachable',
} as const;

function transportReason(err: unknown): string {
  if (err instanceof Error && err.name === 'AbortError') return 'timed out';
  const known = networkFailureReason(err);
  return known ? NETWORK_REASON_TEXT[known] : describeErrorWithCause(err);
}

/** The server's text as part of a one-line message; an HTML error page or a long body is left out. */
function quotedServerText(text: string | undefined): string {
  if (!text || text.startsWith('<') || text.length > 300) return '';
  return `: ${text.replace(/\s+/g, ' ')}`;
}

/** The `server` object of the `status` / `wait-for-ready` envelope. */
export function probeServerData(url: string, result: ProbeResult): Record<string, unknown> {
  if (result.ok) return { url, reachable: true, state: 'ready' };
  return {
    url,
    reachable: result.state !== 'unreachable',
    state: result.state,
    reason: result.reason,
    ...(result.httpStatus !== undefined ? { httpStatus: result.httpStatus } : {}),
  };
}

export interface ProbeFailureReport {
  exitCode: ExitCodeValue;
  error: EnvelopeError;
}

/**
 * What a failed ping means and what to do about it: the one source of this wording for `status` and `wait-for-ready`.
 * `cloudProject`: the project whose cloud hub was asked, so its sign-in can be renewed (else the server wants its own token).
 */
export function describeProbeFailure(failure: ProbeFailure, cloudProject?: string): ProbeFailureReport {
  const { baseUrl, state, reason, httpStatus = 0 } = failure;
  const answer = `${reason}${quotedServerText(failure.serverText)}`;
  const describe = (exitCode: ExitCodeValue, code: EnvelopeError['code'], message: string): ProbeFailureReport =>
    ({ exitCode, error: { code, message, ...(httpStatus ? { httpStatus } : {}) } });

  switch (state) {
    case 'no-editor':
      return describe(ExitCode.Unreachable, 'NO_EDITOR_CONNECTED',
        `The MCP server at ${baseUrl} is running, but no Godot editor is connected to it. Open the project in Godot; `
        + 'if it is already open, check in the AI Game Developer dock that it is connected to this server.');
    case 'sign-in-refused':
      return describe(ExitCode.CommandFailed, 'NOT_AUTHENTICATED',
        `The MCP server at ${baseUrl} is running, but it refused the sign-in (${answer}). `
        + (cloudProject !== undefined
          ? `Run \`${renewSignInCommand(cloudProject)}\`. If you set a token yourself (--token, GODOT_MCP_TOKEN or the project's .env), check it.`
          : 'Pass the token of this server with --token or GODOT_MCP_TOKEN.'));
    case 'server-error':
      return describe(ExitCode.Unreachable, 'SERVER_ERROR',
        `The server at ${baseUrl} answered with an error (${answer}). `
        + (httpStatus >= 500 || httpStatus === 408 || httpStatus === 429
          ? 'It may be busy or restarting: try again in a minute.'
          : 'Check that this is the URL of the MCP server and that the addon is up to date (`godot-cli update`).'));
    case 'unreachable':
      return describe(ExitCode.Unreachable, 'UNREACHABLE',
        `The MCP server at ${baseUrl} is not reachable (${reason}). `
        + (isLocalhostUrl(baseUrl)
          ? 'A local server starts with the editor: open the project in Godot; if it is already open, check the AI Game Developer dock.'
          : 'Check the URL and your network connection.'));
  }
}

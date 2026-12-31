import { SIGN_IN_READ_TIMEOUT_MESSAGE } from './sign-in-store.js';
import { classifyHttpFailure, describeErrorWithCause, networkFailureReason, serverErrorText } from '@baizor/gamedev-cli-core';
import { verbose } from './ui.js';
import { exitWithError, type EnvelopeError } from './output.js';
import { ExitCode, type ExitCodeValue } from './exit-codes.js';
import { LEGAL_REFUSAL, isLegalRefusal } from './legal-refusal.js';
import { renewSignInCommand, type EditorConnection } from './editor-connection.js';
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
 * `legal-acceptance-required`: the account must accept the new Terms first (a 451 that says so).
 * `server-error`: any other HTTP error (a busy server, a proxy, a wrong URL).
 */
export type ProbeFailureState = 'unreachable' | 'no-editor' | 'sign-in-refused' | 'legal-acceptance-required' | 'server-error';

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

const TIMED_OUT = 'timed out';

/** The headers of a request with `token`. One that HTTP cannot carry is a usage error here: `fetch` would quote it in its message. */
export function probeHeaders(token: string | undefined): Record<string, string> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json' };
  if (token) headers['Authorization'] = `Bearer ${token}`;
  try {
    new Headers(headers);
  } catch {
    exitWithError(ExitCode.Usage, 'USAGE', 'The token cannot be sent: it contains a line break or another character that is not allowed in an HTTP header.');
  }
  return headers;
}

/** A server may echo the token in a refusal: it is not shown. The data of a successful call is never changed. */
export function withoutToken(text: string, token: string | undefined): string {
  const sent = token?.trim(); // as `fetch` sends it
  if (!sent) return text;
  // In JSON text a quote or a backslash of the token is escaped.
  return text.split(JSON.stringify(sent).slice(1, -1)).join('***').split(sent).join('***');
}

/** {@link withoutToken} for every text in parsed JSON. */
export function dataWithoutToken(data: unknown, token: string | undefined): unknown {
  if (!token?.trim()) return data;
  if (typeof data === 'string') return withoutToken(data, token);
  if (Array.isArray(data)) return data.map((item) => dataWithoutToken(item, token));
  if (typeof data !== 'object' || data === null) return data;
  return Object.fromEntries(Object.entries(data).map(([key, value]) => [withoutToken(key, token), dataWithoutToken(value, token)]));
}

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

  let response: Response | undefined;
  try {
    response = await fetch(endpoint, {
      method: 'POST',
      headers,
      body: '{}',
      signal: controller.signal,
    });

    const text = await response.text();
    if (response.ok) {
      let data: unknown;
      try { data = JSON.parse(text); } catch { data = text; }
      // Another web server on this URL also answers 200: only the tool's own answer means an editor.
      if (typeof data === 'object' && data !== null && (data as { status?: unknown }).status !== 'error') return { ok: true, baseUrl, data };
      verbose(`[${baseUrl}] HTTP ${response.status} without a ping answer`);
      return { ok: false, baseUrl, state: 'server-error', reason: `HTTP ${response.status} without a ping answer`, httpStatus: response.status };
    }

    const failure = httpFailure(baseUrl, response.status, text);
    // After the classification: a short token can be a word of the server's text.
    if (failure.serverText) failure.serverText = withoutToken(failure.serverText, headers['Authorization']?.slice('Bearer '.length));
    verbose(`[${baseUrl}] ${failure.reason} — ${failure.state}`);
    return failure;
  } catch (err) {
    const reason = transportReason(err);
    verbose(`[${baseUrl}] probe failed: ${reason}`);
    // The headers came, the body did not: the server did answer.
    if (response) return { ok: false, baseUrl, state: 'server-error', reason: `HTTP ${response.status}, ${reason}`, httpStatus: response.status };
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
  const state = noEditor ? 'no-editor'
    : httpStatus === 401 || httpStatus === 403 ? 'sign-in-refused'
    : isLegalRefusal(httpStatus, serverText) ? 'legal-acceptance-required'
    : 'server-error';
  return { ok: false, baseUrl, state, reason: `HTTP ${httpStatus}`, httpStatus, ...(serverText ? { serverText } : {}) };
}

const NETWORK_REASON_TEXT = {
  'connection-refused': 'connection refused',
  'connection-reset': 'connection reset',
  'network-error': 'host not found or unreachable',
  timeout: TIMED_OUT,
} as const;

function transportReason(err: unknown): string {
  if (err instanceof Error && err.name === 'AbortError') return TIMED_OUT;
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
 * `conn` is the connection that was asked: it decides how the user signs in or starts the server.
 */
export function describeProbeFailure(failure: ProbeFailure, conn: Pick<EditorConnection, 'cloud' | 'localFallback' | 'tokenWithheld' | 'otherSignIn'>, projectPath: string): ProbeFailureReport {
  const { baseUrl, state, reason, httpStatus = 0 } = failure;
  const answer = `${reason}${quotedServerText(failure.serverText)}`;
  const describe = (exitCode: ExitCodeValue, code: EnvelopeError['code'], message: string): ProbeFailureReport =>
    ({ exitCode, error: { code, message, ...(httpStatus ? { httpStatus } : {}) } });

  switch (state) {
    case 'no-editor':
      return describe(ExitCode.Unreachable, 'NO_EDITOR_CONNECTED',
        `The MCP server at ${baseUrl} is running, but no Godot editor is connected to it. Open the project in Godot; `
        + 'if it is already open, check in the AI Game Developer dock that it is connected to this server. No such dock? '
        + 'Close the editor and run `godot-cli check`: it says why the addon does not load.');
    case 'sign-in-refused':
      return describe(ExitCode.CommandFailed, 'NOT_AUTHENTICATED',
        `The MCP server at ${baseUrl} is running, but it refused the sign-in (${answer}). `
        + refusedTokenHint(conn, baseUrl, projectPath));
    case 'legal-acceptance-required':
      // The server's whole text: it has the link.
      return describe(LEGAL_REFUSAL.exitCode, LEGAL_REFUSAL.code, failure.serverText ?? reason);
    case 'server-error':
      return describe(ExitCode.Unreachable, 'SERVER_ERROR',
        `The server at ${baseUrl} answered with an error (${answer}). `
        + (httpStatus >= 500 || reason.endsWith(TIMED_OUT) || httpStatus === 408 || httpStatus === 429
          ? 'It may be busy or restarting: try again in a minute.'
          : 'Check that this is the URL of the MCP server and that the addon is up to date (`godot-cli update`).'));
    case 'unreachable':
      if (reason === TIMED_OUT) {
        return describe(ExitCode.Unreachable, 'UNREACHABLE',
          `The MCP server at ${baseUrl} did not answer in time. It or the editor may be busy or starting: try again, or give `
          + 'each check longer (`status --timeout <ms>`, `wait-for-ready --interval <ms>`).');
      }
      return describe(ExitCode.Unreachable, 'UNREACHABLE',
        `The MCP server at ${baseUrl} is not reachable (${reason}). `
        + (conn.localFallback
          ? 'Run `godot-cli open`: it opens the project and starts this server.'
          : isLocalhostUrl(baseUrl)
            ? 'Open the project in Godot and press Start Server in the AI Game Developer dock, or run `godot-cli open --headless`.'
            : 'Check the URL and your network connection.')
        + (conn.tokenWithheld ? ` ${conn.tokenWithheld}` : ''));
  }
}

/** What to do when the server at `url` refused the token of `conn`, or that none was sent. */
export function refusedTokenHint(conn: Pick<EditorConnection, 'cloud' | 'tokenWithheld' | 'otherSignIn' | 'signInReadTimedOut'>, url: string, projectPath: string): string {
  if (conn.signInReadTimedOut) return SIGN_IN_READ_TIMEOUT_MESSAGE;
  if (conn.otherSignIn) return conn.tokenWithheld ? `${conn.otherSignIn} ${conn.tokenWithheld}` : conn.otherSignIn;
  if (conn.tokenWithheld && !conn.cloud) return conn.tokenWithheld;
  if (conn.cloud) {
    return `Run \`${renewSignInCommand(projectPath, url)}\`. If you set a token yourself (--token, GODOT_MCP_TOKEN or the project's .env), check it.`;
  }
  // In Cloud mode `--token` alone goes to the cloud hub, so the URL is part of the advice.
  return `Pass a valid token of this server: \`--url ${url} --token <token>\` (the \`godot-cli login\` sign-in is not used for it).`;
}

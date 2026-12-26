// Godot editor sessions on the shared cli-core EditorSession (Code-Exec plan §4.6): reuse any running editor of
// the project, otherwise start our own (headless by default) connected to the project's LOCAL MCP server, with a
// lease so only our own editor is ever closed. Library-safe: no console output, no `process.exit`.

import * as fs from 'fs';
import * as path from 'path';
import {
  EditorSession,
  EditorSessionError,
  type EditorSessionErrorReason,
  godotAdapter,
  mcpReadinessProbe,
  type EditorSessionOptions,
  type EngineAdapter,
  type EnsureResult,
  type SessionProcessOps,
} from '@baizor/gamedev-cli-core';
import { buildProject } from './build.js';
import { runSystemTool } from './run-tool.js';
import { dotnetRuntimeWorkaroundEnv, findGodotBinary } from '../utils/godot-editor.js';
import { findGodotProcess } from '../utils/godot-process.js';
import { isLocalhostUrl } from '../utils/project-marker.js';
import {
  ENV_AUTH_OPTION,
  ENV_CONNECTION_MODE,
  ENV_HOST,
  ENV_START_SERVER,
  ENV_TOKEN,
  localProjectUrl,
} from '../utils/connection.js';
import type { BuildProjectResult } from './types.js';
import { formatDiagnostic, parseGodotLog, parseMsbuildOutput } from './godot-log.js';
import { godotUserDataDir } from '../utils/editor-connection.js';

/**
 * Where a started editor's log is (Godot's own `user://logs/godot.log`) and the script/load errors in it, for a start
 * that never became ready.
 */
export function startupLogHint(projectPath: string): string {
  const log = path.join(godotUserDataDir(path.resolve(projectPath)), 'logs', 'godot.log');
  let text: string;
  try {
    // Only a log written during this start (it may be an earlier game run's or session's otherwise).
    if (Date.now() - fs.statSync(log).mtimeMs > 10 * 60_000) throw new Error('stale');
    text = fs.readFileSync(log, 'utf-8');
  } catch {
    // No log from this start (the editor's file logging may be off): `check` reproduces the start with logs.
    return '. Run `godot-cli check` to see the script, C# and addon-load errors behind it.';
  }
  const errors = parseGodotLog(text).filter((d) => d.severity === 'error' && d.source !== 'engine').slice(0, 5);
  return `. Its log: ${log}${errors.length > 0 ? `; errors in it:\n${errors.map((d) => `  ${formatDiagnostic(d)}`).join('\n')}` : ''}`
    + '. `godot-cli check` reproduces the start with logs.';
}

/** The plugin's system tool that saves and quits a CLI-started editor (a windowless one gets no WM_CLOSE). */
export const SESSION_CLOSE_TOOL = 'session-close';

/** How to stop an editor godot-cli started that did not quit: it may want the token it was started with. */
export function closeEditorAdvice(projectPath: string): string {
  const close = `godot-cli close "${projectPath}" --owned-only`;
  return `If it was started with a token of its own, run \`${close} --token <its token>\`. As a last resort \`${close} --force\` stops it: `
    + 'unsaved changes may be lost.';
}

/** How long to wait for a user's own editor whose local server does not answer yet (it may still be loading). */
const FOREIGN_READY_TIMEOUT_MS = 60_000;

/** The connection mode of an editor the session starts (a local server), in its env and its lease. */
const SESSION_CONNECTION_MODE = 'Custom';

export interface GodotSessionOptions {
  projectPath: string;
  /**
   * The server the editor's plugin connects to and the session probes. Default: the project's local port
   * (`http://localhost:<derived>`). A non-loopback URL is rejected: headless sessions are local only.
   * {@link ensureEditor} prefers the server of a verified live CLI editor of the project (its lease).
   */
  url?: string;
  /** Bearer token: the started editor uses it (auth Required) and every probe / call sends it. */
  token?: string;
  /** Explicit Godot executable (else GODOT_BIN / PATH / common install locations). */
  editorPath?: string;
  /** A started editor quits after this many seconds without tool calls. `0` = never. Default 300. */
  idleSeconds?: number;
  /** How long to wait for a started editor's MCP server. Default 300000. */
  readyTimeoutMs?: number;
  /** Runs under the session's startup lock right before it starts an editor (the C# build). */
  beforeLaunch?: EditorSessionOptions<string>['beforeLaunch'];
  onStatus?: (message: string) => void;
  /** Tests: OS process primitives. */
  processOps?: Partial<SessionProcessOps>;
}

export interface GodotSession {
  session: EditorSession<string>;
  /** The local server URL the session probes and a started editor binds. */
  url: string;
}

/**
 * Environment of an editor the session starts: Custom mode on the local URL, the plugin starts the local server
 * (there is no dock button to press in a headless editor), and the token when one is given.
 */
export function sessionEditorEnv(url: string, token: string | undefined): Record<string, string> {
  return {
    ...dotnetRuntimeWorkaroundEnv(),
    [ENV_CONNECTION_MODE]: SESSION_CONNECTION_MODE,
    [ENV_HOST]: url,
    [ENV_START_SERVER]: 'true',
    // Without a token the session is anonymous. `None` also when the project's .env has a token for another server.
    ...(token ? { [ENV_TOKEN]: token, [ENV_AUTH_OPTION]: 'Required' } : { [ENV_AUTH_OPTION]: 'None' }),
  };
}

/**
 * The Godot adapter with the CLI's hooks: running-editor detection (its pid, so the session notices when it exits)
 * and the plugin-side graceful close through the verified lease (its nonce, and the server it was started on;
 * `url` serves a lease written before cli-core 0.7.1, which has no `serverUrl`).
 */
export function godotSessionAdapter(url: string, token: string | undefined): EngineAdapter {
  return {
    ...godotAdapter,
    editor: {
      ...godotAdapter.editor!,
      findRunningEditor: async (projectRoot) => findGodotProcess(projectRoot)?.pid ?? false,
      requestClose: async (_pid, _projectRoot, lease) => {
        if (lease === undefined) return false;
        const server = lease.serverUrl ?? url;
        // The lease is a file in the project: the token never follows it to another machine.
        if (!isLocalhostUrl(server)) return false;
        const result = await runSystemTool({
          toolName: SESSION_CLOSE_TOOL,
          url: server,
          ...(token ? { token } : {}),
          input: { nonce: lease.nonce },
          timeoutMs: 15_000,
        });
        // A refusing tool (wrong nonce, an addon without session-close) answers 200 with status "error".
        return result.kind === 'success' && (result.data as { status?: string } | null)?.status !== 'error';
      },
    },
  };
}

function normalizeUrl(url: string): string {
  return url.replace(/\/+$/, '');
}

/** Build the session of a Godot project. Throws when `url` is not local. */
export function createGodotSession(options: GodotSessionOptions): GodotSession {
  const projectRoot = path.resolve(options.projectPath);
  const url = normalizeUrl(options.url ?? localProjectUrl(projectRoot));
  if (!isLocalhostUrl(url)) {
    throw new Error(`editor sessions connect to a local server only; ${url} is not on this machine`);
  }
  const session = new EditorSession<string>({
    adapter: godotSessionAdapter(url, options.token),
    projectRoot,
    probeReady: mcpReadinessProbe({ urls: [url], ...(options.token ? { token: options.token } : {}) }),
    editorBinary: () => {
      const binary = findGodotBinary(options.editorPath);
      if (!binary) throw new Error('no Godot editor binary found (pass --editor-path or set GODOT_BIN)');
      return binary;
    },
    env: sessionEditorEnv(url, options.token),
    // The resolved, normalised connection the started editor gets (env above), recorded in the lease.
    serverUrl: url,
    connectionMode: SESSION_CONNECTION_MODE,
    // The user's editor without a reachable local server: it may still be loading, but do not wait the full start budget.
    foreignReadyTimeoutMs: Math.min(options.readyTimeoutMs ?? FOREIGN_READY_TIMEOUT_MS, FOREIGN_READY_TIMEOUT_MS),
    ...(options.beforeLaunch ? { beforeLaunch: options.beforeLaunch } : {}),
    ...(options.idleSeconds !== undefined ? { idleSeconds: options.idleSeconds } : {}),
    ...(options.readyTimeoutMs !== undefined ? { readyTimeoutMs: options.readyTimeoutMs } : {}),
    ...(options.onStatus ? { onStatus: options.onStatus } : {}),
    ...(options.processOps ? { processOps: options.processOps } : {}),
  });
  return { session, url };
}

/** Injection points for tests. */
export interface EnsureEditorDeps {
  ensure: (session: EditorSession<string>, mode: 'headless' | 'window') => Promise<EnsureResult<string>>;
  build: (projectPath: string) => Promise<BuildProjectResult>;
}

export interface EnsureEditorOptions extends Omit<GodotSessionOptions, 'beforeLaunch'> {
  /** Start the editor with a window instead of headless (only when none is running yet). */
  window?: boolean;
  /** Build the C# assembly before starting an editor. Default true. */
  build?: boolean;
  deps?: Partial<EnsureEditorDeps>;
}

export type EnsureEditorResult =
  | { kind: 'success'; success: true; godot: GodotSession; ensured: EnsureResult<string> }
  | {
      kind: 'failure';
      success: false;
      /**
       * `invalid-options`: e.g. a non-local URL; `build-failed`: the C# build before the start failed;
       * `launch-failed`: no editor could be started; `not-ready`: its server never answered.
       */
      reason: 'invalid-options' | 'build-failed' | 'launch-failed' | 'not-ready';
      /** The editor session's own reason, when it failed (`lock-busy`: another CLI call holds the start lock). */
      sessionReason?: EditorSessionErrorReason;
      message: string;
      error?: Error;
    };

/** The pre-launch C# build failed (thrown from `beforeLaunch`, which `ensure` propagates unchanged). */
class BuildFailedError extends Error {
  constructor(readonly buildError: Error) {
    super(buildError.message);
  }
}

/**
 * A ready editor of the project (the `exec` / `open --headless` policy): reuse a running one, otherwise build the
 * C# assembly (Godot does not build it in a headless editor, and a missing assembly disables the addon) and start
 * ours. The build runs under the session's startup lock, only when this call starts the editor: parallel cold calls
 * build once and join that editor.
 */
export async function ensureEditor(options: EnsureEditorOptions): Promise<EnsureEditorResult> {
  const deps: EnsureEditorDeps = {
    ensure: (session, mode) => session.ensure({ mode }),
    build: (projectPath) => buildProject({ projectPath }),
    ...options.deps,
  };
  const fail = (reason: Extract<EnsureEditorResult, { kind: 'failure' }>['reason'], err: unknown, hint = '') => {
    const error = err instanceof Error ? err : new Error(String(err));
    const sessionReason = err instanceof EditorSessionError ? err.reason : undefined;
    return { kind: 'failure', success: false, reason, ...(sessionReason ? { sessionReason } : {}), message: error.message + hint, error } as const;
  };

  let buildWarnings: string[] = [];
  const beforeLaunch = async (projectRoot: string) => {
    options.onStatus?.('Building C# assembly...');
    let built: BuildProjectResult;
    try {
      built = await deps.build(projectRoot);
    } catch (err) {
      throw new BuildFailedError(err instanceof Error ? err : new Error(String(err)));
    }
    if (built.kind === 'failure') throw new BuildFailedError(built.error);
    buildWarnings = built.warnings;
  };

  const sessionOptions: GodotSessionOptions = { ...options, ...(options.build !== false ? { beforeLaunch } : {}) };
  let godot: GodotSession;
  try {
    godot = createGodotSession(sessionOptions);
    // Our editor of this project runs: talk to the server it was started on (it may differ from --url /
    // GODOT_MCP_HOST). Only a lease cli-core verified live counts: a crashed editor's lease may name a port that
    // another project's editor serves now.
    const leasedUrl = (await godot.session.ownedSession())?.serverUrl;
    if (leasedUrl !== undefined && isLocalhostUrl(leasedUrl) && normalizeUrl(leasedUrl) !== godot.url) {
      godot = createGodotSession({ ...sessionOptions, url: leasedUrl });
    }
  } catch (err) {
    return fail('invalid-options', err);
  }

  try {
    return { kind: 'success', success: true, godot, ensured: await deps.ensure(godot.session, options.window ? 'window' : 'headless') };
  } catch (err) {
    if (err instanceof BuildFailedError) {
      // The compiler errors, not the whole MSBuild transcript.
      const errors = parseMsbuildOutput(err.buildError.message).filter((x) => x.severity === 'error');
      if (errors.length === 0) return fail('build-failed', err.buildError);
      const shown = errors.slice(0, 10).map((x) => `  ${formatDiagnostic(x)}`).join('\n');
      const more = errors.length > 10 ? `\n  … and ${errors.length - 10} more` : '';
      return fail('build-failed', new Error(`The C# build failed with ${errors.length} error(s), so no editor was started:\n${shown}${more}`));
    }
    const sessionError = err instanceof EditorSessionError ? err : undefined;
    let hint = '';
    if (sessionError?.reason === 'not-ready') {
      if (sessionError.source === 'foreign') {
        // Core's message says what is wrong; add only how to fix it in Godot.
        hint = ` (Godot: in that editor's AI Game Developer dock choose Custom mode and start the server on ${godot.url})`;
      } else if (sessionError.source === 'started') {
        // The editor this call started never answered (e.g. the addon failed to load): it would never idle out.
        const closed = await godot.session.closeOwned({ timeoutMs: 5_000, force: true });
        hint = (closed.kind === 'closed' ? ` (stopped the unresponsive editor, PID ${closed.pid})` : '') + startupLogHint(options.projectPath);
      } else {
        // Another call's editor: that call may still be waiting for it, so it is not stopped here.
        hint = `. Another godot-cli call started this editor. ${closeEditorAdvice(options.projectPath)}`;
      }
    }
    const notReady = sessionError?.reason === 'exited' || sessionError?.reason === 'not-ready';
    // What the build warned about (e.g. an assembly name Godot will not find) is the likely reason of a silent addon.
    if (notReady) hint += buildWarnings.map((w) => `\n${w}`).join('');
    return fail(notReady ? 'not-ready' : 'launch-failed', err, hint);
  }
}

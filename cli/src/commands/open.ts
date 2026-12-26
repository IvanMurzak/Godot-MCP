import { Command } from 'commander';
import * as path from 'path';
import * as ui from '../utils/ui.js';
import { verbose } from '../utils/ui.js';
import {
  openProject,
  resolveProjectPath as libResolveProjectPath,
  isGodotProjectDir as libIsGodotProjectDir,
} from '../lib/open.js';
import { localEditorRefusal, localFallbackNote, resolveEditorConnection, resolveOpenAuthToken, resolveSessionConnection, resolveWindowOpenSession, signInState } from '../utils/editor-connection.js';
import { StoreWait } from '../utils/cloud-sign-in.js';
import { ExitCode } from '../utils/exit-codes.js';
import type { EditorSession } from '@baizor/gamedev-cli-core';
import { closeEditorAdvice, createGodotSession, ensureEditor } from '../lib/session.js';
import { parseIntFlag } from '../utils/output.js';
import { DEFAULT_SESSION_IDLE_SECONDS, DEFAULT_SESSION_READY_TIMEOUT_MS } from '@baizor/gamedev-cli-core';
import type { OpenProjectAuthOption, OpenProjectConnectionMode } from '../lib/types.js';
import { pidSuffix } from '../lib/progress.js';

export interface ResolveProjectPathResult {
  /** Absolute, resolved path to the project directory. */
  projectPath: string;
  /** True if no path was supplied and we fell back to `process.cwd()`. */
  usedCwdFallback: boolean;
}

/**
 * Resolve the project path from the positional argument, `--path` option, or
 * the current working directory when neither is provided. Re-exported for tests.
 */
export function resolveOpenProjectPath(
  positionalPath: string | undefined,
  optionPath: string | undefined,
  cwd: string,
): ResolveProjectPathResult {
  const explicit = positionalPath ?? optionPath;
  return libResolveProjectPath(explicit, cwd);
}

/** Re-export for backward compatibility with tests. */
export const isGodotProjectDir = libIsGodotProjectDir;

export const openCommand = new Command('open')
  .description(
    'Open a Godot project in the Godot editor, optionally passing GODOT_MCP_* connection env vars when connection options (--url, --token, etc.) are provided. Use --no-connect to suppress all MCP env vars.',
  )
  .argument('[path]', 'Path to the Godot project (defaults to current directory)')
  .option('--path <path>', 'Path to the Godot project (defaults to current directory)')
  .option('--editor-path <path>', 'Explicit path to the Godot editor executable (skips discovery)')
  .option('--no-build', 'Skip building the C# assembly before launching (GDScript-only projects skip automatically)')
  .option('--build-configuration <cfg>', 'MSBuild configuration for the pre-open build (default: Debug)')
  .option('--no-connect', 'Open without MCP connection environment variables')
  .option('--url <url>', 'MCP server host to connect to (sets GODOT_MCP_HOST)')
  .option('--cloud-url <url>', 'Cloud base URL override (sets GODOT_MCP_CLOUD_URL)')
  .option('--token <token>', 'Auth token (sets GODOT_MCP_TOKEN)')
  .option('--auth <option>', 'Auth option: None or Required (sets GODOT_MCP_AUTH_OPTION)')
  .option('--mode <mode>', 'Connection mode: Cloud or Custom (sets GODOT_MCP_CONNECTION_MODE; a --headless editor always runs Custom)')
  .option('--log-level <level>', 'Log level: Trace/Debug/Info/Warning/Error/None (sets GODOT_MCP_LOG_LEVEL)')
  .option('--headless', "Start a windowless editor on the project's local MCP server and wait until it is ready (reuses a running one)")
  .option('--idle-timeout <seconds>', 'With --headless: the started editor quits after this many seconds without tool calls (0 = never)', String(DEFAULT_SESSION_IDLE_SECONDS))
  .option('--ready-timeout <ms>', 'With --headless: how long to wait for the editor to become ready', String(DEFAULT_SESSION_READY_TIMEOUT_MS))
  .action(
    async (
      positionalPath: string | undefined,
      options: {
        path?: string;
        editorPath?: string;
        build?: boolean;
        buildConfiguration?: string;
        connect?: boolean;
        url?: string;
        cloudUrl?: string;
        token?: string;
        auth?: string;
        mode?: string;
        logLevel?: string;
        headless?: boolean;
        idleTimeout: string;
        readyTimeout: string;
      },
    ) => {
      const { projectPath, usedCwdFallback } = resolveOpenProjectPath(
        positionalPath,
        options.path,
        process.cwd(),
      );

      const fs = await import('fs');
      if (!fs.existsSync(projectPath)) {
        ui.error(`Project path does not exist: ${projectPath}`);
        process.exit(1);
      }

      if (!libIsGodotProjectDir(projectPath)) {
        if (usedCwdFallback) {
          ui.error(`Current directory is not a Godot project: ${projectPath}`);
          ui.info('Run this command from a Godot project folder, or pass a path: godot-cli open <path>');
        } else {
          ui.error(`Not a Godot project (missing project.godot): ${projectPath}`);
        }
        process.exit(1);
      }

      if (usedCwdFallback) {
        verbose(`No path provided — using current directory: ${projectPath}`);
      }
      verbose(`open invoked for project: ${projectPath}`);
      verbose(`--no-connect: ${options.connect === false}`);

      // Validate auth/mode here so the CLI emits a clear error + exit code.
      if (options.auth !== undefined && options.auth !== 'None' && options.auth !== 'Required') {
        ui.error('--auth must be "None" or "Required"');
        process.exit(1);
      }
      if (options.mode !== undefined && options.mode !== 'Cloud' && options.mode !== 'Custom') {
        ui.error('--mode must be "Cloud" or "Custom"');
        process.exit(1);
      }

      if (options.headless) {
        await openHeadless(projectPath, options);
        return;
      }

      // A headless editor this CLI started holds the project: close it so the windowed one can open (its lease
      // names the server it runs on, so `--url` — this open's connection, possibly remote — is not needed here).
      let prepared: Awaited<ReturnType<EditorSession<string>['prepareWindowOpen']>>;
      try {
        prepared = await createGodotSession({ projectPath, ...resolveWindowOpenSession(projectPath, options) }).session.prepareWindowOpen();
      } catch (err) {
        ui.error(err instanceof Error ? err.message : String(err));
        process.exit(1);
      }
      if (prepared.kind === 'already-open') {
        ui.success(`The editor started by godot-cli already runs with a window (PID ${prepared.pid})`);
        process.exit(0);
      }
      if (prepared.kind === 'still-running') {
        ui.error(`The headless editor started by godot-cli (PID ${prepared.pid}) did not quit. ${closeEditorAdvice(projectPath)}`);
        process.exit(1);
      }
      if (prepared.stoppedPid !== undefined) verbose(`Closed the headless editor (PID ${prepared.stoppedPid})`);

      // In Cloud mode with no explicit --token / GODOT_MCP_TOKEN, inject the
      // token persisted by `godot-cli login` so `open --mode Cloud` auto-connects.
      // Nothing chose the connection: follow the project's mode. A machine that never signed in to ai-game.dev gets the
      // project's local server for this editor (in memory: the project stays in Cloud mode); a signed-in one is never
      // switched to a local server.
      let fallbackUrl: string | undefined;
      const storeWait = new StoreWait();
      let otherSignIn: string | undefined;
      const nothingChosen = options.connect !== false && options.url === undefined && options.mode === undefined
        && options.token === undefined && options.cloudUrl === undefined && options.auth === undefined;
      if (nothingChosen) {
        const conn = await resolveEditorConnection(projectPath, { storeWait });
        otherSignIn = conn.otherSignIn;
        if (conn.localFallback) {
          fallbackUrl = conn.url;
          process.stderr.write(`WARN: ${localFallbackNote(conn.url)}
`);
        } else if (conn.signInRequired) {
          // The editor would come up on a Cloud connection it cannot use (and never on a local server instead).
          ui.error(conn.signInRequired);
          process.exit(ExitCode.CommandFailed);
        }
      }

      const authToken = await resolveOpenAuthToken(projectPath, {
        token: options.token, mode: options.mode, cloudUrl: options.cloudUrl, storeWait, onOtherSignIn: (message) => { otherSignIn = message; },
      });
      // The editor may have a token of its own for that hub, and many hubs need none.
      if (otherSignIn) ui.warn(otherSignIn);
      if (authToken !== undefined && options.token === undefined) {
        verbose('Using persisted cloud credential (per-project store, legacy fallback, or machine store)');
      }

      const spinner = ui.startSpinner(
        options.build === false ? 'Locating Godot editor...' : 'Building C# assembly...',
      );

      const result = await openProject({
        projectPath,
        editorPath: options.editorPath,
        build: options.build !== false,
        buildConfiguration: options.buildConfiguration,
        noConnect: options.connect === false,
        url: options.url ?? fallbackUrl,
        ...(fallbackUrl ? { startServer: true } : {}),
        cloudUrl: options.cloudUrl,
        token: authToken,
        auth: (options.auth ?? (fallbackUrl ? 'None' : undefined)) as OpenProjectAuthOption | undefined,
        mode: (options.mode ?? (fallbackUrl ? 'Custom' : undefined)) as OpenProjectConnectionMode | undefined,
        logLevel: options.logLevel,
        onProgress: (event) => {
          switch (event.phase) {
            case 'build-running': {
              spinner.text = `Building ${path.basename(event.csprojPath)} ...`;
              verbose(`Build command: ${event.command}`);
              break;
            }
            case 'build-skipped': {
              // GDScript-only project: no C# to compile. Correct the spinner so
              // it doesn't leave "Building C# assembly..." implying a build ran.
              verbose('No .csproj at project root — skipping build (GDScript-only).');
              spinner.text = 'Locating Godot editor...';
              break;
            }
            case 'build-succeeded': {
              spinner.success('C# assembly built');
              verbose(`Built: ${event.csprojPath} (${event.configuration})`);
              spinner.text = 'Locating Godot editor...';
              spinner.start();
              break;
            }
            case 'editor-resolved': {
              spinner.success('Godot editor located');
              verbose(`Editor path: ${event.editorPath}`);
              break;
            }
            case 'connection-details': {
              const envVars = event.envVars;
              if (Object.keys(envVars).length > 0) {
                ui.heading('Connection Details');
                ui.label('Project', event.projectPath);
                ui.label('Editor', event.editorPath);
                ui.heading('Environment Variables');
                for (const [key, value] of Object.entries(envVars)) {
                  const display = key === 'GODOT_MCP_TOKEN' ? '***' : value;
                  ui.label(key, display);
                }
                ui.divider();
              } else {
                verbose('MCP connection disabled via --no-connect or no options');
              }
              break;
            }
            case 'launching-editor': {
              ui.label('Project', event.projectPath);
              ui.label('Editor', event.editorPath);
              break;
            }
            case 'editor-launched': {
              ui.success(event.message);
              break;
            }
            default:
              break;
          }
        },
      });

      if (result.kind === 'failure') {
        // The spinner.success() on editor-resolved only fires on the happy
        // path; on failure stop it so the error renders cleanly.
        spinner.stop();
        ui.error(result.errorMessage);
        process.exit(1);
      }

      if (result.alreadyRunning) {
        spinner.stop();
        ui.success(`Godot is already running with this project${pidSuffix(result.editorPid)}`);
        ui.info('Skipping launch. Use the running instance or close it first.');
        process.exit(0);
      }

      for (const warning of result.warnings) ui.warn(warning);
      verbose(`Resolved project path: ${path.resolve(result.projectPath)}`);
    },
  );

/** `open --headless`: a ready windowless editor on the project's local server (cli-core EditorSession). */
async function openHeadless(
  projectPath: string,
  options: { url?: string; token?: string; mode?: string; editorPath?: string; build?: boolean; idleTimeout: string; readyTimeout: string },
): Promise<void> {
  const idleSeconds = parseIntFlag(options.idleTimeout, '--idle-timeout', true);
  const readyTimeoutMs = parseIntFlag(options.readyTimeout, '--ready-timeout');
  // A headless editor runs on a local server: never for a Cloud project on a signed-in machine.
  // `--mode Custom` asks for a local server explicitly: a signed-in machine is not a reason to refuse it. (A headless editor
  // always runs Custom, so `--mode Cloud` changes nothing here: the project's own mode decides, as before.)
  const conn = await resolveEditorConnection(projectPath, {
    url: options.url, token: options.token, ...(options.mode === 'Custom' ? { mode: 'Custom' as const } : {}),
  });
  const refusal = localEditorRefusal(conn, () => signInState(projectPath) !== 'missing');
  if (refusal) {
    ui.error(refusal);
    process.exit(ExitCode.CommandFailed);
  }
  // The fallback's URL is the project's local port: the session's default.
  if (conn.localFallback) process.stderr.write(`WARN: ${localFallbackNote(conn.url)}\n`);
  const spinner = ui.startSpinner('Connecting...');
  const result = await ensureEditor({
    projectPath,
    ...resolveSessionConnection(projectPath, options),
    ...(options.editorPath ? { editorPath: options.editorPath } : {}),
    build: options.build !== false,
    idleSeconds,
    readyTimeoutMs,
    onStatus: (message) => {
      verbose(message);
      spinner.text = message;
    },
  });
  if (result.kind === 'failure') {
    spinner.error(result.reason === 'not-ready' ? 'The editor did not become ready' : 'Could not start the Godot editor');
    ui.error(result.message);
    process.exit(1);
  }
  const { ensured } = result;
  const pid = ensured.lease?.pid;
  const what = ensured.source === 'started' ? 'Started a headless Godot editor' : 'A Godot editor is already running for this project';
  spinner.success(`${what}${pid !== undefined ? ` (PID ${pid})` : ''}; MCP server ready at ${ensured.ready}`);
  if (ensured.source === 'started' && idleSeconds > 0) ui.info(`It quits after ${idleSeconds}s without tool calls.`);
}

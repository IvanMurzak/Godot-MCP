import * as fs from 'fs';
import * as path from 'path';
import { verbose } from './ui.js';
import { CloudSignIn } from './cloud-sign-in.js';
import { deriveProjectIdentityV2 } from './project-identity.js';
import { readProjectMarker, isLocalhostUrl } from './project-marker.js';
import { ExitCode } from './exit-codes.js';
import { exitWithError } from './output.js';

// --- Godot MCP connection constants (mirror addons/godot_mcp GodotMcpConfig). ---

/** Default hosted cloud base URL (GodotMcpConfig.DefaultCloudBaseUrl). */
export const DEFAULT_CLOUD_BASE_URL = 'https://ai-game.dev';

/** The MCP hub path appended to a base host (GodotMcpConfig.CloudHubPath). */
export const MCP_HUB_PATH = '/mcp';

/** Resolved cloud MCP-client URL (base + /mcp). */
export const CLOUD_MCP_URL = `${DEFAULT_CLOUD_BASE_URL}${MCP_HUB_PATH}`;

// --- Environment-variable names the addon reads (GodotMcpConfig EnvX consts). ---

export const ENV_CLOUD_URL = 'GODOT_MCP_CLOUD_URL';
export const ENV_HOST = 'GODOT_MCP_HOST';
export const ENV_TOKEN = 'GODOT_MCP_TOKEN';
export const ENV_CONNECTION_MODE = 'GODOT_MCP_CONNECTION_MODE';
export const ENV_AUTH_OPTION = 'GODOT_MCP_AUTH_OPTION';
export const ENV_LOG_LEVEL = 'GODOT_MCP_LOG_LEVEL';
export const ENV_START_SERVER = 'GODOT_MCP_START_SERVER';

export interface ConnectionOptions {
  path?: string;
  url?: string;
  token?: string;
  /** An explicit connection mode (`open --mode`): overrides the project's own. */
  mode?: 'Cloud' | 'Custom';
}

/**
 * Returns true if the given directory looks like a Godot project — i.e.
 * it contains a `project.godot` file. Pure / no I/O beyond `fs.existsSync`.
 */
export function isGodotProject(dir: string): boolean {
  return fs.existsSync(path.join(dir, 'project.godot'));
}

/**
 * Resolve the project path from positional arg, --path option, or cwd.
 */
export function resolveProjectPath(positionalPath: string | undefined, options: ConnectionOptions): string {
  const resolved = path.resolve(positionalPath ?? options.path ?? process.cwd());
  if ((positionalPath !== undefined || options.path !== undefined) && !fs.existsSync(resolved)) {
    exitWithError(ExitCode.Usage, 'NOT_FOUND', `Project path does not exist: ${resolved}`);
  }
  return resolved;
}

/**
 * Resolve the project path and validate it is a Godot project.
 * Skips validation when --url is provided (explicit server override).
 */
export function resolveAndValidateProjectPath(positionalPath: string | undefined, options: ConnectionOptions): string {
  const resolved = resolveProjectPath(positionalPath, options);

  // Skip Godot project validation when --url is explicitly provided
  if (options.url) {
    return resolved;
  }

  if (!isGodotProject(resolved)) {
    // No project at the path: exit 2 NOT_FOUND, as in unity-mcp-cli and unreal-mcp-cli.
    exitWithError(
      ExitCode.Usage,
      'NOT_FOUND',
      `Not a Godot project (missing project.godot): ${resolved}\n` +
        'Provide a Godot project path as an argument, or use --url to connect to a server directly.',
    );
  }

  return resolved;
}

/**
 * Strip a single pair of wrapping double-quotes and surrounding whitespace
 * from an environment value, mirroring the addon's `GodotMcpConfig.NormalizeEnv`
 * so `GODOT_MCP_TOKEN="abc"` yields `abc`.
 */
export function normalizeEnv(raw: string | undefined): string | undefined {
  if (raw === undefined) return undefined;
  const trimmed = raw.trim();
  if (trimmed.length === 0) return undefined;
  return trimmed.replace(/^"(.*)"$/, '$1');
}

/** True when the configured/env mode is Cloud (case-insensitive, name only). */
function isCloudMode(): boolean {
  const mode = normalizeEnv(process.env[ENV_CONNECTION_MODE]);
  return mode !== undefined && mode.toLowerCase() === 'cloud';
}

/**
 * Normalize a cloud/hub base URL so it ends in exactly one `/mcp` hub segment
 * (mirrors `setup-mcp`'s `resolveMcpClientUrl`). The mcp-server's REST
 * direct-tool API is reachable ONLY under the `/mcp`-prefixed route — nginx maps
 * `^/mcp(/|$)` to the mcp-server (stripping `/mcp`) while `/api` alone goes to the
 * cloud backend — so a cloud base that LOSES `/mcp` sends `<base>/api/tools/<name>`
 * to the backend, which 404s (defect A). Trailing slash trimmed; an already-`/mcp`
 * base is left as-is (case-insensitive, idempotent).
 */
export function ensureMcpHubPath(baseUrl: string): string {
  const trimmed = baseUrl.replace(/\/$/, '');
  if (trimmed.toLowerCase().endsWith(MCP_HUB_PATH)) return trimmed;
  return trimmed + MCP_HUB_PATH;
}

/** A resolved connection target: the base URL + whether it is the cloud hub. */
export interface ResolvedTarget {
  /** The base URL to which `<base>/api/tools/<name>` is appended. */
  url: string;
  /** True when the target is the cloud hub — a persisted cloud token then applies. */
  isCloud: boolean;
  /** Nothing named a server: the project's derived local port (step 6). */
  derived?: boolean;
}

/**
 * Resolve the base URL a direct-tool-call POSTs to, plus whether that target is
 * the cloud hub. Priority (first match wins):
 *   1. `--url` flag — explicit override, verbatim (trailing slash trimmed).
 *   2. `GODOT_MCP_HOST` env — an explicit Custom-mode host, verbatim.
 *   3. `GODOT_MCP_CLOUD_URL` env — a cloud base, normalized to its `/mcp` hub URL (fix A).
 *   4. `GODOT_MCP_CONNECTION_MODE=Cloud` — the default hosted `/mcp` hub (fix A).
 *   5. Enrolled project marker (`.ai-game-dev/project.json` `serverTarget`) — the
 *      ZERO-env-config path (fix B): a hosted target routes to its `/mcp` hub (cloud,
 *      so an enrolled project reaches the cloud with no env var set); a localhost
 *      target is used verbatim (the derived port enrollment recorded).
 *   6. Local fallback — `http://localhost:<v2-derived-port>`, the deterministic port
 *      the addon binds locally (fix B; replaces the dead `http://localhost:8080`). An
 *      explicit marker `portOverride` still wins over the hash-derived port.
 */
export function resolveTargetUrl(projectPath: string, options: ConnectionOptions): ResolvedTarget {
  if (options.url) {
    const url = options.url.replace(/\/$/, '');
    verbose(`Using explicit --url: ${url}`);
    return { url, isCloud: false };
  }

  const envHost = normalizeEnv(process.env[ENV_HOST]);
  if (envHost) {
    const url = envHost.replace(/\/$/, '');
    verbose(`Using ${ENV_HOST}: ${url}`);
    return { url, isCloud: false };
  }

  const envCloud = normalizeEnv(process.env[ENV_CLOUD_URL]);
  if (envCloud) {
    const url = ensureMcpHubPath(envCloud);
    verbose(`Using ${ENV_CLOUD_URL} hub URL: ${url}`);
    return { url, isCloud: true };
  }

  if (isCloudMode()) {
    verbose(`Using default cloud hub URL: ${CLOUD_MCP_URL}`);
    return { url: CLOUD_MCP_URL, isCloud: true };
  }

  // The enrolled marker (and any port override) is read once here — it backs both
  // the zero-config marker target (5) and the derived-port fallback (6).
  const marker = readProjectMarker(projectPath);
  const rawTarget = marker?.serverTarget;
  const serverTarget =
    typeof rawTarget === 'string' && rawTarget.trim().length > 0 ? rawTarget.trim() : undefined;
  if (serverTarget) {
    if (isLocalhostUrl(serverTarget)) {
      const url = serverTarget.replace(/\/$/, '');
      verbose(`Using enrolled marker localhost target: ${url}`);
      return { url, isCloud: false };
    }
    const url = ensureMcpHubPath(serverTarget);
    verbose(`Using enrolled marker cloud hub URL: ${url}`);
    return { url, isCloud: true };
  }

  const url = localProjectUrl(projectPath);
  verbose(`Using derived local port fallback: ${url}`);
  return { url, isCloud: false, derived: true };
}

/**
 * Resolve the MCP server base URL + auth token for direct-tool-call requests
 * (the `<base>/api/tools/<name>` HTTP API exposed by a Godot-MCP server).
 *
 * URL priority — see {@link resolveTargetUrl}. A cloud target carries the `/mcp`
 * hub segment so `<base>/api/tools/<name>` reaches the hub (not the 404'ing
 * backend); a local target is the addon's v2 derived port (or the enrolled
 * marker's recorded localhost target).
 *
 * Token priority:
 *   1. --token flag (explicit override)
 *   2. GODOT_MCP_TOKEN env
 *   3. persisted cloud credential (cloud targets only — env Cloud mode OR an enrolled
 *      hosted marker) — see {@link CloudSignIn}: the per-project store
 *      `<project>/.ai-game-dev/` (a `--project` login), then the legacy read-fallback
 *      `<project>/.godot-mcp/credentials.json` (migrate-on-touch, never written — 06 D7),
 *      then the shared machine store `~/.ai-game-dev/` (a default `godot-cli login`), so a
 *      sign-once-per-machine credential is picked up here too. Machine/per-project stores are
 *      served through the cli-core {@link createMachineCredentialProvider provider}, which
 *      proactively refreshes an (about-to-)expired token under the cross-process lock — the CLI
 *      works through expiry instead of handing out a stale bearer.
 *      An enrolled cloud project therefore authenticates with zero env config.
 */
export async function resolveConnection(
  projectPath: string,
  options: ConnectionOptions,
): Promise<{ url: string; token: string | undefined }> {
  const { url, isCloud } = resolveTargetUrl(projectPath, options);

  let token = options.token ?? normalizeEnv(process.env[ENV_TOKEN]);
  if (options.token) {
    verbose('Using explicit --token');
  } else if (token) {
    verbose(`Using ${ENV_TOKEN}`);
  } else if (isCloud) {
    token = await new CloudSignIn(projectPath).read(url);
  }

  return { url, token };
}

/**
 * The local URL of the project's own server: `http://localhost:<v2-derived port>` (or the enrolled marker's
 * port override), the port a Custom-mode editor binds when no host is configured.
 */
export function localProjectUrl(projectPath: string): string {
  const marker = readProjectMarker(projectPath);
  const portOverride = typeof marker?.portOverride === 'number' ? marker.portOverride : null;
  return `http://localhost:${deriveProjectIdentityV2(projectPath, portOverride).port}`;
}

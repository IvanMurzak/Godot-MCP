import { execFileSync, execSync } from 'child_process';
import { platform } from 'os';
import * as path from 'path';
import { verbose } from './ui.js';

/**
 * `ps` prints what its locale cannot show as `?` (the C locale of a service, an agent's shell or an app macOS started), so
 * a project in a folder named in another script was never found.
 */
const PS_ENV: NodeJS.ProcessEnv = { ...process.env, LC_ALL: platform() === 'darwin' ? 'en_US.UTF-8' : 'C.UTF-8' };
/** Windows PowerShell writes its own code page, which loses the same names: ask for UTF-8 first. */
const POWERSHELL_UTF8 = '[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); ';

export interface GodotProcess {
  pid: number;
  projectPath: string;
  commandLine: string;
  /** `--headless`: no window (a CLI session, an import), never the editor a person has open. */
  headless: boolean;
}

/** The arguments of a command line, without the program and its quoted paths. */
function godotArguments(commandLine: string): string {
  return commandLine.replace(/^\s*(?:"[^"]*"|\S+)/, '').replace(/(\s)"(-[^"\s]*)"(?=\s|$)/g, '$1$2').replace(/"[^"]*"/g, ' ');
}

/**
 * Whether a Godot command line is an EDITOR: `-e` / `--editor`. `--path <dir>` alone runs the project's game, and
 * `--remote-debug` is the game an editor plays; neither has the project open. Pure, exported for tests.
 */
export function isGodotEditor(commandLine: string): boolean {
  const args = godotArguments(commandLine);
  return /(?:^|\s)(?:-e|--editor)(?=\s|$)/.test(args) && !/(?:^|\s)--remote-debug(?=[\s=]|$)/.test(args);
}

/**
 * Extract the `--path <project>` value from a Godot editor command line.
 * Quote-aware: a double-quoted path (Windows CIM `CommandLine` shape for paths
 * with spaces) is consumed whole, otherwise the first whitespace-delimited
 * token is used. Returns the resolved absolute path, or null when absent.
 */
function extractProjectPath(commandLine: string): string | null {
  const quoted = commandLine.match(/--path\s+"([^"]+)"/i);
  if (quoted) return path.resolve(quoted[1].trim());
  const unquoted = commandLine.match(/--path\s+(\S+)/i);
  if (unquoted) return path.resolve(unquoted[1].trim());
  return null;
}

/** A windowless run that works on the project without being its editor: an import, an export, a script or a test run. */
function isGodotHeadlessRun(commandLine: string): boolean {
  const args = godotArguments(commandLine);
  return !isGodotEditor(commandLine) && /(?:^|\s)--(?:headless|import|export-(?:release|debug|pack|patch)|build-solutions)(?=\s|$)/.test(args);
}

/**
 * Check if a Godot editor process is running with the given project path (a running game of the project is none, see
 * {@link isGodotEditor}); one with a window first. `windowed`: only such a one, the editor `open` joins instead of
 * starting another. `runs`: also a headless run (an import, an export), for a command that must not work beside it.
 * Returns process info if found, null otherwise.
 */
export function findGodotProcess(projectPath: string, { windowed = false, runs = false }: { windowed?: boolean; runs?: boolean } = {}): GodotProcess | null {
  const isWindows = platform() === 'win32';
  const key = (p: string): string => (isWindows ? p.toLowerCase() : p);
  const target = key(path.resolve(projectPath));
  const found = listGodotProcesses().filter((proc) => key(proc.projectPath) === target
    && (isGodotEditor(proc.commandLine) ? !windowed || !proc.headless : runs && isGodotHeadlessRun(proc.commandLine)));
  const proc = found.find((p) => !p.headless) ?? found[0] ?? null;
  verbose(proc ? `Found Godot process PID ${proc.pid} with project: ${proc.projectPath}` : `No Godot process found for project: ${projectPath}`);
  return proc;
}

/**
 * Windows: the PIDs of a process's direct Godot children (the `_console` wrapper's editor; not its conhost).
 * Empty elsewhere or on error.
 */
export function childProcessIds(pid: number): number[] {
  if (platform() !== 'win32') return [];
  try {
    const filter = `ParentProcessId=${pid} AND Name LIKE '%godot%'`;
    const out = execFileSync(
      'powershell.exe',
      ['-NoProfile', '-Command', `(Get-CimInstance Win32_Process -Filter "${filter}").ProcessId`],
      { encoding: 'utf-8', timeout: 10000, stdio: ['pipe', 'pipe', 'pipe'] },
    );
    return out.split(/\s+/).map((s) => parseInt(s, 10)).filter((n) => Number.isFinite(n) && n > 0);
  } catch {
    return [];
  }
}

/** The Godot process a command line is, or null: no `--path` names its project. */
function godotProcess(pid: number, commandLine: string): GodotProcess | null {
  const projectPath = extractProjectPath(commandLine);
  return projectPath ? { pid, projectPath, commandLine, headless: /(?:^|\s)--headless(?=\s|$)/.test(godotArguments(commandLine)) } : null;
}

/**
 * List all running Godot processes (editors, games, headless runs) with their project paths. Matches
 * any process whose name contains "godot" (covers `Godot.exe`, `Godot_mono.exe`,
 * `godot_mono_console.exe`, the macOS `Godot` binary, and Linux extracted
 * binaries) and that carries a `--path` argument.
 */
function listGodotProcesses(): GodotProcess[] {
  const os = platform();
  const results: GodotProcess[] = [];

  try {
    if (os === 'win32') {
      const psCommand =
        "Get-CimInstance Win32_Process -Filter \"Name LIKE '%godot%'\" | Select-Object ProcessId,CommandLine | ForEach-Object { $_.ProcessId.ToString() + '|||' + $_.CommandLine }";
      const output = execFileSync(
        'powershell.exe',
        ['-NoProfile', '-Command', POWERSHELL_UTF8 + psCommand],
        { encoding: 'utf-8', timeout: 10000, stdio: ['pipe', 'pipe', 'pipe'] },
      );
      const lines = output.split('\n').filter((l) => l.trim().length > 0);

      for (const line of lines) {
        const sepIdx = line.indexOf('|||');
        if (sepIdx === -1) continue;

        const pid = parseInt(line.substring(0, sepIdx).trim(), 10);
        const commandLine = line.substring(sepIdx + 3).trim();
        if (!Number.isFinite(pid) || pid === 0) continue;
        const proc = godotProcess(pid, commandLine);
        if (proc) results.push(proc);
      }
    } else {
      const output = execSync(
        "ps -eo pid,args | grep -i '[g]odot' || true",
        { encoding: 'utf-8', env: PS_ENV, timeout: 5000, stdio: ['pipe', 'pipe', 'pipe'] },
      );
      const lines = output.split('\n').filter((l) => l.trim().length > 0);

      for (const line of lines) {
        const match = line.trim().match(/^(\d+)\s+(.*)$/);
        if (!match) continue;

        const pid = parseInt(match[1], 10);
        const commandLine = match[2];
        const proc = godotProcess(pid, commandLine);
        if (proc) results.push(proc);
      }
    }
  } catch (err) {
    verbose(`Failed to list Godot processes: ${err instanceof Error ? err.message : String(err)}`);
  }

  verbose(`Found ${results.length} Godot process(es)`);
  return results;
}

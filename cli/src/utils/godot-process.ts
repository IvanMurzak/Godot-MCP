import { execFileSync, execSync } from 'child_process';
import { existsSync, readFileSync, readlinkSync } from 'fs';
import { platform } from 'os';
import * as path from 'path';
import { commandLineFileArgs, commandLineFlagValues } from '@baizor/gamedev-cli-core';
import { verbose } from './ui.js';

/** The user's locale when it is a UTF-8 one (on macOS also the bare `UTF-8` Terminal sets), else a UTF-8 one of ours. */
function psEnv(env: NodeJS.ProcessEnv, mac: boolean): NodeJS.ProcessEnv {
  const locale = env.LC_ALL || env.LC_CTYPE || env.LANG || '';
  return (mac ? /utf-?8/i : /\.utf-?8/i).test(locale) ? env : { ...env, LC_ALL: mac ? 'en_US.UTF-8' : 'C.UTF-8' };
}
/**
 * Windows PowerShell writes its own code page, which loses the names in another script: ask for UTF-8 first. Always with
 * `windowsHide` (a console of its own): the setting outlives PowerShell in a shared one, so the user's would stay on UTF-8.
 */
const POWERSHELL_UTF8 = '[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); ';

export interface GodotProcess {
  pid: number;
  projectPath: string;
  commandLine: string;
  /** `--headless`: no window (a CLI session, an import), never the editor a person has open. */
  headless: boolean;
  kind: 'editor' | 'game' | 'run';
}

/** Where the game's own arguments start (a standalone `--` or `++`, not one inside quotes); the line's end without one. */
function gameArgumentsAt(commandLine: string): number {
  const masked = commandLine.replace(/"([^"]*)"/g, (quoted, text: string) => (text === '--' || text === '++' ? quoted : '"'.repeat(quoted.length)));
  const at = masked.search(/\s"?(?:--|\+\+)"?(?=\s|$)/);
  return at < 0 ? commandLine.length : at;
}

/**
 * The folder `--path` names, from cli-core's candidates for its value. A `ps` line has no quotes, so the value may run on
 * into the next arguments (`--path /p/My Game res://main.tscn`): the longest start of it that exists is the one meant.
 */
function pathOption(commandLine: string): string | undefined {
  const flag = /\s"?--path(?=["\s=])/i.exec(commandLine);
  if (!flag || flag.index >= gameArgumentsAt(commandLine)) return undefined;
  const values = commandLineFlagValues(commandLine, '--path');
  const [first] = values;
  if (first === undefined || commandLine.includes(`"${first}"`)) return first;
  // Windows quotes a path with a space: no disk read there (an offline network share would block it).
  if (platform() === 'win32') return first.split(/\s/, 1)[0];
  const longest = values.reduce((a, b) => (b.length > a.length ? b : a));
  for (let value = longest; value; value = value.replace(/\s*\S+$/, '')) if (existsSync(value)) return value;
  return first.split(/\s(?:--|\+\+)(?=\s|$)/, 1)[0];
}

/** The folder of a `<dir>/project.godot` argument: Godot opens the editor on it. */
function projectFileFolder(commandLine: string): string | undefined {
  // Of the starts an unquoted path may have, the longest that exists; never the program's own, whose path with a relative
  // project file after it (`/opt/godot games/plat/project.godot`) reads as one long path.
  const args = commandLine.slice(0, gameArgumentsAt(commandLine)).replace(/^\s*(?:"[^"]*"|\S+)/, '');
  const files = commandLineFileArgs(args, 'project.godot')
    .filter((file) => /^(?:[A-Za-z]:)?[\\/](?:.*[\\/])?project\.godot$/i.test(file))
    .sort((a, b) => b.length - a.length);
  const file = files.length > 1 ? files.find((candidate) => existsSync(candidate)) ?? files.at(-1) : files[0];
  return file?.replace(/project\.godot$/i, '');
}

/** Godot's own options of a command line: no program, no quoted value, no project path (its words may look like options). */
function godotOptions(commandLine: string, project: string | undefined): string {
  const line = project && /\s/.test(project) ? commandLine.split(project).join(' ') : commandLine;
  return line.slice(0, gameArgumentsAt(line))
    .replace(/^\s*(?:"[^"]*"|\S+)/, '').replace(/(\s)"(-[^"\s]*)"(?=\s|$)/g, '$1$2').replace(/"[^"]*"/g, ' ');
}

/** A run that works on the project and ends by itself: an import, an export, a C# build or a script (a test run). */
const RUN_OPTION = /(?:^|\s)(?:--(?:import|export-(?:release|debug|pack|patch)|build-solutions|script)|-s)(?=[\s=]|$)/;

/** `--quit` / `--quit-after`: without a window, an editor that only warms the project up and ends by itself. */
const QUIT_OPTION = /(?:^|\s)--quit(?:-after)?(?=[\s=]|$)/;
/** `project.godot`, alone or behind a relative folder: the editor of a project the line does not place. */
const RELATIVE_PROJECT_FILE = /[\s"](?:[^\s"]*[\\/])?project\.godot(?=["\s]|$)/i;

/**
 * What a Godot command line runs. `editor`: `-e` / `--editor`, or `project.godot` (with or without its folder) as an
 * argument. `run`: an import, an export or a script, and a windowless editor that quits by itself. `game`: the rest, also without a window (`--headless --path <dir>`, a dedicated server), and the one
 * an editor plays (`--remote-debug`). Pure but for paths a `ps` line leaves ambiguous; exported for tests.
 */
export function godotProcessKind(commandLine: string): GodotProcess['kind'] {
  return classify(commandLine).kind;
}

function classify(commandLine: string): Pick<GodotProcess, 'kind' | 'headless'> & { project: string | undefined } {
  const option = pathOption(commandLine);
  const file = projectFileFolder(commandLine);
  const project = option ?? file;
  const options = godotOptions(commandLine, project);
  const headless = /(?:^|\s)--headless(?=\s|$)/.test(options);
  const asked = /(?:^|\s)(?:-e|--editor)(?=\s|$)/.test(options);
  const editor = asked || file !== undefined
    || (option === undefined && RELATIVE_PROJECT_FILE.test(commandLine.slice(0, gameArgumentsAt(commandLine))));
  const kind = /(?:^|\s)--remote-debug(?=[\s=]|$)/.test(options) ? 'game'
    : RUN_OPTION.test(options) && (headless || !asked) ? 'run'
      : editor ? (headless && QUIT_OPTION.test(options) ? 'run' : 'editor') : 'game';
  return { project, kind, headless };
}

/** The program a command line starts. */
export function godotProgram(commandLine: string): string {
  const program = /^\s*(?:"([^"]+)"|(\S+))/.exec(commandLine);
  return program?.[1] ?? program?.[2] ?? '';
}

/** Why a command that needs the project to itself cannot run now, and what to do. `close` ends an editor only. */
export function projectInUseMessage({ pid, kind }: { pid: number; kind?: GodotProcess['kind'] }): string {
  return kind === 'run'
    ? `A Godot run without the editor (an import, an export or a script, PID ${pid}) is working on this project: wait for it to finish`
    : `The project is open in a Godot editor (PID ${pid}): close it first (\`godot-cli close\`)`;
}

/**
 * Check if a Godot editor process is running with the given project path (a running game of the project is none, see
 * {@link godotProcessKind}); one with a window first. `windowed`: only such a one, the editor `open` joins instead of
 * starting another. `runs`: also an import, an export or a script run, for a command that must not work beside it.
 * Returns process info if found, null otherwise.
 */
export function findGodotProcess(projectPath: string, { windowed = false, runs = false }: { windowed?: boolean; runs?: boolean } = {}): GodotProcess | null {
  const isWindows = platform() === 'win32';
  const key = (p: string): string => (isWindows ? p.toLowerCase() : p);
  const target = key(path.resolve(projectPath));
  const found = listGodotProcesses().filter((proc) => key(proc.projectPath) === target
    && (proc.kind === 'editor' ? !windowed || !proc.headless : runs && proc.kind === 'run'));
  // An editor before a run, one with a window first.
  const editors = found.filter((p) => p.kind === 'editor');
  const proc = editors.find((p) => !p.headless) ?? editors[0] ?? found[0] ?? null;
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

/** A process's working folder (`cwd`) or program (`exe`), where the system tells it (Linux, not for another user's process). */
function processLink(pid: number, link: 'cwd' | 'exe'): string | undefined {
  if (platform() !== 'linux') return undefined;
  try { return readlinkSync(`/proc/${pid}/${link}`); } catch { return undefined; }
}

/**
 * Whether the program a process runs is Godot, by its file name as the system reports it: a command line may name Godot
 * or a project file in another program's arguments, and a `ps` line does not show where a program path with spaces ends.
 */
function runsGodot(pid: number, commandLine: string): boolean {
  const isGodot = (program: string): boolean => /godot/i.test(path.basename(program));
  const os = platform();
  // The query already asked for the name.
  if (os === 'win32') return true;
  try {
    if (os !== 'linux') {
      // `comm` is the program as it was started, in full; `ucomm` its file's own name (behind a link), cut to 16 bytes.
      return ['comm=', 'ucomm='].some((column) => isGodot(execFileSync(
        'ps', ['-p', String(pid), '-o', column],
        { encoding: 'utf-8', env: psEnv(process.env, os === 'darwin'), timeout: 5000, stdio: ['pipe', 'pipe', 'pipe'] },
      ).trim()));
    }
    const program = processLink(pid, 'exe');
    if (program !== undefined) return isGodot(program);
    // Another user's process: the name anyone may read, cut to 15 bytes (compared as bytes: the cut may split a letter).
    // The command line has the rest of a cut one.
    const name = readFileSync(`/proc/${pid}/comm`, 'latin1').replace(/\n$/, '');
    return isGodot(name)
      || (name.length === 15 && Buffer.from(commandLine).toString('latin1').split(name).slice(1).some((rest) => /^[^ /]*godot/i.test(rest)));
  } catch (err) {
    verbose(`The program of PID ${pid} cannot be told (it may have ended): ${err instanceof Error ? err.message : String(err)}`);
    return false;
  }
}

/** The Godot process a command line is, or null: another program, or its project cannot be told. */
function godotProcess(pid: number, commandLine: string): GodotProcess | null {
  const { project: named, kind, headless } = classify(commandLine);
  // `godot -e` or `godot project.godot` inside the project: Godot works in that folder.
  const project = named ?? (kind === 'editor' ? processLink(pid, 'cwd') : undefined);
  // Another program that only names Godot or a project file (`xvfb-run godot …`, `vim project.godot`): `close` must not end it.
  // Asked last: on macOS it starts `ps`.
  if (!project || !runsGodot(pid, commandLine)) return null;
  return { pid, projectPath: path.resolve(project), commandLine, headless, kind };
}

/**
 * List all running Godot processes (editors, games, headless runs) with their project paths. Matches
 * any process whose name contains "godot" (covers `Godot.exe`, `Godot_mono.exe`,
 * `godot_mono_console.exe`, the macOS `Godot` binary, and Linux extracted
 * binaries) and that names a project.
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
        { encoding: 'utf-8', timeout: 10000, stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true },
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
        { encoding: 'utf-8', env: psEnv(process.env, os === 'darwin'), timeout: 5000, stdio: ['pipe', 'pipe', 'pipe'] },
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

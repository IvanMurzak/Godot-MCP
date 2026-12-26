// Godot loads the project's C# from `<assembly name>.dll`, the name coming from project.godot. When the csproj builds
// another name, nothing C# loads and Godot says so only with --verbose; the addon, being in that assembly, cannot either.

import * as fs from 'fs';
import * as path from 'path';
import { readAssemblyName, type CsprojAssemblyName } from '../utils/csproj-deps.js';
import { escapeGodotConfigString, parseGodotString, projectGodotPath, readProjectSettings, type ProjectSetting } from '../utils/project-godot.js';

const ASSEMBLY_NAME = 'dotnet/project/assembly_name';
const PROJECT_NAME = 'application/config/name';

/** Names Godot keeps for its own assemblies: it appends `_` (path_utils.cpp, `get_csharp_project_name`). */
const RESERVED_NAMES = ['GodotSharp', 'GodotSharpEditor', 'Godot.SourceGenerators'];

export interface GodotAssemblyName {
  /** The assembly Godot looks for. */
  name: string;
  /** Line of `project/assembly_name` in project.godot; absent when it is not there. */
  line?: number;
  /** Godot derives the name from the project's name: `project/assembly_name` is missing or empty. */
  derived?: true;
}

/**
 * The assembly name Godot uses for a `project.godot` body: `project/assembly_name`, or, when that is missing or empty,
 * `config/name` trimmed and with the characters Godot replaces turned into `-`. Null when it cannot be told from the
 * text (a feature override such as `project/assembly_name.windows`, or a value that is not a string). Pure.
 */
export function godotAssemblyName(projectGodotText: string): GodotAssemblyName | null {
  const settings = readProjectSettings(projectGodotText);
  const keys = [...settings.keys()];
  const read = (key: string): { value: string; setting?: ProjectSetting } | null => {
    if (keys.some((k) => k.startsWith(`${key}.`))) return null;
    const setting = settings.get(key);
    if (setting === undefined || setting.raw === 'null') return { value: '' };
    const value = parseGodotString(setting.raw);
    return value === null ? null : { value, setting };
  };

  const configured = read(ASSEMBLY_NAME);
  if (configured === null) return null;
  let name = configured.value;
  if (name === '') {
    const project = read(PROJECT_NAME);
    if (project === null) return null;
    name = project.value.trim().replace(/[:*?"<>|/\\;'=,]/g, '-') || 'UnnamedProject';
  }
  if (RESERVED_NAMES.includes(name)) name += '_';
  return { name, ...(configured.setting ? { line: configured.setting.line } : {}), ...(configured.value === '' ? { derived: true } : {}) };
}

/** The file systems of Windows and macOS find `mygame.dll` for `MyGame`; Linux does not. */
function sameAssembly(a: string, b: string, platform: NodeJS.Platform): boolean {
  if (platform === 'win32') return a.toLowerCase() === b.toLowerCase();
  if (platform === 'darwin') return a.normalize('NFC').toLowerCase() === b.normalize('NFC').toLowerCase();
  return a === b;
}

/** True when a file MSBuild imports by itself (`Directory.Build.*`, `<csproj>.user`) could name the assembly. */
function implicitImportMayName(projectPath: string, csprojPath: string): boolean {
  const mayName = (file: string): boolean => /<(AssemblyName|TargetName|Import)\b/i.test(fs.readFileSync(file, 'utf-8'));
  if (fs.existsSync(`${csprojPath}.user`) && mayName(`${csprojPath}.user`)) return true;
  return ['Directory.Build.props', 'Directory.Build.targets'].some((file) => {
    // MSBuild imports the nearest one only.
    for (let dir = path.resolve(projectPath); ; dir = path.dirname(dir)) {
      const candidate = path.join(dir, file);
      if (fs.existsSync(candidate)) return mayName(candidate);
      if (path.dirname(dir) === dir) return false;
    }
  });
}

function builtAssemblyName(csprojPath: string): CsprojAssemblyName | null {
  return readAssemblyName(fs.readFileSync(csprojPath, 'utf-8'), path.basename(csprojPath).replace(/\.csproj$/i, ''));
}

/**
 * Those of `csprojPaths` (root csprojs) that surely build the assembly Godot looks for. One that cannot be read, or whose
 * name the text does not tell, is left out; so are all when Godot's name cannot be told. Reads only; never throws.
 */
export function csprojsBuildingGodotAssembly(projectPath: string, csprojPaths: readonly string[], platform: NodeJS.Platform): string[] {
  const orNull = <T>(read: () => T): T | null => {
    try {
      return read();
    } catch {
      return null;
    }
  };
  const wanted = orNull(() => godotAssemblyName(fs.readFileSync(projectGodotPath(projectPath), 'utf-8')));
  if (wanted === null) return [];
  return csprojPaths.filter((csproj) => orNull(() => {
    const built = builtAssemblyName(csproj);
    return built !== null && sameAssembly(wanted.name, built.name, platform) && !implicitImportMayName(projectPath, csproj);
  }) === true);
}

const xmlText = (value: string): string => value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

/**
 * What to tell the user when Godot looks for another assembly than `csprojPath` (the root csproj godot-cli works with)
 * builds: both names, the file and the line to change. Null when they agree, when another root csproj builds the
 * expected name, or when either name cannot be told for sure. Reads only; never throws.
 */
export function assemblyNameWarning(projectPath: string, csprojPath: string, platform: NodeJS.Platform = process.platform): string | null {
  try {
    const godotFile = projectGodotPath(projectPath);
    const wanted = godotAssemblyName(fs.readFileSync(godotFile, 'utf-8'));
    const built = builtAssemblyName(csprojPath);
    if (wanted === null || built === null || sameAssembly(wanted.name, built.name, platform)) return null;
    if (implicitImportMayName(projectPath, csprojPath)) return null;

    const others: string[] = [];
    for (const file of fs.readdirSync(projectPath)) {
      if (!file.toLowerCase().endsWith('.csproj') || file === path.basename(csprojPath)) continue;
      const other = builtAssemblyName(path.join(projectPath, file));
      if (other === null || sameAssembly(wanted.name, other.name, platform)) return null;
      others.push(`${file} builds "${other.name}"`);
    }

    const csproj = path.basename(csprojPath);
    const fileName = csproj.replace(/\.csproj$/i, '');
    const source = wanted.derived
      ? `project.godot sets no project/assembly_name, so Godot takes "${wanted.name}" from the project name`
      : `project.godot sets the C# assembly name "${wanted.name}"`;
    const setGodot = (name: string): string => {
      const setting = `project/assembly_name="${name}"`;
      return wanted.line !== undefined
        ? `in ${godotFile}, change line ${wanted.line} to ${setting}`
        : `in ${godotFile}, add ${setting} to the [dotnet] section (add the section if there is none)`;
    };
    const setCsproj = (name: string): string => `in ${csprojPath}, change line ${built.line} to <AssemblyName>${xmlText(name)}</AssemblyName>`;

    // Godot's own build also looks for `<assembly name>.csproj`, so every name must become the csproj's file name.
    let fix: string;
    if (others.length > 0) {
      fix = `${setGodot('<name>')}, where <name> is what the game's own .csproj builds, and restart the editor`;
    } else if (RESERVED_NAMES.includes(fileName)) {
      fix = `rename ${csproj} (Godot keeps the name "${fileName}" for itself) and set project/assembly_name in ${godotFile} to the new name`;
    } else if (built.line === undefined || built.name === fileName || /[$@%]/.test(fileName)) {
      fix = `${setGodot(escapeGodotConfigString(built.name))} and restart the editor`;
    } else if (wanted.name === fileName) {
      fix = `${setCsproj(fileName)} and build again`;
    } else {
      fix = `${setGodot(escapeGodotConfigString(fileName))}; ${setCsproj(fileName)}; then build again and restart the editor`;
    }
    return `${source}, but ${[`${csproj} builds "${built.name}"`, ...others].join(', ')}. Godot loads "${wanted.name}.dll", which the `
      + `project does not build, so none of its C# loads (or only an old build of it), the Godot-MCP addon included. To fix it: ${fix}.`;
  } catch {
    return null; // an unreadable file is reported by the step that needs it
  }
}

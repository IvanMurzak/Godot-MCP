import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { EventEmitter } from 'events';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import * as lib from '../src/lib.js';
import { buildProject } from '../src/lib/build.js';
import { installExtension } from '../src/lib/install-extension.js';
import { installPlugin } from '../src/lib/install-plugin.js';
import { findProjectCsproj } from '../src/lib/project-csproj.js';
import { updateProject } from '../src/lib/update-project.js';
import { EXTENSIONS_CATALOG } from '../src/utils/extensions-catalog.js';

const godot = (assembly: string) => `config_version=5\n\n[application]\n\nconfig/name="MyGame"\n\n[dotnet]\n\n${assembly}\n`;
const csproj = (properties = '', rest = '') =>
  `<Project Sdk="Godot.NET.Sdk/4.3.0">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n${properties}  </PropertyGroup>\n${rest}</Project>\n`;
const named = (name: string) => csproj(`<AssemblyName>${name}</AssemblyName>\n`);

let dir: string;
const write = (file: string, text: string): void => fs.writeFileSync(path.join(dir, file), text);
const read = (file: string): string => fs.readFileSync(path.join(dir, file), 'utf-8');
beforeEach(() => {
  dir = fs.mkdtempSync(path.join(os.tmpdir(), 'godot-csproj-'));
});
afterEach(() => {
  vi.unstubAllGlobals();
  fs.rmSync(dir, { recursive: true, force: true });
});

describe('findProjectCsproj', () => {
  /** The file picked, and the number of warnings. */
  const pick = (platform: NodeJS.Platform = 'linux'): [string | null, number] => {
    const warnings: string[] = [];
    const found = findProjectCsproj(dir, warnings, platform);
    if (warnings.length > 0) {
      expect(warnings[0]).toContain('Multiple .csproj');
      expect(warnings[0]).toContain(`using ${path.basename(found!)}`);
    }
    return [found && path.relative(dir, found), warnings.length];
  };
  beforeEach(() => write('project.godot', godot('project/assembly_name="MyGame"')));

  it('returns null without a root csproj or without the folder', () => {
    expect(pick()).toEqual([null, 0]);
    expect(findProjectCsproj(path.join(dir, 'nope'), [])).toBeNull();
  });

  it('takes the only csproj, whatever it builds', () => {
    write('Other.csproj', csproj());
    expect(pick()).toEqual(['Other.csproj', 0]);
  });

  it('prefers the csproj Godot loads, by file name, <AssemblyName> or project name', () => {
    write('MyGame.Tests.csproj', csproj());
    write('MyGame.csproj', csproj());
    expect(pick()).toEqual(['MyGame.csproj', 0]);
    write('project.godot', godot(''));
    expect(pick()).toEqual(['MyGame.csproj', 0]);
    write('project.godot', godot('project/assembly_name="Renamed"'));
    write('MyGame.csproj', named('Renamed'));
    expect(pick()).toEqual(['MyGame.csproj', 0]);
  });

  it('is not put off by another csproj that cannot be read or judged', () => {
    write('MyGame.csproj', csproj());
    write('A.csproj', named('$(Prefix).Tests'));
    fs.mkdirSync(path.join(dir, 'B.csproj')); // reading it throws
    expect(pick()).toEqual(['MyGame.csproj', 0]);
  });

  it('takes the first by name and warns when none matches', () => {
    write('Zeta.csproj', csproj());
    write('Alpha.csproj', csproj());
    expect(pick()).toEqual(['Alpha.csproj', 1]);
  });

  it('takes the first by name and warns when several match', () => {
    write('MyGame.csproj', csproj());
    write('Copy.csproj', named('MyGame'));
    expect(pick()).toEqual(['Copy.csproj', 1]);
  });

  it.each<[string, () => void]>([
    ['an MSBuild property', () => write('MyGame.csproj', named('$(GameName)'))],
    ['an import', () => write('MyGame.csproj', csproj('', '<Import Project="x.props" />\n'))],
    ['Directory.Build.props', () => write('Directory.Build.props', '<Project><PropertyGroup><AssemblyName>X</AssemblyName></PropertyGroup></Project>')],
    ['a feature override', () => write('project.godot', godot('project/assembly_name="MyGame"\nproject/assembly_name.linux="B"'))],
    ['no project.godot', () => fs.rmSync(path.join(dir, 'project.godot'))],
  ])('takes the first by name and warns when the name cannot be told: %s', (_, arrange) => {
    write('MyGame.csproj', csproj());
    write('MyGame.Tests.csproj', csproj());
    arrange();
    expect(pick()).toEqual(['MyGame.Tests.csproj', 1]);
  });

  it('ignores the letter case only where the file system does', () => {
    write('project.godot', godot('project/assembly_name="mygame"'));
    write('MyGame.csproj', csproj());
    write('MyGame.Tests.csproj', csproj());
    expect(pick('linux')).toEqual(['MyGame.Tests.csproj', 1]);
    expect(pick('win32')).toEqual(['MyGame.csproj', 0]);
    expect(pick('darwin')).toEqual(['MyGame.csproj', 0]);
  });
});

it('update passes on the warning of an unclear choice', async () => {
  write('project.godot', godot('project/assembly_name="Other"'));
  write('MyGame.csproj', csproj());
  write('MyGame.Tests.csproj', csproj());
  const warning = expect.stringContaining('Multiple .csproj');
  expect(await updateProject({ godotProjectPath: dir })).toMatchObject({ kind: 'success', warnings: [warning] });

  // An outdated addon whose download fails: installPlugin did not get to the warning.
  const addon = path.join(dir, 'addons', 'godot_mcp');
  fs.mkdirSync(addon, { recursive: true });
  fs.writeFileSync(path.join(addon, 'plugin.cfg'), '[plugin]\nversion="1.0.0"\n');
  vi.stubGlobal('fetch', () => Promise.reject(new Error('offline')));
  const failed = await updateProject({ godotProjectPath: dir, version: '2.0.0', findEditor: () => null });
  expect(failed.warnings.filter((w) => w.includes('Multiple .csproj'))).toHaveLength(1);
});

it('install-plugin, install-extension, update and build work on the same csproj', async () => {
  const source = path.join(dir, 'source', 'addons', 'godot_mcp');
  fs.mkdirSync(source, { recursive: true });
  fs.writeFileSync(path.join(source, 'plugin.cfg'), '[plugin]\n');
  write('project.godot', godot('project/assembly_name="MyGame"'));
  write('MyGame.csproj', csproj());
  write('MyGame.Tests.csproj', csproj());
  const game = path.join(dir, 'MyGame.csproj');
  const args: string[][] = [];
  const spawnImpl = ((_bin: string, a: string[]) => {
    args.push(a);
    const child = Object.assign(new EventEmitter(), { stdout: new EventEmitter(), stderr: new EventEmitter() });
    setImmediate(() => child.emit('close', 0));
    return child;
  }) as unknown as typeof import('child_process').spawn;

  const installed = await installPlugin({ godotProjectPath: dir, source });
  expect(installed).toMatchObject({ kind: 'success', csproj: { csprojPath: game } });
  expect(installed.warnings.join()).not.toContain('Multiple');
  const extension = EXTENSIONS_CATALOG[0].packageId;
  expect(await installExtension({ godotProjectPath: dir, extensionId: extension })).toMatchObject({ kind: 'success', csprojPath: game, warnings: [] });
  expect(await buildProject({ projectPath: dir, spawnImpl })).toMatchObject({ kind: 'success', csprojPath: game, warnings: [] });
  expect(await updateProject({ godotProjectPath: dir, spawnImpl })).toMatchObject({ kind: 'success' });
  expect(lib.findProjectCsproj(dir)).toBe(game);

  expect(args.map((a) => a.slice(0, 2))).toEqual([['build', game], ['restore', game]]);
  expect(read('MyGame.csproj')).toContain(extension);
  expect(read('MyGame.Tests.csproj')).toBe(csproj());
});

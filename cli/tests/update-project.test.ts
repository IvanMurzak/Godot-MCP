import { describe, it, expect, afterEach, vi } from 'vitest';
import { EventEmitter } from 'events';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { findGodotProjectRoot, updateProject } from '../src/lib/update-project.js';
import { RETIRED_PACKAGES } from '../src/utils/addon-deps.js';

const CSG = 'com.IvanMurzak.Godot.MCP.CSG';
const TILEMAP = 'com.IvanMurzak.Godot.MCP.Tilemap';
const dirs: string[] = [];

function tmp(): string {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'godot-update-'));
  dirs.push(dir);
  return dir;
}

function writeAddon(dir: string, version: string): void {
  fs.mkdirSync(dir, { recursive: true });
  fs.writeFileSync(path.join(dir, 'plugin.cfg'), `[plugin]\nname="x"\nversion="${version}"\nscript="p.cs"\n`);
}

function project(addonVersion: string | null, references: string): string {
  const root = tmp();
  fs.writeFileSync(path.join(root, 'project.godot'), 'config_version=5\n');
  fs.writeFileSync(
    path.join(root, 'Game.csproj'),
    `<Project Sdk="Godot.NET.Sdk/4.3.0">\n  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>\n  <ItemGroup>\n${references}\n  </ItemGroup>\n</Project>\n`,
  );
  if (addonVersion !== null) writeAddon(path.join(root, 'addons', 'godot_mcp'), addonVersion);
  return root;
}

/** A `spawn` that records its calls and ends with `code`. */
function fakeSpawn(calls: string[][], code = 0): typeof import('child_process').spawn {
  return ((bin: string, args: string[]) => {
    calls.push([bin, ...args]);
    const child = new EventEmitter();
    setImmediate(() => child.emit('close', code));
    return child;
  }) as unknown as typeof import('child_process').spawn;
}

afterEach(() => {
  vi.unstubAllGlobals();
  while (dirs.length) fs.rmSync(dirs.pop()!, { recursive: true, force: true });
});

const floating = `<PackageReference Include="${CSG}" Version="*" />`;

describe('updateProject', () => {
  it('force-restores floating extensions even when the addon is current', async () => {
    const calls: string[][] = [];
    const root = project('2.0.0', floating);

    const result = await updateProject({ godotProjectPath: root, version: '2.0.0', spawnImpl: fakeSpawn(calls) });

    if (result.kind !== 'success') throw result.error;
    expect(result.updated.map((item) => item.packageId)).toEqual([CSG]);
    expect(calls).toEqual([['dotnet', 'restore', path.resolve(root, 'Game.csproj'), '--force', '--no-cache']]);
  });

  it('looks the latest addon up on npm when no version is given', async () => {
    const root = project('2.0.0', '');
    const fetchMock = vi.fn(async () => ({ ok: true, status: 200, json: async () => ({ version: '2.0.0' }) }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await updateProject({ godotProjectPath: root, dryRun: true });

    if (result.kind !== 'success') throw result.error;
    expect(result.items[0]).toMatchObject({ kind: 'plugin', from: '2.0.0', to: '2.0.0', status: 'current' });
    expect(String(fetchMock.mock.calls[0]?.[0 as never])).toContain('registry.npmjs.org/godot-cli');
  });

  it('dryRun reports and neither downloads nor restores', async () => {
    const calls: string[][] = [];
    const root = project('1.0.0', floating);

    const result = await updateProject({ godotProjectPath: root, version: '2.0.0', dryRun: true, spawnImpl: fakeSpawn(calls) });

    if (result.kind !== 'success') throw result.error;
    expect(result.items.map((item) => item.status)).toEqual(['outdated', 'floating']);
    expect(result.updated).toEqual([]);
    expect(calls).toEqual([]);
  });

  it('keeps a concrete pin and reports it', async () => {
    const calls: string[][] = [];
    const root = project('2.0.0', `${floating}\n<PackageReference Include="${TILEMAP}" Version="0.1.0" />`);

    const result = await updateProject({ godotProjectPath: root, version: '2.0.0', spawnImpl: fakeSpawn(calls) });

    if (result.kind !== 'success') throw result.error;
    expect(result.warnings.join('\n')).toContain(TILEMAP);
    expect(fs.readFileSync(path.join(root, 'Game.csproj'), 'utf-8')).toContain(`Include="${TILEMAP}" Version="0.1.0"`);
    expect(result.updated.map((item) => item.packageId)).toEqual([CSG]);
  });

  it('a failed restore is a warning, not a failure', async () => {
    const result = await updateProject({ godotProjectPath: project('2.0.0', floating), version: '2.0.0', spawnImpl: fakeSpawn([], 1) });

    if (result.kind !== 'success') throw result.error;
    expect(result.updated).toEqual([]);
    expect(result.warnings.join('\n')).toContain('dotnet restore exited with 1');
  });

  it('takes a retired package out of a project whose addon is current (an older godot-cli updated it)', async () => {
    const id = RETIRED_PACKAGES[0].package;
    const retired = `<PackageReference Include="${id}" Version="5.7.0" />`;
    const root = project('2.0.0', `${retired}\n<PackageReference Include="${CSG}" Version="1.0.0" />`);
    const csproj = path.join(root, 'Game.csproj');
    const manifest = path.join(root, 'addons', 'godot_mcp', 'nuget-deps.json');

    // The addon does not say what it needs: nothing is taken away.
    const silent = await updateProject({ godotProjectPath: root, version: '2.0.0' });
    expect(silent.kind === 'success' && silent.items.map((item) => item.kind)).toEqual(['plugin', 'extension']);

    fs.writeFileSync(manifest, JSON.stringify({ schemaVersion: 1, packageReferences: [{ id: 'com.IvanMurzak.McpPlugin', version: '9.0.0' }] }));
    const check = await updateProject({ godotProjectPath: root, version: '2.0.0', dryRun: true });
    if (check.kind !== 'success') throw check.error;
    expect(check.items.filter((item) => item.kind === 'package')).toEqual([
      { kind: 'package', name: id, packageId: id, from: '5.7.0', to: null, status: 'outdated' },
      { kind: 'package', name: 'com.IvanMurzak.McpPlugin', packageId: 'com.IvanMurzak.McpPlugin', from: '', to: '9.0.0', status: 'outdated' },
    ]);
    expect(fs.readFileSync(csproj, 'utf-8')).toContain(retired);

    const result = await updateProject({ godotProjectPath: root, version: '2.0.0' });
    if (result.kind !== 'success') throw result.error;
    expect(result.updated.map((item) => item.name)).toEqual([id, 'com.IvanMurzak.McpPlugin']);
    expect(result.warnings.join()).toContain(`Removed ${id} 5.7.0 from Game.csproj`);
    expect(result.warnings.filter((w) => w.includes('CS0433') && w.includes(`${CSG} 1.0.0`))).toHaveLength(1);
    expect(fs.readFileSync(csproj, 'utf-8')).not.toContain(retired);

    // An older addon that needs it keeps it.
    fs.writeFileSync(csproj, fs.readFileSync(csproj, 'utf-8').replace('</PropertyGroup>', `</PropertyGroup><ItemGroup>${retired}</ItemGroup>`));
    fs.writeFileSync(manifest, JSON.stringify({ schemaVersion: 1, packageReferences: [{ id, version: '5.7.0' }] }));
    await updateProject({ godotProjectPath: root, version: '2.0.0' });
    expect(fs.readFileSync(csproj, 'utf-8')).toContain(retired);
  });

  it('finishes a project whose csproj an interrupted update left half-migrated, once', async () => {
    const root = project('2.0.0', '<PackageReference Include="com.IvanMurzak.McpPlugin" Version="8.26.1" />');
    const csproj = path.join(root, 'Game.csproj');
    fs.writeFileSync(path.join(root, 'addons', 'godot_mcp', 'nuget-deps.json'), JSON.stringify({
      schemaVersion: 1,
      packageReferences: [{ id: 'com.IvanMurzak.McpPlugin', version: '9.0.0' }, { id: 'com.IvanMurzak.McpPlugin.Rql', version: '9.0.0' }],
    }));
    const result = await updateProject({ godotProjectPath: root, version: '2.0.0' });
    if (result.kind !== 'success') throw result.error;
    expect(fs.readFileSync(csproj, 'utf-8')).toContain('Include="com.IvanMurzak.McpPlugin.Rql" Version="9.0.0"');
    expect(fs.readFileSync(csproj, 'utf-8')).not.toContain('8.26.1');
    const again = await updateProject({ godotProjectPath: root, version: '2.0.0' });
    expect(again.kind === 'success' && again.updated).toEqual([]);
  });

  it('leaves a linked addon alone', async () => {
    const root = project(null, '');
    const checkout = tmp();
    writeAddon(checkout, '1.0.0');
    fs.mkdirSync(path.join(root, 'addons'));
    fs.symlinkSync(checkout, path.join(root, 'addons', 'godot_mcp'));

    const result = await updateProject({ godotProjectPath: root, version: '2.0.0' });

    if (result.kind !== 'success') throw result.error;
    expect(result.items[0]?.status).toBe('local');
    expect(result.updated).toEqual([]);
  });

  it('refuses to replace the addon under an open editor', async () => {
    const root = project('1.0.0', '');

    const result = await updateProject({ godotProjectPath: root, version: '2.0.0', findEditor: () => ({ pid: 4242 }) });

    expect(result.kind).toBe('failure');
    if (result.kind === 'failure') expect(result.error.message).toContain('4242');
  });

  it('does not move extensions past an addon it could not look up', async () => {
    const calls: string[][] = [];
    vi.stubGlobal('fetch', vi.fn(async () => ({ ok: false, status: 503 })));

    const result = await updateProject({ godotProjectPath: project('1.0.0', floating), spawnImpl: fakeSpawn(calls) });

    if (result.kind !== 'success') throw result.error;
    expect(result.items[0]?.status).toBe('unknown');
    expect(calls).toEqual([]);
    expect(result.warnings.join('\n')).toContain('not updated');
  });

  it('noExtensions restores nothing', async () => {
    const calls: string[][] = [];
    const result = await updateProject({ godotProjectPath: project('2.0.0', floating), version: '2.0.0', noExtensions: true, spawnImpl: fakeSpawn(calls) });

    if (result.kind !== 'success') throw result.error;
    expect(calls).toEqual([]);
  });

  it('fails without throwing outside a Godot project', async () => {
    expect((await updateProject({ godotProjectPath: tmp() })).kind).toBe('failure');
  });
});

describe('findGodotProjectRoot', () => {
  it('finds the project from a subfolder, and null outside one', () => {
    const root = project(null, '');
    const nested = path.join(root, 'scenes', 'levels');
    fs.mkdirSync(nested, { recursive: true });

    expect(findGodotProjectRoot(nested)).toBe(root);
    expect(findGodotProjectRoot(os.tmpdir())).toBeNull();
  });
});

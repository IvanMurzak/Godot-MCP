import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { installPlugin } from '../src/lib/install-plugin.js';
import { findProjectCsproj } from '../src/lib/project-csproj.js';
import { updateProject } from '../src/lib/update-project.js';
import { ADDON_PACKAGE_REFERENCES } from '../src/utils/addon-deps.js';
import { EXTENSIONS_CATALOG } from '../src/utils/extensions-catalog.js';
import { parsePackageReferences } from '../src/utils/extension-install.js';

const [first, second] = EXTENSIONS_CATALOG.map((e) => e.packageId);
const ref = (id: string, version = '*'): string => `    <PackageReference Include="${id}" Version="${version}" />\n`;
const addon = ref('com.IvanMurzak.McpPlugin', '9.1.1');
const csproj = (references = ''): string =>
  `<Project Sdk="Godot.NET.Sdk/4.3.0">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n${references && `  <ItemGroup>\n${references}  </ItemGroup>\n`}</Project>\n`;

let dir: string;
let source: string;
const write = (file: string, text: string): void => fs.writeFileSync(path.join(dir, file), text);
const read = (file: string): string => fs.readFileSync(path.join(dir, file), 'utf-8');
const game = (): Map<string, string> => parsePackageReferences(read('MyGame.csproj'));

beforeEach(() => {
  dir = fs.mkdtempSync(path.join(os.tmpdir(), 'godot-misplaced-'));
  source = path.join(dir, 'source', 'addons', 'godot_mcp');
  fs.mkdirSync(source, { recursive: true });
  fs.writeFileSync(path.join(source, 'plugin.cfg'), '[plugin]\nversion="1.0.0"\n');
  write('project.godot', 'config_version=5\n\n[application]\n\nconfig/name="MyGame"\n\n[dotnet]\n\nproject/assembly_name="MyGame"\n');
  write('MyGame.csproj', csproj());
});
afterEach(() => fs.rmSync(dir, { recursive: true, force: true }));

const install = async () => {
  const result = await installPlugin({ godotProjectPath: dir, source });
  if (result.kind === 'failure') throw result.error;
  return { ...result, named: result.warnings.filter((w) => w.includes('App.Tests.csproj')) };
};

describe('install-plugin', () => {
  it('brings the extensions along with the packages of the addon, once', async () => {
    const wrong = csproj(addon + ref(first) + ref(second, '1.2.3'));
    write('App.Tests.csproj', wrong);
    const result = await install();
    expect(game().get(first.toLowerCase())).toBe('*');
    expect(game().get(second.toLowerCase())).toBe('1.2.3');
    expect(result.csproj.packages).toContainEqual({ id: second, action: 'added', version: '1.2.3' });
    expect(result.named).toEqual([expect.stringContaining(`Added ${first} * to MyGame.csproj`), expect.stringContaining(`Added ${second} 1.2.3`)]);
    expect(read('App.Tests.csproj')).toBe(wrong);

    const after = read('MyGame.csproj');
    expect((await install()).named).toEqual([]);
    expect(read('MyGame.csproj')).toBe(after);
  });

  it('does not take a version from a property of the other csproj', async () => {
    write('App.Tests.csproj', csproj(addon + ref(first, '$(ToolsVersion)')));
    await install();
    expect(game().get(first.toLowerCase())).toBe('*');
  });

  it('only names the extension when the project already has the addon', async () => {
    write('MyGame.csproj', csproj(addon));
    write('App.Tests.csproj', csproj(addon + ref(first)));
    const { named } = await install();
    expect(game().has(first.toLowerCase())).toBe(false);
    expect(named).toEqual([expect.stringContaining(`install-extension ${first} "${dir}"\``)]);
  });

  it('suggests the version the extension had', async () => {
    write('MyGame.csproj', csproj(addon));
    write('App.Tests.csproj', csproj(addon + ref(first, '1.2.3')));
    expect((await install()).named).toEqual([expect.stringContaining(`"${dir}" --version 1.2.3\``)]);
  });

  it.each([
    ['in single quotes', `    <PackageReference Include='${first}' Version='1.2.3' />\n`],
    ['commented out', `    <!-- ${ref(first).trim()} -->\n`],
  ])('takes an extension that the project has %s as present', async (_, own) => {
    write('App.Tests.csproj', csproj(addon + ref(first)));
    for (const text of [csproj(own), csproj(addon + own)]) {
      write('MyGame.csproj', text);
      expect((await install()).named).toEqual([]);
      expect(read('MyGame.csproj').split(first)).toHaveLength(2);
    }
  });

  it.each(['', addon])('leaves the extensions alone when it is not clear which csproj is the game (%#)', async (own) => {
    const real = csproj(addon + ref(first)).replace('</PropertyGroup>', '<AssemblyName>$(GameName)</AssemblyName></PropertyGroup>');
    write('MyGame.csproj', real);
    write('App.Tests.csproj', csproj(own));
    const { warnings } = await install();
    expect(warnings).toContainEqual(expect.stringContaining('Multiple .csproj'));
    expect(warnings.join()).not.toContain(first);
    expect(read('App.Tests.csproj')).not.toContain(first);
    expect(read('MyGame.csproj')).toBe(real);
  });

  it.each([
    ['a csproj without the addon', csproj(ref(first))],
    ['a comment', csproj(`${addon}    <!-- ${ref(first).trim()} -->\n`)],
  ])('leaves an extension in %s alone', async (_, other) => {
    write('App.Tests.csproj', other);
    expect((await install()).named).toEqual([]);
    expect(game().has(first.toLowerCase())).toBe(false);
  });

  it('is not put off by a csproj that cannot be read', async () => {
    fs.mkdirSync(path.join(dir, 'A.csproj'));
    write('App.Tests.csproj', csproj(addon + ref(first)));
    await install();
    expect(game().get(first.toLowerCase())).toBe('*');
  });
});

describe('update of a project whose addon is current', () => {
  const update = (options = {}) => updateProject({
    godotProjectPath: dir,
    version: '1.0.0',
    spawnImpl: (() => { throw new Error('no dotnet here'); }) as never,
    ...options,
  });
  beforeEach(() => {
    const installed = path.join(dir, 'addons', 'godot_mcp');
    fs.cpSync(source, installed, { recursive: true });
    const packageReferences = ADDON_PACKAGE_REFERENCES.map(({ id, version }) => ({ id, version }));
    fs.writeFileSync(path.join(installed, 'nuget-deps.json'), JSON.stringify({ schemaVersion: 1, packageReferences }));
    write('App.Tests.csproj', csproj(addon + ref(first)));
  });

  it('brings the extensions along with the missing packages of the addon', async () => {
    const item = { kind: 'extension', packageId: first, from: '', to: '*', status: 'outdated' };
    const before = read('MyGame.csproj');
    expect(await update({ dryRun: true })).toMatchObject({ kind: 'success', items: expect.arrayContaining([expect.objectContaining(item)]), updated: [] });
    expect(read('MyGame.csproj')).toBe(before);

    expect(await update()).toMatchObject({
      kind: 'success',
      updated: expect.arrayContaining([expect.objectContaining(item)]),
      warnings: [expect.stringContaining(`Added ${first} * to MyGame.csproj`)],
    });
    expect(game().get(first.toLowerCase())).toBe('*');
  });

  it('names the extension when the packages of the addon are already there, unless extensions are left out', async () => {
    write('MyGame.csproj', csproj(ADDON_PACKAGE_REFERENCES.map(({ id, version }) => ref(id, version)).join('')));
    const before = read('MyGame.csproj');
    expect((await update()).warnings).toEqual([expect.stringContaining(`install-extension ${first}`)]);
    expect((await update({ noExtensions: true })).warnings).toEqual([]);
    expect(read('MyGame.csproj')).toBe(before);
  });
});

it('findProjectCsproj returns an absolute path for a relative folder', () => {
  expect(findProjectCsproj(path.relative(process.cwd(), dir))).toBe(path.join(dir, 'MyGame.csproj'));
});

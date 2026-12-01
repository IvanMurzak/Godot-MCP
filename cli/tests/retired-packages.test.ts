import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { installPlugin } from '../src/lib/install-plugin.js';
import { ADDON_PACKAGE_REFERENCES, RETIRED_PACKAGES } from '../src/utils/addon-deps.js';
import { removeRetiredPackageReferences } from '../src/utils/csproj-deps.js';

// A project made with an addon before ReflectorNet's retirement takes the package itself; its types are McpPlugin's now, so
// keeping it gives the project every one of them twice (CS0433). `install-plugin` / `update` take it out.
const RETIRED = 'com.IvanMurzak.ReflectorNet';

const csproj = (...elements: string[]): string =>
  `<Project Sdk="Godot.NET.Sdk/4.5.1">\n  <ItemGroup>\n${elements.map((e) => `    ${e}\n`).join('')}  </ItemGroup>\n</Project>\n`;
const OTHER = '<PackageReference Include="Newtonsoft.Json" Version="13.0.3" />';

describe('removeRetiredPackageReferences', () => {
  it('knows the package, and no pin of this CLI is retired', () => {
    expect(RETIRED_PACKAGES.map((r) => r.package)).toEqual([RETIRED]);
    const pinned = ADDON_PACKAGE_REFERENCES.map((r) => r.id);
    for (const retired of RETIRED_PACKAGES) {
      expect(pinned).not.toContain(retired.package);
      expect(pinned).toContain(retired.movedInto);
    }
  });

  it.each([
    ['self-closing', `<PackageReference Include="${RETIRED}" Version="5.7.0" />`],
    ['Version before Include', `<PackageReference Version="5.7.0" Include="${RETIRED}" />`],
    ['single quotes', `<PackageReference Include='${RETIRED}' Version='5.7.0' />`],
    ['another case', `<PackageReference Include="${RETIRED.toLowerCase()}" Version="5.7.0"/>`],
    ['open / close', `<PackageReference Include="${RETIRED}" Version="5.7.0"></PackageReference>`],
    ['child elements', `<PackageReference Include="${RETIRED}">\n      <Version>5.7.0</Version>\n      <PrivateAssets>all</PrivateAssets>\n    </PackageReference>`],
    ['a Condition of the project', `<PackageReference Include="${RETIRED}" Version="5.7.0" Condition="'$(Configuration)' != 'ExportRelease'" />`],
    ['a Condition with >', `<PackageReference Include="${RETIRED}" Version="5.7.0" Condition="$([System.Int32]::Parse('1')) >= 1" />`],
    ['a range', `<PackageReference Include="${RETIRED}" Version="[5.7.0,6.0.0)" />`],
    ['a pre-release of the forwarding version', `<PackageReference Include="${RETIRED}" Version="5.8.0-preview.1" />`],
    ['a floating version', `<PackageReference Include="${RETIRED}" Version="*" />`],
    ['a property', `<PackageReference Include="${RETIRED}" Version="$(ReflectorNetVersion)" />`],
    ['central package management', `<PackageReference Include="${RETIRED}" />`],
  ])('removes a reference: %s', (_name, element) => {
    const result = removeRetiredPackageReferences(csproj(OTHER, element, OTHER));
    expect(result.changed).toBe(true);
    expect(result.changes).toHaveLength(1);
    expect(result.changes[0].action).toBe('removed');
    expect(result.text).toBe(csproj(OTHER, OTHER)); // nothing else, no empty line
    expect(removeRetiredPackageReferences(result.text).changed).toBe(false);
  });

  it('reports the version it removed and keeps CRLF', () => {
    const before = csproj(`<PackageReference Include="${RETIRED}" Version="5.7.0" />`, OTHER).replace(/\n/g, '\r\n');
    const result = removeRetiredPackageReferences(before);
    expect(result.changes).toEqual([{ id: RETIRED, action: 'removed', version: '5.7.0' }]);
    expect(result.text).toBe(csproj(OTHER).replace(/\n/g, '\r\n'));
  });

  it('removes every reference and the ItemGroup left empty', () => {
    const element = `<PackageReference Include="${RETIRED}" Version="5.7.0" />`;
    const before = `<Project>\n  <ItemGroup>\n    ${element}\n  </ItemGroup>\n  <ItemGroup>\n    ${OTHER}\n    ${element}\n  </ItemGroup>\n</Project>\n`;
    const result = removeRetiredPackageReferences(before);
    expect(result.changes).toHaveLength(2);
    expect(result.text).toBe(`<Project>\n  <ItemGroup>\n    ${OTHER}\n  </ItemGroup>\n</Project>\n`);
  });

  it.each([
    ['the version that only forwards types', `<PackageReference Include="${RETIRED}" Version="6.0.0" />`],
    ['a later one', `<PackageReference Include="${RETIRED}" Version="[6.1.2]" />`],
    ['a VersionOverride of it', `<PackageReference Include="${RETIRED}" VersionOverride="6.0.0" />`],
    ['a <Version> with a Condition', `<PackageReference Include="${RETIRED}"><Version Condition="true">6.0.0</Version></PackageReference>`],
    ['a comment', `<!-- <PackageReference Include="${RETIRED}" Version="5.7.0" /> -->`],
    ['another package of a similar name', `<PackageReference Include="${RETIRED}.Extras" Version="5.7.0" />`],
  ])('keeps %s', (_name, element) => {
    const before = csproj(element, OTHER);
    expect(removeRetiredPackageReferences(before)).toEqual({ text: before, changed: false, changes: [] });
  });

  it('removes McpPlugin.Rql when the installed (older) addon has none, not from another project', () => {
    const before = csproj('<PackageReference Include="com.IvanMurzak.McpPlugin.Rql" Version="9.0.0" />', OTHER);
    const older = [{ id: RETIRED, version: '5.7.0' }, { id: 'com.IvanMurzak.McpPlugin', version: '8.26.1' }];
    expect(removeRetiredPackageReferences(before, older)).toEqual({
      text: csproj(OTHER),
      changed: true,
      changes: [{ id: 'com.IvanMurzak.McpPlugin.Rql', action: 'removed', version: '9.0.0' }],
    });
    expect(removeRetiredPackageReferences(before).changed).toBe(false);
    expect(removeRetiredPackageReferences(before, [{ id: 'Other', version: '1.0.0' }]).changed).toBe(false);
  });

  it('keeps what the installed (older) addon needs', () => {
    const before = csproj(`<PackageReference Include="${RETIRED}" Version="5.7.0" />`);
    expect(removeRetiredPackageReferences(before, [{ id: RETIRED, version: '5.7.0' }]).changed).toBe(false);
  });
});

describe('installPlugin — retired packages', () => {
  let tmp: string;
  let source: string;
  let csprojFile: string;

  beforeEach(() => {
    tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'gmcp-retired-'));
    const project = path.join(tmp, 'game');
    fs.mkdirSync(project);
    fs.writeFileSync(path.join(project, 'project.godot'), 'config_version=5\n\n[application]\n\nconfig/name="Game"\n');
    csprojFile = path.join(project, 'Game.csproj');
    source = path.join(tmp, 'checkout', 'addons', 'godot_mcp');
    fs.mkdirSync(source, { recursive: true });
    fs.writeFileSync(path.join(source, 'plugin.cfg'), '[plugin]\nname="godot_mcp"\nversion="9.9.9"\n');
  });
  afterEach(() => fs.rmSync(tmp, { recursive: true, force: true }));

  const install = async (nugetDeps?: { id: string; version: string }[]) => {
    if (nugetDeps) fs.writeFileSync(path.join(source, 'nuget-deps.json'), JSON.stringify({ schemaVersion: 1, packageReferences: nugetDeps }));
    const result = await installPlugin({ godotProjectPath: path.dirname(csprojFile), source });
    if (result.kind === 'failure') throw result.error;
    return result;
  };

  // What install-plugin 0.44.0 wrote.
  const before0440 = (...extra: string[]): string =>
    csproj(
      `<PackageReference Include="${RETIRED}" Version="5.7.0" />`,
      '<PackageReference Include="com.IvanMurzak.McpPlugin" Version="8.26.1" />',
      '<PackageReference Include="com.IvanMurzak.Rql" Version="0.5.0" />',
      ...extra,
    );

  it('an update of a 0.44.0 project takes it out, adds McpPlugin.Rql and says so', async () => {
    fs.writeFileSync(csprojFile, before0440());
    const result = await install();
    const text = fs.readFileSync(csprojFile, 'utf-8');
    expect(text).not.toContain(RETIRED);
    for (const ref of ADDON_PACKAGE_REFERENCES) expect(text).toContain(`Include="${ref.id}" Version="${ref.version}"`);
    // What it adds lines up with what is there.
    expect(text).toContain('\n    <PackageReference Include="com.IvanMurzak.McpPlugin.Rql"');
    expect(text).not.toMatch(/^<\/ItemGroup>/m);
    expect(result.csproj.changed).toBe(true);
    expect(result.csproj.packages).toContainEqual({ id: RETIRED, action: 'removed', version: '5.7.0' });
    expect(result.warnings.filter((w) => w.includes(RETIRED))).toEqual([
      `Removed ${RETIRED} 5.7.0 from Game.csproj: its types are part of com.IvanMurzak.McpPlugin now (same namespaces; converters are an exception: https://github.com/IvanMurzak/Godot-MCP/blob/main/docs/migration-reflectornet.md).`,
    ]);
    const again = await install();
    expect(again.csproj.changed).toBe(false);
    expect(again.csproj.packages.map((p) => p.action)).not.toContain('removed');
  });

  it('a csproj that cannot be written stops the install before the addon is replaced', async () => {
    fs.writeFileSync(csprojFile, before0440());
    fs.chmodSync(csprojFile, 0o444);
    const result = await installPlugin({ godotProjectPath: path.dirname(csprojFile), source });
    fs.chmodSync(csprojFile, 0o644);
    expect(result.kind).toBe('failure');
    expect(fs.existsSync(path.join(path.dirname(csprojFile), 'addons'))).toBe(false);
  });

  it('names the pinned extensions that can bring it back, not the floating ones', async () => {
    fs.writeFileSync(
      csprojFile,
      before0440(
        '<PackageReference Include="com.IvanMurzak.Godot.MCP.Animation" Version="1.1.2" />',
        '<PackageReference Include="com.IvanMurzak.Godot.MCP.CSG" Version="*" />',
      ),
    );
    const warning = (await install()).warnings.find((w) => w.includes('CS0433'));
    expect(warning).toContain('com.IvanMurzak.Godot.MCP.Animation 1.1.2');
    expect(warning).not.toContain('com.IvanMurzak.Godot.MCP.CSG');
  });

  it('names a pinned extension also when the project took the package only through it', async () => {
    fs.writeFileSync(csprojFile, csproj('<PackageReference Include="com.IvanMurzak.Godot.MCP.Animation" Version="1.1.2" />'));
    expect((await install()).warnings.filter((w) => w.includes('CS0433'))).toHaveLength(1);
    expect((await install()).warnings.filter((w) => w.includes('CS0433'))).toEqual([]);
  });

  it('back to an older addon: McpPlugin.Rql goes, and is named', async () => {
    fs.writeFileSync(csprojFile, csproj(OTHER));
    await install();
    const older = [{ id: RETIRED, version: '5.7.0' }, { id: 'com.IvanMurzak.McpPlugin', version: '8.26.1' }];
    const result = await install(older);
    const text = fs.readFileSync(csprojFile, 'utf-8');
    expect(text).not.toContain('McpPlugin.Rql');
    expect(text).toContain(RETIRED);
    expect(result.warnings.filter((w) => w.startsWith('Removed'))).toEqual([
      `Removed com.IvanMurzak.McpPlugin.Rql ${ADDON_PACKAGE_REFERENCES[1].version} from Game.csproj: the installed addon is older than it and cannot be restored with it.`,
    ]);
  });

  it('two references: each named, the hint once, no gap for a missing version', async () => {
    fs.writeFileSync(csprojFile, before0440(`<PackageReference Include="${RETIRED}" />`, '<PackageReference Include="com.IvanMurzak.Godot.MCP.Animation" Version="1.1.2" />'));
    const warnings = (await install()).warnings;
    expect(warnings.filter((w) => w.startsWith('Removed')).map((w) => w.split(':')[0])).toEqual([
      `Removed ${RETIRED} 5.7.0 from Game.csproj`,
      `Removed ${RETIRED} from Game.csproj`,
    ]);
    expect(warnings.filter((w) => w.includes('CS0433'))).toHaveLength(1);
  });

  it('an older addon keeps the package it needs', async () => {
    fs.writeFileSync(csprojFile, before0440());
    const result = await install([
      { id: RETIRED, version: '5.6.1' },
      { id: 'com.IvanMurzak.McpPlugin', version: '8.25.0' },
    ]);
    expect(fs.readFileSync(csprojFile, 'utf-8')).toContain(`<PackageReference Include="${RETIRED}" Version="5.6.1" />`);
    expect(result.warnings.filter((w) => w.includes('Removed'))).toEqual([]);
  });

  it('a csproj whose only package was the retired one still gets the addon packages', async () => {
    fs.writeFileSync(csprojFile, csproj(`<PackageReference Include="${RETIRED}" Version="5.7.0" />`));
    await install();
    const text = fs.readFileSync(csprojFile, 'utf-8');
    expect(text).not.toContain(RETIRED);
    for (const ref of ADDON_PACKAGE_REFERENCES) expect(text).toContain(`Include="${ref.id}"`);
  });
});

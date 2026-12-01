import { describe, it, expect, afterEach } from 'vitest';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { execFileSync } from 'child_process';
import { fileURLToPath } from 'url';
import { ADDON_PACKAGE_REFERENCES, CODE_EXEC_IN_GAME_CONDITION, EDITOR_ONLY_CONDITION } from '../src/utils/addon-deps.js';
import { parseAddonNugetDeps, parseCsprojPackageReferences } from '../src/utils/addon-nuget-deps.js';

const REPO_ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const GENERATOR = path.join(REPO_ROOT, 'scripts', 'write-nuget-deps.mjs');

describe('parseAddonNugetDeps', () => {
  it('reads the packageReferences list in order', () => {
    const text = JSON.stringify({
      schemaVersion: 1,
      packageReferences: [
        { id: 'com.IvanMurzak.McpPlugin.Rql', version: '5.4.1' },
        { id: 'com.IvanMurzak.McpPlugin', version: '8.7.0-rc.1' },
      ],
    });
    expect(parseAddonNugetDeps(text)).toEqual([
      { id: 'com.IvanMurzak.McpPlugin.Rql', version: '5.4.1' },
      { id: 'com.IvanMurzak.McpPlugin', version: '8.7.0-rc.1' },
    ]);
  });

  it('reads editorOnly: true and ignores any other editorOnly value (older manifests have none)', () => {
    const text = JSON.stringify({
      packageReferences: [
        { id: 'com.IvanMurzak.CodeExec', version: '0.2.1', editorOnly: true },
        { id: 'com.IvanMurzak.Rql', version: '0.1.1', editorOnly: 'yes' },
      ],
    });
    expect(parseAddonNugetDeps(text)).toEqual([
      { id: 'com.IvanMurzak.CodeExec', version: '0.2.1', editorOnly: true },
      { id: 'com.IvanMurzak.Rql', version: '0.1.1' },
    ]);
  });

  it('reads inGameOptIn: true only together with editorOnly', () => {
    const text = JSON.stringify({
      packageReferences: [
        { id: 'com.IvanMurzak.CodeExec', version: '0.2.1', editorOnly: true, inGameOptIn: true },
        { id: 'Microsoft.CodeAnalysis.CSharp', version: '4.12.0', inGameOptIn: true },
        { id: 'com.IvanMurzak.CodeExec.Roslyn', version: '0.2.1', editorOnly: true, inGameOptIn: 'yes' },
      ],
    });
    expect(parseAddonNugetDeps(text)).toEqual([
      { id: 'com.IvanMurzak.CodeExec', version: '0.2.1', editorOnly: true, inGameOptIn: true },
      { id: 'Microsoft.CodeAnalysis.CSharp', version: '4.12.0' },
      { id: 'com.IvanMurzak.CodeExec.Roslyn', version: '0.2.1', editorOnly: true },
    ]);
  });

  it.each([
    ['not JSON', '{'],
    ['null', 'null'],
    ['missing list', '{}'],
    ['empty list', '{"packageReferences":[]}'],
    ['non-string version', '{"packageReferences":[{"id":"a","version":1}]}'],
    ['XML-breaking version', '{"packageReferences":[{"id":"a","version":"1\\" X=\\""}]}'],
    ['XML-breaking id', '{"packageReferences":[{"id":"a<b","version":"1.0.0"}]}'],
  ])('rejects %s', (_label, text) => {
    expect(() => parseAddonNugetDeps(text)).toThrow();
  });
});

describe('parseCsprojPackageReferences', () => {
  it('reads every PackageReference in either attribute order and skips version-less ones', () => {
    const csproj = `<Project>
  <ItemGroup>
    <PackageReference Include="A.B" Version="1.2.3" />
    <PackageReference Version="4.5.6" Include="C.D"></PackageReference>
    <PackageReference Include="NoVersion" />
    <PackageReference Include="E.F" Version="7.8.9" Condition="${EDITOR_ONLY_CONDITION}" />
    <PackageReference Include="G.H" Version="1.0.0" Condition="'$(TargetFramework)' == 'net8.0'" />
    <PackageReference Include="I.J" Version="2.0.0" Condition="${CODE_EXEC_IN_GAME_CONDITION}" />
  </ItemGroup>
</Project>`;
    // Only the canonical Conditions mark a package editor-only (and the in-game one in-game opt-in).
    expect(parseCsprojPackageReferences(csproj)).toEqual([
      { id: 'A.B', version: '1.2.3' },
      { id: 'C.D', version: '4.5.6' },
      { id: 'E.F', version: '7.8.9', editorOnly: true },
      { id: 'G.H', version: '1.0.0' },
      { id: 'I.J', version: '2.0.0', editorOnly: true, inGameOptIn: true },
    ]);
  });
});

describe('scripts/write-nuget-deps.mjs (release-time manifest generator)', () => {
  let out: string | undefined;
  afterEach(() => {
    if (out) fs.rmSync(path.dirname(out), { recursive: true, force: true });
    out = undefined;
  });

  it('writes a manifest the CLI reads back as exactly the Godot-MCP.csproj pins', () => {
    out = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'gmcp-nuget-deps-')), 'nuget-deps.json');
    execFileSync(process.execPath, [GENERATOR, out], { stdio: 'pipe' });

    const fromManifest = parseAddonNugetDeps(fs.readFileSync(out, 'utf-8'));
    const fromCsproj = parseCsprojPackageReferences(fs.readFileSync(path.join(REPO_ROOT, 'Godot-MCP.csproj'), 'utf-8'));
    expect(fromManifest).toEqual(fromCsproj);
    // ...and those are what the CLI's built-in fallback carries (addon-deps parity).
    expect(fromManifest).toEqual([...ADDON_PACKAGE_REFERENCES]);
  });

  it('marks exactly the Code-Exec packages inGameOptIn (RQL never ships in a game)', () => {
    out = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'gmcp-nuget-deps-')), 'nuget-deps.json');
    execFileSync(process.execPath, [GENERATOR, out], { stdio: 'pipe' });

    const raw = JSON.parse(fs.readFileSync(out, 'utf-8')) as { packageReferences: { id: string; inGameOptIn?: boolean }[] };
    expect(raw.packageReferences.filter((r) => r.inGameOptIn).map((r) => r.id)).toEqual([
      'com.IvanMurzak.CodeExec',
      'com.IvanMurzak.CodeExec.Roslyn',
      'Microsoft.CodeAnalysis.CSharp',
    ]);
  });
});

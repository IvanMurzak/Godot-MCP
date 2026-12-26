import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { EventEmitter } from 'events';
import { assemblyNameWarning, godotAssemblyName } from '../src/lib/assembly-name.js';
import { buildProject } from '../src/lib/build.js';
import { installPlugin } from '../src/lib/install-plugin.js';
import { openProject } from '../src/lib/open.js';
import { readAssemblyName } from '../src/utils/csproj-deps.js';
import { parseGodotString, readProjectSettings } from '../src/utils/project-godot.js';

const godot = (assemblyLine: string, name = 'config/name="MyGame"') =>
  `config_version=5\n\n[application]\n\n${name}\n\n[dotnet]\n\n${assemblyLine}\n`;
const csproj = (properties = '', rest = '') =>
  `<Project Sdk="Godot.NET.Sdk/4.3.0">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n${properties}  </PropertyGroup>\n${rest}</Project>\n`;

describe('readProjectSettings', () => {
  it('names settings by section, with their line, also with CRLF and a BOM', () => {
    const text = '\uFEFF; comment = x\nconfig_version=5\n[application]\nconfig/name="A"\n[dotnet]\n\nproject/assembly_name = "B" ; note\n';
    for (const body of [text, text.replace(/\n/g, '\r\n')]) {
      const settings = readProjectSettings(body);
      expect(settings.get('config_version')).toEqual({ raw: '5', line: 2 });
      expect(settings.get('dotnet/project/assembly_name')).toEqual({ raw: '"B"', line: 7 });
    }
  });

  it('does not read settings or sections inside multi-line values, and the last duplicate wins', () => {
    const settings = readProjectSettings(
      '[application]\nconfig/description="text\n[dotnet]\nproject/assembly_name=\\"No\\"\n"\ninput={\n"a": [1,\n2]\n}\n[dotnet]\nproject/assembly_name="One"\nproject/assembly_name="Two"\n',
    );
    expect([...settings.keys()]).toEqual(['application/config/description', 'application/input', 'dotnet/project/assembly_name']);
    expect(settings.get('dotnet/project/assembly_name')).toEqual({ raw: '"Two"', line: 12 });
  });
});

describe('parseGodotString', () => {
  it.each([
    ['"My Game"', 'My Game'],
    ['&"MyGame"', 'MyGame'],
    ['"a \\"b\\" \\\\ \\u0047"', 'a "b" \\ G'],
    ['MyGame', null],
    ['"a" + "b"', null],
  ])('%s', (raw, expected) => expect(parseGodotString(raw)).toBe(expected));
});

// Godot's rule is get_csharp_project_name (modules/mono/utils/path_utils.cpp); tried with the 4.3 .NET editor.
describe('godotAssemblyName', () => {
  it('takes project/assembly_name as it is', () => {
    expect(godotAssemblyName(godot('project/assembly_name="My Game"'))).toEqual({ name: 'My Game', line: 9 });
    expect(godotAssemblyName(godot('project/assembly_name=" MyGame"'))?.name).toBe(' MyGame');
  });

  it('falls back to the cleaned project name when it is missing or empty', () => {
    expect(godotAssemblyName(godot(''))).toEqual({ name: 'MyGame', derived: true });
    expect(godotAssemblyName(godot('project/assembly_name=null'))?.name).toBe('MyGame');
    expect(godotAssemblyName(godot('project/assembly_name=""', 'config/name="  My: Game / 2 "'))).toEqual({ name: 'My- Game - 2', line: 9, derived: true });
    expect(godotAssemblyName('config_version=5\n')).toEqual({ name: 'UnnamedProject', derived: true });
    expect(godotAssemblyName(godot('project/assembly_name="GodotSharp"'))?.name).toBe('GodotSharp_');
  });

  it('is unknown with a feature override or a value that is not a string', () => {
    expect(godotAssemblyName(godot('project/assembly_name="A"\nproject/assembly_name.linux="B"'))).toBeNull();
    expect(godotAssemblyName(godot('project/assembly_name=MyGame'))).toBeNull();
  });
});

// Checked with `dotnet msbuild -getProperty:AssemblyName`.
describe('readAssemblyName', () => {
  it.each([
    ['no AssemblyName', csproj(), { name: 'File' }],
    ['an empty one', csproj('<AssemblyName></AssemblyName>'), { name: 'File' }],
    ['a self-closing one', csproj('<AssemblyName />'), { name: 'File' }],
    ['a whitespace-only one', csproj('<AssemblyName>\n  </AssemblyName>'), { name: 'File' }],
    ['a literal', csproj('<AssemblyName>My Game</AssemblyName>'), { name: 'My Game', line: 4 }],
    ['the last of two', csproj('<AssemblyName>A</AssemblyName>\n<AssemblyName>B</AssemblyName>'), { name: 'B', line: 5 }],
    ['another letter case', csproj('<assemblyname>A</assemblyname>'), { name: 'A', line: 4 }],
    ['XML entities', csproj('<AssemblyName>A &amp; B&#39;s &#x416;</AssemblyName>'), { name: "A & B's Ж", line: 4 }],
    ['$(MSBuildProjectName)', csproj('<AssemblyName>$(MSBuildProjectName)</AssemblyName>'), { name: 'File', line: 4 }],
    ['a commented one', csproj('<!-- <AssemblyName>Old</AssemblyName> -->'), { name: 'File' }],
    ['item metadata of that name', csproj('', '<ItemGroup><X Include="a"><AssemblyName>Z</AssemblyName></X></ItemGroup>'), { name: 'File' }],
    ['an XML declaration and CRLF', `<?xml version="1.0"?>\r\n${csproj('<AssemblyName>A</AssemblyName>').replace(/\n/g, '\r\n')}`, { name: 'A', line: 5 }],
  ])('reads %s', (_, text, expected) => expect(readAssemblyName(text, 'File')).toEqual(expected));

  it.each([
    ['a property', csproj('<AssemblyName>$(Company).Game</AssemblyName>')],
    ['an MSBuild escape', csproj('<AssemblyName>A%20B</AssemblyName>')],
    ['a condition on it', csproj(`<AssemblyName Condition="'$(X)' > '1'">A</AssemblyName>`)],
    ['a condition on its group', csproj('', '<PropertyGroup Condition="true"><AssemblyName>A</AssemblyName></PropertyGroup>')],
    ['a Choose', csproj('', '<Choose><When Condition="true"><PropertyGroup><AssemblyName>A</AssemblyName></PropertyGroup></When></Choose>')],
    ['CDATA', csproj('<AssemblyName><![CDATA[A]]></AssemblyName>')],
    ['a comment inside', csproj('<AssemblyName>A<!-- c -->B</AssemblyName>')],
    ['a TargetName', csproj('<TargetName>A</TargetName>')],
    ['an Import', csproj('', '<Import Project="common.props" />')],
    ['no project', ''],
  ])('does not guess with %s', (_, text) => expect(readAssemblyName(text, 'File')).toBeNull());
});

describe('the assembly name warning', () => {
  let dir: string;
  const write = (file: string, text: string): string => {
    fs.writeFileSync(path.join(dir, file), text);
    return path.join(dir, file);
  };
  beforeEach(() => {
    dir = fs.mkdtempSync(path.join(os.tmpdir(), "gmcp it's a Игра "));
  });
  afterEach(() => fs.rmSync(dir, { recursive: true, force: true }));

  it('names both names, the file, and the line to change', () => {
    const file = write('project.godot', godot('project/assembly_name="My Game"'));
    const warning = assemblyNameWarning(dir, write('MyGame.csproj', csproj()));
    expect(warning).toContain('sets the C# assembly name "My Game", but MyGame.csproj builds "MyGame"');
    expect(warning).toContain(`in ${file}, change line 9 to project/assembly_name="MyGame"`);
    write('project.godot', godot('project/assembly_name="MyGame"'));
    expect(assemblyNameWarning(dir, path.join(dir, 'MyGame.csproj'))).toBeNull();
  });

  it('says which line to add when Godot derives the name', () => {
    const file = write('project.godot', godot('', 'config/name="My Game"'));
    const warning = assemblyNameWarning(dir, write('MyGame.csproj', csproj()));
    expect(warning).toContain('sets no project/assembly_name, so Godot takes "My Game" from the project name');
    expect(warning).toContain(`in ${file}, add project/assembly_name="MyGame" to the [dotnet] section`);
  });

  it('points at <AssemblyName> when project.godot and the csproj file agree', () => {
    write('project.godot', godot('project/assembly_name="A & B"'));
    const file = write('A & B.csproj', csproj('<AssemblyName>Other</AssemblyName>\n'));
    expect(assemblyNameWarning(dir, file)).toContain(`in ${file}, change line 4 to <AssemblyName>A &amp; B</AssemblyName>`);
  });

  it('makes all three names equal: Godot builds `<assembly name>.csproj`', () => {
    const file = write('project.godot', godot('project/assembly_name="Baz"'));
    const project = write('Foo.csproj', csproj('<AssemblyName>Bar</AssemblyName>'));
    const warning = assemblyNameWarning(dir, project);
    expect(warning).toContain('Foo.csproj builds "Bar"');
    expect(warning).toContain(`in ${file}, change line 9 to project/assembly_name="Foo"`);
    expect(warning).toContain(`in ${project}, change line 4 to <AssemblyName>Foo</AssemblyName>`);
  });

  it('says an empty setting is not the source of the name, and still names its line', () => {
    write('project.godot', godot('project/assembly_name=""', 'config/name="My Game"'));
    const warning = assemblyNameWarning(dir, write('MyGame.csproj', csproj()));
    expect(warning).toContain('takes "My Game" from the project name');
    expect(warning).toMatch(/change line \d+ to project\/assembly_name="MyGame"/);
  });

  it('does not advise a name Godot keeps for itself', () => {
    write('project.godot', godot('project/assembly_name="GodotSharp"'));
    expect(assemblyNameWarning(dir, write('GodotSharp.csproj', csproj()))).toContain('rename GodotSharp.csproj');
  });

  it('is silent when <csproj>.user may name the assembly', () => {
    write('project.godot', godot('project/assembly_name="X"'));
    write('MyGame.csproj.user', '<Project><PropertyGroup><AssemblyName>X</AssemblyName></PropertyGroup></Project>');
    expect(assemblyNameWarning(dir, write('MyGame.csproj', csproj()))).toBeNull();
  });

  it('is silent when another root csproj builds the expected name', () => {
    write('project.godot', godot('project/assembly_name="MyGame"'));
    write('MyGame.csproj', csproj());
    expect(assemblyNameWarning(dir, write('MyGame.Tests.csproj', csproj()))).toBeNull();
    fs.rmSync(path.join(dir, 'MyGame.csproj'));
    write('Tools.csproj', csproj());
    expect(assemblyNameWarning(dir, path.join(dir, 'MyGame.Tests.csproj'))).toMatch(/MyGame\.Tests\.csproj builds "MyGame\.Tests", Tools\.csproj builds "Tools".*assembly_name="<name>"/);
  });

  it('is silent when Directory.Build.props of a parent folder may name the assembly', () => {
    write('Directory.Build.props', '<Project><PropertyGroup><AssemblyName>X</AssemblyName></PropertyGroup></Project>');
    const project = path.join(dir, 'game');
    fs.mkdirSync(project);
    write('game/project.godot', godot('project/assembly_name="X"'));
    const file = write('game/MyGame.csproj', csproj());
    expect(assemblyNameWarning(project, file)).toBeNull();
    write('game/Directory.Build.props', '<Project />'); // the nearest one is the only one MSBuild imports
    expect(assemblyNameWarning(project, file)).toContain('"X"');
  });

  it('ignores the letter case only where the file system does', () => {
    write('project.godot', godot('project/assembly_name="mygame"'));
    const file = write('MyGame.csproj', csproj());
    expect(assemblyNameWarning(dir, file, 'linux')).toContain('"mygame"');
    expect(assemblyNameWarning(dir, file, 'win32')).toBeNull();
    expect(assemblyNameWarning(dir, file, 'darwin')).toBeNull();
  });

  const spawnImpl = (() => {
    const child = Object.assign(new EventEmitter(), { stdout: new EventEmitter(), stderr: new EventEmitter() });
    setImmediate(() => child.emit('close', 0));
    return child;
  }) as unknown as typeof import('child_process').spawn;

  it('is a warning of installPlugin (which edits neither name), buildProject and openProject', async () => {
    const source = path.join(dir, 'source', 'addons', 'godot_mcp');
    fs.mkdirSync(source, { recursive: true });
    fs.writeFileSync(path.join(source, 'plugin.cfg'), '[plugin]\n');
    // [editor_plugins] is written before the warning: the line must be right in the file the user opens.
    write('project.godot', `config_version=5\n\n[editor_plugins]\n\n[dotnet]\n\nproject/assembly_name="My Game"\n`);
    write('MyGame.csproj', csproj());

    const installed = await installPlugin({ godotProjectPath: dir, source });
    const text = fs.readFileSync(path.join(dir, 'project.godot'), 'utf-8');
    expect(text).toContain('project/assembly_name="My Game"');
    const line = text.split('\n').findIndex((l) => l.startsWith('project/assembly_name')) + 1;
    const expected = expect.stringContaining(`change line ${line} to project/assembly_name="MyGame"`);
    expect(installed).toMatchObject({ kind: 'success', warnings: expect.arrayContaining([expected]) });

    expect(await buildProject({ projectPath: dir, spawnImpl })).toMatchObject({ kind: 'success', warnings: [expected] });
    const opened = await openProject({ projectPath: dir, editorPath: process.execPath, noConnect: true, buildSpawnImpl: spawnImpl, spawnImpl: () => 4242 });
    expect(opened).toMatchObject({ kind: 'success', warnings: [expected] });
  });
});

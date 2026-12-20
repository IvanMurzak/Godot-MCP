import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { spawn } from 'child_process';
import { godotProcessKind } from '../src/utils/godot-process.js';

const EXE = '/opt/godot/Godot_v4.5-stable_linux.x86_64';

const isGodotEditor = (commandLine: string) => godotProcessKind(commandLine) === 'editor';

describe('godotProcessKind', () => {
  it('only -e / --editor is an editor; the game and the one an editor plays are not', () => {
    expect(isGodotEditor(`${EXE} --editor --path /p`)).toBe(true);
    expect(isGodotEditor(`${EXE} --path /p -e`)).toBe(true);
    expect(isGodotEditor(`${EXE} --headless --editor --path /p`)).toBe(true);
    expect(isGodotEditor(`${EXE} --path /p`)).toBe(false);
    expect(isGodotEditor(`${EXE} --path /p --remote-debug tcp://127.0.0.1:6007 --editor-pid 4120 --position 1,2`)).toBe(false);
    expect(isGodotEditor(`${EXE} --headless --path /p --import`)).toBe(false);
    expect(isGodotEditor('"C:\\Godot.exe" "--editor" "--path" "D:\\p"')).toBe(true);
    // A path that only looks like an option, and an `-e` inside the program's own path.
    expect(isGodotEditor('"D:\\Tools -e x\\Godot.exe" --path "D:\\My --editor game"')).toBe(false);
  });

  it('a windowless game is a game; an import, an export, a build or a script is a run', () => {
    expect(godotProcessKind(`${EXE} --headless --path /p`)).toBe('game');
    for (const job of ['--import', '--export-release Linux out', '--build-solutions --quit', '-s res://t.gd', '--script res://t.gd']) expect(godotProcessKind(`${EXE} --headless --path /p ${job}`)).toBe('run');
  });

  it('a windowless run that ends by itself is no open editor, even with --editor', () => {
    for (const job of ['--editor --quit', '--editor --quit-after 100', '-e --import', '--editor --export-release Linux out', '--editor --script res://t.gd']) {
      expect([job, godotProcessKind(`${EXE} --headless --path /p ${job}`)]).toEqual([job, 'run']);
    }
    expect(godotProcessKind(`${EXE} --headless --quit /p/project.godot`)).toBe('run');
    // With a window a person sees an editor.
    expect(godotProcessKind(`${EXE} --editor --path /p --quit-after 100`)).toBe('editor');
    expect(godotProcessKind(`${EXE} --headless --editor --path /p`)).toBe('editor');
    expect(godotProcessKind(`${EXE} --headless --editor --path /p -- --quit`)).toBe('editor');
  });

  it('a relative project.godot opens the editor too', () => {
    for (const file of ['project.godot', './project.godot', 'games/plat/project.godot']) expect([file, godotProcessKind(`${EXE} ${file}`)]).toEqual([file, 'editor']);
    expect(godotProcessKind('"C:\\Godot.exe" "project.godot"')).toBe('editor');
    expect(godotProcessKind(`${EXE} -- project.godot`)).toBe('game');
    expect(godotProcessKind(`${EXE} project.godot.bak`)).toBe('game');
    expect(godotProcessKind(`${EXE} --headless --import project.godot`)).toBe('run');
  });

  it("the game's own arguments are not Godot's options", () => {
    expect(godotProcessKind(`${EXE} --path /p -- -e`)).toBe('game');
    expect(godotProcessKind(`${EXE} --path /p ++ --import`)).toBe('game');
    expect(godotProcessKind('"C:\\Godot.exe" "--path" "D:\\p" "--" "-e"')).toBe('game');
    expect(godotProcessKind('"C:\\Godot.exe" --path "D:\\Game -- old" -e')).toBe('editor');
  });

  it('a project.godot argument opens the editor, unless the run says otherwise', () => {
    expect(godotProcessKind(`${EXE} /p/project.godot`)).toBe('editor');
    expect(godotProcessKind(`${EXE} --headless --import /p/project.godot`)).toBe('run');
  });
});

describe('findGodotProcess', () => {
  afterEach(() => { vi.doUnmock('child_process'); vi.doUnmock('os'); vi.resetModules(); });

  async function finder(rows: string[], platform = 'linux') {
    vi.resetModules();
    vi.doMock('os', async (original) => ({ ...(await original<typeof import('os')>()), platform: () => platform }));
    vi.doMock('child_process', () => ({ execFileSync: vi.fn(() => `${rows.join('\n')}\n`), execSync: vi.fn(() => `${rows.join('\n')}\n`) }));
    return (await import('../src/utils/godot-process.js')).findGodotProcess;
  }

  it('game only, editor only, both, and a headless editor a window does not join', async () => {
    const game = `10 ${EXE} --path /games/plat`, editor = `11 ${EXE} --editor --path /games/plat`, headless = `12 ${EXE} --headless --editor --path /games/plat`;
    expect((await finder([game]))('/games/plat')).toBeNull();
    expect((await finder([editor]))('/games/plat')?.pid).toBe(11);
    expect((await finder([game, editor]))('/games/plat')?.pid).toBe(11);
    const find = await finder([headless, game]);
    expect(find('/games/plat')).toMatchObject({ pid: 12, headless: true });
    expect(find('/games/plat', { windowed: true })).toBeNull();
    expect((await finder([headless, editor]))('/games/plat', { windowed: true })?.pid).toBe(11);
    // The editor a person sees is the one close and status mean, whatever the list's order.
    expect((await finder([headless, editor]))('/games/plat')?.pid).toBe(11);
  });

  it.skipIf(process.platform !== 'linux')('an editor started inside its project is found by its working folder', async () => {
    const dir = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'godot-cwd-')));
    fs.copyFileSync('/bin/bash', path.join(dir, 'Godot_v4')); fs.chmodSync(path.join(dir, 'Godot_v4'), 0o755);
    const child = spawn(path.join(dir, 'Godot_v4'), ['-c', 'read'], { cwd: dir, stdio: ['pipe', 'ignore', 'ignore'] });
    const other = spawn(process.execPath, ['-e', 'setTimeout(() => {}, 60000)'], { cwd: dir, stdio: 'ignore' });
    try {
      for (const args of ['project.godot', '--rendering-driver opengl3 games/plat/project.godot', '-e']) expect((await finder([`${child.pid} ${EXE} ${args}`]))(dir)?.pid).toBe(child.pid);
      expect((await finder([`${child.pid} ${EXE}`]))(dir)).toBeNull();
      // Another program that names Godot or the project's file.
      for (const line of ['vim project.godot', `/bin/sh /usr/bin/xvfb-run -a ${EXE} -e`, `vim ${dir}/project.godot`]) expect([line, (await finder([`${other.pid} ${line}`]))(dir)]).toEqual([line, null]);
    } finally { child.kill('SIGKILL'); other.kill('SIGKILL'); fs.rmSync(dir, { recursive: true, force: true }); }
  });

  it('an import or an export is no editor, but a command that must not work beside it finds it', async () => {
    const game = `10 ${EXE} --path /games/plat`, importing = `13 ${EXE} --headless --path /games/plat --import`;
    const find = await finder([game, importing]);
    expect(find('/games/plat')).toBeNull();
    expect(find('/games/plat', { runs: true })?.pid).toBe(13);
    expect((await finder([game]))('/games/plat', { runs: true })).toBeNull();
  });

  it('Windows: a command line with every argument quoted names its project', async () => {
    const project = path.resolve('D:\\p');
    const find = await finder(['21|||"C:\\Godot.exe" "--editor" "--path" "D:\\p"', '22|||"C:\\Godot.exe" --path D:\\q -e'], 'win32');
    expect(find('D:\\p')).toMatchObject({ pid: 21, projectPath: project });
    expect(find('D:\\q')?.pid).toBe(22);
  });

  it('Windows: the rows a real Godot 4.5.1 gives (PowerShell 5.1), read in a console of its own', async () => {
    const exe = '"C:\\Godot\\Godot_v4.5.1-stable_mono_win64.exe"', cyrillic = 'C:\\Temp\\Игра -game test', odd = 'C:\\Temp\\My -batchmode -quit game';
    const kindOf = async (row: string, project: string) => (await finder([`1|||${row}`], 'win32'))(project)?.kind;
    expect(await kindOf(`${exe} "--editor" "--path" "${cyrillic}"`, cyrillic)).toBe('editor');
    expect(await kindOf(`${exe} "--editor" "--path" "${odd}"`, odd)).toBe('editor');
    expect(godotProcessKind(`${exe} "${cyrillic}\\project.godot"`)).toBe('editor');
    expect(await kindOf(`${exe} --path "${cyrillic}" -- -e`, cyrillic)).toBeUndefined();
    expect(await kindOf(`${exe} --headless --path "${odd}"`, odd)).toBeUndefined();
    const { execFileSync } = await import('child_process');
    // Otherwise the user's own console stays on code page 65001.
    expect(vi.mocked(execFileSync).mock.calls[0]![2]).toMatchObject({ windowsHide: true });
  });

  it('ps prints no quotes: a folder with spaces, also one whose words look like options', async () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'godot process '));
    try {
      const game = path.join(root, 'My Game'), odd = path.join(root, 'My -e -- game');
      for (const dir of [game, odd]) { fs.mkdirSync(dir); fs.writeFileSync(path.join(dir, 'project.godot'), ''); }
      const find = await finder([`31 ${EXE} --editor --path ${game}`, `32 ${EXE} --path ${odd} res://main.tscn`]);
      expect(find(game)?.pid).toBe(31);
      expect(find(odd)).toBeNull();
      expect((await finder([`33 ${EXE} --path ${game} res://main.tscn -e`]))(game)?.pid).toBe(33);
      expect((await finder([`34 ${EXE} --path ${odd} -e`]))(odd)?.pid).toBe(34);
      expect((await finder([`35 ${EXE} ${path.join(game, 'project.godot')}`]))(game)?.pid).toBe(35);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  });

  it('a dedicated server does not hold the project, and an editor is named before a run', async () => {
    const server = `41 ${EXE} --headless --path /games/plat`, importing = `42 ${EXE} --headless --path /games/plat --import`, editor = `43 ${EXE} --headless --editor --path /games/plat`;
    expect((await finder([server]))('/games/plat', { runs: true })).toBeNull();
    expect((await finder([importing, editor]))('/games/plat', { runs: true })?.pid).toBe(43);
  });

  it("ps runs in the user's locale when it is UTF-8, in ours otherwise", async () => {
    const env = async (locale: Record<string, string>) => {
      for (const name of ['LC_ALL', 'LC_CTYPE', 'LANG']) vi.stubEnv(name, locale[name] ?? '');
      (await finder([]))('/p');
      const { execSync } = await import('child_process');
      return (vi.mocked(execSync).mock.calls[0]![1] as { env: NodeJS.ProcessEnv }).env.LC_ALL;
    };
    try {
      expect(await env({ LANG: 'de_DE.UTF-8' })).toBe('');
      expect(await env({ LANG: 'C' })).toBe('C.UTF-8');
      expect(await env({ LC_ALL: 'C', LANG: 'de_DE.UTF-8' })).toBe('C.UTF-8');
    } finally {
      vi.unstubAllEnvs();
    }
  });
});

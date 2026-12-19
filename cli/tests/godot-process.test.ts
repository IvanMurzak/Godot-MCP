import { afterEach, describe, expect, it, vi } from 'vitest';
import { isGodotEditor } from '../src/utils/godot-process.js';

const EXE = '/opt/godot/Godot_v4.5-stable_linux.x86_64';

describe('isGodotEditor', () => {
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
});

describe('findGodotProcess', () => {
  afterEach(() => { vi.doUnmock('child_process'); vi.doUnmock('os'); vi.resetModules(); });

  async function finder(rows: string[]) {
    vi.resetModules();
    vi.doMock('os', async (original) => ({ ...(await original<typeof import('os')>()), platform: () => 'linux' }));
    vi.doMock('child_process', () => ({ execFileSync: vi.fn(), execSync: vi.fn(() => `${rows.join('\n')}\n`) }));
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

  it('an import or an export is no editor, but a command that must not work beside it finds it', async () => {
    const game = `10 ${EXE} --path /games/plat`, importing = `13 ${EXE} --headless --path /games/plat --import`;
    const find = await finder([game, importing]);
    expect(find('/games/plat')).toBeNull();
    expect(find('/games/plat', { runs: true })?.pid).toBe(13);
    expect((await finder([game]))('/games/plat', { runs: true })).toBeNull();
  });
});

// What Ctrl+C, SIGTERM and a closed terminal do while a command renews the ai-game.dev sign-in.
import { MachineCredentialStore } from '@baizor/gamedev-cli-core';
import * as fs from 'fs';
import * as path from 'path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CloudSignIn } from '../src/utils/cloud-sign-in.js';
import { CLI_PATH } from './helpers/cli.js';
import { cursorOf, ptyUnavailable, runInPty } from './helpers/pty.js';
import { signInCommands, until } from './helpers/sign-in-commands.js';
import { FRESH, World } from './helpers/token-servers.js';

let w: World;
beforeEach(async () => { w = await World.create(); });
afterEach(() => w.stop());

const COMMANDS = signInCommands(() => w);
const status = () => ['status', w.dir, '--format', 'json'];
const saved = () => w.store.read()?.refreshToken;
const locked = () => fs.readdirSync(w.store.baseDirectory).includes('credentials.lock');
const pause = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

describe.skipIf(process.platform === 'win32')('a signal while a renewal is unfinished', () => {
  it.each(COMMANDS)('%s: SIGTERM waits until it is saved, then ends the command', async (_name, args) => {
    w.signIn();
    w.renewDelayMs = 1000;
    const { child, done } = w.spawn(args());
    await until(() => w.presented.length > 0);
    child.kill('SIGTERM');
    const { signal, output } = await done;
    expect(signal).toBe('SIGTERM');
    expect(output).toContain('Saving the renewed ai-game.dev sign-in');
    expect([saved(), locked()]).toEqual(['refresh-2', false]);
    expect(w.cloud.got).not.toContain(FRESH); // the call is not made again
  });

  it.each([['status', () => status()], ['run-tool', () => ['run-tool', 'ping', w.dir]]] as [string, () => string[]][])('%s: also when the expired sign-in is renewed first', async (_name, args) => {
    w.signIn(-60_000);
    w.renewDelayMs = 1000;
    const { child, done } = w.spawn(args());
    await until(() => w.presented.length > 0);
    child.kill('SIGINT');
    expect((await done).signal).toBe('SIGINT');
    expect([saved(), locked()]).toEqual(['refresh-2', false]);
  });

  it.each([['INT', 'status'], ['TERM', 'run-tool']])('SIG%s that arrives while the renewal is written to the disk is not lost (%s)', async (name, command) => {
    w.signIn();
    const { signal } = await w.spawn(command === 'status' ? status() : ['run-tool', 'ping', w.dir], { TEST_SIGNAL_ON_SAVE: name }).done;
    expect(signal).toBe(`SIG${name}`);
    expect([saved(), locked()]).toEqual(['refresh-2', false]);
    expect(w.cloud.got).not.toContain(FRESH);
  });

  it('SIGHUP waits too, however often it comes, and writes nothing', async () => {
    w.signIn();
    w.renewDelayMs = 1000;
    const { child, done } = w.spawn(status());
    await until(() => w.presented.length > 0);
    child.kill('SIGHUP');
    await pause(300);
    child.kill('SIGHUP');
    const { signal, output } = await done;
    expect(signal).toBe('SIGHUP');
    expect(output).not.toContain('Saving');
    expect([saved(), locked()]).toEqual(['refresh-2', false]);
  });

  it('after SIGHUP nobody is there to press again: a later SIGTERM waits too', async () => {
    w.signIn();
    w.renewDelayMs = 1500;
    const { child, done } = w.spawn(status());
    await until(() => w.presented.length > 0);
    child.kill('SIGHUP');
    await pause(300);
    child.kill('SIGTERM');
    expect((await done).signal).toBe('SIGHUP');
    expect([saved(), locked()]).toEqual(['refresh-2', false]);
  });

  it('setup-mcp: Ctrl+C waits until its renewal is saved', async () => {
    w.signIn(-60_000);
    w.renewDelayMs = 1000;
    const { child, done } = w.spawn(['setup-mcp', 'claude-code', w.dir]);
    await until(() => w.presented.length > 0);
    child.kill('SIGINT');
    const { signal, output } = await done;
    expect(signal).toBe('SIGINT');
    expect(output).toContain('Saving the renewed ai-game.dev sign-in');
    expect([saved(), locked()]).toEqual(['refresh-2', false]);
    expect(fs.existsSync(path.join(w.dir, '.mcp.json'))).toBe(false);
  });

  it('the same Ctrl+C forwarded by npx is not a second one; a later one ends the command at once', async () => {
    w.signIn();
    w.renewDelayMs = 3000;
    const { child, done } = w.spawn(status());
    await until(() => w.presented.length > 0);
    const started = Date.now();
    child.kill('SIGINT');
    await pause(15);
    child.kill('SIGINT');
    await pause(400);
    expect(child.signalCode).toBeNull();
    child.kill('SIGINT');
    expect((await done).signal).toBe('SIGINT');
    expect(Date.now() - started).toBeLessThan(2000);
    expect(saved()).toBe('refresh-1');
  });

  it('after the renewal, during the call, it acts at once', async () => {
    w.signIn();
    let calls = 0;
    w.cloud.server.prependListener('request', (req, res) => {
      if (req.headers.authorization === `Bearer ${FRESH}`) { calls++; res.end = (() => res) as typeof res.end; } // never answered
    });
    const { child, done } = w.spawn(['run-tool', 'ping', w.dir]);
    await until(() => calls > 0);
    const started = Date.now();
    child.kill('SIGINT');
    const { signal, output } = await done;
    expect(signal).toBe('SIGINT');
    expect(Date.now() - started).toBeLessThan(1000);
    expect(output).not.toContain('Saving');
  });

  const NO_PTY = ptyUnavailable();
  describe.skipIf(NO_PTY)(`in a terminal, where the spinner handles signals too${NO_PTY ? ` (skipped: ${NO_PTY})` : ''}`, () => {
    it.each([['status', 'C', 130], ['wait-for-ready', 'C', 130], ['wait-for-ready', 'T', 143], ['run-tool', 'C', 130]] as const)(
      '%s: a signal (%s) waits until the renewal is saved', async (command, key, code) => {
        w.signIn();
        w.renewDelayMs = 1200;
        const run = runInPty(['node', CLI_PATH, command, ...(command === 'run-tool' ? ['ping'] : []), w.dir], w.env);
        await until(() => w.presented.length > 0);
        run.press(key);
        const result = await run.done;
        expect(result.code).toBe(code);
        expect(result.output).toContain('Saving the renewed ai-game.dev sign-in');
        expect([saved(), locked()]).toEqual(['refresh-2', false]);
        expect(cursorOf(result.output).visibleAtEnd).toBe(true);
      });

    it.each(['status', 'wait-for-ready', 'run-tool'])('%s: closing the terminal waits until the renewal is saved', async (command) => {
      w.signIn();
      w.renewDelayMs = 1200;
      const run = runInPty(['node', CLI_PATH, command, ...(command === 'run-tool' ? ['ping'] : []), w.dir], w.env);
      await until(() => w.presented.length > 0);
      run.press('H');
      expect((await run.done).code).toBe(129);
      expect([saved(), locked()]).toEqual(['refresh-2', false]);
      expect(w.cloud.got).not.toContain(FRESH);
    });

    it('a second Ctrl+C ends it at once', async () => {
      w.signIn();
      w.renewDelayMs = 3000;
      const run = runInPty(['node', CLI_PATH, 'status', w.dir], w.env);
      await until(() => w.presented.length > 0);
      const started = Date.now();
      run.press('C');
      await pause(300);
      run.press('C');
      const result = await run.done;
      expect(result.code).toBe(130);
      expect(Date.now() - started).toBeLessThan(2000);
      expect(cursorOf(result.output).visibleAtEnd).toBe(true);
    });
  });
});

describe('in a library consumer\'s process', () => {
  it('a renewal adds no signal listener', async () => {
    const other = new MachineCredentialStore(path.join(w.home, 'library'));
    w.signIn(-60_000, w.authUrl, other);
    vi.stubEnv('AI_GAME_DEV_CREDENTIALS_DIR', other.baseDirectory);
    const count = () => ['SIGINT', 'SIGTERM', 'SIGHUP'].reduce((sum, signal) => sum + process.listenerCount(signal), 0);
    const before = count();
    let during = -1;
    const realFetch = globalThis.fetch;
    vi.stubGlobal('fetch', ((...request) => { during = count(); return realFetch(...request); }) as typeof fetch);
    try {
      expect(await new CloudSignIn(w.dir).read(w.authUrl)).toBe(FRESH);
    } finally {
      vi.unstubAllGlobals();
      vi.unstubAllEnvs();
    }
    expect([during, count()]).toEqual([before, before]);
  });
});

// How the commands renew a refused ai-game.dev sign-in, and what Ctrl+C and SIGTERM do meanwhile.
import { MachineCredentialLock, MachineCredentialStore } from '@baizor/gamedev-cli-core';
import * as fs from 'fs';
import * as path from 'path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CloudSignIn } from '../src/utils/cloud-sign-in.js';
import { CLI_PATH } from './helpers/cli.js';
import { cursorOf, ptyUnavailable, runInPty } from './helpers/pty.js';
import { FRESH, GIVEN, STALE, World } from './helpers/token-servers.js';

let w: World;
beforeEach(async () => { w = await new World().start(); });
afterEach(() => w.stop());

const status = (...args: string[]) => ['status', w.dir, '--format', 'json', ...args];
const wait = (...args: string[]) => ['wait-for-ready', w.dir, '--interval', '300', '--format', 'json', ...args];
const COMMANDS: [string, () => string[]][] = [
  ['status', () => status()],
  ['wait-for-ready', () => wait('--timeout', '8000')],
  ['run-tool', () => ['run-tool', 'ping', w.dir]],
  ['run-system-tool', () => ['run-system-tool', 'ping', w.dir]],
  ['rql', () => ['rql', 'scenes', '--path', w.dir]],
  ['exec', () => ['exec', '1 + 1', '--path', w.dir]],
  ['tools', () => ['tools', '--path', w.dir]],
];
const saved = () => w.store.read()?.refreshToken;
const locked = () => fs.readdirSync(w.store.baseDirectory).includes('credentials.lock');
const pause = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));
const until = async (condition: () => boolean) => {
  for (const end = Date.now() + 5000; !condition(); await pause(10)) if (Date.now() > end) throw new Error('it did not happen within 5 s');
};

describe('renewing a refused sign-in', () => {
  it.each(COMMANDS)('%s renews it once, saves it and goes on', async (_name, args) => {
    w.signIn();
    expect((await w.run(args())).exitCode).toBe(0);
    expect(w.got).toEqual({ cloud: [STALE, FRESH] });
    expect(w.presented).toEqual(['refresh-1']);
    expect(w.store.read()).toMatchObject({ accessToken: FRESH, refreshToken: 'refresh-2' });
  });

  it.each(COMMANDS)('%s never renews for a --token', async (name, args) => {
    w.signIn();
    await w.run([...(name === 'wait-for-ready' ? wait('--timeout', '700') : args()), '--token', GIVEN]);
    expect(w.got).toEqual({ cloud: [GIVEN] });
    expect(w.presented).toEqual([]);
  });

  it('a renewed sign-in that is refused too is renewed only once, however long the wait', async () => {
    w.signIn();
    w.cloud.accepts = undefined;
    const { exitCode, envelope } = await w.run(wait('--timeout', '2000'));
    expect(exitCode).toBe(14);
    expect(envelope!.errors![0]!.message).toContain('`godot-cli login --force`');
    expect(w.cloud.got.length).toBeGreaterThan(3);
    expect(w.presented).toEqual(['refresh-1']);
  });

  it('a renewal the server refuses: the 401 as before, and the stored sign-in is kept', async () => {
    w.signIn();
    w.renewStatus = 400;
    const { exitCode, envelope } = await w.run(status());
    expect(exitCode).toBe(6);
    expect(envelope!.errors).toMatchObject([{ code: 'NOT_AUTHENTICATED', httpStatus: 401 }]);
    expect(saved()).toBe('refresh-1');
  });

  it.each([['status', status], ['wait-for-ready', wait]] as const)('%s: a renewal slower than --timeout is still saved', async (_name, args) => {
    w.signIn();
    w.renewDelayMs = 1500;
    await w.run(args('--timeout', '500'));
    expect(w.presented).toEqual(['refresh-1']);
    expect(saved()).toBe('refresh-2');
  });

  it.each([['refused', 3_600_000], ['expired', -60_000]])('a locked store is waited for no longer than --timeout (sign-in %s)', async (_name, ttl) => {
    w.signIn(ttl);
    const lock = new MachineCredentialLock(w.store.baseDirectory);
    await lock.acquire();
    try {
      const started = Date.now();
      expect((await w.run(status('--timeout', '500'))).exitCode).toBe(6);
      expect((await w.run(wait('--timeout', '500'))).exitCode).toBe(ttl > 0 ? 14 : 6);
      expect(Date.now() - started).toBeLessThan(6000);
      expect(w.presented).toEqual([]);
    } finally {
      lock.release();
    }
  });

  it('two processes at once present the refresh token once and are both ready', async () => {
    w.signIn();
    w.renewDelayMs = 400;
    const results = await Promise.all([w.run(status()), w.run(wait('--timeout', '8000'))]);
    expect(results.map((r) => r.exitCode)).toEqual([0, 0]);
    expect(w.presented).toEqual(['refresh-1']);
  });

  it.each(COMMANDS.filter(([name]) => name !== 'wait-for-ready' && name !== 'tools'))('%s on a read-only disk: a classified refusal, no raw error', async (_name, args) => {
    for (const ttl of [3_600_000, -60_000]) {
      w.signIn(ttl);
      const { exitCode, output } = await w.run([...args(), '--verbose'], { TEST_READ_ONLY: '1' });
      expect(exitCode).toBe(6);
      expect(output).toContain('`godot-cli login --force`');
      expect(output.split('\n').filter((line) => line.includes('EROFS') && !line.includes('Cannot lock the credential store'))).toEqual([]);
    }
    expect(w.presented).toEqual([]);
  });

  it('a token in its last minute is used while the store cannot be locked', async () => {
    w.signIn(30_000);
    w.cloud.accepts = STALE;
    expect((await w.run(status(), { TEST_READ_ONLY: '1' })).exitCode).toBe(0);
  });
});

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
    const count = () => process.listenerCount('SIGINT') + process.listenerCount('SIGTERM');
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

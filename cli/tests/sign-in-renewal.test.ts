// How the commands renew a refused ai-game.dev sign-in, and how long they wait for the credential store.
import { MachineCredentialLock } from '@baizor/gamedev-cli-core';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { pathToFileURL } from 'url';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CloudSignIn } from '../src/utils/cloud-sign-in.js';
import { signInCommands } from './helpers/sign-in-commands.js';
import { FRESH, GIVEN, REMOTE, STALE, World } from './helpers/token-servers.js';

let w: World;
beforeEach(async () => { w = await World.create(); });
afterEach(() => w.stop());

const status = (...args: string[]) => ['status', w.dir, '--format', 'json', ...args];
const wait = (...args: string[]) => ['wait-for-ready', w.dir, '--interval', '300', '--format', 'json', ...args];
const COMMANDS = signInCommands(() => w);
const saved = () => w.store.read()?.refreshToken;
/** What a `login` to another server saves. */
const otherLogin = () => w.store.write({ version: 1, accessToken: 'tok-other', refreshToken: 'refresh-other', expiresAt: new Date(Date.now() + 3_600_000).toISOString(), clientId: 'godot-cli', serverTarget: REMOTE });
const pause = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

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

  it('a sign-in renewed before the first request is not renewed again', async () => {
    w.signIn(-60_000);
    w.cloud.accepts = undefined;
    // The clock runs 20 times faster: the store's own pause of 60 s between two renewals passes.
    const clock = path.join(w.home, 'clock.mjs');
    fs.writeFileSync(clock, 'const base = Date.now(), now = Date.now; Date.now = () => base + (now() - base) * 20;');
    await w.run(['wait-for-ready', w.dir, '--interval', '500', '--timeout', '90000'], { NODE_OPTIONS: `${w.env.NODE_OPTIONS} --import ${pathToFileURL(clock).href}` });
    expect(w.cloud.got.length).toBeGreaterThan(3);
    expect(w.presented).toEqual(['refresh-1']);
  });

  it('a login to another server during wait-for-ready: neither server gets the token of the other', async () => {
    w.signIn();
    w.cloud.onRequest = () => { if (w.cloud.got.length === 1) otherLogin(); };
    await w.run(wait('--timeout', '1500'));
    expect(w.got).toEqual({ cloud: [STALE] });
    expect(w.presented).toEqual([]);
  });

  it.each([['read', -60_000], ['renew', 3_600_000]] as const)('a login to another server while %s waits for the store: its token is not used', async (step, ttl) => {
    w.signIn(ttl);
    vi.stubEnv('AI_GAME_DEV_CREDENTIALS_DIR', w.store.baseDirectory);
    const lock = new MachineCredentialLock(w.store.baseDirectory);
    try {
      const signIn = new CloudSignIn(w.dir);
      if (step === 'renew') expect(await signIn.read('https://ai-game.dev/mcp')).toBe(STALE);
      await lock.acquire();
      const token = step === 'read' ? signIn.read('https://ai-game.dev/mcp') : signIn.renew();
      await new Promise(setImmediate); // it has read the store and waits for the lock
      otherLogin();
      lock.release();
      expect(await token).toBeUndefined();
      expect(signIn.otherServer).toBe(REMOTE);
    } finally {
      lock.release();
      vi.unstubAllEnvs();
    }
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

  const CALLS = COMMANDS.filter(([name]) => name.startsWith('run-') || name === 'exec' || name === 'rql');

  // Root can write everywhere.
  it.skipIf(process.platform === 'win32' || process.getuid?.() === 0).each(CALLS)('%s does not wait for a folder without write access', async (_command, args) => {
    w.signIn(30_000); // about to expire: the read tries to renew it, then the refusal does
    fs.chmodSync(w.store.baseDirectory, 0o555);
    try {
      const started = Date.now();
      expect((await w.run(args())).exitCode).toBe(6);
      expect(Date.now() - started).toBeLessThan(5000);
      expect([w.got, w.presented]).toEqual([{ cloud: [STALE] }, []]);
    } finally {
      fs.chmodSync(w.store.baseDirectory, 0o755);
    }
  });

  it.each(CALLS)('%s waits for the lock of a killed process once, for the read and the renewal together, no longer than --timeout', async (_command, args) => {
    w.signIn(30_000);
    fs.writeFileSync(path.join(w.store.baseDirectory, 'credentials.lock'), JSON.stringify({ pid: 1, startedAt: new Date().toISOString(), hostId: os.hostname() }));
    const started = Date.now();
    expect((await w.run([...args(), '--timeout', '2500'])).exitCode).toBe(6);
    expect(Date.now() - started).toBeGreaterThan(2400);
    expect(Date.now() - started).toBeLessThan(4900); // twice would be more than 5000
    expect([w.got, w.presented]).toEqual([{ cloud: [STALE] }, []]);
  });

  it('parallel commands wait for a slow renewal of one of them', async () => {
    w.signIn(-60_000);
    w.renewDelayMs = 7000;
    const results = await Promise.all([1, 2, 3].map(() => w.run(['run-tool', 'ping', w.dir])));
    expect(results.map((r) => r.exitCode)).toEqual([0, 0, 0]);
    expect(w.presented).toEqual(['refresh-1']);
  });

  it('wait-for-ready goes on asking after it gave up on the store, warns once, and renews when the lock is gone', async () => {
    w.signIn();
    const lock = new MachineCredentialLock(w.store.baseDirectory);
    await lock.acquire();
    const { done } = w.spawn(wait('--timeout', '12000'));
    try {
      await pause(7000);
      expect(w.cloud.got.length).toBeGreaterThan(3);
    } finally {
      lock.release();
    }
    const { exitCode, output } = await done;
    expect(exitCode).toBe(0);
    expect(output.split('Credential refresh is busy').length).toBe(2);
    expect(w.presented).toEqual(['refresh-1']);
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

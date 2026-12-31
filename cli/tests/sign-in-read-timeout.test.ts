// PowerShell does not answer, so the saved ai-game.dev sign-in cannot be read: every command ends in its own time and says
// to retry, never to sign in, and no server gets a token.
import { afterEach, beforeEach, expect, it } from 'vitest';
import { readLimits, slowPowerShell } from './helpers/slow-powershell.js';
import { STALE, World } from './helpers/token-servers.js';

const RETRY = 'could not be read in time';
/** The reads of the commands without a time limit of their own end after this, not after 60 s. */
const CAP_MS = 1500;

let world: World;
beforeEach(async () => { world = await World.create(); world.signIn(); });
afterEach(() => world.stop());

const run = (...args: string[]) => world.run(args, { NODE_OPTIONS: slowPowerShell(world.home, world.env.NODE_OPTIONS, CAP_MS) });

const LIMITED: [string, (dir: string) => string[]][] = [
  ['status', (dir) => ['status', dir]],
  ['wait-for-ready', (dir) => ['wait-for-ready', dir]],
  ['run-tool', (dir) => ['run-tool', 'ping', dir]],
  ['exec', (dir) => ['exec', '1 + 1', '--path', dir]],
];

it.each(LIMITED)('%s waits no longer than its --timeout', async (_name, args) => {
  const { exitCode, output } = await run(...args(world.dir), '--timeout', '1000');
  expect(exitCode, output).not.toBe(0);
  expect(output).toContain(RETRY);
  expect(output).not.toMatch(/godot-cli login|blocking read/);
  expect(readLimits(output).length).toBeGreaterThan(0);
  expect(Math.max(...readLimits(output))).toBeLessThanOrEqual(1000);
  expect([...world.cloud.tokens, ...world.local.tokens].filter((token) => token !== 'none')).toEqual([]);
});

it('setup-mcp writes the config without a key and says to retry', async () => {
  const { exitCode, output } = await run('setup-mcp', 'claude-code', world.dir);
  expect(exitCode, output).toBe(0);
  expect(output).toContain('No project key written');
  expect(output).toContain(RETRY);
  expect(output).not.toMatch(/godot-cli login|blocking read/);
});

it.each([
  ['a whole sign-in', () => {}],
  ['a partial one', () => world.store.write({ version: 1, serverTarget: 'https://ai-game.dev', agent: { accessToken: STALE, refreshToken: 'refresh-1' } } as never)],
])('login keeps %s and starts no new one', async (_name, save) => {
  save();
  const { exitCode, output } = await run('login');
  expect(exitCode, output).toBe(1);
  expect(output).toContain(RETRY);
  expect(output).not.toMatch(/Cloud Authentication|blocking read/);
  expect(world.presented).toEqual([]);
});

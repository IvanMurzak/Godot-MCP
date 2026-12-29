// The account must accept the new Terms (HTTP 451, LEGAL_ACCEPTANCE_REQUIRED): each command prints the server's text and
// exits 4, without a renewal of the sign-in, a wait or a new editor. Passes with a cli-core that knows the code or not.
import * as fs from 'fs';
import * as path from 'path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { writeToolsCache } from '../src/lib/list-tools.js';
import { classifyToolFailure } from '../src/utils/legal-refusal.js';
import { STALE, World } from './helpers/token-servers.js';

const LINK = 'https://ai-game.dev/legal/accept';
// Longer than the 300 characters that the other states quote of a server's text.
const TEXT = `The Terms have changed. ${'An owner of the account must accept them. '.repeat(8)}Open ${LINK} (LEGAL_ACCEPTANCE_REQUIRED)`;
const BODY = JSON.stringify({ error: TEXT, code: 'LEGAL_ACCEPTANCE_REQUIRED', url: LINK });

let w: World;
beforeEach(async () => {
  w = await World.create();
  for (const server of [w.cloud, w.local]) {
    server.accepts = undefined;
    server.refusal = 451;
    server.refusalBody = BODY;
  }
  w.signIn();
});
afterEach(() => w.stop());

const COMMANDS: [string, () => string[]][] = [
  ['run-tool', () => ['run-tool', 'ping', w.dir]],
  ['run-system-tool', () => ['run-system-tool', 'ping', w.dir]],
  ['rql', () => ['rql', 'scenes', '--path', w.dir]],
  ['exec', () => ['exec', '1 + 1', '--path', w.dir]],
  ['tools', () => ['tools', '--path', w.dir]],
  ['status', () => ['status', w.dir]],
  ['wait-for-ready', () => ['wait-for-ready', w.dir, '--timeout', '20000']],
];

describe('Cloud mode, signed in, new Terms not accepted', () => {
  it.each(COMMANDS)('%s: the text of the server, exit 4, no renewal, no wait', async (_name, args) => {
    const before = w.store.read();
    const started = Date.now();
    const text = await w.run(args());
    const json = await w.run([...args(), '--format', 'json']);

    expect(text.exitCode).toBe(4);
    expect(text.output).toContain(TEXT);
    expect(text.output).not.toMatch(/\blogin\b/);
    expect(json.exitCode).toBe(4);
    expect(json.envelope!.errors).toMatchObject([{ code: 'LEGAL_ACCEPTANCE_REQUIRED', message: expect.stringContaining(TEXT), httpStatus: 451 }]);

    // One request per run, and the project's local server is not tried instead.
    expect(w.cloud.got).toEqual([STALE, STALE]);
    expect(w.got).toEqual({ cloud: [STALE] });
    expect(w.presented).toEqual([]);
    expect(w.store.read()).toEqual(before);
    expect(Date.now() - started).toBeLessThan(15_000);
  });

  it('status and wait-for-ready name the state', async () => {
    for (const command of ['status', 'wait-for-ready']) {
      const { envelope } = await w.run([command, w.dir, '--format', 'json']);
      expect(envelope!.data.server).toMatchObject({ reachable: true, state: 'legal-acceptance-required', httpStatus: 451 });
    }
  });

  it('run-tool --raw prints the body of the answer', async () => {
    expect(await w.run(['run-tool', 'ping', w.dir, '--raw'])).toMatchObject({ exitCode: 4, output: BODY });
  });

  it('the token is not shown when the server echoes it', async () => {
    w.cloud.refusalBody = JSON.stringify({ error: `${STALE} refused (LEGAL_ACCEPTANCE_REQUIRED)` });
    for (const [, args] of COMMANDS) expect((await w.run(args())).output).toContain('*** refused (LEGAL_ACCEPTANCE_REQUIRED)');
  });

  it('any other 451 is an ordinary error', async () => {
    w.cloud.refusalBody = '{"error":"Not available in your country"}';
    expect((await w.run(['run-tool', 'ping', w.dir])).exitCode).toBe(2);
    expect((await w.run(['status', w.dir, '--format', 'json'])).envelope!.errors).toMatchObject([{ code: 'SERVER_ERROR', httpStatus: 451 }]);
  });
});

describe('a local server', () => {
  it('tools does not show the saved list instead', async () => {
    writeToolsCache(w.dir, w.localUrl, [{ name: 'cached-tool', description: 'Cached.' }]);
    w.envFile({ CONNECTION_MODE: 'Custom', HOST: w.localUrl });
    const { exitCode, output } = await w.run(['tools', '--path', w.dir]);
    expect(exitCode).toBe(4);
    expect(output).toContain(TEXT);
    expect(output).not.toContain('cached-tool');
    expect(w.got).toEqual({ local: ['none'] });
  });

  it('run-tool starts no editor', async () => {
    const { exitCode, output } = await w.run(['run-tool', 'ping', w.dir, '--url', w.localUrl]);
    expect(exitCode).toBe(4);
    expect(output).not.toMatch(/starting/i);
    expect(fs.existsSync(path.join(w.dir, '.ai-game-dev'))).toBe(false);
  });
});

it('the refusal is a 451 with the code in the text of the server', () => {
  const failure = (httpStatus: number, error: string) =>
    ({ kind: 'failure', success: false, endpoint: 'e', reason: 'http-error', httpStatus, message: 'm', data: { error } }) as const;
  expect(classifyToolFailure(failure(451, TEXT))).toEqual({ exitCode: 4, code: 'LEGAL_ACCEPTANCE_REQUIRED', httpStatus: 451 });
  expect(classifyToolFailure(failure(451, 'other'))).toEqual({ exitCode: 2, code: 'USAGE', httpStatus: 451 });
  expect(classifyToolFailure(failure(401, TEXT))).toEqual({ exitCode: 6, code: 'NOT_AUTHENTICATED', httpStatus: 401 });
});

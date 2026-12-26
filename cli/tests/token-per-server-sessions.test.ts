// Every server gets its own token only: `exec` and the editor sessions (`open`, `close`), which use the local server.
import { readProcessStart } from '@baizor/gamedev-cli-core';
import { spawn, type ChildProcess } from 'child_process';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ANY, FRESH, GIVEN, LOCAL, PROJECT, REMOTE, STALE, World } from './helpers/token-servers.js';

let w: World;
beforeEach(async () => { w = await World.create(); });
afterEach(() => w.stop());

type Command = (...args: string[]) => Promise<Awaited<ReturnType<World['run']>>>;

describe('exec', () => {
  const exec: Command = (...args) => w.run(['exec', '1 + 1', '--path', w.dir, '--format', 'json', ...args]);
  // The local server answers the readiness check, so no editor is started.
  it.each([
    ['the local token of the .env', () => w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL }), [], LOCAL],
    ['a --token', () => w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL }), ['--token', GIVEN], GIVEN],
    ['the token of a remote host is not sent', () => w.envFile({ CONNECTION_MODE: 'Custom', HOST: REMOTE, TOKEN: PROJECT }), [], 'none'],
    ['the .env has only the token, Custom from the environment', () => { w.envFile({ TOKEN: LOCAL }); w.env.GODOT_MCP_CONNECTION_MODE = 'Custom'; }, [], LOCAL],
    ['nor in the local fallback', () => w.envFile({ HOST: REMOTE, TOKEN: PROJECT }), [], 'none'],
  ] as [string, () => void, string[], string][])('the local server: %s', async (_case, setup, args, expected) => {
    setup();
    w.local.accepts = expected;
    expect((await exec(...args)).exitCode).toBe(0);
    expect(w.got).toEqual({ local: [expected] });
    expect(w.local.paths.some((p) => p.includes('csharp-exec'))).toBe(true);
  });

  it('Cloud mode: the sign-in goes to ai-game.dev, renewed once', async () => {
    w.signIn();
    expect((await exec()).exitCode).toBe(0);
    expect(w.got).toEqual({ cloud: [STALE, FRESH] });
    expect(w.presented).toEqual(['refresh-1']);
  });

  it('a local server that refuses: the advised --url and --token work', async () => {
    w.local.accepts = GIVEN;
    expect((await exec()).envelope!.errors![0]!.message).toContain(`Unauthorized. Pass a valid token of this server: \`--url ${w.localUrl} --token <token>\``);
    expect((await exec('--url', w.localUrl, '--token', GIVEN)).exitCode).toBe(0);
  });

  it('a hub that the sign-in is not for is asked without it; its refusal says what to do', async () => {
    w.signIn();
    w.marker(REMOTE);
    const refused = await exec();
    expect(refused.exitCode).toBe(6);
    expect(refused.output).toContain('The stored sign-in is for https://ai-game.dev');
    w.remote.accepts = ANY;
    expect((await exec()).exitCode).toBe(0);
    expect(w.got).toEqual({ remote: ['none'] });
  });

  it('shows no token the server quotes, in no format', async () => {
    w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL });
    w.local.echo = true;
    w.local.accepts = undefined;
    for (const extra of [[], ['--verbose'], ['--format', 'text', '--verbose'], ['--format', 'text', '--raw']]) await exec(...extra); // `run` checks the output
    w.remote.echo = true;
    expect((await exec('--url', REMOTE, '--token', GIVEN)).output).toContain('bad ***');
  });

  it('a successful answer is printed as it is, also where it has the token', async () => {
    w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: 'dev' });
    w.local.echo = true;
    w.local.accepts = ANY;
    expect((await exec()).envelope!.data.response.structured).toEqual({ dev: ['dev', 1] });
  });

  it('a token with a line break: a usage error that does not quote it', async () => {
    const { exitCode, output } = await exec('--token', 'half-one\nhalf-two');
    expect(exitCode).toBe(2);
    expect(output).not.toMatch(/half-(one|two)/);
  });

  it('a remote --url gets only its own token, and the refusal says so', async () => {
    w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL });
    const { output, exitCode } = await exec('--url', REMOTE);
    expect(w.got).toEqual({ remote: ['none'] });
    expect(exitCode).toBe(6);
    expect(output).toContain("is for the project's local server, so it was not sent to https://mcp.example.com");
  });
});

describe.skipIf(process.platform === 'win32')('the request that asks the headless editor to quit', () => {
  let editor: ChildProcess;
  beforeEach(async () => {
    // Stands for the editor: it ends when its server gets the request.
    editor = spawn('sleep', ['60'], { stdio: 'ignore' });
    w.local.onRequest = (url) => { if (url.includes('session-close') && w.local.got.at(-1) === w.local.accepts) editor.kill(); };
    await lease({});
  });
  afterEach(() => { editor.kill('SIGKILL'); });

  async function lease(extra: object): Promise<void> {
    fs.mkdirSync(path.join(w.dir, '.ai-game-dev'), { recursive: true });
    fs.writeFileSync(path.join(w.dir, '.ai-game-dev', 'session.json'), JSON.stringify({
      pid: editor.pid, nonce: 'n', engine: 'godot', mode: 'headless', startedAt: new Date().toISOString(), ownedBy: 'cli', hostId: os.hostname(),
      projectRoot: w.dir, processStart: await readProcessStart(editor.pid!), serverUrl: w.localUrl, ...extra,
    }));
  }
  const close = (...args: string[]) => w.run(['close', w.dir, '--owned-only', '--timeout', '5', ...args]);
  // The editor to open does not exist, so nothing is started: the request to the old one comes first.
  const open = (...args: string[]) => w.run(['open', w.dir, '--no-build', '--editor-path', path.join(w.home, 'no-editor'), ...args]);

  it.each([
    ['close: the local token of the .env', () => w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL }), close, [], {}, LOCAL],
    ['close: a --token', () => undefined, close, ['--token', GIVEN], {}, GIVEN],
    ['close: GODOT_MCP_TOKEN', () => undefined, close, [], { GODOT_MCP_TOKEN: GIVEN }, GIVEN],
    ['close: GODOT_MCP_TOKEN of a remote GODOT_MCP_HOST', () => undefined, close, [], { GODOT_MCP_TOKEN: PROJECT, GODOT_MCP_HOST: REMOTE }, 'none'],
    ['close: the .env token of a remote host', () => w.envFile({ CONNECTION_MODE: 'Custom', HOST: REMOTE, TOKEN: PROJECT }), close, [], {}, 'none'],
    ['open: the local token of the .env', () => w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL }), open, [], {}, LOCAL],
    ['open: a --token', () => undefined, open, ['--token', GIVEN], {}, GIVEN],
    ['open: a --token for a remote --url', () => undefined, open, ['--url', REMOTE, '--token', GIVEN], {}, 'none'],
    ['open: a --token for a remote host of the .env', () => w.envFile({ CONNECTION_MODE: 'Custom', HOST: REMOTE }), open, ['--token', GIVEN], {}, 'none'],
    ['open: a --token for the cloud', () => undefined, open, ['--mode', 'Cloud', '--token', GIVEN], {}, 'none'],
    ['open: a --token, Cloud mode from the .env', () => w.envFile({ CONNECTION_MODE: 'Cloud' }), open, ['--token', GIVEN], {}, 'none'],
    ['open: a --token, a hub from the .env', () => w.envFile({ CLOUD_URL: REMOTE }), open, ['--token', GIVEN], {}, 'none'],
    ['open: a --token, a hub from the environment', () => undefined, open, ['--token', GIVEN], { GODOT_MCP_CLOUD_URL: REMOTE }, 'none'],
    ['open: a --token, the default mode of a signed-in machine', () => w.signIn(), open, ['--token', GIVEN], {}, 'none'],
    ['open: a --token, the Cloud mode the addon saves by default', () => w.addonConfig({ connectionMode: 'Cloud' }), open, ['--token', GIVEN], {}, GIVEN],
    ['open: a --token, --mode Custom', () => { w.signIn(); w.envFile({ CONNECTION_MODE: 'Cloud' }); }, open, ['--mode', 'Custom', '--token', GIVEN], {}, GIVEN],
    ['open: a --token, --mode Custom with a remote host', () => w.envFile({ HOST: REMOTE }), open, ['--mode', 'Custom', '--token', GIVEN], {}, 'none'],
    ['open: a remote token, and the local one of the .env', () => w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL }), open, ['--url', REMOTE, '--token', GIVEN], {}, LOCAL],
    ['open: the sign-in', () => w.signIn(), open, ['--mode', 'Cloud'], {}, 'none'],
  ] as [string, () => void, Command, string[], NodeJS.ProcessEnv, string][])('%s', async (_case, setup, command, args, extra, expected) => {
    setup();
    Object.assign(w.env, extra);
    w.local.accepts = expected;
    await command(...args);
    expect(w.local.paths).toContain('/api/system-tools/session-close');
    expect(w.got).toEqual({ local: [expected] });
    expect(fs.existsSync(path.join(w.dir, '.ai-game-dev', 'session.json'))).toBe(false); // it quit
  });

  it('open for another hub names the other server of a sign-in, and only when there is one', async () => {
    w.local.accepts = 'none'; // the editor of the lease quits
    const cloud = ['--mode', 'Cloud', '--cloud-url', REMOTE];
    expect((await open(...cloud)).output).not.toContain('The stored sign-in is for');
    w.signIn();
    expect((await open(...cloud)).output).toContain('The stored sign-in is for https://ai-game.dev');
  });

  it('an editor with a token of its own: the advice to pass it to close works, without --force', async () => {
    w.local.accepts = LOCAL;
    const { exitCode, output } = await open('--mode', 'Cloud', '--token', GIVEN);
    expect(exitCode).toBe(1);
    const advice = `godot-cli close "${w.dir}" --owned-only`;
    expect(output).toContain(`\`${advice} --token <its token>\``);
    expect(output.indexOf(`${advice} --force`)).toBeGreaterThan(output.indexOf('--token <its token>'));
    expect(output).toContain('unsaved changes may be lost');
    expect((await close('--timeout', '1')).output).toContain('--token <its token>');
    expect((await close('--token', LOCAL)).output).toContain('closed');
  });

  it('a plain open for a hub that the sign-in is not for warns once and starts the editor', async () => {
    w.signIn();
    w.marker(REMOTE);
    w.local.accepts = 'none';
    const editorPath = path.join(w.home, 'editor.sh');
    fs.writeFileSync(editorPath, `#!/bin/sh\necho "$GODOT_MCP_TOKEN" > "${w.home}/started"\n`, { mode: 0o755 });
    for (const extra of [{}, { GODOT_MCP_CONNECTION_MODE: 'Cloud' }]) {
      fs.rmSync(path.join(w.home, 'started'), { force: true });
      const { exitCode, output } = await w.run(['open', w.dir, '--no-build', '--editor-path', editorPath], extra);
      expect(exitCode).toBe(0);
      expect(output.split('The stored sign-in is for https://ai-game.dev').length).toBe(2);
      await expect.poll(() => fs.existsSync(path.join(w.home, 'started')) && fs.readFileSync(path.join(w.home, 'started'), 'utf-8')).toBe('\n');
    }
  });

  it('a lease that names a server on another machine gets no request', async () => {
    await lease({ serverUrl: REMOTE });
    expect((await close('--token', GIVEN)).exitCode).toBe(1);
    expect(w.got).toEqual({});
  });
});

describe.skipIf(process.platform === 'win32')('an editor started with a token', () => {
  /** Stands for Godot: serves the local MCP server its environment names, for its token only, and notes that environment. */
  function fakeEditor(): string {
    const script = path.join(w.home, 'editor.mjs');
    fs.writeFileSync(script, `#!${process.execPath}
import http from 'node:http'; import fs from 'node:fs';
const { GODOT_MCP_HOST: host, GODOT_MCP_TOKEN: token } = process.env;
fs.writeFileSync(${JSON.stringify(path.join(w.home, 'editor.json'))}, JSON.stringify({ host, token }));
http.createServer((req, res) => { req.resume();
  const ok = !token || req.headers.authorization === 'Bearer ' + token;
  res.writeHead(ok ? 200 : 401).end(JSON.stringify(ok ? { status: 'success', structured: { result: 'pong' } } : { error: 'Unauthorized' }));
  if (ok && req.url.includes('session-close')) setTimeout(() => process.exit(0), 50);
}).listen(Number(new URL(host).port), '127.0.0.1');
setTimeout(() => process.exit(0), 60000);
`, { mode: 0o755 });
    return script;
  }

  it.each([
    ['Cloud mode, --token', {}, ['--token', GIVEN], GIVEN],
    ['Custom mode, the local token of the .env', { CONNECTION_MODE: 'Custom', TOKEN: LOCAL }, [], LOCAL],
    ['the .env token of a remote host', { CONNECTION_MODE: 'Custom', HOST: REMOTE, TOKEN: PROJECT }, [], undefined],
  ] as [string, Record<string, string>, string[], string | undefined][])('%s: ready, callable and closed without more flags', async (_case, envFile, args, token) => {
    await new Promise((resolve) => w.local.server.close(resolve));
    w.envFile(envFile);
    const opened = await w.run(['open', w.dir, '--headless', '--no-build', '--ready-timeout', '15000', '--editor-path', fakeEditor(), ...args]);
    try {
      expect(opened.output).toContain('Started a headless Godot editor');
      expect(JSON.parse(fs.readFileSync(path.join(w.home, 'editor.json'), 'utf-8'))).toEqual({ host: w.localUrl, ...(token ? { token } : {}) });
      expect((await w.run(['exec', '1', '--path', w.dir, ...(args.length ? ['--url', w.localUrl] : []), ...args])).exitCode).toBe(0);
    } finally {
      expect((await w.run(['close', w.dir, '--owned-only', '--timeout', '10', ...args])).output).toContain('closed');
    }
    expect(w.got).toEqual({});
    w.local.server.listen(0);
  });
});

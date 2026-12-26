// Every server gets its own token only: by command, and by where the project's configuration has a token from.
import { MachineCredentialStore } from '@baizor/gamedev-cli-core';
import * as path from 'path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ANY, FRESH, GIVEN, LOCAL, PROJECT, REMOTE, STALE, World } from './helpers/token-servers.js';

let w: World;
beforeEach(async () => { w = await World.create(); });
afterEach(() => w.stop());

type Command = (...args: string[]) => Promise<Awaited<ReturnType<World['run']>>>;
const COMMANDS: [string, Command][] = [
  ['status', (...args) => w.run(['status', w.dir, '--format', 'json', ...args])],
  ['wait-for-ready', (...args) => w.run(['wait-for-ready', w.dir, '--interval', '300', '--timeout', '900', '--format', 'json', ...args])],
  ['run-tool', (...args) => w.run(['run-tool', 'ping', w.dir, '--no-start', '--format', 'json', ...args])],
  ['run-system-tool', (...args) => w.run(['run-system-tool', 'ping', w.dir, '--no-start', '--format', 'json', ...args])],
  ['rql', (...args) => w.run(['rql', 'scenes', '--path', w.dir, '--no-start', '--format', 'json', ...args])],
  ['tools', (...args) => w.run(['tools', '--path', w.dir, '--no-start', '--format', 'json', ...args])],
];

describe.each(COMMANDS)('%s', (name, command) => {
  const REMOTE_ENV = { CONNECTION_MODE: 'Custom', HOST: REMOTE, TOKEN: PROJECT };
  type Case = [name: string, setup: () => void, args: string[], got: Record<string, string[]>];
  const cases: Case[] = [
    ['a sign-in goes to ai-game.dev', () => w.signIn(), [], { cloud: [STALE, FRESH] }],
    ['a --token goes to ai-game.dev in Cloud mode', () => w.signIn(), ['--token', GIVEN], { cloud: [GIVEN] }],
    ['Custom mode: the local token of the .env', () => { w.signIn(); w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL }); }, [], { local: [LOCAL] }],
    ['Custom mode without a token: none', () => { w.signIn(); w.envFile({ CONNECTION_MODE: 'Custom' }); }, [], { local: ['none'] }],
    ['the token of a remote host is not sent to the local server', () => w.envFile(REMOTE_ENV), [], { local: ['none'] }],
    ['a remote host the addon saved', () => { w.envFile({ TOKEN: PROJECT }); w.addonConfig({ connectionMode: 'Custom', host: REMOTE }); }, [], { local: ['none'] }],
    ['a remote host without a mode: not to ai-game.dev, nor to the local fallback', () => w.envFile({ HOST: REMOTE, TOKEN: PROJECT }), [], { local: ['none'] }],
    ['an explicit Cloud mode: the token is for ai-game.dev, whatever host is left over', () => w.envFile({ ...REMOTE_ENV, CONNECTION_MODE: 'Cloud' }), [], { cloud: [PROJECT] }],
    ['127.0.0.2 in the .env is this machine', () => w.envFile({ CONNECTION_MODE: 'Custom', HOST: w.localUrl.replace('localhost', '127.0.0.2'), TOKEN: LOCAL }), ['--url', 'LOCAL'], { local: [LOCAL] }],
    ['0.0.0.0 in the .env is this machine', () => w.envFile({ CONNECTION_MODE: 'Custom', HOST: w.localUrl.replace('localhost', '0.0.0.0'), TOKEN: LOCAL }), [], { local: [LOCAL] }],
    ['a local host without a scheme in the .env', () => w.envFile({ CONNECTION_MODE: 'Custom', HOST: w.localUrl.replace('http://', ''), TOKEN: LOCAL }), [], { local: [LOCAL] }],
    ['a cloud token of the .env goes to its hub', () => w.envFile({ CONNECTION_MODE: 'Cloud', HOST: 'http://localhost:1', TOKEN: PROJECT }), [], { cloud: [PROJECT] }],
    ['a token for the hub the .env names, not for the enrolled one', () => { w.envFile({ CLOUD_URL: 'https://ai-game.dev', TOKEN: PROJECT }); w.marker(REMOTE); }, [], { cloud: [PROJECT] }],
    ['--url: the token is for the hub the .env names, not for the host the addon saved', () => { w.envFile({ CLOUD_URL: 'https://hub.example.net', TOKEN: PROJECT }); w.addonConfig({ connectionMode: 'Custom', host: REMOTE }); }, ['--url', REMOTE], { remote: ['none'] }],
    ['a sign-in is not sent to another hub, which is asked without one', () => { w.signIn(); w.marker(REMOTE); }, [], { remote: ['none'] }],
    ['--url: a remote server', () => { w.signIn(); w.envFile(REMOTE_ENV); }, ['--url', `${REMOTE}/`], { remote: [PROJECT] }],
    ['--url: another server gets no token', () => { w.signIn(); w.envFile(REMOTE_ENV); }, ['--url', 'https://other.example.com'], { remote: ['none'] }],
    ['--url and --token: any server', () => w.envFile(REMOTE_ENV), ['--url', 'https://other.example.com', '--token', GIVEN], { remote: [GIVEN] }],
  ];
  it.each(cases)('%s', async (_case, setup, args, got) => {
    setup();
    await command(...args.map((arg) => (arg === 'LOCAL' ? w.localUrl : arg)));
    expect(w.got).toEqual(got);
  });

  // The .env has only the token, or says itself which server it is for.
  it.each([
    ['only a token, Custom from the environment', { TOKEN: LOCAL }, { GODOT_MCP_CONNECTION_MODE: 'Custom' }, LOCAL],
    ['only a token, a local GODOT_MCP_HOST', { TOKEN: LOCAL }, { GODOT_MCP_HOST: 'LOCAL' }, LOCAL],
    ['a Cloud mode in the .env', { TOKEN: PROJECT, CONNECTION_MODE: 'Cloud' }, { GODOT_MCP_CONNECTION_MODE: 'Custom' }, 'none'],
    ['a hub in the .env', { TOKEN: PROJECT, CLOUD_URL: REMOTE }, { GODOT_MCP_CONNECTION_MODE: 'Custom' }, 'none'],
    ['a remote host in the .env', { TOKEN: PROJECT, HOST: REMOTE }, { GODOT_MCP_HOST: 'LOCAL' }, 'none'],
  ] as [string, Record<string, string>, Record<string, string>, string][])('the .env token and the mode in effect: %s', async (_case, envFile, extra, expected) => {
    w.envFile(envFile);
    for (const [key, value] of Object.entries(extra)) w.env[key] = value === 'LOCAL' ? w.localUrl : value;
    await command();
    expect(w.got).toEqual({ local: [expected] });
  });

  it('GODOT_MCP_HOST with GODOT_MCP_TOKEN: that server only', async () => {
    w.signIn();
    Object.assign(w.env, { GODOT_MCP_HOST: REMOTE, GODOT_MCP_TOKEN: GIVEN });
    await command();
    expect(w.got).toEqual({ remote: [GIVEN] });
  });

  it.each([['Custom mode', REMOTE_ENV], ['no mode', { HOST: REMOTE, TOKEN: PROJECT }]])('says which token was left out, and its advice works (%s)', async (_mode, envFile) => {
    w.envFile(envFile);
    const { output } = await command();
    expect(output).toContain(`is for ${REMOTE}, so it was not sent to ${w.localUrl}`);
    expect(output).toContain(`--url ${w.localUrl} --token <token>`);
    w.local.accepts = GIVEN;
    expect((await command('--url', w.localUrl, '--token', GIVEN)).exitCode).toBe(0);
    w.remote.accepts = PROJECT;
    expect(output).toContain(`--url ${REMOTE}\``);
    expect((await command('--url', REMOTE)).exitCode).toBe(0);
  });

  it('a local fallback that wants a token: the advice names the URL, as --token alone goes to ai-game.dev', async () => {
    const { output } = await command();
    expect(w.got).toEqual({ local: ['none'] });
    expect(output).toContain(`--url ${w.localUrl} --token <token>`);
  });

  it('a sign-in for another server: a hub that needs no token works without one', async () => {
    w.signIn();
    w.marker(REMOTE);
    w.remote.accepts = ANY;
    const { exitCode, output } = await command();
    expect(exitCode).toBe(0);
    expect(w.got).toEqual({ remote: ['none'] });
    expect(output).not.toContain('The stored sign-in is for');
  });

  it('a sign-in for another server: when the hub refuses, the login that fits', async () => {
    w.signIn();
    w.marker(REMOTE);
    const { exitCode, output } = await command();
    expect(exitCode).toBe(name === 'wait-for-ready' ? 14 : 6);
    expect(output).toContain('The stored sign-in is for https://ai-game.dev');
    expect(output).toMatch(/godot-cli login --force --base-url https:\/\/mcp\.example\.com --project/);
    // What that login saves.
    w.signIn(3_600_000, REMOTE, new MachineCredentialStore(path.join(w.dir, '.ai-game-dev')));
    w.remote.accepts = STALE;
    w.remote.got = [];
    expect((await command()).exitCode).toBe(0);
    expect(w.got).toEqual({ remote: [STALE] });
  });

  it('a sign-in for localhost is one for 127.0.0.1, and the reverse; not for another port', async () => {
    const hub = w.remote.url; // http://127.0.0.1:<port>
    const localhost = hub.replace('127.0.0.1', 'localhost');
    w.remote.accepts = STALE;
    for (const [issuer, target, sent] of [[localhost, hub, STALE], [hub, localhost, STALE], [w.cloud.url, hub, 'none']] as const) {
      w.remote.got = [];
      w.signIn(3_600_000, issuer);
      w.env.GODOT_MCP_CLOUD_URL = target;
      await command();
      expect(w.got).toEqual({ remote: [sent] });
    }
  });

  it('shows no token the server quotes, in no format', async () => {
    w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL });
    w.local.echo = true;
    w.local.accepts = undefined;
    for (const extra of [[], ['--verbose'], ['--format', 'text', '--verbose'], ...(name.startsWith('run-') ? [['--format', 'text', '--raw']] : [])]) await command(...extra); // `run` checks the output
  });

  if (name.startsWith('run-')) {
    it('a successful answer is printed as it is, also where it has the token', async () => {
      w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: 'dev' });
      w.local.echo = true;
      w.local.accepts = ANY;
      const { envelope, exitCode } = await command();
      expect(exitCode).toBe(0);
      expect(envelope!.data).toEqual({ status: 'success', content: [{ type: 'text', text: 'you sent dev' }], structured: { dev: ['dev', 1] } });
    });
  }

  if (['status', 'run-tool'].includes(name)) {
    it('a token that is a word of the refusal does not change its code', async () => {
      const code = async (token: string) => { w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: token }); return (await command()).envelope!.errors![0]!.code; };
      w.local.refusal = 503;
      const expected = await code(LOCAL);
      for (const token of ['plugin', 'error']) expect(await code(token)).toBe(expected);
    });
  }

  it('a token with a line break: a usage error that does not quote it', async () => {
    const { exitCode, output } = await command('--url', w.localUrl, '--token', 'half-one\nhalf-two');
    expect(exitCode).toBe(2);
    expect(output).toContain('The token cannot be sent');
    expect(output).not.toMatch(/half-(one|two)/);
    expect(w.got).toEqual({});
  });

  if (name === 'status') {
    const sameServer: [string, string | undefined, string, boolean][] = [
      ['another path, case and the default port', `${REMOTE}/mcp`, 'https://MCP.example.com:443/other', true],
      ['another port', REMOTE, 'https://mcp.example.com:8443', false],
      ['another scheme', REMOTE, 'http://mcp.example.com', false],
      ['the host as a prefix', REMOTE, 'https://mcp.example.com.example.net', false],
      ['the host as user info', REMOTE, 'https://mcp.example.com@other.example.net', false],
      ['a host without a scheme', 'mcp.example.com:443', REMOTE, false],
      ['no host, remote --url', undefined, REMOTE, false],
      ['local host, remote --url', 'http://localhost:1', REMOTE, false],
      ['no host, a loopback --url', undefined, 'LOOPBACK', true],
      ['local host, a loopback --url with another port', 'http://localhost:1', 'LOOPBACK', true],
      ['remote host, a loopback --url', REMOTE, 'LOOPBACK', false],
    ];
    it.each(sameServer)('--url without --token: %s', async (_case, host, url, sent) => {
      w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: PROJECT, ...(host ? { HOST: host } : {}) });
      await command('--url', url === 'LOOPBACK' ? w.cloud.url : url);
      expect(w.got).toEqual({ [url === 'LOOPBACK' ? 'cloud' : 'remote']: [sent ? PROJECT : 'none'] });
    });

    it('shows no token the server quotes', async () => {
      w.envFile({ CONNECTION_MODE: 'Custom', TOKEN: LOCAL });
      w.local.echo = true;
      expect((await command('--verbose')).output).toContain('bad ***'); // `run` checks that no output has a token
      expect((await w.run(['tools', '--path', w.dir, '--no-start'])).output).toContain('bad ***');
    });

    it('shows no password of a configured URL', async () => {
      w.envFile({ CONNECTION_MODE: 'Custom', HOST: 'https://me:pass-word@mcp.example.com', TOKEN: PROJECT });
      expect((await command()).output).not.toContain('pass-word');
    });
  }
});

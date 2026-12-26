// Every server gets its own token only: by command, and by where the project's configuration has a token from.
import { MachineCredentialStore } from '@baizor/gamedev-cli-core';
import * as path from 'path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { FRESH, GIVEN, LOCAL, PROJECT, REMOTE, STALE, World } from './helpers/token-servers.js';

let w: World;
beforeEach(async () => { w = await new World().start(); });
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
    ['a remote host in Cloud mode: the sign-in, not that token', () => { w.signIn(); w.envFile({ ...REMOTE_ENV, CONNECTION_MODE: 'Cloud' }); }, [], { cloud: [STALE, FRESH] }],
    ['a cloud token of the .env goes to its hub', () => w.envFile({ CONNECTION_MODE: 'Cloud', HOST: 'http://localhost:1', TOKEN: PROJECT }), [], { cloud: [PROJECT] }],
    ['a token for the hub the .env names, not for the enrolled one', () => { w.envFile({ CLOUD_URL: 'https://ai-game.dev', TOKEN: PROJECT }); w.marker(REMOTE); }, [], { cloud: [PROJECT] }],
    ['a sign-in is not sent to another hub', () => { w.signIn(); w.marker(REMOTE); }, [], {}],
    ['--url: a remote server', () => { w.signIn(); w.envFile(REMOTE_ENV); }, ['--url', `${REMOTE}/`], { remote: [PROJECT] }],
    ['--url: another server gets no token', () => { w.signIn(); w.envFile(REMOTE_ENV); }, ['--url', 'https://other.example.com'], { remote: ['none'] }],
    ['--url and --token: any server', () => w.envFile(REMOTE_ENV), ['--url', 'https://other.example.com', '--token', GIVEN], { remote: [GIVEN] }],
  ];
  it.each(cases)('%s', async (_case, setup, args, got) => {
    setup();
    await command(...args);
    expect(w.got).toEqual(got);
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

  it('a sign-in for another server: refused, with the login that fits', async () => {
    w.signIn();
    w.marker(REMOTE);
    const { exitCode, output } = await command();
    expect(exitCode).toBe(6);
    expect(output).toContain('The stored sign-in is for https://ai-game.dev');
    expect(output).toMatch(/godot-cli login --force --base-url https:\/\/mcp\.example\.com --project/);
    // What that login saves.
    w.signIn(3_600_000, REMOTE, new MachineCredentialStore(path.join(w.dir, '.ai-game-dev')));
    w.remote.accepts = STALE;
    expect((await command()).exitCode).toBe(0);
    expect(w.got).toEqual({ remote: [STALE] });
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

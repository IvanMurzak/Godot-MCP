import { describe, it, expect, beforeAll, afterAll } from 'vitest';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import http from 'http';
import { spawn } from 'child_process';
import { describeProbeFailure, probe, probeServerData, type ProbeFailure } from '../src/utils/probe.js';
import { CLI_PATH } from './helpers/cli.js';
import { CLI_SPAWN_TIMEOUT_MS } from './helpers/timeouts.js';

const NO_EDITOR = 'No engine plugin is connected to this session, so the request was not sent. Open the project in its engine editor.';
const EXPLICIT = { cloud: false, localFallback: false };
const json = (error: string): string => JSON.stringify({ error });

/** What the stub answers next: `[status, body]`. */
let answer: [number, string] = [200, '{}'];
let server: http.Server;
let url: string;
let deadUrl: string;
let home: string;

const listen = (s: http.Server): Promise<string> => new Promise((resolve) => {
  s.listen(0, '127.0.0.1', () => resolve(`http://127.0.0.1:${(s.address() as { port: number }).port}`));
});

beforeAll(async () => {
  home = fs.mkdtempSync(path.join(os.tmpdir(), 'godot-cli-probe-'));
  server = http.createServer((req, res) => {
    req.resume();
    req.on('end', () => {
      res.writeHead(answer[0]);
      res.end(answer[1]);
    });
  });
  url = await listen(server);
  const closed = http.createServer();
  deadUrl = await listen(closed);
  await new Promise((r) => closed.close(r));
});

afterAll(async () => {
  await new Promise((r) => server.close(r));
  fs.rmSync(home, { recursive: true, force: true });
});

async function failure(status: number, body: string): Promise<ProbeFailure> {
  answer = [status, body];
  const result = await probe(url, {}, 5000);
  if (result.ok) throw new Error('expected a failure');
  return result;
}

function runCli(args: string[]): Promise<{ stdout: string; stderr: string; exitCode: number }> {
  const env = { ...process.env, HOME: home, USERPROFILE: home };
  for (const key of Object.keys(env)) if (key.startsWith('GODOT_MCP_')) delete (env as Record<string, unknown>)[key];
  return new Promise((resolve) => {
    const child = spawn('node', [CLI_PATH, ...args], { stdio: 'pipe', env });
    let stdout = '';
    let stderr = '';
    const timer = setTimeout(() => child.kill(), CLI_SPAWN_TIMEOUT_MS);
    child.stdout.on('data', (d: Buffer) => (stdout += d.toString()));
    child.stderr.on('data', (d: Buffer) => (stderr += d.toString()));
    child.on('close', (code) => {
      clearTimeout(timer);
      resolve({ stdout, stderr, exitCode: code ?? 1 });
    });
  });
}

describe('probe: why the ping failed', () => {
  it.each([
    [503, json(NO_EDITOR)],
    [503, json('No game engine is connected for your account. To set up: call enroll_engine_plugin.')],
    [503, json('The engine for this project is not connected — open the project in your editor.')],
    [500, json('No connected clients')],
    [503, NO_EDITOR],
  ])('HTTP %i %s: no editor', async (status, body) => {
    expect(await failure(status, body)).toMatchObject({ state: 'no-editor', httpStatus: status });
  });

  it.each([
    ['an empty body', 503, ''],
    ['a proxy page', 503, '<html><body>No engine plugin is connected</body></html>'],
    ['an overloaded server', 503, json('Too many requests in flight.')],
    ['a bad gateway', 502, 'Bad Gateway'],
    ['a plugin lost after the send', 502, json('The connection to the plugin was lost.')],
    ['another web server', 404, 'Not Found'],
  ])('%s is a server error, not a missing editor', async (_name, status, body) => {
    expect(await failure(status, body)).toMatchObject({ state: 'server-error', reason: `HTTP ${status}` });
  });

  it.each([401, 403])('HTTP %i: sign-in refused', async (status) => {
    expect((await failure(status, '')).state).toBe('sign-in-refused');
  });

  it.each([['a web page', '<html></html>'], ['an empty body', ''], ['an error status', '{"status":"error"}']])(
    'HTTP 200 with %s is not a connected editor', async (_name, body) => {
      expect(await failure(200, body)).toMatchObject({ state: 'server-error', httpStatus: 200 });
    });

  it('a body that never comes: the server answered', async () => {
    const stalled = http.createServer((_req, res) => { res.writeHead(503, { 'Content-Length': '10' }); res.write('{'); });
    const stalledUrl = await listen(stalled);
    try {
      expect(await probe(stalledUrl, {}, 500)).toMatchObject({ state: 'server-error', reason: 'HTTP 503, timed out', httpStatus: 503 });
    } finally {
      stalled.closeAllConnections();
      await new Promise((r) => stalled.close(r));
    }
  });

  it('nothing answers: unreachable', async () => {
    expect(await probe(deadUrl, {}, 5000)).toMatchObject({ state: 'unreachable', reason: 'connection refused' });
    const silent = http.createServer(() => undefined);
    const silentUrl = await listen(silent);
    try {
      expect(await probe(silentUrl, {}, 200)).toMatchObject({ state: 'unreachable', reason: 'timed out' });
    } finally {
      silent.closeAllConnections();
      await new Promise((r) => silent.close(r));
    }
  });
});

describe('describeProbeFailure', () => {
  it('names the login command only for the cloud hub', async () => {
    const refused = await failure(401, json('invalid_token'));
    const cloud = describeProbeFailure(refused, { cloud: true, localFallback: false }, home);
    expect(cloud).toMatchObject({ exitCode: 6, error: { code: 'NOT_AUTHENTICATED', httpStatus: 401 } });
    expect(cloud.error.message).toContain('HTTP 401: invalid_token');
    expect(cloud.error.message).toContain(`\`godot-cli login --force --base-url ${url}\``);
    expect(describeProbeFailure({ ...refused, baseUrl: 'https://ai-game.dev/mcp' }, { cloud: true, localFallback: false }, home).error.message)
      .toContain('`godot-cli login --force`');
    const signedIn = path.join(home, 'Signed In');
    fs.mkdirSync(path.join(signedIn, '.godot-mcp'), { recursive: true });
    fs.writeFileSync(path.join(signedIn, '.godot-mcp', 'credentials.json'), '{}');
    expect(describeProbeFailure(refused, { cloud: true, localFallback: false }, signedIn).error.message).toContain(`\`godot-cli login --force --base-url ${url} --project "${signedIn}"\``);
    expect(describeProbeFailure(refused, EXPLICIT, home).error.message).toContain('--token');
    expect(describeProbeFailure(refused, EXPLICIT, home).error.message).not.toContain('login --force');
  });

  it('quotes the server text, never an HTML page', async () => {
    expect(describeProbeFailure(await failure(503, json('Reloading\r\nC#')), EXPLICIT, home).error.message).toContain('(HTTP 503: Reloading C#)');
    expect(describeProbeFailure(await failure(503, '<html>x</html>'), EXPLICIT, home).error.message).toContain('(HTTP 503)');
  });

  it('suggests a retry for a busy server and a URL check otherwise', async () => {
    expect(describeProbeFailure(await failure(503, ''), EXPLICIT, home).error.message).toContain('try again');
    expect(describeProbeFailure(await failure(404, ''), EXPLICIT, home).error.message).toContain('Check that this is the URL');
  });

  it('says how this server is started when nothing answers', async () => {
    const dead = await probe(deadUrl, {}, 5000);
    if (dead.ok) throw new Error('expected a failure');
    expect(describeProbeFailure(dead, EXPLICIT, home).error.message).toContain('press Start Server');
    expect(describeProbeFailure(dead, { cloud: false, localFallback: true }, home).error.message).toContain('Run `godot-cli open`');
    const slow = describeProbeFailure({ ...dead, reason: 'timed out' }, EXPLICIT, home);
    expect(slow).toMatchObject({ exitCode: 7, error: { code: 'UNREACHABLE' } });
    expect(slow.error.message).toContain('did not answer in time');
    expect(slow.error.message).not.toContain('not reachable');
  });

  it('server data: reachable is true whenever the server answered', async () => {
    expect(probeServerData(url, await failure(503, json(NO_EDITOR))))
      .toEqual({ url, reachable: true, state: 'no-editor', reason: 'HTTP 503', httpStatus: 503 });
    expect(probeServerData(deadUrl, await probe(deadUrl, {}, 5000)))
      .toEqual({ url: deadUrl, reachable: false, state: 'unreachable', reason: 'connection refused' });
  });
});

describe('status / wait-for-ready with a server that answers an error', () => {
  it.each([
    [503, json(NO_EDITOR), 7, 'NO_EDITOR_CONNECTED', 'no-editor'],
    [401, '', 6, 'NOT_AUTHENTICATED', 'sign-in-refused'],
    [503, '', 7, 'SERVER_ERROR', 'server-error'],
  ])('status --format json: HTTP %i %s exits %i %s', async (status, body, exit, code, state) => {
    answer = [status, body];
    const { stdout, exitCode } = await runCli(['status', '--url', url, '--format', 'json']);
    expect(exitCode).toBe(exit);
    const envelope = JSON.parse(stdout);
    expect(envelope.errors).toMatchObject([{ code, httpStatus: status }]);
    expect(envelope.data.server).toMatchObject({ url, reachable: true, state, httpStatus: status });
  });

  it('a token HTTP cannot carry is a usage error that does not print it', async () => {
    const { stdout, stderr, exitCode } = await runCli(['status', '--url', url, '--token', 'SECRET\nline', '--format', 'json']);
    expect(exitCode).toBe(2);
    expect(JSON.parse(stdout).errors[0].code).toBe('USAGE');
    expect(stdout + stderr).not.toContain('SECRET');
  });

  it('status in text says the server runs and the editor is missing', async () => {
    answer = [503, json(NO_EDITOR)];
    const { stdout, stderr } = await runCli(['status', '--url', url]);
    expect(stderr).toContain('is running, but no Godot editor is connected');
    expect(stdout + stderr).not.toContain('not reachable');
  });

  it('wait-for-ready names the last reason on timeout', async () => {
    answer = [503, json(NO_EDITOR)];
    const { stdout, exitCode } = await runCli(['wait-for-ready', '--url', url, '--timeout', '3000', '--interval', '1000', '--format', 'json']);
    expect(exitCode).toBe(14);
    const envelope = JSON.parse(stdout);
    expect(envelope.errors[0].code).toBe('TIMEOUT');
    expect(envelope.errors[0].message).toContain('no Godot editor is connected');
    expect(envelope.data).toMatchObject({ ready: false, server: { reachable: true, state: 'no-editor' } });
  });

  it('a cloud project with a refused token is told to sign in', async () => {
    const project = path.join(home, 'My Game');
    fs.mkdirSync(project);
    fs.writeFileSync(path.join(project, 'project.godot'), 'config_version=5\n');
    fs.writeFileSync(path.join(project, '.env'), `GODOT_MCP_CONNECTION_MODE=Cloud\r\nGODOT_MCP_CLOUD_URL=${url}\r\nGODOT_MCP_TOKEN=old\r\n`);
    answer = [401, ''];
    const { stdout, exitCode } = await runCli(['status', project, '--format', 'json']);
    expect(exitCode).toBe(6);
    expect(JSON.parse(stdout).errors[0].message).toContain(`\`godot-cli login --force --base-url ${url}\``);
  });
});

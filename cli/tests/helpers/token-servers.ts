// Fake servers, a temporary home and a project for the tests of which token goes where. The CLI runs as a child process
// with a preload that maps https://ai-game.dev and example.com to loopback servers: nothing leaves this machine.
import { MachineCredentialStore } from '@baizor/gamedev-cli-core';
import { spawn } from 'child_process';
import * as fs from 'fs';
import * as http from 'http';
import type { AddressInfo } from 'net';
import * as os from 'os';
import * as path from 'path';
import { pathToFileURL } from 'url';
import { expect } from 'vitest';
import { localProjectUrl } from '../../src/utils/connection.js';
import { CLI_PATH } from './cli.js';
import { CLI_SPAWN_TIMEOUT_MS } from './timeouts.js';

export const REMOTE = 'https://mcp.example.com';
/** Every token contains this, so an output that shows one is found. */
export const SECRET = 'tok-';
export const STALE = `${SECRET}stale`;
export const FRESH = `${SECRET}fresh`;
export const LOCAL = `${SECRET}local`;
export const GIVEN = `${SECRET}given`;
export const PROJECT = `${SECRET}project`;

/** {@link Fake.accepts}: the server needs no token. */
export const ANY = '*';

/** A server that records the token of every request (`none` without one) and answers for `accepts` only. */
export class Fake {
  got: string[] = [];
  paths: string[] = [];
  accepts: string | undefined;
  refusal = 401;
  /** The body of a refusal; without one it depends on the status. */
  refusalBody: string | undefined;
  /** Every answer quotes the token it got, a refusal too. */
  echo = false;
  /** Runs before the answer: the CLI is another process and may act on the answer at once. */
  onRequest: ((url: string) => void) | undefined;
  readonly server = http.createServer((req, res) => {
    let body = '';
    req.on('data', (d: Buffer) => (body += d.toString()));
    req.on('end', () => {
      const token = req.headers.authorization?.replace('Bearer ', '') ?? 'none';
      this.got.push(token);
      this.paths.push(req.url ?? '');
      this.onRequest?.(req.url ?? '');
      const ok = this.accepts === ANY || token === this.accepts;
      res.writeHead(ok ? 200 : this.refusal, { 'Content-Type': 'application/json' });
      if (!ok) res.end(this.refusalBody ?? (this.refusal === 503 ? '{"error":"No engine plugin is connected to this session."}' : JSON.stringify({ error: this.echo ? `bad ${token}` : 'Unauthorized' })));
      else if (/\/mcp$/.test(req.url ?? '')) res.end(JSON.stringify({ jsonrpc: '2.0', id: (JSON.parse(body || '{}') as { id?: number }).id, result: { tools: [{ name: 'ping', description: 'Ping.' }] } }));
      else if (this.echo) res.end(JSON.stringify({ status: 'success', content: [{ type: 'text', text: `you sent ${token}` }], structured: { [token]: [token, 1] } }));
      else res.end('{"status":"success","structured":{"result":"pong"}}');
    });
  });
  url = '';
  async listen(port = 0): Promise<this> {
    await new Promise<void>((resolve, reject) => { this.server.once('error', reject); this.server.listen(port, '127.0.0.1', resolve); });
    this.url = `http://127.0.0.1:${(this.server.address() as AddressInfo).port}`;
    return this;
  }
  /** The distinct tokens this server got. */
  get tokens(): string[] {
    return [...new Set(this.got)];
  }
}

export interface RunResult { exitCode: number | null; signal: NodeJS.Signals | null; output: string; envelope: { data?: any; errors?: { code: string; message: string; httpStatus?: number }[] } | undefined }

export class World {
  readonly home = fs.mkdtempSync(path.join(os.tmpdir(), 'godot-cli-tokens-'));
  readonly dir = path.join(this.home, 'Game');
  readonly store = new MachineCredentialStore(path.join(this.home, '.ai-game-dev'));
  readonly cloud = new Fake();
  readonly remote = new Fake();
  readonly local = new Fake();
  /** The refresh tokens the authorization server got. It accepts each only once, as the real one. */
  presented: string[] = [];
  renewDelayMs = 0;
  renewStatus = 200;
  authUrl = '';
  env: NodeJS.ProcessEnv = {};
  private current = 'refresh-1';
  private readonly auth = http.createServer((req, res) => {
    let body = '';
    req.on('data', (d: Buffer) => (body += d.toString()));
    req.on('end', () => {
      const token = new URLSearchParams(body).get('refresh_token') ?? '';
      this.presented.push(token);
      const ok = this.renewStatus === 200 && token === this.current;
      if (ok) this.current = `refresh-${this.presented.length + 1}`;
      const answer = ok ? { access_token: FRESH, refresh_token: this.current, expires_in: 3600, token_type: 'Bearer' } : { error: 'invalid_grant' };
      setTimeout(() => {
        res.writeHead(ok ? 200 : 400, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify(answer));
      }, this.renewDelayMs);
    });
  });

  get localUrl(): string {
    return localProjectUrl(this.dir);
  }

  /** The project's local port comes from its folder: when another test has it, another folder. */
  static async create(attempts = 5): Promise<World> {
    const world = new World();
    try {
      return await world.start();
    } catch (err) {
      await world.stop();
      if (attempts <= 1 || (err as NodeJS.ErrnoException).code !== 'EADDRINUSE') throw err;
      return World.create(attempts - 1);
    }
  }

  private async start(): Promise<this> {
    fs.mkdirSync(this.dir);
    fs.writeFileSync(path.join(this.dir, 'project.godot'), 'config_version=5\n\n[application]\n\nconfig/name="Game"\n');
    await Promise.all([this.cloud.listen(), this.remote.listen(), this.local.listen(Number(new URL(this.localUrl).port))]);
    this.cloud.accepts = FRESH;
    this.authUrl = await new Promise((resolve) => this.auth.listen(0, '127.0.0.1', () => resolve(`http://127.0.0.1:${(this.auth.address() as AddressInfo).port}`)));
    const preload = path.join(this.home, 'preload.mjs');
    fs.writeFileSync(preload, `import fs from 'node:fs'; import { syncBuiltinESMExports } from 'node:module';
      const real = globalThis.fetch;
      globalThis.fetch = (url, init) => {
        const { protocol, host, hostname, pathname } = new URL(url);
        if (protocol + '//' + host === 'https://ai-game.dev') return real((pathname.startsWith('/oauth') ? '${this.authUrl}' : '${this.cloud.url}') + pathname, init);
        if (/(^|\\.)example\\.(com|net)\\.?$/.test(hostname)) return real('${this.remote.url}' + pathname, init);
        if (hostname !== 'localhost' && hostname !== '127.0.0.1') throw new Error('unexpected host in a test: ' + url);
        return real(url, init);
      };
      if (process.env.TEST_SIGNAL_ON_SAVE) {
        const { spawnSync } = await import('node:child_process');
        const rename = fs.renameSync;
        fs.renameSync = (from, to) => { rename(from, to); if (String(to).endsWith('credentials.json')) spawnSync('kill', ['-' + process.env.TEST_SIGNAL_ON_SAVE, String(process.pid)]); };
        syncBuiltinESMExports();
      }
      if (process.env.TEST_READ_ONLY) {
        const open = fs.openSync;
        fs.openSync = (p, ...rest) => { if (String(p).endsWith('credentials.lock')) throw Object.assign(new Error('EROFS: read-only file system'), { code: 'EROFS' }); return open(p, ...rest); };
        syncBuiltinESMExports();
      }`);
    // Nothing of the machine's own configuration.
    const clean = Object.fromEntries(Object.entries(process.env).filter(([key]) => !/^(GODOT|AI_GAME_DEV|AIGD|XDG_)/.test(key)));
    this.env = { ...clean, HOME: this.home, USERPROFILE: this.home, APPDATA: path.join(this.home, 'AppData'), NODE_OPTIONS: `--import ${pathToFileURL(preload).href}` };
    return this;
  }

  async stop(): Promise<void> {
    await Promise.all([this.cloud.server, this.remote.server, this.local.server, this.auth].map((s) => { s.closeAllConnections(); return new Promise((r) => s.close(r)); }));
    fs.rmSync(this.home, { recursive: true, force: true });
  }

  /** Sign in with an access token that expires in `ttlMs`. */
  signIn(ttlMs = 3_600_000, serverTarget = 'https://ai-game.dev', store = this.store): void {
    store.write({ version: 1, accessToken: STALE, refreshToken: 'refresh-1', expiresAt: new Date(Date.now() + ttlMs).toISOString(), clientId: 'godot-cli', serverTarget });
  }

  /** The project's `.env`; keys without their GODOT_MCP_ prefix. */
  envFile(values: Record<string, string>): void {
    fs.writeFileSync(path.join(this.dir, '.env'), Object.entries(values).map(([key, value]) => `GODOT_MCP_${key}=${value}\n`).join(''));
  }

  /** What the addon saved for the project. */
  addonConfig(config: object): void {
    const data = process.platform === 'win32' ? ['AppData', 'Godot'] : process.platform === 'darwin' ? ['Library', 'Application Support', 'Godot'] : ['.local', 'share', 'godot'];
    const folder = path.join(this.home, ...data, 'app_userdata', 'Game');
    fs.mkdirSync(folder, { recursive: true });
    fs.writeFileSync(path.join(folder, 'godot-mcp-config.json'), JSON.stringify(config));
  }

  /** The enrolled project marker. */
  marker(serverTarget: string): void {
    fs.mkdirSync(path.join(this.dir, '.ai-game-dev'), { recursive: true });
    fs.writeFileSync(path.join(this.dir, '.ai-game-dev', 'project.json'), JSON.stringify({ serverTarget }));
  }

  spawn(args: string[], extra: NodeJS.ProcessEnv = {}) {
    const child = spawn('node', [CLI_PATH, ...args], { stdio: ['ignore', 'pipe', 'pipe'], env: { ...this.env, ...extra } });
    let stdout = '';
    let stderr = '';
    child.stdout.on('data', (d: Buffer) => (stdout += d.toString()));
    child.stderr.on('data', (d: Buffer) => (stderr += d.toString()));
    const timer = setTimeout(() => child.kill('SIGKILL'), CLI_SPAWN_TIMEOUT_MS);
    const done = new Promise<RunResult>((resolve) => child.on('close', (exitCode, signal) => {
      clearTimeout(timer);
      let envelope: RunResult['envelope'];
      try { envelope = JSON.parse(stdout) as RunResult['envelope']; } catch { envelope = undefined; }
      resolve({ exitCode, signal, output: stdout + stderr, envelope });
    }));
    return { child, done };
  }

  /** Runs the CLI; no output may show a token. */
  async run(args: string[], extra?: NodeJS.ProcessEnv): Promise<RunResult> {
    const result = await this.spawn(args, extra).done;
    expect(result.output).not.toContain(SECRET);
    expect(result.output).not.toContain('refresh-');
    return result;
  }

  /** The tokens each server got; a server that got no request is left out. */
  get got(): Record<string, string[]> {
    return Object.fromEntries((['local', 'cloud', 'remote'] as const).filter((name) => this[name].got.length > 0).map((name) => [name, this[name].tokens]));
  }
}

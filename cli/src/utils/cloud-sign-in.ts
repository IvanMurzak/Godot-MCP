// The stored ai-game.dev sign-in of one command: read, renewed ahead of its expiry, and renewed once more when the server
// refuses it.

import * as fs from 'fs';
import * as path from 'path';
import {
  CredentialLockBusyError,
  DEFAULT_CLOUD_BASE_URL,
  MachineCredentialLock,
  describeErrorWithCause,
  type MachineCredentialProvider,
  type MachineCredentialStore,
} from '@baizor/gamedev-cli-core';
import { readCloudToken, readCredentials } from './credentials.js';
import {
  createMachineCredentialProvider,
  hasUsableFamily,
  openMachineStore,
  openProjectStore,
} from './machine-store.js';
import { isSameServer, originOf } from './project-marker.js';
import { renewalSignals } from './signal-hold.js';
import * as ui from './ui.js';
import { verbose } from './ui.js';

/** How long one command waits in all for a locked credential store: longer than another process renews the sign-in (two requests of at most 15 s). */
const STORE_WAIT_MS = 40_000;

/**
 * The time one command run may wait for locked credential stores: 40 s, or its `--timeout` when that is shorter, for all its
 * sign-in reads and renewals together. After it gave up once it only tries, without waiting.
 */
export class StoreWait {
  private left: number;

  /** `limitMs`: the time the command itself still has, asked when a read or a renewal starts. */
  constructor(readonly limitMs: () => number = () => STORE_WAIT_MS) {
    this.left = Math.min(STORE_WAIT_MS, limitMs());
  }

  /** Runs `acquire` with the time it may wait, which ends at `deadline` too. */
  async spend(deadline: number, acquire: (budgetMs: number) => Promise<void>): Promise<void> {
    const started = Date.now();
    try {
      await acquire(Math.max(0, Math.min(this.left, deadline - started)));
      this.left -= Date.now() - started;
    } catch (err) {
      this.left = 0;
      throw err;
    }
  }
}

/**
 * The sign-in a project uses, from the first of these that has one:
 *
 *   1. **Per-project store** `<project>/.ai-game-dev/` (`login --project`). An unusable one is never silently shadowed by
 *      the machine account: that would run the command as a different account than the project chose (04 §1 / F11.4).
 *   2. **Legacy file** `<project>/.godot-mcp/credentials.json` (06 D7): read for one more release, never written, and
 *      migrated on touch into an empty machine store.
 *   3. **Machine store** `~/.ai-game-dev/`.
 *
 * A stored sign-in goes only to the server that issued it (`serverTarget`, by default ai-game.dev). That is checked again after
 * every read and renewal: a `login` to another server may have replaced it meanwhile.
 *
 * Waiting for the store's lock ends at the time limit ({@link StoreWait}), no renewal is sent after the command's own, and a store that cannot be locked (a
 * read-only or full disk) counts as busy: a token that is still valid is then used as it is. A renewal that was sent is
 * always finished: the server may have rotated the refresh token already, and leaving before the new one is saved signs the
 * machine out.
 */
export class CloudSignIn {
  /** Set by {@link read}: there is a sign-in, but for this other server, so it was not used. */
  otherServer: string | undefined;

  private provider: MachineCredentialProvider | undefined;
  /** Whether the store of {@link provider} still has a sign-in for the hub. */
  private stillForHub = () => false;
  private deadline = 0;
  /** The running call sent the refresh token. */
  private sent = false;
  private renewalSent = false;
  private renewed = false;

  constructor(private readonly projectPath: string, private readonly wait: StoreWait = new StoreWait()) {}

  /** The access token for the hub at `hubUrl`, renewed when it is about to expire; undefined when there is no usable one. */
  async read(hubUrl: string): Promise<string | undefined> {
    this.deadline = Date.now() + this.wait.limitMs();
    const projectStore = openProjectStore(this.projectPath);
    const state = projectStore.readState();
    if (state.status === 'unreadable') {
      ui.warn(
        `The per-project credential store (${projectStore.credentialsPath}) is unreadable `
          + `(${state.reason}). Not falling back to the machine credential — `
          + 'run `godot-cli login --project <path>` to re-authorize this project.',
      );
      return undefined;
    }
    if (state.status === 'ok' && hasUsableFamily(state.credentials)) {
      return this.readStore(projectStore, state.credentials.serverTarget, hubUrl);
    }

    const legacyToken = readCloudToken(this.projectPath);
    if (legacyToken) {
      const issuer = readCredentials(this.projectPath)?.cloudBaseUrl;
      if (!this.isFor(hubUrl, issuer)) return undefined;
      await this.migrateLegacy(legacyToken, issuer);
      verbose('Using persisted cloud token (legacy project store read-fallback)');
      return legacyToken;
    }

    const machineStore = openMachineStore();
    const machine = machineStore.readState();
    if (machine.status === 'missing') return undefined;
    return this.readStore(machineStore, machine.status === 'ok' ? machine.credentials.serverTarget : hubUrl, hubUrl);
  }

  /**
   * The new access token after the server refused the one {@link read} returned; undefined when it did not work. One renewal
   * is sent per command, {@link read}'s included: only a call that sent nothing, as the store was locked, may be repeated.
   */
  async renew(): Promise<string | undefined> {
    const provider = this.provider;
    if (!provider || this.renewed || !this.stillForHub()) return undefined;
    this.deadline = Date.now() + this.wait.limitMs();
    const token = await this.call(async () => (await provider.refresh({ family: 'plugin' })).accessToken);
    this.renewed = token !== undefined || this.renewalSent;
    return token !== undefined && this.stillForHub() ? token : undefined;
  }

  private async readStore(store: MachineCredentialStore, issuer: unknown, hubUrl: string): Promise<string | undefined> {
    if (!this.isFor(hubUrl, issuer)) return undefined;
    const warned = new Set<string>(); // `wait-for-ready` tries again and again
    const provider = createMachineCredentialProvider({
      storeDir: store.baseDirectory,
      onWarning: (message) => { if (!warned.has(message)) ui.warn(message); warned.add(message); },
      lock: this.lock(store.baseDirectory),
      fetchImpl: renewalSignals.fetch((...request) => {
        this.sent = true;
        this.renewalSent = true;
        return fetch(...request);
      }),
    });
    this.provider = provider;
    this.stillForHub = () => {
      const state = store.readState();
      return state.status === 'ok' && this.isFor(hubUrl, state.credentials.serverTarget);
    };
    const token = await this.call(() => provider.getAccessToken({ family: 'plugin' }));
    this.renewed = this.renewalSent;
    return token !== undefined && this.stillForHub() ? token : undefined;
  }

  /** Whether a sign-in issued by `issuer` (unset: ai-game.dev) is for `hubUrl`; {@link otherServer} says when not. */
  private isFor(hubUrl: string, issuer: unknown): boolean {
    const server = typeof issuer === 'string' && issuer.trim() ? issuer.trim() : DEFAULT_CLOUD_BASE_URL;
    if (isSameServer(server, hubUrl)) return true;
    this.otherServer = originOf(server) ?? 'another server';
    verbose(`The stored sign-in is for ${this.otherServer}, not for ${hubUrl}: not used`);
    return false;
  }

  private async call(work: () => Promise<string | undefined>): Promise<string | undefined> {
    try {
      return await renewalSignals.run(work);
    } catch (err) {
      // Never token material: cli-core's reasons are safe.
      verbose(`Stored sign-in unusable: ${err instanceof Error ? err.message : String(err)}`);
      return undefined;
    } finally {
      this.sent = false;
    }
  }

  private lock(directory: string): MachineCredentialLock {
    return new TimedLock(directory, this.wait, () => this.deadline, () => this.sent);
  }

  /**
   * F11.2 migrate-on-touch: adopt the legacy credential into the machine store as `families.legacy` (mint client unknown
   * by definition), and ONLY when that store is empty. The legacy file is left untouched. Best-effort: a busy lock or an
   * unreadable store never blocks the command.
   */
  private async migrateLegacy(accessToken: string, issuer: unknown): Promise<void> {
    try {
      const store = openMachineStore();
      if (store.readState().status !== 'missing') return;
      await this.lock(store.baseDirectory).withLock(() => {
        // Double-checked under the lock: a peer may have signed in while we waited.
        if (store.readState().status !== 'missing') return;
        store.writeFamily('legacy', { accessToken }, { serverTarget: typeof issuer === 'string' ? issuer : DEFAULT_CLOUD_BASE_URL });
        verbose('Migrated the legacy project credential into the machine store (families.legacy)');
      });
    } catch (err) {
      verbose(`Legacy credential migration skipped: ${err instanceof Error ? err.message : String(err)}`);
    }
  }
}

/** cli-core takes a folder that is not writable for a lock that another process holds, and would wait for it in vain. */
function isWritable(directory: string): boolean {
  try {
    fs.accessSync(directory, fs.constants.W_OK);
    return true;
  } catch (err) {
    return (err as NodeJS.ErrnoException).code === 'ENOENT'; // created with the lock
  }
}

/** The lock of a credential store, waited for as `wait` allows. Past the `deadline` only a repeat of a `sent` renewal goes on. */
class TimedLock extends MachineCredentialLock {
  constructor(
    private readonly directory: string,
    private readonly wait: StoreWait,
    private readonly deadline: () => number,
    private readonly sent: () => boolean,
  ) {
    super(directory);
  }

  override async withLock<T>(fn: () => T | Promise<T>): Promise<T> {
    let lock!: MachineCredentialLock;
    const busy = () => new CredentialLockBusyError(this.lockPath, 0);
    if (!isWritable(path.dirname(this.lockPath))) throw busy();
    try {
      await this.wait.spend(this.deadline(), (acquireBudgetMs) => {
        lock = new MachineCredentialLock(this.directory, { acquireBudgetMs, onWarning: verbose });
        return lock.acquire();
      });
    } catch (err) {
      if (err instanceof CredentialLockBusyError) throw err;
      verbose(`Cannot lock the credential store: ${describeErrorWithCause(err)}`);
      throw busy();
    }
    try {
      if (!this.sent() && Date.now() >= this.deadline()) throw busy();
      return await fn();
    } finally {
      lock.release();
    }
  }
}

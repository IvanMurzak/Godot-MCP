import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { spawnSync } from 'child_process';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { fileURLToPath } from 'url';

// `scripts/bump-version.mjs` edits the repo it lives in, so each test runs a copy of it in a temporary tree
// that holds the real files it rewrites.
const REPO = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const SCRIPT = 'scripts/bump-version.mjs';
const CHANGELOG = 'cli/CHANGELOG.md';
const FILES = [
  SCRIPT,
  'addons/godot_mcp/plugin.cfg',
  'cli/package.json',
  'cli/package-lock.json',
  'addons/godot_mcp/Runtime/Connection/GodotMcpConnection.cs',
  'addons/godot_mcp/Runtime/GodotMcpRuntime.cs',
  'docs/assetlib/SUBMISSION.md',
  CHANGELOG,
];
const OLDER = '## 0.1.0 - 2026-06-06\n\n- Old.\n';

describe('scripts/bump-version.mjs and cli/CHANGELOG.md', () => {
  let root: string;
  const read = (file: string) => fs.readFileSync(path.join(root, file), 'utf8');
  const writeChangelog = (text: string) => fs.writeFileSync(path.join(root, CHANGELOG), text);
  const bump = (...args: string[]) =>
    spawnSync(process.execPath, [path.join(root, SCRIPT), ...args], { encoding: 'utf8' });

  beforeEach(() => {
    root = fs.mkdtempSync(path.join(os.tmpdir(), 'bump-version-'));
    for (const file of FILES) {
      fs.mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
      fs.copyFileSync(path.join(REPO, file), path.join(root, file));
    }
  });
  afterEach(() => fs.rmSync(root, { recursive: true, force: true }));

  it('moves the unreleased entries under the new version', () => {
    writeChangelog(`# Changelog\n\n## Unreleased\n\n- New.\n  - Detail.\n\n${OLDER}`);
    expect(bump('99.0.0').status).toBe(0);
    const date = '\\d{4}-\\d\\d-\\d\\d';
    expect(read(CHANGELOG)).toMatch(
      new RegExp(`^# Changelog\n\n## Unreleased\n\n## 99\\.0\\.0 - ${date}\n\n- New\\.\n  - Detail\\.\n\n${OLDER}$`),
    );
    expect(read('addons/godot_mcp/plugin.cfg')).toContain('version="99.0.0"');

    // A version without entries gets no section.
    const released = read(CHANGELOG);
    expect(bump('99.0.1').status).toBe(0);
    expect(read(CHANGELOG)).toBe(released);
  });

  it('never adds a second section for a version', () => {
    const before = '## Unreleased\n\n- Newer.\n\n## 99.0.0 - 2026-01-01\n\n- New.\n';
    writeChangelog(before);
    expect(bump('99.0.0').status).toBe(0);
    expect(read(CHANGELOG)).toBe(before);
  });

  it('dates the section today in UTC, also when Unreleased is the last one', () => {
    writeChangelog('## Unreleased\n\n- New.\n');
    const days = [new Date().toISOString().slice(0, 10)];
    expect(bump('99.0.0').status).toBe(0);
    days.push(new Date().toISOString().slice(0, 10));
    expect(days.map((day) => `## Unreleased\n\n## 99.0.0 - ${day}\n\n- New.\n`)).toContain(read(CHANGELOG));
  });

  it('keeps CRLF line endings', () => {
    writeChangelog(`## Unreleased\n\n- New.\n\n${OLDER}`.replace(/\n/g, '\r\n'));
    expect(bump('99.0.0').status).toBe(0);
    expect(read(CHANGELOG)).toMatch(/^## Unreleased\r\n\r\n## 99\.0\.0 - \S+\r\n\r\n- New\.\r\n\r\n## 0\.1\.0/);
    expect(read(CHANGELOG)).not.toMatch(/[^\r]\n/);
  });

  it('leaves the entries unreleased for a pre-release and in a dry run', () => {
    const before = `## Unreleased\n\n- New.\n\n${OLDER}`;
    writeChangelog(before);
    expect(bump('99.0.0', '--dry-run').stdout).toMatch(/\+## 99\.0\.0 - /);
    expect(read(CHANGELOG)).toBe(before);
    expect(bump('99.0.0-beta.1').status).toBe(0);
    expect(read(CHANGELOG)).toBe(before);
  });

  it('fails before it writes anything when the Unreleased heading is missing', () => {
    writeChangelog(`# Changelog\n\n${OLDER}`);
    const cfg = read('addons/godot_mcp/plugin.cfg');
    const result = bump('99.0.0');
    expect(result.status).toBe(1);
    expect(result.stderr).toContain('no "## Unreleased" heading');
    expect(read('addons/godot_mcp/plugin.cfg')).toBe(cfg);
  });
});

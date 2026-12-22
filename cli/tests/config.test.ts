import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import * as fs from 'fs';
import * as path from 'path';
import * as os from 'os';
import {
  getConfigPath,
  getOrCreateConfig,
  readConfig,
  readFeatures,
  updateFeatures,
  writeConfig,
  type GodotMcpFeaturesConfig,
} from '../src/utils/config.js';

describe('features config', () => {
  let tmpDir: string;

  beforeEach(() => {
    tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'godot-cfg-'));
  });
  afterEach(() => {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  });

  it('config path is project-local .godot-mcp/features.json', () => {
    expect(getConfigPath(tmpDir)).toBe(path.join(tmpDir, '.godot-mcp', 'features.json'));
  });

  it('returns null when no config exists', () => {
    expect(readConfig(tmpDir)).toBeNull();
  });

  it('getOrCreateConfig writes a default empty config', () => {
    const cfg = getOrCreateConfig(tmpDir);
    expect(cfg).toEqual({ tools: [], prompts: [], resources: [] });
    expect(fs.existsSync(getConfigPath(tmpDir))).toBe(true);
  });

  it('updateFeatures enables and disables named features', () => {
    const cfg: GodotMcpFeaturesConfig = { tools: [], prompts: [], resources: [] };
    updateFeatures(cfg, 'tools', { enableNames: ['a', 'b'] });
    expect(cfg.tools).toEqual([
      { name: 'a', visible: true },
      { name: 'b', visible: true },
    ]);
    updateFeatures(cfg, 'tools', { disableNames: ['a'] });
    expect(cfg.tools).toContainEqual({ name: 'a', visible: false });
    expect(cfg.tools).toContainEqual({ name: 'b', visible: true });
  });

  it('updateFeatures enableAll / disableAll covers every item, also the ones the file did not list', () => {
    const cfg: GodotMcpFeaturesConfig = { tools: [{ name: 'a', visible: true }] };
    updateFeatures(cfg, 'tools', { disableAll: true });
    expect(cfg.tools).toEqual([{ name: '*', visible: false }]);
    updateFeatures(cfg, 'tools', { enableAll: true });
    expect(cfg.tools).toEqual([{ name: '*', visible: true }]);
  });

  it('updateFeatures applies the names on top of disableAll', () => {
    const cfg: GodotMcpFeaturesConfig = {};
    updateFeatures(cfg, 'tools', { disableAll: true, enableNames: ['a'] });
    expect(cfg.tools).toEqual([{ name: '*', visible: false }, { name: 'a', visible: true }]);
  });

  it('reads a repeated name as its last entry, as the addon does', () => {
    const cfg: GodotMcpFeaturesConfig = { tools: [{ name: 'a', visible: true }, { name: 'a', visible: false }] };
    expect(readFeatures(cfg.tools)).toEqual([{ name: 'a', visible: false }]);
    updateFeatures(cfg, 'tools', { enableNames: ['a'] });
    expect(cfg.tools).toEqual([{ name: 'a', visible: true }]);
  });

  it.each(['[]', 'null', '1'])('refuses a file whose root is not an object: %s', (json) => {
    fs.mkdirSync(path.dirname(getConfigPath(tmpDir)), { recursive: true });
    fs.writeFileSync(getConfigPath(tmpDir), json);
    expect(() => readConfig(tmpDir)).toThrow('The root is not a JSON object');
  });

  it('round-trips through write/read', () => {
    const cfg = getOrCreateConfig(tmpDir);
    updateFeatures(cfg, 'resources', { enableNames: ['res-a'] });
    writeConfig(tmpDir, cfg);
    const reread = readConfig(tmpDir);
    expect(reread?.resources).toContainEqual({ name: 'res-a', visible: true });
  });
});

describe('features.json written before the Enabled -> Visible rename', () => {
  it('reads the old enabled key, and visible wins when both are present', () => {
    expect(readFeatures([{ name: 'a', enabled: false }, { name: 'b', enabled: true, visible: false }])).toEqual([
      { name: 'a', visible: false },
      { name: 'b', visible: false },
    ]);
  });

  it('writes visible when it updates an old file', () => {
    const cfg: GodotMcpFeaturesConfig = { tools: [{ name: 'a', enabled: false } as never] };
    updateFeatures(cfg, 'tools', { enableNames: ['b'] });
    expect(cfg.tools).toEqual([
      { name: 'a', visible: false },
      { name: 'b', visible: true },
    ]);
  });
});

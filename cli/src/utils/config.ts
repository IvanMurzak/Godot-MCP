import * as fs from 'fs';
import * as path from 'path';

/**
 * Project-local list of which tools/prompts/resources are visible (listed to
 * MCP clients) or hidden, small enough to commit alongside the project. The
 * addon reads it when the editor starts (`GodotMcpProjectFeatures.cs`): an entry
 * here wins over the choice the dock saved in `user://godot-mcp-config.json`, and a
 * dock toggle of an item listed here updates this file. The entry named
 * {@link ALL_FEATURES} covers every item without an entry of its own.
 * Visibility is not an access control: a hidden tool still runs through
 * tools/call. Entries are written as `{ name, visible }`; a file written before
 * the rename (`{ name, enabled }`) is still read.
 */
export const CONFIG_RELATIVE_PATH = '.godot-mcp/features.json';

/** The entry name that stands for every item without its own entry (`--disable-all-tools`). */
export const ALL_FEATURES = '*';

export interface McpFeature {
  name: string;
  visible: boolean;
}

/**
 * The well-formed entries of a feature group, as `{ name, visible }`. Accepts the pre-rename key `enabled`;
 * `visible` wins when both are present. A repeated name is one entry, the last one, as the addon reads it. Anything else (non-objects, a non-string name, no boolean flag) is dropped.
 */
export function readFeatures(raw: unknown): McpFeature[] {
  if (!Array.isArray(raw)) return [];
  const features = new Map<string, McpFeature>();
  for (const entry of raw as unknown[]) {
    if (typeof entry !== 'object' || entry === null) continue;
    const { name, visible, enabled } = entry as { name?: unknown; visible?: unknown; enabled?: unknown };
    if (typeof name !== 'string') continue;
    const flag = typeof visible === 'boolean' ? visible : typeof enabled === 'boolean' ? enabled : undefined;
    if (flag === undefined) continue;
    features.set(name, { name, visible: flag });
  }
  return [...features.values()];
}

export interface GodotMcpFeaturesConfig {
  tools?: McpFeature[];
  prompts?: McpFeature[];
  resources?: McpFeature[];
  [key: string]: unknown;
}

export function getConfigPath(projectPath: string): string {
  return path.join(projectPath, CONFIG_RELATIVE_PATH);
}

/** Create a default (empty) features config. */
export function createDefaultConfig(): GodotMcpFeaturesConfig {
  return { tools: [], prompts: [], resources: [] };
}

/** Read the features config from a project. Returns null when absent. */
export function readConfig(projectPath: string): GodotMcpFeaturesConfig | null {
  const configPath = getConfigPath(projectPath);
  if (!fs.existsSync(configPath)) {
    return null;
  }
  const json = fs.readFileSync(configPath, 'utf-8');
  try {
    const parsed: unknown = JSON.parse(json);
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
      throw new SyntaxError('The root is not a JSON object.');
    }
    return parsed as GodotMcpFeaturesConfig;
  } catch (err) {
    if (err instanceof SyntaxError) {
      throw new SyntaxError(`Malformed JSON in config file: ${configPath}\n${err.message}`);
    }
    throw err;
  }
}

/** Write the features config, creating the parent directory if needed. */
export function writeConfig(projectPath: string, config: GodotMcpFeaturesConfig): void {
  const configPath = getConfigPath(projectPath);
  const dir = path.dirname(configPath);
  if (!fs.existsSync(dir)) {
    fs.mkdirSync(dir, { recursive: true });
  }
  fs.writeFileSync(configPath, JSON.stringify(config, null, 2) + '\n');
}

/** Read the config, creating it with defaults if it does not exist. */
export function getOrCreateConfig(projectPath: string): GodotMcpFeaturesConfig {
  if (fs.existsSync(getConfigPath(projectPath))) {
    return readConfig(projectPath) as GodotMcpFeaturesConfig;
  }
  const config = createDefaultConfig();
  writeConfig(projectPath, config);
  return config;
}

/**
 * Update a feature group (tools / prompts / resources) in the config.
 *   - enableNames: set these to visible=true
 *   - disableNames: set these to visible=false (hidden)
 *   - enableAll / disableAll: replace the group with one ALL_FEATURES entry; the names given in the same
 *     call are applied on top (`--disable-all-tools --enable-tools a` leaves only `a` visible)
 */
export function updateFeatures(
  config: GodotMcpFeaturesConfig,
  featureType: 'tools' | 'prompts' | 'resources',
  options: {
    enableNames?: string[];
    disableNames?: string[];
    enableAll?: boolean;
    disableAll?: boolean;
  },
): void {
  const all = options.enableAll || options.disableAll;
  const features = all
    ? [{ name: ALL_FEATURES, visible: options.enableAll === true }]
    : readFeatures(config[featureType]);

  if (options.enableNames) {
    for (const name of options.enableNames) {
      const existing = features.find((f) => f.name === name);
      if (existing) existing.visible = true;
      else features.push({ name, visible: true });
    }
  }

  if (options.disableNames) {
    for (const name of options.disableNames) {
      const existing = features.find((f) => f.name === name);
      if (existing) existing.visible = false;
      else features.push({ name, visible: false });
    }
  }

  config[featureType] = features;
}

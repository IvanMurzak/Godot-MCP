import * as fs from 'fs';
import * as path from 'path';

/**
 * The plugin.cfg resource path Godot uses to identify the godot_mcp addon in
 * the `[editor_plugins]` `enabled` array.
 */
export const GODOT_MCP_PLUGIN_PATH = 'res://addons/godot_mcp/plugin.cfg';

/** Absolute path to a project's `project.godot` manifest. */
export function projectGodotPath(projectRoot: string): string {
  return path.join(projectRoot, 'project.godot');
}

/** True when `<projectRoot>/project.godot` exists. */
export function isGodotProjectRoot(projectRoot: string): boolean {
  return fs.existsSync(projectGodotPath(projectRoot));
}

/**
 * Parse the `enabled=PackedStringArray("a", "b")` entry inside the
 * `[editor_plugins]` section of a `project.godot` file body, returning the
 * ordered list of enabled plugin.cfg paths. Returns an empty array when the
 * section or the `enabled` key is absent.
 *
 * Pure — operates on the file text only. Exported for unit tests.
 */
export function parseEnabledPlugins(projectGodotText: string): string[] {
  const section = extractEditorPluginsSection(projectGodotText);
  if (section === null) return [];

  const match = section.match(/enabled\s*=\s*PackedStringArray\(([^)]*)\)/);
  if (!match) return [];

  const inner = match[1];
  const paths: string[] = [];
  // Match each double-quoted string literal in the array.
  const re = /"([^"]*)"/g;
  let m: RegExpExecArray | null;
  while ((m = re.exec(inner)) !== null) {
    paths.push(m[1]);
  }
  return paths;
}

/**
 * Extract the raw text of the `[editor_plugins]` section (everything between
 * its header and the next `[section]` header or EOF). Returns null when the
 * section is absent.
 */
function extractEditorPluginsSection(text: string): string | null {
  const lines = text.split('\n');
  const headerIdx = lines.findIndex((l) => l.trim() === '[editor_plugins]');
  if (headerIdx === -1) return null;

  let endIdx = headerIdx + 1;
  while (endIdx < lines.length && !lines[endIdx].trim().startsWith('[')) {
    endIdx++;
  }
  return lines.slice(headerIdx + 1, endIdx).join('\n');
}

/**
 * Render a PackedStringArray literal from a list of plugin paths.
 */
function renderEnabledLine(paths: string[]): string {
  const quoted = paths.map((p) => `"${p}"`).join(', ');
  return `enabled=PackedStringArray(${quoted})`;
}

export type PluginToggleResult =
  | { kind: 'changed'; enabled: string[] }
  | { kind: 'unchanged'; enabled: string[] };

/**
 * Return a new `project.godot` body with the godot_mcp plugin path added to
 * (enable) or removed from (disable) the `[editor_plugins]` `enabled` array.
 *
 * - Creates the `[editor_plugins]` section / `enabled` line when enabling and
 *   they are absent.
 * - Idempotent: enabling an already-enabled plugin (or disabling an
 *   already-disabled one) returns `{ kind: 'unchanged' }` with the original
 *   text untouched.
 *
 * Pure — returns the new text; never touches the filesystem. Exported for
 * unit tests.
 */
export function togglePluginInText(
  projectGodotText: string,
  enable: boolean,
  pluginPath: string = GODOT_MCP_PLUGIN_PATH,
): { text: string } & PluginToggleResult {
  const current = parseEnabledPlugins(projectGodotText);
  const has = current.includes(pluginPath);

  if (enable && has) {
    return { text: projectGodotText, kind: 'unchanged', enabled: current };
  }
  if (!enable && !has) {
    return { text: projectGodotText, kind: 'unchanged', enabled: current };
  }

  const next = enable
    ? [...current, pluginPath]
    : current.filter((p) => p !== pluginPath);

  const newText = writeEnabledArray(projectGodotText, next);
  return { text: newText, kind: 'changed', enabled: next };
}

/**
 * Write the `enabled=PackedStringArray(...)` line into the `[editor_plugins]`
 * section, creating the section/line if needed. The Godot `[editor_plugins]`
 * section is conventionally written with a blank line between the header and
 * the `enabled` line; this preserves that shape on creation.
 */
function writeEnabledArray(text: string, paths: string[]): string {
  const lines = text.split('\n');
  const headerIdx = lines.findIndex((l) => l.trim() === '[editor_plugins]');
  const enabledLine = renderEnabledLine(paths);

  if (headerIdx === -1) {
    // Append a fresh [editor_plugins] section.
    const prefix = text.length > 0 && !text.endsWith('\n') ? '\n' : '';
    const sep = text.trim().length > 0 ? '\n' : '';
    return `${text}${prefix}${sep}[editor_plugins]\n\n${enabledLine}\n`;
  }

  // Find an existing `enabled` line within the section.
  let endIdx = headerIdx + 1;
  while (endIdx < lines.length && !lines[endIdx].trim().startsWith('[')) {
    endIdx++;
  }
  const enabledIdx = lines.findIndex(
    (l, i) => i > headerIdx && i < endIdx && /^\s*enabled\s*=/.test(l),
  );

  if (enabledIdx >= 0) {
    lines[enabledIdx] = enabledLine;
  } else {
    // Insert after the header (and a following blank line if present).
    const insertAt = headerIdx + 1 < lines.length && lines[headerIdx + 1].trim() === ''
      ? headerIdx + 2
      : headerIdx + 1;
    lines.splice(insertAt, 0, enabledLine);
  }

  return lines.join('\n');
}

/** One `key=value` of a `project.godot`: the value as written, and the 1-based line its key is on. */
export interface ProjectSetting {
  raw: string;
  line: number;
}

/**
 * Every setting of a `project.godot` body by its full name (`dotnet/project/assembly_name`), the last one winning as in
 * Godot. Follows strings, brackets and `;` comments, so text inside a multi-line value is never read as a setting.
 * Pure.
 */
export function readProjectSettings(projectGodotText: string): Map<string, ProjectSetting> {
  const text = projectGodotText;
  const settings = new Map<string, ProjectSetting>();
  let section = '';
  let pos = 0;
  let line = 1;
  let countedTo = 0;
  const lineAt = (offset: number): number => {
    for (; countedTo < offset; countedTo++) if (text[countedTo] === '\n') line++;
    return line;
  };
  const endOfLine = (from: number): number => {
    const end = text.indexOf('\n', from);
    return end === -1 ? text.length : end;
  };

  while (pos < text.length) {
    const c = text[pos];
    if (/[\s\uFEFF]/.test(c)) {
      pos++;
    } else if (c === ';') {
      pos = endOfLine(pos);
    } else if (c === '[') {
      const close = text.indexOf(']', pos);
      if (close === -1) break;
      section = text.slice(pos + 1, close).trim();
      pos = close + 1;
    } else {
      const equals = text.indexOf('=', pos);
      if (equals === -1) break;
      const key = text.slice(pos, equals).replace(/\s+/g, '');
      const keyLine = lineAt(pos);
      const end = endOfValue(text, equals + 1);
      settings.set(section === '' ? key : `${section}/${key}`, { raw: text.slice(equals + 1, end).trim(), line: keyLine });
      pos = end;
    }
  }
  return settings;
}

/** Where the value starting at `from` ends: the line end or a comment, outside strings and brackets. */
function endOfValue(text: string, from: number): number {
  let depth = 0;
  let inString = false;
  for (let i = from; i < text.length; i++) {
    const c = text[i];
    if (inString) {
      if (c === '\\') i++;
      else if (c === '"') inString = false;
    } else if (c === '"') inString = true;
    else if ('([{'.includes(c)) depth++;
    else if (')]}'.includes(c)) depth--;
    else if (depth <= 0 && (c === '\n' || c === ';')) return i;
  }
  return text.length;
}

/** The text of a quoted Godot value (`"…"` or `&"…"`), or null when `raw` is something else. Pure. */
export function parseGodotString(raw: string): string | null {
  const match = /^&?"((?:[^"\\]|\\[\s\S])*)"$/.exec(raw);
  if (!match) return null;
  const control: Record<string, string> = { b: '\b', t: '\t', n: '\n', f: '\f', r: '\r' };
  return match[1].replace(/\\(?:u([0-9a-fA-F]{4})|U([0-9a-fA-F]{6})|([\s\S]))/g, (whole, u4?: string, u6?: string, char?: string) => {
    if (char !== undefined) return control[char] ?? char;
    const code = parseInt((u4 ?? u6)!, 16);
    return code <= 0x10ffff ? String.fromCodePoint(code) : whole;
  });
}

/**
 * Escape a string for embedding inside a double-quoted Godot `ConfigFile`
 * value (the `project.godot` format): backslash -> `\\` and double-quote ->
 * `\"`. Without this, a name containing `"` or `\` produces a `project.godot`
 * Godot cannot parse — or, worse, lets a crafted name inject arbitrary config
 * keys. Pure. Exported for unit tests.
 */
export function escapeGodotConfigString(value: string): string {
  return value.replace(/\\/g, '\\\\').replace(/"/g, '\\"');
}

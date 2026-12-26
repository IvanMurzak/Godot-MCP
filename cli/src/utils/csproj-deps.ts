import { isNewerVersion } from '@baizor/gamedev-cli-core';
import {
  ADDON_PACKAGE_REFERENCES,
  ADDON_EMBEDDED_RESOURCES,
  CODE_EXEC_IN_GAME_CONDITION,
  EDITOR_ONLY_CONDITION,
  COMPANION_PACKAGES,
  RETIRED_PACKAGES,
  canonicalCondition,
  type AddonPackageReference,
  type AddonEmbeddedResource,
} from './addon-deps.js';

/**
 * Idempotently reconcile a Godot consumer `.csproj`'s `<PackageReference>`s so it
 * declares the addon's required NuGet pins (`requiredRefs`; default: `addon-deps.ts`).
 *
 * Pure: operates on the csproj TEXT and returns the new text + what changed; never
 * touches the filesystem. Exported for unit tests. Handles, idempotently:
 *  - a project with NO `<ItemGroup>` at all (appends one before `</Project>`);
 *  - a project that already declares both pins at the right version (no change);
 *  - a project that declares one or both at a DIFFERENT version (reconciles in place);
 *  - a project that declares only one of the two (adds the missing one);
 *  - an editor-only package declared without a Condition (adds the editor-only Condition, see `desiredCondition`).
 *
 * It deliberately does a minimal, well-scoped text edit rather than a full XML
 * parse/serialize, to preserve the rest of the consumer's csproj formatting
 * verbatim. The `<PackageReference Include="..." />` shape it reads/writes is the
 * single self-closing form the scaffold and the addon README both use.
 */

export type CsprojPatchChange =
  | { id: string; action: 'added'; version: string }
  | { id: string; action: 'updated'; from: string; version: string }
  | { id: string; action: 'unchanged'; version: string }
  | { id: string; action: 'removed'; version: string };

export interface CsprojPatchResult {
  /** The new csproj text (identical to input when nothing changed). */
  text: string;
  /** True when the text was modified. */
  changed: boolean;
  /** One entry per required package describing what happened to it. */
  changes: CsprojPatchChange[];
}

export type CsprojEmbedChange =
  | { include: string; action: 'added'; logicalName: string }
  | { include: string; action: 'updated'; from: string; logicalName: string }
  | { include: string; action: 'unchanged'; logicalName: string };

export interface CsprojEmbedResult {
  /** The new csproj text (identical to input when nothing changed). */
  text: string;
  /** True when the text was modified. */
  changed: boolean;
  /** One entry per required embedded resource describing what happened to it. */
  changes: CsprojEmbedChange[];
}

/** Escape a string for use inside a RegExp source. */
function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/**
 * Match an existing `<PackageReference Include="<id>" Version="<ver>" />` element
 * for a specific package id, capturing the whole element and its version, in
 * either attribute order (`Include` before or after `Version`). The element may
 * also be a `<PackageReference ...></PackageReference>` open/close pair.
 */
function packageRefRegex(id: string): RegExp {
  const escId = escapeRegExp(id);
  // <PackageReference ... Include="id" ... Version="x" ... /> (Include before Version)
  // or Version before Include. Two alternations cover both orders; either may end
  // with a self-close `/>` or an explicit `></PackageReference>`.
  return new RegExp(
    `<PackageReference\\b[^>]*?\\bInclude\\s*=\\s*"${escId}"[^>]*?\\bVersion\\s*=\\s*"([^"]*)"[^>]*?(?:/>|></PackageReference>)` +
      `|` +
      `<PackageReference\\b[^>]*?\\bVersion\\s*=\\s*"([^"]*)"[^>]*?\\bInclude\\s*=\\s*"${escId}"[^>]*?(?:/>|></PackageReference>)`,
    'i',
  );
}

/**
 * Match an existing `<EmbeddedResource ... Include="<include>" ... />` element for a
 * specific file path, capturing the whole element (in either attribute order, and
 * whether self-closed `/>` or an explicit `></EmbeddedResource>` pair). The
 * `LogicalName` is extracted from the captured element text separately so the regex
 * stays order-agnostic and tolerant of an absent `LogicalName`.
 */
function embeddedResourceRegex(include: string): RegExp {
  const escInclude = escapeRegExp(include);
  return new RegExp(
    `<EmbeddedResource\\b[^>]*?\\bInclude\\s*=\\s*"${escInclude}"[^>]*?(?:/>|></EmbeddedResource>)`,
    'i',
  );
}

/** Render the self-closing element for a reference, with its Condition when it has one. */
function renderRef(ref: AddonPackageReference, condition: string | undefined): string {
  const conditionAttr = condition === undefined ? '' : ` Condition="${condition}"`;
  return `<PackageReference Include="${ref.id}" Version="${ref.version}"${conditionAttr} />`;
}

/**
 * Rewrite an existing element's Version and Condition in place, keeping every other attribute the project set
 * (`PrivateAssets`, `IncludeAssets`, ...) and its attribute order.
 */
function patchRef(element: string, version: string, condition: string | undefined): string {
  const conditionRe = /\s+Condition\s*=\s*"[^"]*"/i;
  // Function replacers throughout: a Condition holds `$`.
  let out = element.replace(/(\bVersion\s*=\s*")[^"]*"/i, (_m, head: string) => `${head}${version}"`);
  if (condition === undefined) return out.replace(conditionRe, '');
  if (conditionRe.test(out)) return out.replace(conditionRe, () => ` Condition="${condition}"`);
  out = out.replace(/\s*(\/>|><\/PackageReference>)$/i, (_m, end: string) =>
    ` Condition="${condition}"${end === '/>' ? ' />' : end}`,
  );
  return out;
}

/**
 * The packages this CLI knows as editor-only now or in an older addon (an older addon's manifest may not mark them):
 * a canonical Condition an older install wrote on one is install-plugin's own, not the project's. RQL was editor-only
 * until it became the value layer of in-game tools too.
 */
const KNOWN_EDITOR_ONLY_IDS = new Set([
  ...ADDON_PACKAGE_REFERENCES.filter((r) => r.editorOnly).map((r) => r.id),
  'com.IvanMurzak.Rql',
]);

/** The Conditions `install-plugin` writes; any other Condition on an element is the project's own. */
const CANONICAL_CONDITIONS: ReadonlySet<string> = new Set([EDITOR_ONLY_CONDITION, CODE_EXEC_IN_GAME_CONDITION]);

/**
 * The Condition a reference's element should carry, given the one it has (`undefined` for a new element): a missing or
 * canonical Condition becomes the reference's canonical one (dropped for a known editor-only package the addon now needs
 * in exports); any other Condition is the project's own and stays. Cases: `csproj-deps.test.ts`.
 */
function desiredCondition(ref: AddonPackageReference, existing: string | undefined): string | undefined {
  const canonical = existing === undefined || CANONICAL_CONDITIONS.has(existing);
  if (ref.editorOnly) return canonical ? canonicalCondition(ref) : existing;
  return canonical && KNOWN_EDITOR_ONLY_IDS.has(ref.id) ? undefined : existing;
}

/** The Condition this addon's embed elements carry: `Exists('<include>')`. */
function desiredEmbedCondition(res: AddonEmbeddedResource): string {
  return `Exists('${res.include}')`;
}

/** Render the canonical self-closing element for a required embedded resource. */
function renderEmbed(res: AddonEmbeddedResource): string {
  return `<EmbeddedResource Include="${res.include}" LogicalName="${res.logicalName}" Condition="${desiredEmbedCondition(res)}" />`;
}

/** Append an attribute to an existing `<EmbeddedResource ...>` element (self-closing or with an end tag). */
function addEmbedAttribute(element: string, attribute: string): string {
  return element.replace(/\s*(\/>|><\/EmbeddedResource>)$/i, (_m, end: string) =>
    ` ${attribute}${end === '/>' ? ' />' : end}`,
  );
}

/**
 * Detect the indentation used by the FIRST existing `<PackageReference>` /
 * `<EmbeddedResource>` (or fall back to 4 spaces) so appended/inserted elements
 * match the consumer's style.
 */
function detectIndent(text: string): string {
  const m = text.match(/\n([ \t]*)<(?:PackageReference|EmbeddedResource)\b/);
  return m ? m[1] : '    ';
}

/**
 * Detect the dominant line ending of the csproj so inserted/appended XML matches
 * it (a CRLF csproj should not gain bare-LF lines). Returns `\r\n` when CRLF
 * line endings outnumber bare-LF ones, else `\n`.
 */
function detectEol(text: string): '\n' | '\r\n' {
  const crlf = (text.match(/\r\n/g) ?? []).length;
  const lf = (text.match(/\n/g) ?? []).length - crlf;
  return crlf > lf ? '\r\n' : '\n';
}

export function addAddonPackageReferences(
  csprojText: string,
  requiredRefs: readonly AddonPackageReference[] = ADDON_PACKAGE_REFERENCES,
): CsprojPatchResult {
  const changes: CsprojPatchChange[] = [];
  let text = csprojText;
  const indent = detectIndent(text);
  const eol = detectEol(text);

  // First pass: reconcile any references that already exist (possibly at a
  // different version). Collect the ones still missing for the append pass.
  const missing: AddonPackageReference[] = [];

  for (const ref of requiredRefs) {
    const re = packageRefRegex(ref.id);
    const match = text.match(re);
    if (!match) {
      missing.push(ref);
      continue;
    }
    const existingVersion = match[1] ?? match[2] ?? '';
    const existingCondition = /\bCondition\s*=\s*"([^"]*)"/i.exec(match[0])?.[1];
    // A third-party package (Roslyn) the project already uses at a newer version keeps its version and, unless an older
    // install wrote one of our canonical Conditions, its Condition: the addon needs "at least" (the source-only
    // Code-Exec adapter compiles against Roslyn 3.8+), and a downgrade, or making it editor-only, would break the
    // project's own use. A canonical Condition still moves to the current canonical one (editor-only -> in-game opt-in).
    if (!ref.id.startsWith('com.IvanMurzak.') && isNewerVersion(ref.version, existingVersion)) {
      const migrated =
        ref.editorOnly && existingCondition !== undefined && CANONICAL_CONDITIONS.has(existingCondition)
          ? canonicalCondition(ref)
          : existingCondition;
      if (migrated === existingCondition) {
        changes.push({ id: ref.id, action: 'unchanged', version: existingVersion });
      } else {
        const patched = patchRef(match[0], existingVersion, migrated);
        text = text.replace(re, () => patched);
        changes.push({ id: ref.id, action: 'updated', from: existingVersion, version: existingVersion });
      }
      continue;
    }
    const condition = desiredCondition(ref, existingCondition);
    if (existingVersion === ref.version && condition === existingCondition) {
      changes.push({ id: ref.id, action: 'unchanged', version: ref.version });
      continue;
    }
    // Reconcile in place: patch Version / Condition, keeping the element's other attributes.
    const patched = patchRef(match[0], ref.version, condition);
    text = text.replace(re, () => patched);
    changes.push({ id: ref.id, action: 'updated', from: existingVersion, version: ref.version });
  }

  // Second pass: add the missing references. Prefer an existing <ItemGroup> that
  // already holds a <PackageReference> (group them together); else append a fresh
  // <ItemGroup> just before </Project>.
  if (missing.length > 0) {
    const block = missing.map((ref) => `${indent}${renderRef(ref, desiredCondition(ref, undefined))}`).join(eol);

    const pkgItemGroupClose = findPackageReferenceItemGroupClose(text);
    if (pkgItemGroupClose !== -1) {
      // Insert the missing refs just before that ItemGroup's closing tag.
      text = `${text.slice(0, pkgItemGroupClose)}${block}${eol}${text.slice(pkgItemGroupClose)}`;
    } else {
      // No PackageReference ItemGroup — append a new one before </Project>.
      const groupIndent = indent.length >= 2 ? indent.slice(0, Math.floor(indent.length / 2)) : '  ';
      const newGroup = `${groupIndent}<ItemGroup>${eol}${block}${eol}${groupIndent}</ItemGroup>${eol}`;
      const closeIdx = text.lastIndexOf('</Project>');
      if (closeIdx === -1) {
        // Not a recognizable csproj; append best-effort at EOF.
        text = `${text}${eol}${newGroup}`;
      } else {
        text = `${text.slice(0, closeIdx)}${newGroup}${text.slice(closeIdx)}`;
      }
    }

    for (const ref of missing) {
      changes.push({ id: ref.id, action: 'added', version: ref.version });
    }
  }

  // Restore the required-order in `changes` to match `requiredRefs` for stable output.
  const orderedChanges = requiredRefs
    .map((ref) => changes.find((c) => c.id === ref.id))
    .filter((c): c is CsprojPatchChange => c !== undefined);

  return {
    text,
    changed: orderedChanges.some((c) => c.action !== 'unchanged'),
    changes: orderedChanges,
  };
}

/**
 * Remove the references to `RETIRED_PACKAGES` from a csproj text: with both, the project has every moved type twice and does
 * not compile. One stays that the installed addon needs (`requiredRefs`, an addon older than the move), that only forwards
 * types (`forwardsFrom`), or that is commented out. Likewise `COMPANION_PACKAGES` of an addon that has none. Pure; an
 * `<ItemGroup>` left empty goes too.
 */
export function removeRetiredPackageReferences(
  csprojText: string,
  requiredRefs: readonly AddonPackageReference[] = ADDON_PACKAGE_REFERENCES,
): CsprojPatchResult {
  const requires = (id: string): boolean => requiredRefs.some((ref) => ref.id.toLowerCase() === id.toLowerCase());
  // Lower-case id -> the version from which the package may stay ('' = none).
  const unwanted = new Map<string, string>();
  for (const r of RETIRED_PACKAGES) if (!requires(r.package)) unwanted.set(r.package.toLowerCase(), r.forwardsFrom);
  for (const c of COMPANION_PACKAGES) if (!requires(c.package) && requires(c.of)) unwanted.set(c.package.toLowerCase(), '');

  const changes: CsprojPatchChange[] = [];
  // A comment, or a reference with its line: self-closing, or with a closing tag (it may hold <Version> / <ExcludeAssets>).
  const element = /<!--[\s\S]*?-->|(?:\r?\n[ \t]*)?<PackageReference\b(?:"[^"]*"|'[^']*'|[^"'>])*(?:\/>|(?<!\/)>[\s\S]*?<\/PackageReference\s*>)/gi;
  const text = csprojText.replace(element, (match) => {
    if (match.startsWith('<!--')) return match;
    const include = /\bInclude\s*=\s*(["'])(.*?)\1/i.exec(match)?.[2].trim();
    const staysFrom = include === undefined ? undefined : unwanted.get(include.toLowerCase());
    if (include === undefined || staysFrom === undefined) return match;
    const version = (
      /\bVersion(?:Override)?\s*=\s*(["'])(.*?)\1/i.exec(match)?.[2] ?? /<Version(?:Override)?\b[^>]*>(.*?)<\//is.exec(match)?.[1] ?? ''
    ).trim();
    const lowest = /^[[(]?\s*(\d[\w.+-]*)/.exec(version)?.[1];
    if (staysFrom !== '' && lowest !== undefined && !isNewerVersion(lowest, staysFrom)) return match;
    changes.push({ id: include, action: 'removed', version });
    return '';
  });
  if (changes.length === 0) return { text: csprojText, changed: false, changes };
  return { text: text.replace(/(?:\r?\n)?[ \t]*<ItemGroup>\s*<\/ItemGroup>/gi, ''), changed: true, changes };
}

/**
 * Idempotently reconcile a Godot consumer `.csproj`'s `<EmbeddedResource>`s so it
 * declares exactly the addon's required embeds (see `addon-deps.ts`
 * `ADDON_EMBEDDED_RESOURCES`). Pure (operates on csproj TEXT, never touches the
 * filesystem) and exported for unit tests. Sibling of `addAddonPackageReferences`.
 * Handles, idempotently:
 *  - a project with NO `<EmbeddedResource>` ItemGroup (groups into one, else appends
 *    a fresh `<ItemGroup>` before `</Project>`);
 *  - a project that already embeds the resource with the right LogicalName (no change);
 *  - a project that embeds the same Include with a DIFFERENT LogicalName (reconciles
 *    in place);
 *  - an element written by an older CLI with no Condition (upgraded in place to
 *    `Condition="Exists('<include>')"` — an unconditional item breaks the build with
 *    CS1566 when the gitignored addon dir is absent); a project's own Condition stays;
 * Re-running `install-plugin` therefore never duplicates the `<EmbeddedResource>`.
 */
export function addAddonEmbeddedResources(
  csprojText: string,
  requiredResources: readonly AddonEmbeddedResource[] = ADDON_EMBEDDED_RESOURCES,
): CsprojEmbedResult {
  const changes: CsprojEmbedChange[] = [];
  let text = csprojText;
  const indent = detectIndent(text);
  const eol = detectEol(text);

  // First pass: reconcile any embeds that already exist (possibly with a different
  // LogicalName). Collect the ones still missing for the append pass.
  const missing: AddonEmbeddedResource[] = [];

  for (const res of requiredResources) {
    const re = embeddedResourceRegex(res.include);
    const match = text.match(re);
    if (!match) {
      missing.push(res);
      continue;
    }
    // Attributes in either quote style. A Condition already on the element (any Condition) is the project's own
    // and stays; a missing one gets the `Exists()` guard (an older CLI wrote the element unconditionally).
    const element = match[0];
    const logicalMatch = /\bLogicalName\s*=\s*(["'])(.*?)\1/is.exec(element);
    const existingLogical = logicalMatch ? logicalMatch[2] : '';
    const hasCondition = /\bCondition\s*=\s*(["']).*?\1/is.test(element);
    if (existingLogical === res.logicalName && hasCondition) {
      changes.push({ include: res.include, action: 'unchanged', logicalName: res.logicalName });
      continue;
    }
    // Patch in place, keeping every other attribute. Function replacers: attribute values may hold `$'` / `$&`.
    let patched = element;
    if (logicalMatch) {
      if (existingLogical !== res.logicalName) {
        patched = patched.replace(logicalMatch[0], () => `LogicalName="${res.logicalName}"`);
      }
    } else {
      patched = addEmbedAttribute(patched, `LogicalName="${res.logicalName}"`);
    }
    if (!hasCondition) patched = addEmbedAttribute(patched, `Condition="${desiredEmbedCondition(res)}"`);
    text = text.replace(re, () => patched);
    changes.push({ include: res.include, action: 'updated', from: existingLogical, logicalName: res.logicalName });
  }

  // Second pass: add the missing embeds. Prefer an existing <ItemGroup> that already
  // holds an <EmbeddedResource> (group them together); else append a fresh
  // <ItemGroup> just before </Project>. Deliberately NOT grouped with the
  // PackageReference ItemGroup — the addon's own csproj keeps the two in separate
  // groups, and this keeps the scaffold's layout identical.
  if (missing.length > 0) {
    const block = missing.map((res) => `${indent}${renderEmbed(res)}`).join(eol);

    const embedItemGroupClose = findItemGroupCloseContaining(text, /<EmbeddedResource\b/i);
    if (embedItemGroupClose !== -1) {
      text = `${text.slice(0, embedItemGroupClose)}${block}${eol}${text.slice(embedItemGroupClose)}`;
    } else {
      const groupIndent = indent.length >= 2 ? indent.slice(0, Math.floor(indent.length / 2)) : '  ';
      const newGroup = `${groupIndent}<ItemGroup>${eol}${block}${eol}${groupIndent}</ItemGroup>${eol}`;
      const closeIdx = text.lastIndexOf('</Project>');
      if (closeIdx === -1) {
        text = `${text}${eol}${newGroup}`;
      } else {
        text = `${text.slice(0, closeIdx)}${newGroup}${text.slice(closeIdx)}`;
      }
    }

    for (const res of missing) {
      changes.push({ include: res.include, action: 'added', logicalName: res.logicalName });
    }
  }

  // Restore required-order in `changes` to match `requiredResources` for stable output.
  const orderedChanges = requiredResources
    .map((res) => changes.find((c) => c.include === res.include))
    .filter((c): c is CsprojEmbedChange => c !== undefined);

  return {
    text,
    changed: orderedChanges.some((c) => c.action !== 'unchanged'),
    changes: orderedChanges,
  };
}

/**
 * Return the index of the `</ItemGroup>` that closes the FIRST `<ItemGroup>`
 * containing a `<PackageReference>`, or -1 when none exists. Used to group the
 * added pins with the consumer's existing package references.
 */
function findPackageReferenceItemGroupClose(text: string): number {
  return findItemGroupCloseContaining(text, /<PackageReference\b/i);
}

/**
 * Return the index of the line of the `</ItemGroup>` (or of the tag, when something precedes it on its line) that closes the
 * FIRST `<ItemGroup>` whose body matches `childTagRe`, or -1 when none exists. Used to group an added element
 * with the consumer's existing items of the same kind. `childTagRe` MUST NOT be a
 * global regex (a stateful `lastIndex` would corrupt the `.test` below).
 */
function findItemGroupCloseContaining(text: string, childTagRe: RegExp): number {
  const itemGroupRe = /<ItemGroup\b[^>]*>([\s\S]*?)<\/ItemGroup>/gi;
  let m: RegExpExecArray | null;
  while ((m = itemGroupRe.exec(text)) !== null) {
    if (childTagRe.test(m[1])) {
      // The close tag starts at the end of the match minus its length.
      const closeTag = '</ItemGroup>';
      const close = m.index + m[0].length - closeTag.length;
      return close - /[ \t]*$/.exec(text.slice(0, close))![0].length;
    }
  }
  return -1;
}

export interface CsprojPropertyResult {
  /** The new csproj text (identical to input when nothing changed). */
  text: string;
  /** True when the text was modified. */
  changed: boolean;
}

/**
 * Make sure the consumer `.csproj` has `<EnableDynamicLoading>true</EnableDynamicLoading>`, as Godot's own C# project
 * template does. Without it the build does not copy the NuGet package assemblies (the addon's packages, and the Debug
 * configuration's GodotSharpEditor reference) into `.godot/mono/temp/bin/<config>/`, and a game run from the editor cannot
 * instantiate any C# script. Pure (csproj TEXT in, text out). Only unconditional `<PropertyGroup>`s count (comments are
 * ignored): a value there other than `true` (an empty or self-closing element included) becomes `true`; without one the
 * property is added to the first unconditional `<PropertyGroup>`, or to a new one after `<Project …>`.
 */
export function ensureEnableDynamicLoading(csprojText: string): CsprojPropertyResult {
  const element = '<EnableDynamicLoading>true</EnableDynamicLoading>';
  // Comments blanked out (same length, so indices stay valid in the original text).
  const masked = csprojText.replace(/<!--[\s\S]*?-->/g, (c) => c.replace(/[^\r\n]/g, ' '));
  const groupRe = /<PropertyGroup\b([^>]*)>([\s\S]*?)<\/PropertyGroup>/gi;
  const propertyRe = /<EnableDynamicLoading\b[^>]*?(?:\/>|>([^<]*)<\/EnableDynamicLoading>)/i;
  let firstGroup: { index: number; open: string } | undefined;
  let last: { index: number; text: string; value: string } | undefined;
  for (let g = groupRe.exec(masked); g !== null; g = groupRe.exec(masked)) {
    if (/\bCondition\s*=/i.test(g[1])) continue;
    const bodyStart = g.index + g[0].indexOf('>') + 1;
    firstGroup ??= { index: g.index, open: masked.slice(g.index, bodyStart) };
    const p = propertyRe.exec(g[2]);
    if (p) last = { index: bodyStart + p.index, text: p[0], value: (p[1] ?? '').trim() };
  }
  // MSBuild takes the last unconditional assignment.
  if (last) {
    if (last.value.toLowerCase() === 'true') return { text: csprojText, changed: false };
    return { text: csprojText.slice(0, last.index) + element + csprojText.slice(last.index + last.text.length), changed: true };
  }
  const eol = detectEol(csprojText);
  if (firstGroup) {
    const lineStart = csprojText.lastIndexOf('\n', firstGroup.index) + 1;
    const groupIndent = /^[ \t]*/.exec(csprojText.slice(lineStart, firstGroup.index))?.[0] ?? '';
    const indent = `${groupIndent}${groupIndent || '  '}`;
    const insertAt = firstGroup.index + firstGroup.open.length;
    return { text: `${csprojText.slice(0, insertAt)}${eol}${indent}${element}${csprojText.slice(insertAt)}`, changed: true };
  }
  const project = /<Project\b[^>]*>/i.exec(masked);
  if (!project) return { text: csprojText, changed: false };
  const insertAt = project.index + project[0].length;
  const block = `${eol}  <PropertyGroup>${eol}    ${element}${eol}  </PropertyGroup>`;
  return { text: `${csprojText.slice(0, insertAt)}${block}${csprojText.slice(insertAt)}`, changed: true };
}

/** The assembly name a csproj builds; `line` (1-based) is set when a non-empty `<AssemblyName>` gives it. */
export interface CsprojAssemblyName {
  name: string;
  line?: number;
}

/**
 * The name of the assembly a csproj builds: its `<AssemblyName>`, else `projectName` (the file name without `.csproj`),
 * as MSBuild defaults it. Null when the text alone does not tell: a condition, an MSBuild expression or escape, a
 * `<TargetName>`, or an `<Import>` that could set it. Pure.
 */
export function readAssemblyName(csprojText: string, projectName: string): CsprojAssemblyName | null {
  const token = /<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<\?[\s\S]*?\?>|<(\/?)([\w.:-]+)((?:[^>"']|"[^"]*"|'[^']*')*)>/g;
  const open: { name: string; conditional: boolean }[] = [];
  let result: CsprojAssemblyName | null = null;
  for (let m = token.exec(csprojText); m !== null; m = token.exec(csprojText)) {
    const [, slash, tag, attributes] = m;
    if (tag === undefined) continue; // comment, CDATA, processing instruction
    if (slash === '/') {
      open.pop();
      continue;
    }
    const selfClosing = attributes.trimEnd().endsWith('/');
    const element = { name: tag, conditional: /\bCondition\s*=/i.test(attributes) };
    if (open.length === 0) {
      if (tag !== 'Project') return null;
      result = { name: projectName };
    }
    if (tag === 'Import') return null;
    if (open.at(-1)?.name === 'PropertyGroup') {
      const property = tag.toLowerCase(); // MSBuild property names ignore case
      if (property === 'targetname') return null;
      if (property === 'assemblyname') {
        // Only `Project > PropertyGroup` without a condition is certain (not a <Choose> or a <Target>).
        if (element.conditional || open.length !== 2 || open.some((o) => o.conditional)) return null;
        const start = m.index + m[0].length;
        const value = selfClosing ? '' : /^([^<]*)<\//.exec(csprojText.slice(start))?.[1];
        const name = value === undefined ? null : literalPropertyValue(value, projectName);
        if (name === null) return null;
        // MSBuild reads a whitespace-only value as empty, but keeps the spaces around any other.
        result = name.trim() === '' ? { name: projectName } : { name, line: csprojText.slice(0, m.index).split('\n').length };
      }
    }
    if (!selfClosing) open.push(element);
  }
  return result;
}

/** An MSBuild property value without expressions, its XML entities decoded; null when MSBuild would change it. */
function literalPropertyValue(value: string, projectName: string): string | null {
  const parts = value.split(/\$\(MSBuildProjectName\)/i);
  if (parts.some((part) => /[$@%]/.test(part))) return null;
  const named: Record<string, string> = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'" };
  let known = true;
  const decoded = parts.map((part) => part.replace(/&(?:#(\d+)|#x([0-9a-f]+)|(\w+));/gi, (whole, dec?: string, hex?: string, entity?: string) => {
    const code = entity === undefined ? (dec !== undefined ? parseInt(dec, 10) : parseInt(hex!, 16)) : undefined;
    if (code !== undefined && code <= 0x10ffff) return String.fromCodePoint(code);
    if (entity !== undefined && entity in named) return named[entity];
    known = false;
    return whole;
  }));
  return known ? decoded.join(projectName) : null;
}

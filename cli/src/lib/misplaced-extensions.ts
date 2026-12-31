// godot-cli 0.48 and older took the first root csproj by name, so in a project with several the addon's packages and the
// extensions could go into one that Godot does not load. The addon's packages come to the right csproj with the next
// install; these helpers do the same for the extensions.

import * as fs from 'fs';
import * as path from 'path';
import { EXTENSIONS_CATALOG, type ExtensionDescriptor } from '../utils/extensions-catalog.js';
import { parsePackageReferences, planExtensionInstall } from '../utils/extension-install.js';
import type { CsprojPatchChange } from '../utils/csproj-deps.js';
import { findProjectCsproj, rootCsprojs } from './project-csproj.js';

/** Every version of the addon needs it: the csproj that has it is one the addon was installed into. */
const ADDON_PACKAGE = 'com.ivanmurzak.mcpplugin';

interface MisplacedExtension {
  extension: ExtensionDescriptor;
  /** As the other csproj has it; `''` when it has none. */
  version: string;
  /** The file name of the other csproj. */
  file: string;
}

/** Whether a csproj text names the package, in either quote style; also in a comment, which is the user's choice. */
function names(csprojText: string, id: string): boolean {
  const text = csprojText.toLowerCase();
  return text.includes(`"${id}"`) || text.includes(`'${id}'`);
}

/**
 * The extensions that another root csproj with the addon's packages has and `csprojText`, the text of `csprojPath`, does
 * not. None when it is not clear which csproj is the game's: the other one may be it.
 */
function misplacedExtensions(projectPath: string, csprojPath: string, csprojText: string): MisplacedExtension[] {
  const unclear: string[] = [];
  findProjectCsproj(projectPath, unclear);
  if (unclear.length > 0) return [];
  const others = rootCsprojs(projectPath)
    .filter((other) => other !== csprojPath)
    .map((other) => ({ file: path.basename(other), references: readPackageReferences(other) }))
    .filter(({ references }) => references.has(ADDON_PACKAGE));
  return EXTENSIONS_CATALOG.flatMap((extension) => {
    const id = extension.packageId.toLowerCase();
    const other = names(csprojText, id) ? undefined : others.find(({ references }) => references.has(id));
    return other === undefined ? [] : [{ extension, version: other.references.get(id)!, file: other.file }];
  });
}

/** The package references of a csproj file, without the commented out ones; none when it cannot be read. */
function readPackageReferences(csprojPath: string): Map<string, string> {
  try {
    return parsePackageReferences(fs.readFileSync(csprojPath, 'utf-8').replace(/<!--[\s\S]*?-->/g, ''));
  } catch {
    return new Map();
  }
}

/**
 * When the addon's packages are only now coming to `csprojPath` (`before`: its text without them), bring the extensions
 * along, at the version they have. The other csproj stays as it is. Pure but for reading the other csprojs: `text` is
 * the csproj text to add them to, and the result the caller's to write.
 */
export function bringMisplacedExtensions(
  projectPath: string,
  csprojPath: string,
  before: string,
  text: string,
): { text: string; changes: CsprojPatchChange[]; warnings: string[] } {
  const changes: CsprojPatchChange[] = [];
  const warnings: string[] = [];
  if (names(before, ADDON_PACKAGE)) return { text, changes, warnings };
  for (const { extension, version, file } of misplacedExtensions(projectPath, csprojPath, before)) {
    // A property of the other csproj means nothing here.
    const plan = planExtensionInstall({ ...extension, version: version.includes('$(') ? extension.version : version }, text);
    text = plan.resultingCsproj;
    changes.push({ id: extension.packageId, action: 'added', version: plan.toVersion ?? '' });
    warnings.push(
      `Added ${extension.packageId} ${plan.toVersion} to ${path.basename(csprojPath)}: an older godot-cli had put it into ${file}, which is not the project godot-cli builds.`,
    );
  }
  return { text, changes, warnings };
}

/**
 * The extensions left behind in a project whose addon packages are already in the right csproj (repaired by godot-cli
 * 0.49 or 0.50). Only named: the user may have removed one from the game's csproj on purpose.
 */
export function misplacedExtensionWarnings(projectPath: string, csprojPath: string): string[] {
  const text = fs.readFileSync(csprojPath, 'utf-8');
  if (!names(text, ADDON_PACKAGE)) return [];
  return misplacedExtensions(projectPath, csprojPath, text).map(({ extension: { packageId }, version, file }) => {
    const pin = /^\d[\w.+-]*$/.test(version) ? ` --version ${version}` : '';
    return `${packageId} is in ${file}, but not in ${path.basename(csprojPath)}, the project godot-cli builds. ` +
      `To use it, run \`godot-cli install-extension ${packageId} "${projectPath}"${pin}\`; if you do not need it, remove it from ${file}.`;
  });
}

import * as fs from 'fs';
import * as path from 'path';
import { csprojsBuildingGodotAssembly } from './assembly-name.js';

/** The absolute paths of the `.csproj` files at the project root, sorted by name; empty when the folder cannot be read. */
export function rootCsprojs(projectPath: string): string[] {
  try {
    return fs.readdirSync(projectPath).filter((n) => n.toLowerCase().endsWith('.csproj')).sort().map((name) => path.resolve(projectPath, name));
  } catch {
    return [];
  }
}

/**
 * The root `.csproj` every godot-cli command works with: the one Godot compiles the project's C# (the addon included)
 * into. Null when the root has none (a GDScript-only project).
 *
 * Of several, it is the only one that builds the assembly Godot loads (`MyGame.csproj`, not `MyGame.Tests.csproj`). When
 * none or more than one surely does, it is the first by name, with a warning added to `warnings`. Reads only; never throws.
 */
export function findProjectCsproj(projectPath: string, warnings: string[] = [], platform: NodeJS.Platform = process.platform): string | null {
  const files = rootCsprojs(projectPath);
  if (files.length === 0) return null;
  if (files.length === 1) return files[0];

  const matches = csprojsBuildingGodotAssembly(projectPath, files, platform);
  if (matches.length === 1) return matches[0];
  const names = files.map((file) => path.basename(file));
  warnings.push(
    `Multiple .csproj files found at the project root (${names.join(', ')}), and it is not clear which one builds the assembly Godot loads; using ${names[0]}. `
      + "If another one is the game's project, move the others to a subfolder, or make it the only one that builds the project/assembly_name of project.godot (godot-cli cannot see a name that a property or an import sets).",
  );
  return files[0];
}

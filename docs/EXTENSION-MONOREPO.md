# Independent extension modules

```
Godot-MCP/
├── addons/godot_mcp/                 core addon
├── cli/                             godot-cli (released with core)
├── extensions/
│   ├── manifest.json                explicit module inventory
│   └── Godot-AI-<Feature>/
│       ├── extension.json           identity, version, SDK floor, test fixtures
│       ├── src/Godot-AI-<Feature>/   independent source-only NuGet package
│       ├── tests/                   original xUnit and live tool assertions
│       └── testbed/                 standalone consumer example
├── templates/extension/             new module scaffold
└── .artifacts/extensions/<SDK>/<run>/
    ├── core/                        compile only, zero extensions
    ├── Godot-AI-<Feature>/           compile only, exactly one extension
    └── combined/                    ONE Godot editor for compatible extensions
```

Run `python scripts/test_extensions.py --sdk 4.5.1 --godot <Godot-mono-executable> --prove-isolation`.
The command builds each authoring project in Debug (including `#if TOOLS`) against its declared
dependency floors, runs all original unit tests, packs actual source-only packages into a private feed,
compiles independent consumers, then runs every compatible module's live manifest through one
editor and one local MCP server. It downloads the core's pinned server and test-only third-party
addons. Use `--server` to supply that server locally. Owned processes are stopped on success or failure.
The consumers target `net8.0` (the addon's floor); `--target-framework net10.0` builds them for .NET 10
(CI's `net10-extension-suite-*` leg) and checks every built assembly targets it. Each `testbed/` builds
as `net10.0` with `-p:GodotMcpTestTargetFramework=net10.0`.
`--unit-only` and `--prepare-only` explicitly omit the live editor stage.

Each SDK/profile gets new project and cache directories; editors never migrate a shared project.
The CI matrix is 4.3.0, 4.4.0, 4.5.1, 4.6.3 and 4.7.0, plus 4.8.0 with net10.0 consumers only (Godot
4.8's C# needs .NET 10). Modules requiring 4.4 are excluded only
from 4.3. Existing core runtime, installation and reload tests remain separate lifecycle tests.
The extension suite uses one editor **per supported version**, not one editor across all versions.

Isolation is a required compile gate. The core consumer sees no module sources; a single-module
consumer sees only its NuGet sources. A deliberate reference to Beehave passes in the combined
project and must fail in the Animation-only project. This catches the undeclared dependency
that a combined editor alone could conceal. Live assertions, success envelopes and response
expectations are retained. Script and assembly errors, and any other engine error, also fail the suite.
Godot 4.4's [upstream cold-import progress-dialog diagnostic](https://github.com/godotengine/godot/issues/103398)
is also matched by exact native frames, only in the log captured before the first tool call,
and reported separately. It remains fatal during tool calls or on other engine versions.
Dialogic fixtures use alpha-18 on 4.4 (alpha-19 editor resources require `DPITexture`, introduced
in 4.5) and alpha-20 on 4.5+, since alpha-20 contains the
upstream Godot 4.7 parser fix and requires Godot 4.5. Terrain3D uses v1.0.2 up to 4.7 and v1.1.0 on 4.8+
(v1.0.2 fails to register its classes on 4.8). On 4.8 Terrain3D v1.1.0 logs "Node not found" for its
internal viewports (`MouseViewport`, `DBufferViewport`) when the editor leaves its scene; the suite reports
these exact frames separately on 4.8+ only. These are test fixtures, not bundled addons.

## Releases and installation

Versions remain independent. Bump one module with
`python scripts/extension_release.py bump --only Godot-AI-Animation --version 0.1.3` (`--what-if` previews;
`version --only <module>` prints the current one). Move the core pins of every module and the template in
lockstep with `python scripts/update_core.py --mcp-plugin <v> [--rql <v>]`
(`--only <module>` narrows it, `--what-if` previews). The modules carry no per-module `commands/`.
Dispatch `release_extensions.yml` on main with `extensions=Godot-AI-Animation` (or a comma-separated
selection / `all`). Dry run defaults to true. All test gates precede publication.
NuGet Trusted Publishing must authorize `IvanMurzak/Godot-MCP`, `release_extensions.yml`, and
the package family `com.IvanMurzak.Godot.MCP.*`; repository variable `NUGET_USER` is the owning
NuGet account name. No permanent publishing key is required.

```
NuGet.org
└── com.IvanMurzak.Godot.MCP.Animation / <its-version> / source-only .nupkg
GitHub Godot-MCP Releases
├── v<core-version>                  addon ZIP + core/CLI release
├── animation-v<its-version>         Animation.nupkg + SHA256SUMS
└── particles-v<its-version>         Particles.nupkg + SHA256SUMS
```

Unchanged versions reuse the immutable registry package and are not rebuilt or republished.
All missing packages are submitted before waiting for NuGet validation/indexing (up to one hour).
The workflow then verifies their public payloads before creating GitHub component releases.
Existing published assets must match; retries resume drafts without replacing public assets.
Component releases never replace the core's GitHub `latest` release.

## Godot Asset Library

Extensions are **not** submitted to the Godot Asset Library. The Asset Library moderators rejected
the per-extension entries as asset spam and asked us to stop
([#557](https://github.com/IvanMurzak/Godot-MCP/issues/557)): an extension is not a standalone asset,
because it needs the core addon. Only the core addon has an Asset Library entry. Users install
extensions with the in-editor **Extensions** dock, `godot-cli install-extension`, or
`dotnet add package` (see the README's Extensions section). Do not add an Asset Library step to
`release_extensions.yml`.

The CLI and dock resolve each package's latest stable version from NuGet, independently of
GitHub tags. Package IDs stay unchanged, so historical versions remain installable. Extensions
contain C# sources and MSBuild props, not compiled Godot DLLs; they compile against the user's SDK.
Third-party addon fixtures are never included in extension packages.

## Add a module

Run `python scripts/new_extension.py MyFeature` from this repository. It copies the scaffold
into `extensions/Godot-AI-MyFeature/`, registers metadata and both shared catalog mirrors (with an
empty `tools` list), and does not create a repository or separate workflows. An extension is an
**RQL module** ([docs/rql.md](rql.md#extensions-are-rql-modules)): implement its adapters, sources and
guide under `Editor/Rql/`, the xUnit tests, and the live manifest that runs every guide example, then
run the same central suite. Packaging constraints are documented in each module's
`docs/source-only-nuget-recipe.md`. The script does not touch the root `README.md`: add the module's row
(and any required addon or Godot version) to its "Install Additional Skills and Tools" table, which
`ReadmeTableParity` in `scripts/tests/test_extensions.py` checks.

The live manifests call the core `rql-query` / `rql-mutate` / `rql-schema` tools and match the default
compact text results; `scripts/extension_e2e.py` drives them. A call marked `expectFailure` must fail with
its `expect` substrings (a value the module rejects); its error response is tolerated only in the editor-log
lines written during that call. Every test project links the shared guide checks in `extensions/Shared/Tests/`.

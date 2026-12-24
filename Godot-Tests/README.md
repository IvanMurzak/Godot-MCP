# Godot-Tests — headless CI testbed

A deliberately minimal Godot 4 (C#/mono) project used **only by CI** to verify that
the `godot_mcp` addon loads cleanly across a matrix of Godot engine versions
(**4.3 / 4.4 / 4.5**, mono). It is the Godot analog of Unity-MCP's
`Unity-Tests/<version>/` projects, and mirrors the infra repo's
`Godot-Test-Project/` testbed — but self-contained inside this repo so CI needs no
external checkout or junction.

## What it contains

- `project.godot` — enables `res://addons/godot_mcp/plugin.cfg` in `[editor_plugins]`.
- `Godot-Tests.csproj` — `Godot.NET.Sdk` + the **same frozen NuGet pins** as
  `../Godot-MCP.csproj` (`com.IvanMurzak.McpPlugin`,
  `com.IvanMurzak.McpPlugin.Rql`,
  RQL, Code-Exec + Roslyn, at the versions pinned there), so the addon's C# compiles into the project
  assembly. Excluded from `../Godot-MCP.sln` so the `dotnet build (.NET 8)` gate is
  unaffected. Its `TargetFramework` is `net8.0` (the addon's floor) unless the
  `GodotMcpTestTargetFramework` property (or env var) names another one.
- No game content, no scenes, no committed addon copy.

## How CI uses it

`.github/workflows/test_godot_plugin.yml` (reusable, inputs `godotVersion`, optional
`targetFramework`, default `net8.0`, and optional `preRelease`):

1. installs the requested Godot **mono** binary + .NET 8 (+ .NET 10 for a `net10.0` leg, which
   sets `GodotMcpTestTargetFramework` so the project, as a user's may, targets `net10.0`),
2. **copies** `../addons/godot_mcp` into `Godot-Tests/addons/godot_mcp` (a dev
   junction does not survive checkout in CI; the copy is `.gitignore`d here),
3. imports the project once (`<godot> --headless --path Godot-Tests --import --quit`)
   to materialize the `.godot/` layout on a cold checkout,
4. builds the project C# with **`dotnet build Godot-Tests/Godot-Tests.csproj`** —
   the addon `*.cs` globs into the project assembly, so a clean build proves the
   addon compiles against the frozen pins. (`godot --build-solutions` is a silent
   no-op on a cold headless checkout, so `dotnet build` is used directly.)
5. boots the editor headless (`<godot> --headless --path Godot-Tests --editor --quit`)
   and **fails the job** unless `[Godot-MCP] plugin loaded` appears with no
   `FileNotFoundException` / addon-load exception.

With `preRelease: true` the leg does not gate: it builds with that version's `Godot.NET.Sdk` instead of the
4.3.0 floor, and a failure or a hang is a warning on a green check.

`.github/workflows/test_pull_request.yml` fans this out once per matrix version, plus a
`net10.0` leg on the newest Godot (`net10-godot-*`, and `net10-runtime-harness-*` for the harness below) and a
non-gating leg on the newest pre-release (`prerelease-godot-*`),
alongside the `dotnet build (.NET 8)` + xUnit job and the `godot-mcp-cli` node
tests. The live matrix only runs in the PR's own GitHub CI run (the runners
download Godot).

## Runtime integration harness (issue #186)

Beyond the addon-LOAD smoke above, `Harness/` holds a RUNTIME INTEGRATION harness
that boots a **headless GAME** (not the editor) and exercises the whole end-to-end
path the `#if TOOLS`-excluded xUnit suite cannot reach — live SignalR connect +
handshake + tool dispatch, and in-game runtime-error capture:

- `Harness/Main.tscn` — `project.godot`'s `run/main_scene`; its root node carries
  `RuntimeHarness.cs`.
- `Harness/RuntimeHarness.cs` — gated by `GODOT_MCP_HARNESS=1` (a normal load/run is
  untouched). On boot it `GodotMcpRuntime.Initialize(b => b.WithRuntimeErrorCapture())
  .Build()` + `.Connect()`s to a LOCAL `gamedev-mcp-server`, raises a GDScript runtime
  fault + `push_error`/`push_warning` + a C# unobserved-Task exception, reads them back
  via `RuntimeErrorCollector.Current.QuerySince(...)`, writes a structured JSON result
  (path = `GODOT_MCP_HARNESS_RESULT`), and quits with a pass/fail exit code.
- `Harness/EngineType*.cs` — tools with Godot-type parameters and results (every type × shape, wrong values), called through
  the in-game binding here, through the editor's by `scripts/smoke_csharp_exec.py` and engine-free in xUnit, and again
  without the binding (the converters of `GodotRqlHost.CreateReflector`), plus prompt arguments and every `NodeRef` / `ResourceRef` form; known gaps are
  listed as `KnownIssues`.
- `Harness/EngineTypeExotic*.cs` — what the matrix has no row for: odd user types, freed and queued nodes, cycles, Variant kinds, a
  game's own `IRqlModule` (`EngineTypeGameModule.cs`). A known issue that holds fails the run, so the lists cannot go stale;
  the run prints its coverage counts. `GODOT_MCP_HARNESS_FILTER=<text>` runs only the cases whose name holds it.
- `Harness/CrashSweep.*` — the crash sweep (below); a sample of it runs in the harness (game and editor).
- `Harness/Goldens.*` — the golden recorder (below).
- `Harness/Faulty.gd` — a small call chain whose innermost frame calls a nonexistent
  method, producing a genuine engine GDScript runtime error with a deep multi-frame
  backtrace (issue #163) on Godot 4.5+.

`.github/workflows/test_godot_runtime_harness.yml` (reusable, input `godotVersion`)
downloads the released `gamedev-mcp-server` (`v<ServerVersion>`), runs it
`authorization=none` on a fixed port, builds the testbed C# with the SDK matching the
matrix Godot version (so the engine 4.5+ logger compiles in on 4.5 and is stubbed on
4.3/4.4), boots the headless harness game, POSTs `ping` to the server while the game
holds the connection (proving connect + handshake + dispatch), and asserts the result
via `scripts/assert_runtime_harness.py`. The **4.5.1** leg asserts the engine GDScript
backtrace + `push_error`/`push_warning`; the **4.3/4.4** legs assert graceful stub
degradation (no engine logger, frames null) while the C# channel still captures.
`test_pull_request.yml` and `release.yml` both fan it out across the Godot matrix.

After the game, the same job boots a headless **editor** twice against that server for the live editor smokes:
`scripts/smoke_rql.py` (RQL tools) and `scripts/smoke_csharp_exec.py` (`csharp-exec`: Code-Exec + Roslyn; its
fixture game type is written by `--prepare` before the C# build). Both run on every matrix version.

## Crash sweep and goldens (local, not in CI)

Both take a copy of this project with the addon, imported and built with the SDK of the Godot binary ("Local run" below):

```bash
python scripts/crash_sweep.py --godot <mono console binary> --project <copy> --env game     # ~15 s
python scripts/crash_sweep.py --godot <mono console binary> --project <copy> --env editor   # ~100 s
python scripts/goldens.py     --godot <mono console binary> --project <copy>                # compare; --record writes them
```

The sweep takes every public type of GodotSharp (and GodotSharpEditor) through RQL in child processes: read, write (editor), show,
describe, recurse, free, use as argument and result. A crash, hang, exception, engine error line or leaked orphan node fails it;
`fixtures/crash-sweep-known.json` lists the findings that are the engine's own, with the reason. On Godot 4.3 an editor sweep now and then
ends with a crash while the editor quits (`shutdown: exit 0xc0000005`, after the last operation; cause not found, not seen on 4.5).
`GODOT_MCP_SWEEP_PLANT_CRASH` / `_HANG` = the name of an operation prove that it finds one. The goldens
(`fixtures/goldens/`, Godot 4.5.1) are tools/list, the type texts and every answer, for the proof that a refactor changes no byte an agent sees.

## Local run

Mirror the CI smoke against the infra testbed instead (it junctions the live
addon) — see [`../AGENTS.md`](../AGENTS.md) "Headless live-editor smoke". To run this exact project locally,
copy the addon in first:

```bash
cp -r ../addons/godot_mcp addons/godot_mcp
"$GODOT" --headless --path . --import --quit          # generate .godot/ (cold start)
dotnet build Godot-Tests.csproj --configuration Debug # -> .godot/mono/temp/bin/Debug/Godot-MCP-Tests.dll
"$GODOT" --headless --path . --editor --quit          # expect: [Godot-MCP] plugin loaded
```

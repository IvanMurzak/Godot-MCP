# Changelog

All notable changes to `godot-cli` are documented in this file. The CLI is released with the addon, at the same
version; a version without a section here has no recorded CLI changes.

## Unreleased

## 0.51.0 - 2027-01-02

- **Extensions no longer stay in the wrong `.csproj`** (DEV-1361). In a project with several `.csproj` files at the root, godot-cli 0.48
  and older could put the addon's packages and the extensions into one that Godot does not load. `install-plugin` and `update` moved only
  the addon's packages to the right one, without a word about the extensions. Now the extensions come along, at the version they have. Where
  0.49 or 0.50 already repaired the addon, both commands name the extension, the file and the `install-extension` command to run.
- **Library: `findProjectCsproj(projectPath)`** (DEV-1361) returns the `.csproj` that `buildProject` builds, or null.
- **Windows: a PowerShell that does not answer no longer holds a command past its time** (DEV-1242). Reading the saved sign-in ends with
  the command's `--timeout`, and after 60 s where none is given; it could take 120 s. The command then says that the sign-in could not be
  read in time and to retry, no longer to sign in again. `login` says so too, instead of starting a new sign-in.
- **A sign-in that cannot be saved** (DEV-1044): the message names the one reason and what to do about it, not three possible ones.
- **A sign-in on another server replaces the saved one** (DEV-1336) and signs it out on its own server, with a warning; before, the old
  tokens could be kept and sent to the new server.
- **A project key is no longer cached for the wrong account** (DEV-1333) when someone signs in as another one meanwhile.
- **Two calls that renew the sign-in at the same time** (DEV-1327) no longer fail with a lock error.

## 0.50.0 - 2026-12-30

- **New Terms to accept** (DEV-1210). When the server refuses a call because the account must accept the new Terms first (HTTP 451,
  `LEGAL_ACCEPTANCE_REQUIRED`), every command that asks it prints the server's text with the link and exits with the new code 4, without
  renewing the sign-in, advising a new one or starting an editor. `wait-for-ready` ends at once, and `tools` does not show the cached or
  built-in list instead. The code is in the list of `commands`, and `exec` on a local server that refuses this way starts no editor
  first.
- **Windows: a slow PowerShell no longer costs the saved sign-in** (DEV-1240, DEV-1243). Reading it waits up to 60 s and tries once more;
  it gave up after 20 s and took the user for signed out. A PowerShell that never answers can therefore hold a command for up to 120 s.
  A renewed sign-in that PowerShell did not save in time is saved again.

## 0.49.0 - 2026-12-27

- **A tool call may take longer than 5 minutes** (DEV-1074). `run-tool`, `run-system-tool`, `rql` and `exec` failed with "fetch
  failed" after 300 seconds, whatever `--timeout` said (the library functions too, with `timeoutMs`): Node's `fetch` has a limit of
  its own. Now only the call's timeout ends it.
- **Every server gets its own token only** (DEV-997, DEV-991, DEV-981). The ai-game.dev sign-in goes only to the server that issued
  it, no longer to any `GODOT_MCP_CLOUD_URL` or enrolled hub. Another hub is called without a token; when it answers 401, the command
  stops (exit 6, now also `tools`) and names the `login` that fits. A plain `open` warns and starts the editor.
  A `GODOT_MCP_TOKEN` in the project's `.env` that is for a remote host no longer goes to the project's local server or to
  ai-game.dev, and now goes with a `--url` of the same server (same scheme, host and port, or both on this machine). When the `.env`
  has only the token, the mode in effect decides (a `GODOT_MCP_HOST` in the environment does not count). `close` and `open` no longer send the token of a remote server or
  of the cloud to the headless editor they ask to quit. A `--token`, or `GODOT_MCP_TOKEN` in the environment, still goes to the server of the call.
  When a token was left out, the error names the server it is for and what to pass.
- **A refused ai-game.dev sign-in is renewed** (DEV-968). `status`, `wait-for-ready`, `run-tool`, `run-system-tool`, `rql`, `exec` and
  `tools` renew it once and ask again when the server answers 401; before, they failed until the token's expiry. On a read-only
  disk a token that is still valid is used, also in its last minute. The advice is now `godot-cli login --force`: `login` alone keeps
  the saved sign-in.
- **A locked credential store no longer blocks a command for 75 s**: it waits 40 s in all, or its `--timeout` when that is shorter, and
  not at all for a folder that is not writable. `wait-for-ready` waits 5 s and goes on
  asking; `setup-mcp` waits as before.
- **Ctrl+C or a closed terminal during a renewal no longer signs the machine out** (DEV-982), `setup-mcp` included. The command first
  saves the new sign-in, then ends by the signal; a second Ctrl+C ends it at once.
- **`run-tool`, `run-system-tool`, `rql` and `exec` show `***` where a refusal of the server repeats the token**, in every format; the answer of a
  successful call is printed as it is. A token with a line
  break is a usage error (exit 2) that does not quote it, in `tools` too.
- **An editor that needs its own token to quit**: the message of `open` and `close` now names `close --owned-only --token` first, and
  `--force` as the last resort.
- **A local host in `.env` may be any `127.x.x.x`, `0.0.0.0` or have no scheme** (`localhost:5000`) for the CLI; the addon needs `http://`. A sign-in for `http://localhost:<port>` is also valid
  for `http://127.0.0.1:<port>`.
- **`setup-mcp` uses the sign-in in `AI_GAME_DEV_CREDENTIALS_DIR`** when that is set, as every other command.
- **`exec`, `open --headless` and `close` use the local token of the project's `.env`**, as `run-tool` did. `exec` was refused by the
  editor `run-tool` had started. An editor that `exec` or `open --headless` starts in such a project now asks for that token.
- **An assembly name that Godot will not find is named** (DEV-963). When `project/assembly_name` in `project.godot` (or, without
  it, the project's name) differs from the assembly the `.csproj` builds, Godot loads none of the project's C#, the addon included,
  and says nothing. `install-plugin`, `build`, `open` and an `update` of the addon now warn with both names, the file and the line to change;
  `check` gives it as the cause of "The Godot-MCP addon did not load" (exit code unchanged), and `exec` / `open --headless` add it
  when the editor they started does not answer. Nothing is edited for you, and a name the `.csproj` computes (a property, a
  condition, an import) is not judged.
- **With several `.csproj` files at the root, godot-cli works on the game's own** (DEV-967): the one that builds the assembly Godot
  loads (`project/assembly_name`, or without it the project's name). `install-plugin`, `install-extension`, `update`, `build`, `open`, `exec` and
  `check` took the first by name, so `MyGame.Tests.csproj` won over `MyGame.csproj`. They all make the same choice now, without a
  warning. When none or more than one surely matches (a name that a property or an import sets is not judged), it is still the first by
  name, with a warning that says how to choose; `update` and `check` give that warning too now. If an earlier version patched the wrong file, run `install-plugin` again (and `install-extension` for each
  extension); it does not remove the packages it added to the other file.
- **`open` prints its warnings** (several `.csproj` files at the root, for example); it dropped them before.
- **`status` says when the server is fine and only the editor is missing** (DEV-964). It printed "MCP server is not reachable"
  (`HTTP 503`) for a running server with no Godot editor connected. It now tells apart no editor connected, a refused sign-in,
  another HTTP error and a server that does not answer, each with what to do. In `--format json`, `data.server` has a new
  `state` (and `httpStatus`), `server.reachable` is true whenever the server answered, and the error code is
  `NO_EDITOR_CONNECTED`, `NOT_AUTHENTICATED` (exit 6, was 7), `SERVER_ERROR` or `UNREACHABLE`. `wait-for-ready` names the last
  of these when it times out. A web page that answers 200 is no longer taken for a connected editor, and a token with a line break is
  a usage error that does not print the token.
- **`check --strict` lists the warnings that do not fail it** in `warnings` of `--format json` (NuGet's `NU…`, for example); it left them out.

## 0.48.0 - 2026-12-23

- **`configure --enable-*` / `--disable-*` now change what the editor lists** (DEV-720). They wrote `.godot-mcp/features.json`,
  which the addon never read. The addon of this release applies it on the editor's next start (an older addon still ignores it):
  an entry there wins over the choice saved in the dock, and a dock toggle of an item the file decides updates the file. A file left
  from an earlier `configure` takes effect too: check it with `configure --list`.
- **`configure --enable-all-*` / `--disable-all-*` cover every item**, not only the ones already in the file: they write one entry
  named `*`. Names given in the same call apply on top (`--disable-all-tools --enable-tools rql-query` lists only `rql-query`).
- **`script-execute`, the old name of `csharp-exec`, is gone** (deprecated since 0.43.0, DEV-314, DEV-716). The addon no longer
  runs it (a call answers to use `csharp-exec`): call `csharp-exec`, and allow that name where a client's saved permissions list the old one. `exec` no longer
  falls back to it, so it needs addon 0.43.0 or later (`godot-cli update`). Library API: `SCRIPT_EXECUTE_TOOL` and
  `buildScriptExecuteInput` are removed. Games: `GodotMcpRuntimeBuilder.WithScriptExecute()` is removed, call
  `WithCsharpExec()`. A tool choice saved in the dock under the old name still applies to `csharp-exec`.

## 0.47.0 - 2026-12-21

- **A text editor with `project.godot` open is not taken for the Godot editor on macOS either**, nor is one another user runs on
  Linux: `open` opens Godot instead of answering "already running", and `close` leaves that program alone (DEV-694).

## 0.46.1 - 2026-12-20

- **A running game is no longer taken for the open editor.** A Godot process counts as the project's editor only with `-e` /
  `--editor`: the game (`--path <project>` alone, or the one the editor plays) does not. `open` now opens the editor beside a
  running game instead of "already running", `close` never ends the game, and `status`, `exec`, `test`, `import`, `export` and
  `update` no longer read it as an editor that has the project open. The library's `openProject` closes the headless editor
  godot-cli itself started for the project first, as `open` does (DEV-655).
- **An editor of a project in a folder with a non-Latin name is found** (Windows PowerShell's code page and a C-locale `ps` lost
  the name, so `open` started a second editor and `close` found none). So is one whose folder has spaces on macOS and Linux, one
  started with every argument quoted, and one started with `<dir>/project.godot` instead of `--path`.
- **`import`, `export`, `test` and `update` say what holds the project.** They refuse beside an open editor (close it) and beside
  another import, export or script run (wait for it); a game without a window (`--headless --path`, a dedicated server) no
  longer blocks them. The game's own arguments (after `--`) are not read as Godot's.
- **A windowless run that ends by itself is not an open editor**, even with `--editor` (`--headless --editor --quit-after …`, an
  import or an export), and an editor started inside its project (`godot project.godot`, or `godot -e` on Linux) is one. On Linux another
  program that only names Godot or a `project.godot` (`xvfb-run godot …`, an editor of text) is never taken for it, nor ended by `close`.
- The library's `openProject` reports the headless editor it closed first as a warning.

## 0.46.0 - 2026-12-15

- **`tools` shows whether a tool reads or changes the project.** `tools` keeps each tool's MCP behaviour hints from
  `tools/list` (`readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`): the list marks a tool `[read-only]`,
  `[modifies]` or `[destructive]`, `tools <name>` prints the hints, and `--format json` and the saved `tools.json` carry them
  (`annotations`), so a harness can gate mutating tools without a hand-made list (DEV-371, as `unity-mcp-cli` in DEV-361). A
  tool that is not read-only and does not say `destructiveHint: false` counts as destructive, as in the MCP spec. The
  built-in list (no editor, no cache) has no hints.
- **`test`: a run that verified nothing says so.** When no test ran (none found in the dirs, `--filter` matched no
  script, or every test was skipped) it exits `6` with the new error code `NO_TESTS_RAN` (was `TEST_RUN_ERROR` with
  "No tests ran: no verdict", and an all-skipped run passed with `0`); the message echoes the runner, `--dir` and
  `--filter`, and `data.filter` carries the filter. A gdUnit4 `--filter` that matches no test script is refused before
  Godot starts (it used to start gdUnit4 with no test to run); `--filter` now matches gdUnit4 C# suites (`.cs`) too.

## 0.45.0 - 2026-12-01

- **ReflectorNet is retired.** `install-plugin` and `update` remove `com.IvanMurzak.ReflectorNet` from the project's `.csproj`
  (its types are part of `com.IvanMurzak.McpPlugin` now, under the same namespaces; a project with both has every type twice
  and fails with `CS0433`) and add `com.IvanMurzak.McpPlugin.Rql`. They say what they removed, and name the extension packages
  pinned to a version that may still bring it. `update` does so too when the addon is already current (an older godot-cli
  updated it). Going back to an older addon (`--version`) removes McpPlugin.Rql, which its McpPlugin cannot be restored with. Kept: a reference an older addon (`--version`) needs, and 6.0.0 or later, which
  only forwards the types. See [Migrating from ReflectorNet](../docs/migration-reflectornet.md).

## 0.44.0 - 2026-11-28

- **`install-plugin` writes `com.IvanMurzak.Rql` without the editor-only `Condition`.** RQL is now the value layer of
  in-game tools too, so exported games need it. A re-run removes the editor-only `Condition` an older install wrote on
  RQL; a `Condition` the project set itself is kept.

## 0.43.0 - 2026-11-28

- **`script-execute` is now `csharp-exec`** (DEV-314): the tool name says which language it runs, also in a list that
  mixes several engines. `exec` calls `csharp-exec` and falls back to `script-execute` on an addon older than the rename.
  The addon keeps `script-execute` as a hidden alias until 0.46.0 (not listed, no skill; saved permissions and prompts keep
  working). Library API: `CSHARP_EXEC_TOOL` and `buildCsharpExecInput`; `SCRIPT_EXECUTE_TOOL` (now the old id) and
  `buildScriptExecuteInput` are deprecated. Games: `GodotMcpRuntimeBuilder.WithCsharpExec()`; `WithScriptExecute()` is obsolete.

## 0.42.0 - 2026-11-21

- **`export` exports a Web preset from a .NET editor.** No Godot 4 .NET editor exports to Web, so a GDScript project
  with the Godot-MCP addon could not be exported to Web through `godot-cli`. For a `platform="Web"` preset run from a .NET
  editor, `export` now uses the standard editor of the same version: an official, unrenamed build beside the .NET
  editor's folder, on `PATH` or in the usual install folders (`data.editor` names it; on macOS pass it with
  `--editor-path`). A Web preset fails before the export runs when the project has C# besides `addons/godot_mcp/`
  (`EXPORT_FAILED`), and, from a .NET editor, when there is no standard editor (`NOT_FOUND`).

## 0.40.0 - 2026-11-17

- **`install-plugin` guards the extension-catalog embed with `Exists()`.** The `<EmbeddedResource>` it writes now carries
  `Condition="Exists('addons/godot_mcp/extensions.catalog.json')"`, so a clone that gitignores `addons/` builds (it
  failed with `CS1566`) and the extension list is empty until the addon is installed. A re-run adds the guard to an
  element an older CLI wrote; a Condition the project wrote stays (#511, thanks @Jrbesse).

## 0.39.2 - 2026-11-14

- **`rql` takes several statements separated by `;`.** The addon's `rql-query` / `rql-mutate` run them in one call (one
  result block each). `rql` now sends text to `rql-mutate` when any statement ends in `set` / `call` (it looked at the last
  stage of the whole text): text that mixes a change and a read (`… | set …; nodes | count`) gets `rql-mutate`'s refusal
  before anything runs instead of `rql-query`'s, and `--dry-run` / `--max-targets` are accepted for it.
- **Node.js 22.14 or later is required.** `engines.node` is now `>=22.14.0` (was `^20.19.0 || >=22.12.0`):
  Node.js 20 is no longer supported. commander 15, chalk 6, vitest 5 and `@baizor/gamedev-cli-core` 0.11.1 already
  require Node.js 22 or later (cli-core: 22.14). CI tests the CLI on Node.js 22, 24 and 26.

## 0.39.1 - 2026-11-12

- **Dependencies:** commander 15, chalk 6, yocto-spinner 1.2.2; dev: TypeScript 7 (native compiler), vitest 5.
  Two visible changes, both from commander: a call with too many arguments now names them
  (`error: too many arguments for 'check'. Expected 1 argument but got 2: a, b.`), and a negative number such as `-5` is
  read as an argument (`exec -1`, `rql --schema -1`, `run-script x.gd -5`) instead of failing with `unknown option '-5'`.
  commander 15 and chalk 6 declare
  Node.js >= 22.12 / >= 22; `@baizor/gamedev-cli-core` already required Node.js >= 22.14.

## 0.39.0 - 2026-11-12

- **A connection dropped mid-call exits 7 `UNREACHABLE`.** A socket the server took and then closed — before the
  answer's headers, in the middle of its body, a reset (`ECONNRESET`, `EPIPE`, undici's `UND_ERR_SOCKET` "other side
  closed" / "terminated") — now fails `run-tool`, `run-system-tool`, `exec`, `rql` and `tools` with exit **7** `UNREACHABLE`
  (`connection-reset`), the same in all three engine CLIs (one helper, `networkFailureReason` of
  `@baizor/gamedev-cli-core` ^0.11.1). It was exit 1 `ERROR`, and a body cut off after a 200 was read as an empty
  answer. A connect timeout or an unreachable host (`ETIMEDOUT`, `EHOSTUNREACH`, `ENETUNREACH`) is exit 7 too (was 1).
  `tools` fails the same way (exit 7) when no cached list exists: a server that dropped the connection is no longer
  answered with the built-in list, which stays for an editor that is not running.
- **One failure table shared with `unity-mcp-cli` and `unreal-mcp-cli`.** A failed `run-tool`, `run-system-tool`,
  `exec`, `rql` or `tools` call is classified by `classifyToolFailure` of `@baizor/gamedev-cli-core` ^0.11.0, so all
  three engine CLIs give the same exit code and error code (table in the README, `errorCodes` in
  `commands --format json`). The envelope error carries the server's HTTP status: `errors[{code, message, httpStatus}]`.
  Behaviour changes:
  - HTTP 404 (no such tool): exit **2** `NOT_FOUND` (was 6 `TOOL_FAILED`); `tools <name>` with no such tool: exit **2**
    `NOT_FOUND` (was 6).
  - HTTP 401 / 403: exit 6 `NOT_AUTHENTICATED` (was 6 `TOOL_FAILED`).
  - HTTP 400 and any other 4xx: exit **2** `USAGE` (was 6 `TOOL_FAILED`); a 422 whose error starts with
    `[invalid_params]` is `USAGE` too.
  - HTTP 408: exit 14 `TIMEOUT`; HTTP 429: exit 17 `BUSY` (were 6 `TOOL_FAILED`).
  - HTTP 503 whose error says no engine plugin is connected: exit **7** `UNREACHABLE` (was 17 `BUSY`).
  - An editor start that waited out another CLI call's start lock: exit **17** `BUSY` (was 7 `UNREACHABLE`).
  - A path that does not exist or is not a Godot project (no `project.godot`): error code `NOT_FOUND` (was `USAGE`;
    exit 2 either way).
- **`close` stops the editor's local MCP server too.** The addon runs `gamedev-mcp-server` as a child of the editor and
  stops it when the editor quits cleanly, but `close --force` hard-kills a GUI editor without its children, so the
  server kept running. `close` now notes the servers in that editor's process tree before closing it (by parentage, not
  by command line) and, once the editor is gone, kills each one still running with the processes it started, after
  checking its PID still names the same process. Another project's or editor's server is never touched.
- **ReflectorNet 5.5.2.** The `install-plugin` fallback pin (addons without `nuget-deps.json`) follows the addon: its
  reflection caches no longer reserve storage for their full capacity up front (about 1 MB less per converter).
- **`run-tool` no longer prints a screenshot's base64 in text mode.** A tool answer with an image fell back to the whole
  response JSON, so one `screenshot-viewport` call wrote about 2 MB to stdout. The JSON now names the image's size
  instead of its data; `--format json` and `--raw` keep the data, and a screenshot tool's `savePath` writes a file.
- **`setup-skills` writes a cold-start `godot-cli` skill** instead of the outdated install guide and the ten
  hand-written tool-family skills: no `status` / `run-tool rql-schema` first, `rql` recipes, `check` / `test`,
  `--format json` and the exit codes, with `references/rql.md` and `references/install.md` for depth. Offline, from
  the same source as the root `--help` (`src/lib/cli-guide.ts`). The `godot-mcp*` skills of earlier versions are
  removed; the addon's own install guide is now `godot-cli-install`, so the editor no longer overwrites `godot-cli`.
  The skill shows every `rql` recipe, among them a Godot property or script variable by name (`props["..."]`);
  `references/rql.md` holds the language. Its description says it is for editor work and that editing scripts alone
  needs only `check`.
- **`rql '<query>'`: one RQL query without JSON quoting.** A query ending in `set` / `call` goes to `rql-mutate`
  (`--dry-run`, `--max-targets`), any other to `rql-query`; `--schema [type]` runs `rql-schema`; `-f <file>` / `-f -`
  reads the query. After a save (`SaveScene()`, `NewScene(...)`, resource edits) it lists the files written, and an
  operator spelled as in another language (`startsWith`, `like`) gets a hint.
- **`run-tool` text mode prints the answer alone**: a text answer as its text, without the heading, the Tool / URL /
  Auth lines, the divider and the spinner lines (`--verbose` adds the endpoint; status lines go to stderr; `--raw` and
  `--format json` are unchanged).
- **A shorter root `--help` (5.7 KB -> 1.7 KB)**: the everyday commands, the other command names and seven RQL recipes;
  a subcommand's help starts with a plain line instead of a box.
- **The exit codes, `--format`, the result envelope, the `commands` manifest and the local-server fallback rule
  now come from `@baizor/gamedev-cli-core` 0.9.0** (one contract for the three engine CLIs). `commands --format json` lists the commands in registration order, adds `globalOptions` and option `choices`, leaves out hidden options (`close --url`) and has reworded exit-code descriptions; `--format` is trimmed, the last one on the command line wins (up to `--`), and a bad value reports `--format must be one of: …`; a `UsageError` reaching the entry point exits 2 (`USAGE`); the envelope is written synchronously, and a json/ndjson command that exits without one still leaves one on stdout. An unreadable
  sign-in no longer prints PowerShell's DPAPI exception, and a forced close of an editor godot-cli started also kills its
  child processes.
- **`tools [name]`** lists the editor's AI tools (MCP `tools/list`, starting a headless editor when none answers; cached in
  `.ai-game-dev/tools.json`), and with a name shows its arguments and an example `run-tool` call. A tool that does not
  exist (HTTP 404) now prints the server's error and points to `godot-cli tools`; the raw response only with `--verbose`.
  The root `--help` ends with the everyday workflow.
- **`open` on a machine that never signed in** gives the editor the project's local server (Custom, the plugin starts
  it; in memory, nothing is persisted) instead of a Cloud connection that cannot work, so `wait-for-ready` / `run-tool`
  reach it. `status` and `wait-for-ready` follow the project's connection mode like `run-tool`.
- **A signed-in machine is never switched to a local server.** On a Cloud project, `open --headless` (and the
  auto-start of `run-tool` / `tools`) no longer starts an editor on the project's local server: a sign-in that cannot be
  used fails with its sign-in message (exit 6), a working one says to use `open`, `run-tool` and `exec`, which go
  through ai-game.dev (exit 6). A windowed `open` with an unusable sign-in also exits 6 instead of starting an editor
  on a connection it cannot use. `exec` calls a non-local `--url` / `GODOT_MCP_HOST` directly instead of starting an
  editor on the local port, and `GODOT_MCP_CLOUD_URL` no longer turns a Custom project into a Cloud one.
- **`close` closes an editor godot-cli started** through its plugin (as `--owned-only` does) instead of a window close it
  cannot receive. For an editor run by the `_console` build (no window of its own), a plain `close` asks the editor window
  it runs to quit; **`close --force`** stops such an editor and its child process; `close` and `setup-skills` accept `--path`.
- **A C# build that fails before an editor start** is reported as its compiler errors (`file(line,col): error CS…`), and
  an editor that never became ready points to `godot-cli check`.
- **Headless commands that judge Godot by its log, not its exit code** (an `--import` with a GDScript parse error or an
  addon that fails to load still exits 0). `check [path] [--strict]`: a CI gate without an editor (import, `dotnet
  build`, editor boot with the addon's load marker, a load of every GDScript) reporting `res://file:line` and
  `file(line,col): error CS…`. `test [path]`: GUT or gdUnit4, headless, hard timeout, verdict from the JUnit report
  cross-checked with the log (a test script that fails to load does not pass); `--filter`, `--output`, `--format github`.
  `export <preset> <output> [--debug|--pack]`: checks the templates first and the output file and log afterwards.
  `import [path]`, and `run-script <file.gd>` (one-shot `SceneTree` script, exit from `quit(code)`). They refuse a
  project open in an editor (`PROJECT_OPEN`, `--allow-open` overrides). Library: `checkProject`, `importProject`,
  `runTests`, `exportProject`, `runScript`, `parseGodotLog`, `parseJUnit`.
- **Exit codes and `--format` shared with unity-mcp-cli and unreal-mcp-cli.** 0 success, 1 unclassified, 2 usage
  (also unknown options, which exited 1), 6 command failed (a tool answering `status: "error"` or an HTTP error
  other than 502/503/504, script or compilation errors), 7 unreachable (was 1; also HTTP 502), 8 tests failed (a
  suite-level setup/teardown failure counts), 14 timeout (`wait-for-ready` timed out with 1; also HTTP 504), 17 busy
  (HTTP 503), 18 awaiting input. A headless run stopped by Ctrl+C / SIGTERM kills the Godot process tree and exits 1.
  `--format text|json|ndjson` on `run-tool`, `run-system-tool`, `exec`, `status`, `wait-for-ready` and the new
  commands: one `{success, command, data, errors, warnings}` envelope on stdout (also for argument errors), logs on
  stderr (ndjson: one JSON event per line). `commands [--format json]` prints a manifest of every command, its
  arguments and options, and the exit codes.
- **`run-tool`, `run-system-tool` and `exec` follow the project's connection mode.** Without `--url` / env / marker they
  read the mode the addon uses (env, project `.env`, persisted config, default Cloud): Cloud goes to ai-game.dev with
  the sign-in; a machine that never signed in falls back to the project's local server with a warning; a sign-in that
  cannot be used fails with `NOT_AUTHENTICATED` (exit 6) instead of switching to a local server.
- **`run-tool` / `run-system-tool` start a headless editor** when the call is refused on the project's local server,
  like `exec` (a running editor is reused and never closed). `--no-start` turns it off; `--once` closes the editor
  afterwards when this call started it; `--no-build`, `--editor-path`, `--ready-timeout`.

## 0.37.0 - 2026-11-08

- **`update` updates everything.** `update [path]` brings the project's addon and installed extensions to their latest
  versions, then updates the CLI itself (it used to update only the CLI). From a subfolder it finds the project; outside a
  project it updates only the CLI. `--check` reports (exit 2 when something is outdated); `--no-self`, `--no-project` and
  `--no-extensions` skip a step. A linked addon is left alone. Extensions float (`Version="*"`), so a forced `dotnet restore`
  moves them; one pinned to a concrete version is kept and reported, and a failed restore is a warning. Library:
  `updateProject`.

## 0.36.0 - 2026-11-07

- **Code-Exec 0.4.1.** The `install-plugin` fallback pins (addons without `nuget-deps.json`) follow the addon: a
  `Monitor.Pulse` between two slices of a guarded `Monitor.Wait` is no longer lost.

## 0.35.0 - 2026-11-05

- **McpPlugin 8.19.0.** The `install-plugin` fallback pin follows the addon (McpPlugin 8.16: `ToolUnavailableException`
  answers 503; 8.17: restart notices, portless local server URLs repaired; 8.18: Claude Desktop takes no HTTP config
  file entry, in Cloud mode it is added as a Claude custom connector).
- **McpPlugin 8.15.0.** The `install-plugin` fallback pin follows the addon (McpPlugin: a tool that throws on the
  request's content is HTTP 422 on the server's direct endpoint, not 500).

## 0.34.0 - 2026-10-31

- **`openProject` `spawnImpl`** (type `EditorSpawnImpl`): an embedder starts the editor its own way. It gets the
  editor path, arguments and full environment, and returns the started process or a promise of the editor's pid,
  which `openProject` waits for before `editor-launched` and `editorPid`; a rejection fails the open. The
  `editor-launched` line (and `open`'s output) names the pid once known and never says `PID: unknown`.
- **Editors the CLI starts get `DOTNET_ThreadPool_ThreadsToKeepAlive=-1`** (`open`, `open --headless`, `exec`; a value
  you set is kept). Works around the .NET 10 runtime bug dotnet/runtime#135441 (crash or hang after a C# assembly
  reload) until the servicing fix dotnet/runtime#136481 ships.
- **`configure`: tools are shown or hidden, not enabled or disabled.** The flag only decides what MCP clients see listed;
  a hidden tool still runs when called by name. `.godot-mcp/features.json` entries are written as `{ name, visible }`
  (a file with the old `enabled` key is still read); `--list` prints `[visible]` / `[hidden]`. Flag names are unchanged.
- **McpPlugin 8.14.0, ReflectorNet 5.5.1, server 9.3.0.** The `install-plugin` fallback pins and the default server
  download follow the addon (McpPlugin: game-only tools reach the game while the editor is connected; no
  warnings about list changes while disconnected or about a connect canceled on request; status queries do not
  connect).
- **`install-plugin` sets `EnableDynamicLoading`.** The consumer `.csproj` gets `<EnableDynamicLoading>true</EnableDynamicLoading>`
  (as in Godot's own C# template) when it lacks it or has it `false`: without it the package assemblies are not copied
  to `.godot/mono/temp/bin/<config>/` and a game run from the editor cannot instantiate any C# script.
- **RQL 0.3.0, Code-Exec 0.4.0.** The `install-plugin` fallback pins (addons without `nuget-deps.json`) follow the
  addon (RQL: typed Resource literals, vector functions, key warnings; Code-Exec: a `timeout` budget, snippet threads
  stopped with their run, blocking waits stop at the budget).

## 0.32.1 - 2026-10-22

- **ReflectorNet 5.5.0, McpPlugin 8.12.0, server 9.2.15.** The `install-plugin` fallback pins (addons without
  `nuget-deps.json`) and the default server download follow. ReflectorNet 5.5.0's base `MainThread` now detects the main
  thread by its `SynchronizationContext`; the addon is unaffected (`GodotMainThread` overrides that detection).

## 0.32.0 - 2026-10-20

- **In-game `script-execute` opt-in.** `install-plugin` writes Code-Exec, its Roslyn adapter and
  `Microsoft.CodeAnalysis.CSharp` with `'$(GodotMcpCodeExecInGame)' == 'true' or (<editor-only condition>)`, so a game
  that sets `GodotMcpCodeExecInGame=true` keeps them in its exports (RQL stays editor-only). Entries an older
  version wrote with the editor-only condition are upgraded; a `Condition` the project set is kept. The addon marks
  those packages `inGameOptIn` in `nuget-deps.json` (an older `godot-cli` ignores the flag and writes them
  editor-only; with `--source` it reads the new csproj condition as none and writes them unconditioned, so use
  this version for `--source` installs). A newer Roslyn the project pins keeps its version but moves between the
  two canonical conditions too.

## 0.31.0 - 2026-10-20

- **McpPlugin 8.11.0; `exec` waits for the server's tool timeout.** `install-plugin` pins `com.IvanMurzak.McpPlugin`
  8.11.0 (fallback for addons without `nuget-deps.json`). The addon starts its local server with
  `tool-timeout=300000` (on a server built on McpPlugin 8.11.0+ a call is sent to the editor once and may run
  5 minutes; `plugin-timeout` is only the connection timeout), so `exec`'s default `--timeout` goes from 180000 to
  310000 ms and a slow call ends with the server's timeout error rather than a client abort. Older servers ignore
  `tool-timeout` and still give up after about 110 s.
- **No Roslyn in exported games.** `install-plugin` writes the addon's editor-only packages (RQL, Code-Exec, Roslyn)
  with a Condition that leaves them out of Godot's export builds, and adds it to entries an older version wrote (a
  `Condition` the project set is kept). The installed addon says which packages are editor-only (`editorOnly` in
  `nuget-deps.json`); an older addon marks none.
- **Editor sessions on `@baizor/gamedev-cli-core` 0.7.1.** The pre-launch C# build of `exec` / `open --headless`
  runs in the session's `beforeLaunch` hook, under its heartbeated startup lock and only when the call starts the
  editor: parallel cold calls build once (the CLI's own `.ai-game-dev/build.lock` is gone). The lease records the
  server URL and connection mode; while cli-core verifies that lease live (same host, pid and process start time),
  `exec` / `open --headless` talk to that server whatever `--url` / `GODOT_MCP_HOST` say (a crashed editor's lease
  is never followed), and `close --owned-only` / a windowed `open` send `session-close` there with the lease's nonce
  (`close --url` is now a hidden fallback for a lease written by 0.30.0). A user's editor that does not answer is
  reported after the session's own `foreign` wait (now 60 s, as in unity-mcp-cli). An editor started by another
  call that does not answer is no longer stopped (that call may still wait for it). The session files are listed
  in `.ai-game-dev/.gitignore`. Library: `createGodotSession` and the `GodotSession` type are exported;
  `GodotSession.probe` is removed (the session probes itself).

## 0.30.0 - 2026-10-19

- **`exec`: run C# in the editor.** `godot-cli exec '<code>'` (or `-f <file>` / stdin, repeatable `--using` /
  `--include`) calls the addon's new `script-execute` tool. A running editor of the project is reused; otherwise the
  C# assembly is built and a **headless** editor starts (`--window` for a GUI one) on the project's local server,
  which its plugin starts itself (`GODOT_MCP_START_SERVER`); a headless one quits by itself after `--idle` seconds
  (default 300) without tool calls. A user's editor whose local server does not answer is reported after 20 s. Built on `@baizor/gamedev-cli-core` 0.7.0 `EditorSession` (lease
  `.ai-game-dev/session.json`, startup lock: parallel calls start one editor). Library: `execCode`, `ensureEditor`,
  `createGodotSession`.
- **`open --headless [--idle-timeout <s>]`** starts that session without running code; a windowed `open` first
  closes a headless editor the CLI started for the project. **`close --owned-only`** saves and quits only an editor
  the CLI started, through the plugin's `session-close` system tool (a windowless editor gets no WM_CLOSE).
- `install-plugin` keeps a newer third-party package the project already pins (e.g. its own Roslyn) instead of
  downgrading it to the addon's pin; `com.IvanMurzak.*` pins are still reconciled exactly.
- `install-plugin` writes the addon's three new NuGet pins (`com.IvanMurzak.CodeExec` and `.Roslyn` 0.2.0,
  `Microsoft.CodeAnalysis.CSharp` 4.12.0); `setup-skills` lists `script-execute` and the `session` family.

## 0.29.0 - 2026-10-18

- **Extension catalog: the extensions are RQL modules.** The `EXTENSIONS_CATALOG` mirror follows the shared
  `extensions.catalog.json`: every Godot-AI-* extension (1.0.0) contributes no MCP tools any more (`tools: []`) and
  its description names the RQL surface it adds to `rql-query` / `rql-mutate` instead.

## 0.26.0 - 2026-10-12

- **`install-plugin` pins the NuGet packages of the addon it installs.** The consumer `.csproj`'s
  `PackageReference` versions now come from the installed addon — `addons/godot_mcp/nuget-deps.json`,
  which the release workflow generates from `Godot-MCP.csproj` into the addon zip — instead of the
  versions baked into this CLI build, so `--version <other>` and `skipMaterialize` over a different
  addon no longer pin mismatched packages. `--source <checkout>/addons/godot_mcp` reads the checkout's
  `Godot-MCP.csproj`. Addon zips without the manifest (releases up to and including 0.25.2) fall
  back to the built-in pins with a warning. The library result gains `csproj.packagesOrigin`
  (`addon-manifest` | `source-csproj` | `builtin`).

## 0.25.0 - 2026-09-24

- **Antigravity: two config file locations.** Antigravity reads its global MCP config from
  `~/.gemini/config/mcp_config.json` *or* `~/.gemini/antigravity/mcp_config.json` (which one differs per
  install), so `setup-mcp antigravity` now writes the entry into **both** (creating missing files,
  preserving every other entry), prints both paths, and fails naming the path it could not write.
  The library result gains `configPaths`.
- **`setup-mcp <agent> --regenerate-key` no longer breaks the project's other agent configs.** Before
  revoking the previous key it rewrites every other agent config whose `ai-game-developer` entry still
  carries it (pinned or `--no-pin` URL); if any cannot be rewritten — or still holds the key anywhere
  else — the previous key is NOT revoked and the configs are named in a warning. The library result gains `rewrittenConfigPaths`.

## 0.21.0 - 2026-08-16

- **Unified machine auth (unified-machine-auth f2).** The CLI adopts
  `@baizor/gamedev-cli-core@0.4.0`'s shared machine-auth stack; the CLI-local machine-credential
  store copy (`src/utils/machine-credentials.ts`) is **deleted** — cli-core is the only TS store
  implementation (families schema v2, atomic writes, cross-process lock, unreadable-store honesty).
  - `login` now runs the F1 agent login: an **agent-scope** (`mcp:agent`) device grant, committed
    under a first lock hold, with the tools (`mcp:plugin`) credential **derived via RFC 8693 token
    exchange** and committed (+ the v1 compat mirror) under a second hold. A failed exchange leaves
    the machine "partially authorized" (agent family committed) and the derivation is retried.
  - New **`login --tools-only`** (O10): CI/automation mode — mints and stores a plugin family
    ONLY, so the desktop App cannot pick the sign-in up and the runner is its own revocable device.
  - New **`login --yes`** + account-switch guard (D6/F7): signing in as a *different* account than
    the machine store holds now requires confirmation (TTY prompt, `--yes`, or fail-closed decline
    in non-interactive runs); declining revokes the just-minted credential and leaves the store
    untouched.
  - Commands that use a persisted cloud credential (`open --mode Cloud`, `run-tool`, `status`,
    `wait-for-ready`) now resolve it through cli-core's `MachineCredentialProvider` — an expired
    access token is **refreshed automatically** under the cross-process lock (presenting the
    family's stored `client_id`, `scope`/`resource` omitted) instead of being handed out stale.
  - The legacy per-project sink `<project>/.godot-mcp/credentials.json` is **no longer written
    anywhere**. It is still read as a fallback for one release and is **migrated into the machine
    store on first use** (as a legacy family, under the lock, only when the machine store is
    empty); `login --project` now persists to the per-project store
    `<project>/.ai-game-dev/credentials.json` (gitignored) instead.
  - `install-plugin --enroll` commits its redeemed credential through the same shared machinery
    (plugin family, own `client_id`, under the lock), with the account-switch guard failing closed.
  - The `login` "already authenticated" gate is **plugin-plane-gated**, and a **partially
    authorized** machine (agent family committed, plugin derivation failed) is repaired by
    `login` in place: it re-runs ONLY the derivation leg from the committed agent family — no
    second device flow, no browser — or fails with an actionable message naming `--force`.
    An agent-only store never reads as "already authenticated" (review f2 B1).
  - An **unreadable per-project credential store** now surfaces "re-authorize this project"
    instead of silently falling back to the machine account (review f2 A1 — a command must not
    run as a different account than the project chose).

## 0.20.0 - 2026-07-26

- **BREAKING (requires a matching addon).** `status` and `wait-for-ready` now probe
  `/api/system-tools/ping` instead of `/api/tools/ping`. The addon's `ping` became a **System** tool
  (owner ruling 2026-07-25, for parity with Unity-MCP), and `McpPluginBuilder` partitions tools by
  `ToolType` into two disjoint registries — so `ping` no longer answers on the standard tool route at
  all. Pair this CLI with an addon of the same release; against an OLDER addon (where `ping` is still
  Standard) both commands report a healthy editor as unreachable. There is deliberately no fallback
  probe, matching the Unity CLI, which has always probed the system route.

## 0.14.0 - 2026-06-28

- `install-extension <id> [path]` — install a Godot-MCP **extension** (an optional AI-tool-family package)
  into a Godot C# project: resolve `<id>` from the shared catalog, add/update its `<PackageReference>` in
  the project `.csproj` (added when absent, version-bumped only when newer, no-op when up to date), then
  ask the user to rebuild. Idempotent and behaviorally identical to the in-editor Extensions dock.
- Added `installExtension` to the library API, plus the shared `EXTENSIONS_CATALOG` + `findExtension`
  exports so the app can render/install the same list the dock + CLI use.
- The extension catalog (`addons/godot_mcp/extensions.catalog.json`) is now the single source of truth
  consumed by all three channels: the dock parses it via an embedded resource, the CLI mirrors it
  (`extensions-catalog.ts`, parity-tested), and the app imports it from the `godot-cli` library.

## 0.1.0 - 2026-06-06

Initial release. A cross-platform CLI for Godot-MCP, mirroring `unity-mcp-cli`'s feature set and structure,
adapted for Godot.

- `open` — resolve the Godot editor binary (`GODOT_BIN`/`GODOT4_BIN` → PATH → per-OS common dirs) and
  launch `--editor --path <project>` with the `GODOT_MCP_*` connection env vars.
- `run-tool` / `run-system-tool` — POST to `<url>/api/tools/<name>` and `<url>/api/system-tools/<name>`.
- `status` — detect a running Godot editor and probe MCP-server health.
- `wait-for-ready` — poll the server until it answers `ping`.
- `setup-mcp` — write an AI-agent MCP-client config (claude-code, claude-desktop, cursor, vscode, custom)
  pointing at the Godot server's `<host>/mcp` URL.
- `configure` — list / enable / disable tools, prompts, and resources in the project-local
  `.godot-mcp/features.json`.
- `close` — gracefully terminate the Godot editor for a project (`--force` to hard-kill).
- `install-plugin` / `remove-plugin` — enable/disable the `godot_mcp` addon in `project.godot`
  `[editor_plugins]`.
- `update` — check npm for a newer version and install it.

`setup-skills` is intentionally not ported: Godot skills are generated addon-side by the McpPlugin engine,
and the Godot MCP server exposes no skill-generate HTTP endpoint.

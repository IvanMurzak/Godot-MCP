**English** · [中文](runtime-security.zh-CN.md) · [日本語](runtime-security.ja.md) · [Español](runtime-security.es.md) · [فارسی](runtime-security.fa.md) · [हिन्दी](runtime-security.hi.md) · [العربية](runtime-security.ar.md)

# Runtime (in-game) security contract

Godot-MCP can run **inside a running / exported game build** (debug or release), not only the editor —
see [Runtime usage (in-game)](runtime.md) for the full how-to. Running an MCP
connection inside a shipped game opens a **remote-control surface**: anything your registered
`[AiToolType]` tools can do, a connected MCP client can drive. This document is the security contract
for that mode. Read it before shipping a build that calls `GodotMcpRuntime.Initialize(...)`.

## Guarantees the runtime gives you

- **Opt-in only — never auto-connects.** The editor plugin connects on boot; a game build does **not**.
  `GodotMcpRuntime.Initialize(...).Build()` returns a **default-OFF** `GodotMcpRuntimeHandle`. Nothing
  connects until *your* code explicitly calls `handle.Connect()`. There is no auto-connect code path in
  a non-editor build.
- **Zero tools by default — strictly manual.** A freshly-built runtime registers **no** MCP tools. The
  attack surface is exactly the set of `[AiToolType]` classes you opt in via
  `builder.WithToolsFromAssembly(...)` / `builder.WithTools(...)` — no more. With none registered, the
  connection still builds and connects with an empty tool set (exactly Unity-MCP's model).
- **Editor tool families cannot leak in.** The addon's editor tool families (`Tool_Rql`, `Tool_Script`,
  `Tool_Screenshot`, `Tool_Session`) are gated by `#if TOOLS` and do **not compile** into an exported game build. Even a
  `WithToolsFromAssembly(...)` over the addon's own assembly cannot register them.
- **No persisted-config auto-load.** A game build never silently reads a saved (`user://`) config file —
  that is an editor-only convenience. Host and token come only from your code (`WithConfig`) or from
  `GODOT_MCP_*` process environment / a project `.env`, which `GodotMcpConfig` reads live.

## What you must do when enabling it

- **Connect deliberately.** Only call `handle.Connect()` when you actually intend to expose tools (a dev
  build, a QA harness, an explicitly-designed in-game agent feature). Call `handle.Disconnect()` /
  `handle.Dispose()` to stop exposing them.
- **Register the minimum tool set.** Prefer `WithTools(typeof(MyToolFamily))` over a broad
  `WithToolsFromAssembly(...)` when you only need a few tools. Every registered tool is reachable by a
  connected client.
- **Prefer loopback + a token.** For local tooling, bind Custom mode to a loopback host
  (`http://localhost:…` / `127.0.0.1`) and set `AuthOption = Consts.MCP.Server.AuthOption.token` with a real
  `Token`:

  ```csharp
  // using McpServerConsts = com.IvanMurzak.McpPlugin.Common.Consts.MCP.Server;
  builder.WithConfig(config =>
  {
      config.ConnectionMode = GodotMcpConnectionMode.Custom;
      config.Host           = "http://localhost:8080";   // loopback
      config.AuthOption     = McpServerConsts.AuthOption.token;
      config.Token          = "your-secret-token";  // discouraged: see the env-var form below — don't ship a hard-coded secret
  });
  ```

  Prefer the out-of-band form below, so the build carries no embedded secret:

  ```bash
  export GODOT_MCP_CONNECTION_MODE=Custom
  export GODOT_MCP_HOST=http://localhost:8080
  export GODOT_MCP_AUTH_OPTION=token
  export GODOT_MCP_TOKEN=your-secret-token
  ```

- **Do not expose an unauthenticated MCP surface on a public interface in a release build** unless you
  have explicitly designed and secured that surface. Treat any non-loopback host as a deliberate,
  reviewed decision.
- **Change the host or mode only while disconnected.** Unless you assign your own `CredentialProvider`, each
  connection's bearer is bound to the mode and host it dials: after a change, a reconnect of the existing link
  is sent no token, so call `handle.Disconnect()` and `handle.Connect()` to switch servers.
- **Do not embed long-lived secrets in the shipped binary.** Prefer `GODOT_MCP_TOKEN` from the
  environment over a hard-coded `config.Token` so the token is not extractable from the build.
- **Enable runtime-error capture only on a trusted connection.** `builder.WithRuntimeErrorCapture()` is
  **OFF by default**. When enabled, captured errors forward the **full** message and (for C# faults) the
  **full managed stack trace** to the connected agent via the `runtime-errors-get` tool. Those strings can
  embed sensitive runtime data — absolute filesystem paths, machine/user names, query strings, or a
  secret/token that surfaced in an exception message or argument. That is the intended diagnostic value,
  but it widens the data exposed over the connection. Enable it only on a loopback host with
  `AuthOption = Consts.MCP.Server.AuthOption.token` and a real token — never on an unauthenticated public
  interface in a release build.

## In-game code execution (`WithCsharpExec`)

`builder.WithCsharpExec()` registers `csharp-exec` in the game: a connected client sends C#, the game
compiles it with Roslyn and runs it on its main thread. That is **arbitrary code execution in the game
process**, with the player's file system and network access. It is OFF by default and it needs a build
opt-in: an exported game has Code-Exec and Roslyn only when its `.csproj` sets `GodotMcpCodeExecInGame=true`
and defines `GODOT_MCP_CODE_EXEC_IN_GAME` ([Running C# in the game](runtime.md#running-c-in-the-game)). Without the opt-in the call logs
a warning and registers nothing.

> **Games started from the editor.** Their build is the editor build (`TOOLS`), so the addon's editor tool
> families compile into the game assembly too. A `WithToolsFromAssembly(...)` over that assembly then
> registers them, the editor `csharp-exec` included, with or without `WithCsharpExec()`. In an export
> build they do not exist. Register specific types (`WithTools(...)`) if a game run from the editor must not
> offer them.

- **Debug / dev builds only.** Gate the call (and the csproj opt-in) behind your own dev switch. Never ship it
  enabled in a public release build.
- **Loopback + token, always.** Use a loopback host and `AuthOption = token` with a real token from the
  environment. Anyone who can call tools on the connection owns the process.
- **Desktop CoreCLR only.** NativeAOT and iOS cannot run code emitted at run time; mobile is untested.
- **Size.** The opt-in adds Roslyn (`Microsoft.CodeAnalysis*.dll`, several MB) to the export.

## Environment variables

The runtime config (`GodotMcpConfig`) reads these `GODOT_MCP_*` variables live (process env or project
`.env`). They override values set in code at resolution time.

| Variable | Values | Description |
| -------- | ------ | ----------- |
| `GODOT_MCP_CONNECTION_MODE` | `Cloud` / `Custom` | Connection mode (a loopback host implies `Custom`). |
| `GODOT_MCP_CLOUD_URL` | URL | Override the Cloud base URL (default `https://ai-game.dev`). |
| `GODOT_MCP_HOST` | URL | Custom-mode server host (default `http://localhost:8080`). |
| `GODOT_MCP_AUTH_OPTION` | `none` / `oauth` / `token` | Custom-mode auth: anonymous / account (oauth) / offline bearer (`token`). Unset, a `GODOT_MCP_TOKEN` selects `token`. |
| `GODOT_MCP_TOKEN` | string | The bearer token (routed to Cloud or Custom by the active mode). |
| `GODOT_MCP_LOG_LEVEL` | `Trace` / `Debug` / `Info` / `Warning` / `Error` / `None` | Log-verbosity threshold. In the editor, tool calls and their results are printed to the Output panel only at `Debug` / `Trace`; at the default `Info` they go to the process's stdout. |
| `GODOT_MCP_EDITOR_PID` | process id | Set by the editor plugin in the editor process, so every process the editor starts inherits it. While that editor runs, the runtime's `Connect()` stays offline in a process that carries it (unless opted in below). |
| `GODOT_MCP_RUNTIME_FROM_EDITOR` | `1` / `true` | Process env only. Lets the runtime connect in a game started from the Godot editor (default: it stays offline there, because the game inherits the editor's `GODOT_MCP_*` settings); same as `builder.ConnectWhenRunFromEditor()`. |

## Editor-side surfaces (accepted posture)

The contract above is for a **game build**. Two editor-side surfaces are documented here for completeness;
both are **by design** today (no encryption / no shared-secret is implemented yet — those are deferred,
parity-constrained decisions to coordinate across the Unity / Godot / Unreal siblings).

### Editor token storage is plaintext at rest

When you connect the **editor plugin** (Cloud device-auth, or a Custom-mode token), it persists your
connection config to **`user://godot-mcp-config.json`** (Godot resolves `user://` to the per-platform user
data directory via `ProjectSettings.GlobalizePath`). The bearer token (`token`) and Cloud token
(`cloudToken`) are written as **plaintext JSON** — they are **not** encrypted and **not** stored in an OS
keystore.

- **Trust assumption: the local user account.** Anyone who can read your user data directory can read the
  token. Treat `user://godot-mcp-config.json` as a secret — don't commit it, sync it to a shared drive, or
  paste it.
- **Rotation.** Clear the saved token in the dock (or delete the file) and reconnect.
- **Precedence.** A `GODOT_MCP_TOKEN` process-env value, or a Custom-mode `.env` value, shadows the persisted
  token at resolution time and is **not** written back into this file — so a CI / shared machine can run
  without ever persisting a token to disk. A `.env` token read in Cloud mode is written back on a dock save.
- **A set `GODOT_MCP_TOKEN` is sent to the Custom host.** With no `GODOT_MCP_AUTH_OPTION` it overrides a configured
  `AuthOption = none`, including one set in code. Set `GODOT_MCP_AUTH_OPTION=none` to keep a connection anonymous.

### The dev-control bridge is unauthenticated but gated OFF

A development-only inject/control HTTP bridge (`DevControlServer`) exists for driving the editor dock from
tests / a terminal. It is **unauthenticated**, but its security boundary is threefold:

1. **Editor-only.** It is compiled behind `#if TOOLS`, so it does not exist in an exported game build.
2. **Loopback-only.** It binds **`127.0.0.1`** exclusively — never a routable interface.
3. **Env-gated OFF.** It is constructed and started **only when `GODOT_MCP_DEV_CONTROL=1`** (exactly `1`).
   An unset / any-other value means the bridge never listens — a shipped addon, and any normal editor
   session, never opens the surface.

That env gate is **load-bearing**: it is the single thing standing between "dev scaffolding" and "an
unauthenticated control surface on the live dock". It is enforced by a pure-managed predicate
(`DevControlGate.IsEnabled`) with a unit test (`DevControlGateTests`) **and** a boot-time assertion at the
construction site (`DevControlGate.AssertEnabledOrThrow`), so a regression that wires the bridge on without
the env var fails fast in CI and at runtime rather than silently shipping enabled.

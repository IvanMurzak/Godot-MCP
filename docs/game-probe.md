# Live game inspection

Use a running editor debug session to reproduce an interaction, read actual C# state and save game images or short clips. The add-on uses Godot's existing debugger channel. It opens no extra game port and needs no game-specific scripts or external video encoder.

## Setup

1. Install and enable the Godot .NET add-on as usual. To recover a local server automatically, use a loopback custom connection with Keep Connected enabled. Check **Start local server with editor** in the connection panel. This choice is local to the project on this machine. It uses the same server installation and credentials as the manual Start button. Stop pauses recovery. Headless launches and an explicit `GODOT_MCP_START_SERVER` setting keep their own startup policy.
2. For game inspection, add the following entry to the project's existing autoload section, or create the section once. This choice is independent of server startup.

```ini
[autoload]
GodotMcpProbe="*res://addons/godot_mcp/Runtime/LiveGameProbe.cs"
```

3. Build C#, restart the editor, then start the game with F5 or the editor's `PlayScene` call. Use a trusted development session. The probe can simulate input and invoke getters in your game. Choose public state that is safe to read and avoid secrets. Remove the autoload before uninstalling the add-on.

The autoload is inert in exports. Only editor builds running the game with an active debugger start the probe. Headless `game-run` is a separate standalone check.

## Request and reply

Send one line at a time with `rql-mutate`. Every call returns an integer request ID immediately. The final optional argument is the Godot debugger session index, default 0. Split-screen cameras share the same session.

```text
editor | call GameViews()
editor | call InspectGame("/root", "", 2)
```

Use `rql-query` to poll your ID, replacing 1 below. Wait a short interval between queries while the status is `pending`. The result is either `ok` with text or an absolute capture path, or `error` with a diagnostic.

```text
gameProbes | where id == 1 | select status result
gameProbes | first 5 | select id session operation status result
```

Up to eight requests may be pending. The editor keeps up to 32 rows, newest first. Requests time out after 30 seconds. If no reply arrives, check the autoload, debugger session and pause state. Restart the game after a C# reload. A game runs at most one input sequence, one performance sample and one capture concurrently.

## Examples

Substitute paths from the running tree and camera list.

```text
editor | call InspectGame("/root/Main/Car", "Health,Grip", 0)
editor | call DriveGame("W:30,W+D:20,none:5,@fire:3")
editor | call DriveGame("cancel")
editor | call SampleGame("/root/Main/Car", 120)
editor | call CaptureGame()
editor | call CaptureGame("/root/Main/Player2/View")
editor | call CaptureGame("/root", 3, 15)
```

- `InspectGame(path, properties, depth)` walks up to 64 nodes at depth 0–8. Request up to 16 public C# properties or fields by name. Getters can have side effects. Rigid bodies and vehicle wheels include physics details where available. Contact counts depend on the body's contact reporting settings.
- `DriveGame(sequence)` holds case-sensitive Godot C# key names or mapped `@actions` for physics ticks. Combine keys with `+` and use `none` to release. The limit is 64 steps and 600 total ticks. Simulated keys go through Godot input. Mapped actions use `Input.ActionPress` and do not emit key events. Avoid manual input during a sequence. The probe releases its inputs on completion, cancellation or shutdown.
- `SampleGame(path, frames)` measures 2–300 frame intervals, with a 25-second sampling limit. Use an empty path for global metrics. Mean, p95 and worst frame time use wall time. Engine monitors can lag. Render setup measures CPU time. For rigid bodies, peak estimated net force uses mass times the change in velocity per physics tick divided by tick duration. It includes collisions and gravity. Individual tire forces require instrumentation in the game.
- `GameViews()` lists viewport paths, sizes and current cameras. `CaptureGame(path, seconds, fps)` takes a full-resolution PNG by default. Use `/root` for the composite image, or a viewport or its current camera for that viewport's rendered contents. Use a windowed or fullscreen game with rendering active. Clips last 1–5 seconds at 1–24 fps, fit within 960 × 540 and use Motion JPEG with stereo PCM audio in AVI. Audio comes from the shared master bus, even for a single view. The capture effect is temporary. Slow frames may be repeated. Measure performance separately because image readback and encoding cost frame time.

Images and clips stay in the game's `user://godot-mcp/` directory until you delete them. Only the absolute file path comes back through the probe. If NPU_For_MCP is available on that machine, pass two returned PNG paths to `compare_images` or an AVI path to `analyze_video` for additional checks. This works with window capture disabled. Confirm gameplay outcomes using live state.

## Check a local installation

With the debugger running, set `GODOT_MCP_TOKEN` in the test process environment if bearer authentication is enabled. Use the actual local server port. The script needs Python 3 and the server's local HTTP tools API.

```sh
python scripts/smoke_game_probe.py --port 25160 --capture
```

The test checks inspection, camera discovery, timing, idle input and validation errors. The optional capture check writes a PNG and a one-second AVI with audio on the same machine. It leaves the game running.

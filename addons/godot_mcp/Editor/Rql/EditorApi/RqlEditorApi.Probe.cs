/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS
#nullable enable
using System;
using com.IvanMurzak.Godot.MCP.Editor.Inspection;
using Rql;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    public sealed partial class RqlEditorApi
    {
        static ProbeDebugger Debugger => ProbeDebugger.Current ??
            throw new InvalidOperationException("Add the GodotMcpProbe autoload and restart the editor. See docs/game-probe.md.");

        [RqlCallable("Inspect a running game's node and descendants (depth 0..8). Optional comma-separated property names. Poll gameProbes by returned id.")]
        public int InspectGame(string path = "/root", string properties = "", int depth = 1, int session = 0) =>
            Debugger.Send(session, "inspect", path, properties, depth, 0);

        [RqlCallable("List active game viewports, image sizes and current cameras. Poll gameProbes for paths usable with CaptureGame.")]
        public int GameViews(int session = 0) =>
            Debugger.Send(session, "views", "", "", 0, 0);

        [RqlCallable("Sample live frame, rendering and physics metrics for 2..300 frames, optionally following a node. Poll gameProbes by returned id.")]
        public int SampleGame(string path = "", int frames = 60, int session = 0) =>
            Debugger.Send(session, "sample", path, "", frames, 0);

        [RqlCallable("Simulate held keys or @actions for physics ticks, e.g. W:30,W+D:20,none:5. Use cancel to release. Poll gameProbes.")]
        public int DriveGame(string sequence, int session = 0) =>
            Debugger.Send(session, "input", "", sequence, 0, 0);

        [RqlCallable("Capture a PNG of the root, a viewport or its active camera. For a clip with game audio specify 1..5 seconds and 1..24 fps. Poll gameProbes for the file path.")]
        public int CaptureGame(string path = "/root", int seconds = 0, int fps = 12, int session = 0) =>
            Debugger.Send(session, "capture", path, "", seconds, fps);
    }
}
#endif

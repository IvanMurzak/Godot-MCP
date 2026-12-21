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
using System.Collections.Generic;
using System.Linq;
using Godot;
using Array = Godot.Collections.Array;

namespace com.IvanMurzak.Godot.MCP.Editor.Inspection
{
    public sealed class ProbeResult
    {
        public int id { get; init; }
        public int session { get; init; }
        public string operation { get; init; } = "";
        public string status { get; internal set; } = "pending";
        public string result { get; internal set; } = "";
        internal ulong Started = Time.GetTicksMsec();
    }

    // Do not wait in a tool call. Godot delivers debugger replies on the same main thread.
    [Tool]
    public partial class ProbeDebugger : EditorDebuggerPlugin
    {
        internal static ProbeDebugger? Current;
        readonly List<ProbeResult> _results = new();
        int _nextId;

        public override bool _HasCapture(string capture) => capture == "godot_mcp_probe" && Current == this;

        public override bool _Capture(string message, Array data, int sessionId)
        {
            if (Current != this || message != "godot_mcp_probe:reply" || data.Count != 3) return false;
            var entry = _results.Find(r => r.id == data[0].AsInt32() && r.session == sessionId);
            if (entry != null && entry.status == "pending")
            {
                entry.status = data[1].AsBool() ? "ok" : "error";
                entry.result = data[2].AsString();
            }
            return true;
        }

        internal List<ProbeResult> Results()
        {
            foreach (var row in _results)
            {
                if (row.status != "pending" || Time.GetTicksMsec() - row.Started < 30000) continue;
                row.status = "error";
                row.result = "No reply in 30s. Check the debugger, probe autoload and game pause state.";
            }
            return new List<ProbeResult>(_results);
        }

        internal int Send(int session, string operation, string path, string options, int count, int rate)
        {
            if (path.Length > 1024 || options.Length > 2048)
                throw new ArgumentException("Probe request is too long.");
            if (session < 0 || session >= GetSessions().Count || !GetSession(session).IsActive())
                throw new InvalidOperationException("Start the scene with the editor debugger first.");
            if (Results().Count(r => r.status == "pending") >= 8)
                throw new InvalidOperationException("Wait for an outstanding probe to finish.");
            if (_results.Count >= 32) _results.Remove(_results.Last(r => r.status != "pending"));
            int id = ++_nextId;
            _results.Insert(0, new ProbeResult { id = id, session = session, operation = operation });
            GetSession(session).SendMessage("godot_mcp_probe:request", new Array { id, operation, path, options, count, rate });
            return id;
        }
    }
}
#endif

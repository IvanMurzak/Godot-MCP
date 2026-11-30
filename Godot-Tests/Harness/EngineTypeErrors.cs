/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#nullable enable
#if GODOT4_5_OR_GREATER
using System;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>Godot's error lines (not its warnings) while it is added to the loggers.</summary>
    public partial class EngineTypeErrors : Logger
    {
        readonly Action<string>? _found;

        public EngineTypeErrors() { }

        public EngineTypeErrors(Action<string> found) { _found = found; }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            global::Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (errorType != (int)ErrorType.Warning) _found?.Invoke(rationale.Length > 0 ? rationale : code);
        }
    }
}
#endif

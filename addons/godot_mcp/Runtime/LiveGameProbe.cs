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
using Godot;

namespace com.IvanMurzak.Godot.MCP
{
    // Optional autoload. Keep a valid inert Node in exports, without a debugger,
    // capture code, input simulation or any network client.
    public partial class LiveGameProbe : Node
    {
#if TOOLS
        public override void _Ready()
        {
            if (!Engine.IsEditorHint() && EngineDebugger.IsActive() && OS.HasFeature("editor"))
                AddChild(new Editor.Inspection.ProbeAgent());
        }
#endif
    }
}

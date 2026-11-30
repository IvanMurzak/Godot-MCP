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

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>A project's own resource with exports (EngineTypeMatrix).</summary>
    [GlobalClass]
    public partial class EngineTypeGear : Resource
    {
        [Export] public int Teeth { get; set; } = 8;
        [Export] public Vector3 Axis = Vector3.Up;
        [Export] public Texture2D? Icon { get; set; }
        [Export] public global::Godot.Collections.Array<int> Ratios { get; set; } = new();
    }
}

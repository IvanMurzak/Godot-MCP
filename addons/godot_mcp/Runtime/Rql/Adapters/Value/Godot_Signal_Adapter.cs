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
using System.Text.Json.Nodes;
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>A signal: its name and its owner's reference (not the owner's members).</summary>
    public sealed class Godot_Signal_Adapter : RqlTypeAdapter<Signal>
    {
        protected override JsonNode? Encode(Signal value, EncodeContext context) => new JsonObject
        {
            ["Owner"] = value.Owner is { } owner && GodotObject.IsInstanceValid(owner) ? context.Summary(owner) : null,
            ["Name"] = value.Name?.ToString(),
        };
    }
}

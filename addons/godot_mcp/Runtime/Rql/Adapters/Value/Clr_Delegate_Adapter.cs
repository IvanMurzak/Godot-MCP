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
using System;
using System.Text.Json.Nodes;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>A delegate in a result is the name of its method (RQL writes out its target's members).</summary>
    public sealed class Clr_Delegate_Adapter : RqlTypeAdapter<Delegate>
    {
        protected override JsonNode? Encode(Delegate value, EncodeContext context) =>
            JsonValue.Create(value.Method.DeclaringType is { } type ? type.FullName + "." + value.Method.Name : value.Method.Name);
    }
}

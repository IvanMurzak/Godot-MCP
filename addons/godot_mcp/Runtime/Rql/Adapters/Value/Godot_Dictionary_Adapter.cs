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
using System.Collections;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>A map (an object literal) where a Godot dictionary is expected, as <see cref="Godot_Array_Adapter"/> takes a list.</summary>
    public sealed class Godot_Dictionary_Adapter : RqlTypeAdapter<global::Godot.Collections.Dictionary>
    {
        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            result = null;
            reason = null;
            if (target != typeof(global::Godot.Collections.Dictionary) || value is not IDictionary) return AdapterOutcome.NotHandled;
            try
            {
                result = GodotVariants.ToVariant(value).AsGodotDictionary();
                return AdapterOutcome.Ok;
            }
            catch (ArgumentException ex)
            {
                reason = ex.Message;
                return AdapterOutcome.Failed;
            }
        }
    }
}

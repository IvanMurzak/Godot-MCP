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
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// A Godot array or dictionary as RQL encodes a list or map, one that (indirectly) holds itself as "…". RQL tells an open
    /// collection by its CLR reference, but every read of a nested Godot collection makes a new wrapper: two references of an array
    /// to itself would be followed 2^32 times.
    /// </summary>
    internal static class GodotContainers
    {
        // Godot collections are encoded on the main thread only.
        private static readonly List<Variant> Outer = new();

        public static JsonNode Encode(global::Godot.Collections.Array array, int maxItems, EncodeContext context) => Guarded(array, () =>
        {
            var json = new JsonArray();
            var shown = Math.Min(array.Count, maxItems);
            for (var i = 0; i < shown; i++) json.Add(context.EncodeValue(GodotVariants.ToClr(array[i])));
            if (array.Count > shown) json.Add("…+" + More(array.Count - shown));
            return json;
        });

        public static JsonNode Encode(global::Godot.Collections.Dictionary map, int maxItems, EncodeContext context) => Guarded(map, () =>
        {
            var json = new JsonObject();
            var shown = 0;
            foreach (var entry in map)
            {
                if (shown == maxItems) break;
                if (!json.TryAdd(entry.Key.ToString(), null)) continue;
                json[entry.Key.ToString()] = context.EncodeValue(GodotVariants.ToClr(entry.Value));
                shown++;
            }
            if (map.Count > shown) json["…"] = "+" + More(map.Count - shown);
            return json;
        });

        private static string More(int count) => count.ToString(CultureInfo.InvariantCulture);

        // GDScript's is_same (the same native collection, not an equal one): C# has no binding of it.
        private static Expression? _isSame;

        private static bool IsSame(Variant a, Variant b)
        {
            if (a.VariantType != b.VariantType) return false;
            if (_isSame == null)
            {
                var expression = new Expression();
                expression.Parse("is_same(a, b)", new[] { "a", "b" });
                _isSame = expression;
            }
            return _isSame.Execute(new global::Godot.Collections.Array { a, b }).AsBool();
        }

        private static JsonNode Guarded(Variant container, Func<JsonNode> encode)
        {
            foreach (var outer in Outer)
                if (IsSame(outer, container)) return JsonValue.Create("…");
            Outer.Add(container);
            try { return encode(); }
            finally { Outer.RemoveAt(Outer.Count - 1); }
        }
    }

    /// <summary>The values of a Godot array (<see cref="GodotVariants.Elements"/>).</summary>
    internal sealed class Godot_Elements_Adapter : RqlTypeAdapter<ConvertingList<Variant>>
    {
        private readonly EngineDefaults _defaults;

        public Godot_Elements_Adapter(EngineDefaults defaults) { _defaults = defaults; }

        protected override JsonNode? Encode(ConvertingList<Variant> value, EncodeContext context) =>
            value.Inner is global::Godot.Collections.Array array ? GodotContainers.Encode(array, _defaults.MaxListItems, context) : null;
    }

    internal sealed class Godot_Dictionary_Adapter : RqlTypeAdapter<global::Godot.Collections.Dictionary>
    {
        private readonly EngineDefaults _defaults;

        public Godot_Dictionary_Adapter(EngineDefaults defaults) { _defaults = defaults; }

        protected override JsonNode? Encode(global::Godot.Collections.Dictionary value, EncodeContext context) =>
            GodotContainers.Encode(value, _defaults.MaxListItems, context);
    }
}

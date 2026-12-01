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
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// Variant (the elements of Godot arrays and dictionaries, Variant-typed C# members and tool parameters): shown as the
    /// value it holds; any RQL value is accepted where a Variant is expected (lists and object literals become Godot arrays
    /// and dictionaries; a whole number on its own is an int as in GDScript, <c>42</c> Int, <c>42.5</c> Float — numbers inside a
    /// list or map stay Float, like every other Variant conversion).
    /// </summary>
    public sealed class Godot_Variant_Adapter : RqlTypeAdapter<Variant>
    {
        public override string Description => "Variant: any value (number — a whole number on its own is an int —, text, bool, vector, color, object, list, map); " +
            "another type by name: {variantType: \"Vector3\", value: [1, 2, 3]}";

        /// <summary>Nil and a freed object are null (never read: before Godot 4.5 that makes a wrapper around freed memory, and the game crashes when it ends).</summary>
        protected override bool? Alive(Variant value) => GodotVariants.HasValue(value);

        protected override JsonNode? Encode(Variant value, EncodeContext context) => context.EncodeValue(GodotVariants.ToClr(value));

        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            result = null;
            reason = null;
            if (target != typeof(Variant)) return AdapterOutcome.NotHandled;
            if (value is ObjectValue literal && literal.TryGetValue("variantType", out var name) && literal.Keys.All(k => k is "variantType" or "value"))
            {
                if (!(name is string text) || !Enum.TryParse<Variant.Type>(text, ignoreCase: true, out var type) || type == Variant.Type.Max || !Enum.IsDefined(type))
                {
                    reason = $"no variantType '{name}' ({string.Join(", ", Enum.GetNames<Variant.Type>().Where(n => n != nameof(Variant.Type.Max)))})";
                    return AdapterOutcome.Failed;
                }
                literal.TryGetValue("value", out value);
                if (type == Variant.Type.Nil && value != null) reason = "Nil has no value";
                else if (type != Variant.Type.Nil && !kernel.TryCoerce(value, GodotVariants.ClrType(type), out value, out var why)) reason = "'value': " + why;
                else if (type != Variant.Type.Nil && type != Variant.Type.Object && value == null) reason = $"a {type} has a value";
                if (reason != null) return AdapterOutcome.Failed;
                result = GodotVariants.ToVariant(value);
                return AdapterOutcome.Ok;
            }
            try
            {
                // The form results have ({"$ref": "Node3D#12", …}) is the object, also in a list or map; one that resolves to nothing is refused.
                if (!TryResolve(value, kernel, out value, out reason)) return AdapterOutcome.Failed;
                result = GodotVariants.ToVariant(Input(value));
                return AdapterOutcome.Ok;
            }
            catch (ArgumentException ex)
            {
                reason = ex.Message;
                return AdapterOutcome.Failed;
            }
        }

        private static bool TryResolve(object? value, RqlKernel kernel, out object? resolved, out string? reason)
        {
            reason = null;
            resolved = value;
            switch (value)
            {
                case ObjectValue literal when literal.ContainsKey("$ref"):
                    return kernel.TryCoerce(literal, typeof(GodotObject), out resolved, out reason);
                case ObjectValue map:
                {
                    var copy = new Dictionary<object, object?>();
                    foreach (var entry in map)
                    {
                        if (!TryResolve(entry.Value, kernel, out var item, out reason)) return false;
                        copy[entry.Key] = item;
                    }
                    resolved = copy;
                    return true;
                }
                case List<object?> list:
                {
                    var copy = new List<object?>(list.Count);
                    foreach (var item in list)
                    {
                        if (!TryResolve(item, kernel, out var element, out reason)) return false;
                        copy.Add(element);
                    }
                    resolved = copy;
                    return true;
                }
                default:
                    return true;
            }
        }

        /// <summary>
        /// The CLR value a Variant is made from: RQL numbers are doubles, and a whole one becomes a long (Variant Int), as a
        /// GDScript literal 42 would; anything else is unchanged. Pure (unit-tested; making the Variant needs Godot).
        /// </summary>
        internal static object? Input(object? value) =>
            value is double d && Math.Floor(d) == d && Math.Abs(d) < 9e15 ? (long)d : value;

        protected override void Members(MemberTable<Variant> m) => m.HideWhere(member => member.Name != "VariantType" && member.Name != "Obj");
    }
}

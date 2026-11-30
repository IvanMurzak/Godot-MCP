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

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    /// <summary>GDScript functions C# has no binding of. On the main thread.</summary>
    internal static class GodotExpressions
    {
        private static Expression? _isSame;

        /// <summary>The same native collection (or object), not an equal one.</summary>
        public static bool IsSame(Variant a, Variant b) =>
            a.VariantType == b.VariantType && Execute(ref _isSame, "is_same(a, b)", a, b);

#if !GODOT4_5_OR_GREATER
        private static Expression? _isValid;

        /// <summary>
        /// Whether the object a Variant holds is alive. Asked before C# reads it: Godot 4.3 makes a wrapper around the memory of a
        /// freed one.
        /// </summary>
        public static bool IsValid(Variant value) => Execute(ref _isValid, "is_instance_valid(a)", value, default);
#endif

        private static bool Execute(ref Expression? expression, string text, Variant a, Variant b)
        {
            if (expression == null)
            {
                expression = new Expression();
                expression.Parse(text, new[] { "a", "b" });
            }
            return expression.Execute(new global::Godot.Collections.Array { a, b }).AsBool();
        }
    }
}

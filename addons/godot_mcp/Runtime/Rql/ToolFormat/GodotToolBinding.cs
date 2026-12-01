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
using System.Reflection;
using System.Text.Json;
using com.IvanMurzak.Godot.MCP.Data;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Rql;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat
{
    /// <summary>
    /// RQL as the value layer of every tool (McpPlugin.Rql's binding with <see cref="GodotRqlHost"/>), in the editor and in a game.
    /// Godot's own: <c>csharp-exec</c> results, and null as a value of a Variant.
    /// </summary>
    public sealed class GodotToolBinding : RqlToolBinding, IToolBinding
    {
        /// <summary>The editor's binding (over the editor engine); a game builds its own (<see cref="GodotRqlRuntime"/>).</summary>
        public static GodotToolBinding Instance { get; private set; } = NotInstalled();

        /// <summary>
        /// The editor has an engine: <c>RqlInstaller</c>, when the plugin starts. The same instance, since the plugin's reflector was
        /// made from its host before.
        /// </summary>
        internal static void Use(Func<RqlEngine> engine, Action<Action>? mainThread) => Instance.Host.Open(engine, mainThread);

        /// <summary>The editor has no engine any more (plugin teardown); nothing is kept of it.</summary>
        internal static void Drop()
        {
            Instance.Host.Close();
            Instance = NotInstalled();
        }

        private static GodotToolBinding NotInstalled() => new GodotToolBinding(new GodotRqlHost(GodotRqlHost.NoEngine, null));

        public GodotToolBinding(GodotRqlHost host) : base(host) { Host = host; }

        public new GodotRqlHost Host { get; }

        // Implemented again (the package's is not virtual).
        bool IToolBinding.TryConvert(MethodInfo method, ParameterInfo parameter, JsonElement value, out object? converted)
        {
            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            // "12-3" is the name or the text, not the id or the number 9 (RQL has that rule for object).
            if ((type == typeof(global::Godot.Variant) || type == typeof(NodeRef) || type == typeof(ResourceRef)) && GodotRqlHost.IsArithmetic(value))
                return TryConvert(method, parameter, GodotRqlHost.Quoted(value), out converted);
            if (Host.IsTupleText(type, value)) return TryConvert(method, parameter, GodotRqlHost.Quoted(value), out converted);
            if (type == typeof(global::Godot.Variant))
            {
                // Null, and the text "null", is a value of it (Nil).
                if (type == parameter.ParameterType && (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || (value.ValueKind == JsonValueKind.String && GodotRqlHost.Text(value).Trim() == "null")))
                {
                    converted = default(global::Godot.Variant);
                    return true;
                }
                if (GodotRqlHost.IsVariantLiteral(value))
                    return Host.EvaluateVariant(value.GetString()!, out converted, out var refusal) ? true : throw new ArgumentException($"'{parameter.Name}': {refusal}");
            }
            return TryConvert(method, parameter, value, out converted);
        }

        public override ResponseCallTool? Result(MethodInfo method, object? value)
        {
            if (value is not ScriptExecuteResult script) return base.Result(method, value);
            // csharp-exec: "Type: value" (the plain value presented like any result), then what the code printed.
            var shown = script.TypeName == null ? "Success" : script.TypeName + ": " + ScriptValue(script);
            if (script.Logs is { Count: > 0 } logs) shown += "\nlogs:\n" + string.Join("\n", logs);
            return ResponseCallTool.Success(shown);
        }

        /// <summary>A csharp-exec value: a scalar as itself, anything else presented, cut at the result's limit.</summary>
        private string ScriptValue(ScriptExecuteResult script)
        {
            var text = script.Result switch
            {
                bool b => b ? "true" : "false",
                IFormattable f when f.GetType().IsPrimitive || f is decimal || f.GetType().IsEnum => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                var value => TryPresent(value, out var presented) ? presented : "<" + presented + ">",
            };
            return Clip(text, script.MaxValueChars);
        }

        /// <summary><paramref name="text"/> cut at <paramref name="limit"/> characters (0 = none), the way Code-Exec clips its output.</summary>
        internal static string Clip(string text, int limit)
        {
            if (limit <= 0 || text.Length <= limit) return text;
            var keep = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
            return text.Substring(0, keep) + "... [truncated: " + keep + " of " + text.Length + " characters shown; return a count, a summary or a slice]";
        }
    }
}

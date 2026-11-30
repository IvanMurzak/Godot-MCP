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
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Rql;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat
{
    /// <summary>
    /// What RQL as the value layer of tools (McpPlugin.Rql) needs to know of Godot: one instance per RQL engine, shared by the tool
    /// binding (<see cref="GodotToolBinding"/>) and the Godot values in a plugin's JSON (<see cref="CreateReflector"/>: prompts,
    /// resources, structured content, a tool without the binding).
    /// </summary>
    public sealed class GodotRqlHost : RqlHost
    {
        // The plugin's reflector, whose options the [JsonConverter]s of types and members get; null until there is one.
        private volatile Reflector? _reflector;
        private volatile Action<Action>? _mainThread;

        /// <param name="engine">The editor's engine, a game's, or a test's.</param>
        /// <param name="mainThread">Runs a callback on Godot's main thread and waits (inline when called there); null = inline (tests).</param>
        public GodotRqlHost(Func<RqlEngine> engine, Action<Action>? mainThread)
        {
            _engine = engine;
            _mainThread = mainThread;
        }

        private volatile Func<RqlEngine> _engine;

        public RqlEngine GetEngine() => _engine();

        /// <summary>The engine is gone (plugin teardown): a late call of a tool must not make a new one.</summary>
        internal void Close()
        {
            _engine = NoEngine;
            _reflector = null;
        }

        internal static RqlEngine NoEngine() => throw new InvalidOperationException("RQL engine is not installed");

        internal void Open(Func<RqlEngine> engine, Action<Action>? mainThread)
        {
            _mainThread = mainThread;
            _engine = engine;
        }

        /// <summary>A plugin's reflector: it invokes the methods, and the Godot values in its JSON are this host's.</summary>
        public Reflector CreateReflector()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new RqlJsonConverter(this));
            reflector.JsonSerializer.AddConverter(new GodotJsonConverter(this));
            _reflector = reflector;
            return reflector;
        }

        protected override RqlEngine Engine => _engine();

        protected override void RunOnMainThread(Action action)
        {
            if (_mainThread == null) action();
            else _mainThread(action);
        }

        internal T OnMainThread<T>(Func<RqlEngine, T> f)
        {
            var result = default(T);
            RunOnMainThread(() => result = f(Engine));
            return result!;
        }

        protected override JsonSerializerOptions? JsonOptions => _reflector?.JsonSerializerOptions;

        protected override ILogger Logger => RqlWarnings.Instance;

        protected override bool IsEngineObject(Type type) => typeof(global::Godot.GodotObject).IsAssignableFrom(type);

        protected override bool IsEngineType(Type type) => IsEngineObject(type) || (IsGodotSharp(type) && !type.IsEnum && !type.IsArray);

        /// <summary>Godot's vectors, colors, transforms …: no Godot object is touched to convert one.</summary>
        protected override bool IsPlainValue(Type type) => type.IsValueType && !type.IsEnum && IsGodotSharp(type)
            && type != typeof(global::Godot.Variant) && type != typeof(global::Godot.Callable) && type != typeof(global::Godot.Signal);

        internal static bool IsGodotSharp(Type type) => type.Assembly == typeof(global::Godot.GodotObject).Assembly;

        protected override string RefExample => "Node3D#12";

        protected override string FindFunction => "godot.find";

        protected override string? HowToGive(Type type, TypeInfo info) => base.HowToGive(type, info) is not { } text ? null
            : text + (typeof(global::Godot.Node).IsAssignableFrom(type) ? ", godot.find(\"Name\") or a node path \"Root/Child\"" : "")
                   + (typeof(global::Godot.Resource).IsAssignableFrom(type) ? " or a resource path \"res://…\"" : "");

        // Any type but a map and JSON, whose own key it may be.
        protected override bool AcceptsRefObject(Type type) => IsPlainValue(type) || type != typeof(JsonElement) && !typeof(JsonNode).IsAssignableFrom(type)
            && !typeof(IDictionary).IsAssignableFrom(type) && !type.GetInterfaces().Append(type).Any(IsMap);

        private static bool IsMap(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>));

        protected override string RefByNameHint(string name) => "";

        // A tool's text blocks next to structured content only repeat it; images, audio and resources are kept.
        protected override bool IsDataBlock(ContentBlock block, JsonNode data) =>
            block.Type == com.IvanMurzak.McpPlugin.Common.Consts.ContentType.Text;

        // Text that is never an expression: a tuple, a list of numbers or a hex color.
        protected override bool IsPlainJson(JsonElement json) => base.IsPlainJson(json) || PlainData.IsMatch(Text(json));

        private static readonly Regex PlainData = new Regex(@"^\s*([(\[][-+0-9.,eE\s()\[\]]*|#[0-9a-fA-F]+)$", RegexOptions.CultureInvariant);

        /// <summary>Whether text for a Godot struct is a tuple or a hex color: never an expression, which RQL would parse (and fail to) several times first.</summary>
        internal bool IsTupleText(Type type, JsonElement json) => json.ValueKind == JsonValueKind.String && IsPlainValue(type) && TupleText.IsMatch(Text(json));

        private static readonly Regex TupleText = new Regex(@"^\s*(\(\s*[-+]?[0-9.][-+0-9.eE]*\s*,|#[0-9a-fA-F]+\s*$)", RegexOptions.CultureInvariant);

        protected override bool AcceptsNumberAsText(Type type) => true;

        protected override bool IsJsonKey(Type type) => true;

        protected override string JsonSchemaDescription(Type type) => $"Godot {type.Name} as an RQL value";

        // ------------------------------------------------------------ Variant: text is a value of it

        /// <summary>
        /// Whether <paramref name="json"/> given for a Variant is the text of a list or an object literal. Any text is a value of a
        /// Variant, so a literal that is refused (<c>{variantType: "Vektor3", …}</c>) would become the text itself: <see cref="EvaluateVariant"/>.
        /// </summary>
        internal static bool IsVariantLiteral(JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.String || Text(json).TrimStart() is not (['{' or '[', ..] and var text)) return false;
            try { global::Rql.RqlParser.ParseValue(text); return true; }
            catch (Exception) { return false; } // no expression: the text itself
        }

        /// <summary>Whether <paramref name="json"/> is text that RQL would calculate (<c>12-3</c>, <c>2020-01-02</c>, <c>2/1</c>); a negative number is one.</summary>
        internal static bool IsArithmetic(JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.String) return false;
            try { return global::Rql.RqlParser.ParseValue(Text(json)) is global::Rql.OpExpr { Op: not "neg" } sum && sum.Args.All(IsPlain); }
            catch (Exception) { return false; } // no expression
        }

        // Words and numbers; with a call in it (ref(…), godot.find(…)) it is meant as an expression.
        private static bool IsPlain(global::Rql.Expr part) => part is global::Rql.LitExpr or global::Rql.PathExpr { On: null } || part is global::Rql.OpExpr op && op.Args.All(IsPlain);

        /// <summary>The text as an RQL string.</summary>
        internal static JsonElement Quoted(JsonElement text) => JsonSerializer.SerializeToElement(JsonSerializer.Serialize(Text(text), Plain));

        private static readonly JsonSerializerOptions Plain = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>A JSON string's text; "" for one with half a surrogate pair, which System.Text.Json refuses to read (it is no data and no literal).</summary>
        internal static string Text(JsonElement json)
        {
            try { return json.GetString()!; }
            catch (InvalidOperationException) { return ""; }
        }

        /// <summary>
        /// The Variant a literal stands for. Text in brackets that is none is the text (<c>[Level-1]</c>); false with the refusal when it
        /// names a Variant type or calls something. What the host's code throws is thrown: it is no refusal, so the text is no value either.
        /// </summary>
        internal bool EvaluateVariant(string literal, out object? result, out string? refusal)
        {
            object? value = null;
            Exception? thrown = null;
            var error = OnMainThread(engine => engine.TryEvaluateValue(literal, typeof(global::Godot.Variant), out value, out var why, out thrown) ? null
                : Refusal(why, "Variant — " + engine.Types.Info(typeof(global::Godot.Variant)).Description));
            if (thrown != null) ExceptionDispatchInfo.Capture(thrown).Throw();
            if (error != null && !literal.Contains("variantType", StringComparison.Ordinal) && !literal.Contains('('))
            {
                value = global::Godot.Variant.From(literal);
                error = null;
            }
            result = value;
            refusal = error;
            return error == null;
        }

        /// <summary>What RQL does not do with a type (a Newtonsoft.Json converter is not run), in Godot's log.</summary>
        private sealed class RqlWarnings : ILogger
        {
            public static readonly RqlWarnings Instance = new RqlWarnings();

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;

            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(level)) GodotMcpLog.Warning("[Godot-MCP] " + formatter(state, exception));
            }
        }
    }
}

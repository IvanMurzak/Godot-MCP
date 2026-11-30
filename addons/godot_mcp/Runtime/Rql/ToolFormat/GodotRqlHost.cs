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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Rql;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Json;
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

        /// <param name="engine">The editor's engine, a game's, or a test's.</param>
        /// <param name="mainThread">Runs a callback on Godot's main thread and waits (inline when called there); null = inline (tests).</param>
        public GodotRqlHost(Func<RqlEngine> engine, Func<Func<object?>, object?>? mainThread)
        {
            EngineProvider = engine;
            MainThreadRunner = mainThread;
        }

        public Func<RqlEngine> EngineProvider { get; }

        public Func<Func<object?>, object?>? MainThreadRunner { get; }

        /// <summary>A plugin's reflector: it invokes the methods, and the Godot values in its JSON are this host's.</summary>
        public Reflector CreateReflector()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new RqlJsonConverter(this));
            reflector.JsonSerializer.AddConverter(new VariantJsonConverter(this));
            _reflector = reflector;
            return reflector;
        }

        protected override RqlEngine Engine => EngineProvider();

        protected override void RunOnMainThread(Action action)
        {
            if (MainThreadRunner == null) action();
            else MainThreadRunner(() => { action(); return null; });
        }

        protected override JsonSerializerOptions? JsonOptions => _reflector?.JsonSerializerOptions;

        protected override ILogger Logger => RqlWarnings.Instance;

        protected override bool IsEngineObject(Type type) => typeof(global::Godot.GodotObject).IsAssignableFrom(type);

        protected override bool IsEngineType(Type type) => IsEngineObject(type) || (IsGodotSharp(type) && !type.IsEnum && !type.IsArray);

        /// <summary>Godot's vectors, colors, transforms …: no Godot object is touched to convert one.</summary>
        protected override bool IsPlainValue(Type type) => type.IsValueType && !type.IsEnum && IsGodotSharp(type)
            && type != typeof(global::Godot.Variant) && type != typeof(global::Godot.Callable) && type != typeof(global::Godot.Signal);

        private static bool IsGodotSharp(Type type) => type.Assembly == typeof(global::Godot.GodotObject).Assembly;

        protected override string RefExample => "Node3D#12";

        protected override string FindFunction => "godot.find";

        protected override string? HowToGive(Type type, TypeInfo info) => base.HowToGive(type, info) is not { } text ? null
            : text + (typeof(global::Godot.Node).IsAssignableFrom(type) ? ", godot.find(\"Name\") or a node path \"Root/Child\"" : "")
                   + (typeof(global::Godot.Resource).IsAssignableFrom(type) ? " or a resource path \"res://…\"" : "");

        protected override bool AcceptsRefObject(Type type) => true;

        protected override string RefByNameHint(string name) => "";

        // A tool's text blocks next to structured content only repeat it; images, audio and resources are kept.
        protected override bool IsDataBlock(ContentBlock block, JsonNode data) =>
            block.Type == com.IvanMurzak.McpPlugin.Common.Consts.ContentType.Text;

        // Text that is never an expression: a tuple, a list of numbers or a hex color.
        protected override bool IsPlainJson(JsonElement json) => base.IsPlainJson(json) || PlainData.IsMatch(Text(json));

        private static readonly Regex PlainData = new Regex(@"^\s*([(\[][-+0-9.,eE\s()\[\]]*|#[0-9a-fA-F]+)$", RegexOptions.CultureInvariant);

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

        /// <summary>A JSON string's text; "" for one with half a surrogate pair, which System.Text.Json refuses to read (it is no data and no literal).</summary>
        internal static string Text(JsonElement json)
        {
            try { return json.GetString()!; }
            catch (InvalidOperationException) { return ""; }
        }

        /// <summary>The Variant a literal stands for; false with the refusal when it is none.</summary>
        internal bool EvaluateVariant(string literal, out object? result, out string? refusal)
        {
            object? value = null;
            string? error = null;
            RunOnMainThread(() =>
            {
                var engine = Engine;
                if (!engine.TryEvaluateValue(literal, typeof(global::Godot.Variant), out value, out var why))
                    error = Refusal(why, "Variant — " + engine.Types.Info(typeof(global::Godot.Variant)).Description);
            });
            result = value;
            refusal = error;
            return error == null;
        }

        /// <summary>A Variant in JSON: RQL's, but for a refused literal and nothing (Nil, a freed object): null is no JSON of a struct.</summary>
        private sealed class VariantJsonConverter : JsonConverter<global::Godot.Variant>, IJsonSchemaConverter
        {
            private readonly GodotRqlHost _host;
            private readonly JsonConverter<object?> _rql;

            public VariantJsonConverter(GodotRqlHost host)
            {
                _host = host;
                _rql = (JsonConverter<object?>)new RqlJsonConverter(host).CreateConverter(typeof(global::Godot.Variant), new JsonSerializerOptions());
            }

            public override bool HandleNull => true;

            public override global::Godot.Variant Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null) return default;
                using var json = JsonDocument.ParseValue(ref reader);
                if (!IsVariantLiteral(json.RootElement)) return (global::Godot.Variant)Rql(json.RootElement, options)!;
                return _host.EvaluateVariant(json.RootElement.GetString()!, out var value, out var refusal) ? (global::Godot.Variant)value! : throw new JsonException(refusal);
            }

            private object? Rql(JsonElement json, JsonSerializerOptions options)
            {
                var reader = new Utf8JsonReader(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(json));
                reader.Read();
                return _rql.Read(ref reader, typeof(global::Godot.Variant), options);
            }

            public override void Write(Utf8JsonWriter writer, global::Godot.Variant value, JsonSerializerOptions options)
            {
                if (GodotVariants.ToClr(value) != null)
                {
                    _rql.Write(writer, value, options);
                    return;
                }
                writer.WriteStartObject();
                writer.WriteString("variantType", "Nil");
                writer.WriteEndObject();
            }

            public override global::Godot.Variant ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                (global::Godot.Variant)_rql.ReadAsPropertyName(ref reader, type, options)!;

            public override void WriteAsPropertyName(Utf8JsonWriter writer, global::Godot.Variant value, JsonSerializerOptions options) =>
                _rql.WriteAsPropertyName(writer, value, options);

            public string Id => ((IJsonSchemaConverter)_rql).Id;
            public JsonNode GetSchema() => ((IJsonSchemaConverter)_rql).GetSchema();
            public JsonNode GetSchemaRef() => ((IJsonSchemaConverter)_rql).GetSchemaRef();
            public System.Collections.Generic.IEnumerable<Type> GetDefinedTypes() => ((IJsonSchemaConverter)_rql).GetDefinedTypes();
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

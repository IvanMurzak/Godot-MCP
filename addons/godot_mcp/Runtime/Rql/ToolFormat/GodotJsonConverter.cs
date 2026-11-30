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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using com.IvanMurzak.McpPlugin.Rql;
using com.IvanMurzak.ReflectorNet.Json;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat
{
    /// <summary>
    /// What of Godot's JSON is not as McpPlugin.Rql's converter (<see cref="RqlJsonConverter"/>, which reads both) has it:
    /// <list type="bullet">
    /// <item>a Variant that holds nothing is <c>{"variantType": "Nil"}</c> (null is no JSON of a struct), and a refused literal is no text;</item>
    /// <item>an object of Godot's own classes is always its <c>$ref</c>, also one without a name (a Tween), which a result shows by its members.</item>
    /// </list>
    /// A converter that a module or a game added wins.
    /// </summary>
    internal sealed class GodotJsonConverter : JsonConverterFactory
    {
        private readonly GodotRqlHost _host;
        private readonly RqlJsonConverter _rql;

        public GodotJsonConverter(GodotRqlHost host)
        {
            _host = host;
            _rql = new RqlJsonConverter(host);
        }

        public override bool CanConvert(Type type) => type == typeof(global::Godot.Variant)
            || (typeof(global::Godot.GodotObject).IsAssignableFrom(type) && GodotRqlHost.IsGodotSharp(type));

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options)
        {
            switch (options.Converters.FirstOrDefault(c => c is not (GodotJsonConverter or RqlJsonConverter) && c.CanConvert(type)))
            {
                case JsonConverterFactory factory: return factory.CreateConverter(type, options)!;
                case { } converter: return converter;
            }
            var rql = (JsonConverter<object?>)_rql.CreateConverter(type, new JsonSerializerOptions());
            return type == typeof(global::Godot.Variant) ? new VariantValue(_host, rql) : new EngineObject(_host, rql);
        }

        /// <summary>RQL's converter of the type: its schema, keys and reading.</summary>
        private abstract class Value : JsonConverter<object?>, IJsonSchemaConverter
        {
            private readonly IJsonSchemaConverter _schema;

            protected Value(GodotRqlHost host, JsonConverter<object?> rql)
            {
                Host = host;
                Rql = rql;
                _schema = (IJsonSchemaConverter)rql;
            }

            protected GodotRqlHost Host { get; }
            protected JsonConverter<object?> Rql { get; }

            public override bool HandleNull => true;
            public override bool CanConvert(Type type) => Rql.CanConvert(type);
            public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Rql.Read(ref reader, type, options);
            public override object? ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Rql.ReadAsPropertyName(ref reader, type, options);
            public override void WriteAsPropertyName(Utf8JsonWriter writer, object? value, JsonSerializerOptions options) => Rql.WriteAsPropertyName(writer, value!, options);

            public string Id => _schema.Id;
            public JsonNode GetSchema() => _schema.GetSchema();
            public JsonNode GetSchemaRef() => _schema.GetSchemaRef();
            public IEnumerable<Type> GetDefinedTypes() => _schema.GetDefinedTypes();
        }

        private sealed class VariantValue : Value
        {
            public VariantValue(GodotRqlHost host, JsonConverter<object?> rql) : base(host, rql) { }

            public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null) return default(global::Godot.Variant);
                if (reader.TokenType != JsonTokenType.String) return base.Read(ref reader, type, options);
                return TryText(JsonElement.ParseValue(ref reader), out var value) ? value : base.Read(ref reader, type, options);
            }

            public override object? ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                return TryText(JsonSerializer.SerializeToElement(reader.GetString()), out var value) ? value : base.ReadAsPropertyName(ref reader, type, options);
            }

            // Text that RQL would calculate is the text; a list or an object literal is one, or refused.
            private bool TryText(JsonElement json, out object? value)
            {
                value = null;
                if (GodotRqlHost.IsArithmetic(json)) value = global::Godot.Variant.From(json.GetString()!);
                else if (!GodotRqlHost.IsVariantLiteral(json)) return false;
                else if (!Host.EvaluateVariant(json.GetString()!, out value, out var refusal)) throw new JsonException(refusal);
                return true;
            }

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (IsNil(value)) writer.WriteRawValue(Nil);
                else Rql.Write(writer, value, options);
            }

            public override void WriteAsPropertyName(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (IsNil(value)) writer.WritePropertyName(Nil);
                else base.WriteAsPropertyName(writer, value, options);
            }

            private const string Nil = @"{""variantType"":""Nil""}";

            // Whether an object is freed is asked of Godot: on the main thread.
            private bool IsNil(object? value) => value is not global::Godot.Variant variant || variant.VariantType == global::Godot.Variant.Type.Nil
                || variant.VariantType == global::Godot.Variant.Type.Object && !Host.OnMainThread(_ => GodotVariants.HasValue(variant));
        }

        private sealed class EngineObject : Value
        {
            public EngineObject(GodotRqlHost host, JsonConverter<object?> rql) : base(host, rql) { }

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                var json = value == null ? null : Host.OnMainThread(engine =>
                {
                    var presented = engine.Present(value, expand: 0);
                    if (!presented.Ok) throw new JsonException(AgentFormat.Render(presented, OutputFormat.Table));
                    var shown = presented.HasValue ? presented.Value : presented.Items?.FirstOrDefault();
                    return shown is JsonObject members && !members.ContainsKey("$ref") && GodotRqlHost.IsGodotSharp(value.GetType()) ? new JsonObject { ["$ref"] = engine.RefOf(value) } : shown;
                });
                if (json == null) writer.WriteNullValue(); // a freed object
                else json.WriteTo(writer, options);
            }
        }
    }
}

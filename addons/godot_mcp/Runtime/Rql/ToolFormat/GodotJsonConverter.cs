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
using Rql;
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
            || (typeof(global::Godot.GodotObject).IsAssignableFrom(type) && type.Assembly == typeof(global::Godot.GodotObject).Assembly);

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options)
        {
            switch (options.Converters.FirstOrDefault(c => c is not (GodotJsonConverter or RqlJsonConverter) && c.CanConvert(type)))
            {
                case JsonConverterFactory factory: return factory.CreateConverter(type, options)!;
                case { } converter: return converter;
            }
            var rql = (JsonConverter<object?>)_rql.CreateConverter(type, new JsonSerializerOptions());
            return type == typeof(global::Godot.Variant) ? new VariantValue(_host, rql) : new EngineObject(type, _host, rql);
        }

        /// <summary>RQL's converter of the type: its schema, keys and reading.</summary>
        private abstract class Value : JsonConverter<object?>, IJsonSchemaConverter
        {
            protected Value(GodotRqlHost host, JsonConverter<object?> rql)
            {
                Host = host;
                Rql = rql;
            }

            protected GodotRqlHost Host { get; }
            protected JsonConverter<object?> Rql { get; }

            public override bool HandleNull => true;
            public override bool CanConvert(Type type) => Rql.CanConvert(type);
            public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Rql.Read(ref reader, type, options);
            public override object? ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Rql.ReadAsPropertyName(ref reader, type, options);
            public override void WriteAsPropertyName(Utf8JsonWriter writer, object? value, JsonSerializerOptions options) => Rql.WriteAsPropertyName(writer, value!, options);

            public string Id => ((IJsonSchemaConverter)Rql).Id;
            public JsonNode GetSchema() => ((IJsonSchemaConverter)Rql).GetSchema();
            public JsonNode GetSchemaRef() => ((IJsonSchemaConverter)Rql).GetSchemaRef();
            public IEnumerable<Type> GetDefinedTypes() => ((IJsonSchemaConverter)Rql).GetDefinedTypes();
        }

        private sealed class VariantValue : Value
        {
            public VariantValue(GodotRqlHost host, JsonConverter<object?> rql) : base(host, rql) { }

            public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null) return default(global::Godot.Variant);
                if (reader.TokenType != JsonTokenType.String) return base.Read(ref reader, type, options);
                var copy = reader;
                var json = JsonElement.ParseValue(ref copy);
                if (!GodotRqlHost.IsVariantLiteral(json)) return base.Read(ref reader, type, options);
                reader = copy;
                return Host.EvaluateVariant(json.GetString()!, out var value, out var refusal) ? value : throw new JsonException(refusal);
            }

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (value is global::Godot.Variant variant && GodotVariants.ToClr(variant) != null)
                {
                    Rql.Write(writer, value, options);
                    return;
                }
                writer.WriteStartObject();
                writer.WriteString("variantType", "Nil");
                writer.WriteEndObject();
            }
        }

        private sealed class EngineObject : Value
        {
            private readonly Type _type;

            public EngineObject(Type type, GodotRqlHost host, JsonConverter<object?> rql) : base(host, rql) { _type = type; }

            public override bool CanConvert(Type type) => type == _type;

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                var json = value == null ? null : Host.OnMainThread(engine =>
                {
                    var presented = engine.Present(value, expand: 0);
                    if (!presented.Ok) throw new JsonException(AgentFormat.Render(presented, OutputFormat.Table));
                    var shown = presented.HasValue ? presented.Value : presented.Items?.FirstOrDefault();
                    return shown is JsonObject members && !members.ContainsKey("$ref") ? new JsonObject { ["$ref"] = engine.RefOf(value) } : shown;
                });
                if (json == null) writer.WriteNullValue(); // a freed object
                else json.WriteTo(writer, options);
            }
        }
    }
}

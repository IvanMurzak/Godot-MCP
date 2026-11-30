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
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat
{
    /// <summary>
    /// Godot values in the JSON of a plugin's <see cref="Reflector"/>, converted by RQL (<see cref="RqlToolBinding"/>): what the
    /// tool binding does not convert (prompts, system tools, a tool without the binding) takes a bound tool's forms and gives values as RQL results show
    /// them. It claims Godot types only (GodotSharp's, enums excluded, and every class derived from GodotObject); anything
    /// else, lists and classes that hold Godot values included, stays with ReflectorNet's JSON and reaches this per value.
    /// Registering it costs nothing: a type is looked at when it is first converted.
    /// </summary>
    public sealed class GodotJsonConverter : JsonConverterFactory
    {
        private readonly RqlToolBinding _rql;

        public GodotJsonConverter(RqlToolBinding rql) { _rql = rql; }

        /// <summary>The reflector of a plugin: it invokes the methods, and the Godot values in its JSON are <paramref name="rql"/>'s.</summary>
        public static Reflector CreateReflector(RqlToolBinding rql)
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new GodotJsonConverter(rql));
            return reflector;
        }

        public override bool CanConvert(Type type) =>
            (typeof(global::Godot.GodotObject).IsAssignableFrom(type)
                || (type.Assembly == typeof(global::Godot.GodotObject).Assembly && !type.IsEnum && !type.IsArray))
            && !type.IsDefined(typeof(JsonConverterAttribute), inherit: false); // a game's class with its own converter

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            // A JSON converter an extension or a game added (IReflectorModule) wins.
            options.Converters.FirstOrDefault(c => !ReferenceEquals(c, this) && c.CanConvert(type)) switch
            {
                JsonConverterFactory factory => factory.CreateConverter(type, options)!,
                { } converter => converter,
                _ => type == typeof(global::Godot.Variant) ? new VariantValue(_rql) : new Value(type, _rql),
            };

        // Null is a value of a Variant (Nil). The base constructor asks, so a field cannot answer.
        private sealed class VariantValue : Value
        {
            public VariantValue(RqlToolBinding rql) : base(typeof(global::Godot.Variant), rql) { }

            public override bool HandleNull => true;
        }

        private class Value : JsonConverter<object>, IJsonSchemaConverter
        {
            private readonly Type _type;
            private readonly RqlToolBinding _rql;

            public Value(Type type, RqlToolBinding rql) { _type = type; _rql = rql; }

            public override bool CanConvert(Type type) => type == _type;

            public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                using var json = JsonDocument.ParseValue(ref reader);
                return _rql.FromJson(json.RootElement, _type);
            }

            public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
            {
                var json = value == null ? null : _rql.ToJson(value);
                if (json == null) writer.WriteNullValue(); // a freed object
                else json.WriteTo(writer);
            }

            public override object ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                _rql.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(reader.GetString()), _type)!;

            public override void WriteAsPropertyName(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
                writer.WritePropertyName(_rql.ToJson(value)?.ToString() ?? "");

            // ReflectorNet's schema of the type: any JSON (RQL takes text, lists and object literals), not its .NET members.
            public string Id => _type.GetSchemaTypeId();
            public JsonNode GetSchema() => new JsonObject { [JsonSchema.Description] = $"Godot {_type.Name} as an RQL value" };
            public JsonNode GetSchemaRef() => new JsonObject { [JsonSchema.Ref] = JsonSchema.RefValue + Id };
            public IEnumerable<Type> GetDefinedTypes() => Array.Empty<Type>();
        }
    }
}

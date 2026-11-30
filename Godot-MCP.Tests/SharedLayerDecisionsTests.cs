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
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.Godot.MCP.Tests.Project.Harness;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using Godot;
using Rql.Execution;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    public sealed class SharedLayerTextConverter : JsonConverter<SharedLayerBase>
    {
        public override SharedLayerBase Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new SharedLayerBase { Name = "read:" + reader.GetString() };
        public override void Write(Utf8JsonWriter writer, SharedLayerBase value, JsonSerializerOptions options) => writer.WriteStringValue("written:" + value.Name);
    }

    [JsonConverter(typeof(SharedLayerTextConverter))]
    public class SharedLayerBase { public string Name = ""; }

    public sealed class SharedLayerThrowingVariant : RqlTypeAdapter<Variant>
    {
        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason) => throw new NotSupportedException("boom");
    }

    public class SharedLayerDerived : SharedLayerBase { public int Extra; }

    public sealed class SharedLayerWeight { public int Grams; }

    public sealed class SharedLayerWeightConverter : JsonConverter<SharedLayerWeight>
    {
        public override SharedLayerWeight Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new SharedLayerWeight { Grams = int.Parse(reader.GetString()!.TrimEnd('g')) };
        public override void Write(Utf8JsonWriter writer, SharedLayerWeight value, JsonSerializerOptions options) => writer.WriteStringValue(value.Grams + "g");
    }

    public enum SharedLayerMode { Fast, Slow }

    public sealed class SharedLayerData
    {
        public SharedLayerMode Mode;
        public System.Collections.Generic.List<Vector3> Points = new();
        public System.Collections.Generic.Dictionary<string, int> Names = new();
    }

    public sealed class SharedLayerOld
    {
        public int New = 1;
        [Obsolete("old")] public int Former => throw new InvalidOperationException("read");
    }

    [JsonConverter(typeof(SharedLayerDateConverter))]
    public sealed class SharedLayerDate { public string Text = ""; }

    public sealed class SharedLayerDateConverter : JsonConverter<SharedLayerDate>
    {
        public override SharedLayerDate Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new SharedLayerDate { Text = reader.TokenType == JsonTokenType.Number ? "number " + reader.GetDouble() : "text " + reader.GetString() };
        public override void Write(Utf8JsonWriter writer, SharedLayerDate value, JsonSerializerOptions options) => writer.WriteStringValue(value.Text);
    }

    /// <summary>What Godot took over from the shared layer (McpPlugin.Rql) and how Godot's types behave in it, over both accessor modes.</summary>
    [Collection(RqlToolBindingCollection.Name)] // serial: warnings and the binding are process-wide
    public sealed class SharedLayerDecisionsTests
    {
        public static string Optional(Vector2? v) => v?.ToString() ?? "none";
        public static string Required(Vector2 v) => v.ToString();
        public static string Json(JsonElement e) => e.GetRawText();
        public static string Node(JsonNode? n) => n?.ToJsonString() ?? "none";
        public static SharedLayerBase Base(SharedLayerBase b) => b;
        public static SharedLayerDerived Derived(SharedLayerDerived d) => d;
        public static SharedLayerWeight Weight(SharedLayerWeight w) => new SharedLayerWeight { Grams = w.Grams * 2 };

        public static int Number(int n, System.Collections.Generic.List<int>? more = null) => n + (more?.Count ?? 0);
        public static SharedLayerData Data(SharedLayerMode mode) => new SharedLayerData { Mode = mode, Points = { Vector3.One } };
        public static System.Collections.Generic.Dictionary<string, string> Map(System.Collections.Generic.Dictionary<string, string> map) => map;
        public static SharedLayerOld Old() => new SharedLayerOld();
        public static SharedLayerDate Date(SharedLayerDate d) => d;

        private static McpToolManager Tools(AccessorMode accessors, bool binding = true, JsonConverter? converter = null, Action<Action>? mainThread = null)
        {
            var engine = GodotRqlRuntime.CreateEngine(accessors);
            var rql = new GodotToolBinding(new GodotRqlHost(() => engine, mainThread));
            var reflector = rql.Host.CreateReflector();
            if (converter != null) reflector.JsonSerializer.AddConverter(converter);
            var tools = new McpToolManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null));
            foreach (var method in typeof(SharedLayerDecisionsTests).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                tools.AddTool(method.Name, RunTool.CreateFromStaticMethod(reflector, null, method.Name, method));
            if (binding) rql.Install(tools, ToolTextEscaping.Minimal);
            return tools;
        }

        [Theory]
        [InlineData("Optional", "{\"v\": null}", "none")]
        [InlineData("Optional", "{\"v\": \"null\"}", "none")] // the text null for T?
        [InlineData("Optional", "{}", "none")]
        [InlineData("Optional", "{\"v\": [1, 2]}", "(1, 2)")]
        [InlineData("Required", "{\"v\": null}", "!'v': null is not allowed. Expected Vector2 — ")]
        [InlineData("Required", "{\"v\": \"null\"}", "!'v': null is not allowed for Vector2: expected (x, y) or [x, y]. Expected Vector2 — ")]
        [InlineData("Json", "{\"e\": {\"a\": [1, \"b\", null]}}", "{\"a\": [1, \"b\", null]}")]
        [InlineData("Json", "{\"e\": \"text\"}", "\"text\"")]
        [InlineData("Node", "{\"n\": {\"a\": [1, true]}}", "{\"a\":[1,true]}")]
        [InlineData("Node", "{\"n\": null}", "none")]
        [InlineData("Json", "{\"e\": {\"$ref\": \"Node3D#12\", \"b\": 1}}", "{\"$ref\": \"Node3D#12\", \"b\": 1}")] // a map's or JSON's own key
        [InlineData("Map", "{\"map\": {\"$ref\": \"Node3D#12\", \"b\": \"c\"}}", "{$ref:Node3D#12,b:c}")]
        [InlineData("Date", "{\"d\": \"2020-01-02\"}", "text 2020-01-02")] // not the number 2017
        [InlineData("Old", "{}", "{New:1}")] // an [Obsolete] member is read only when named
        [InlineData("Base", "{\"b\": \"x\"}", "written:read:x")]
        [InlineData("Derived", "{\"d\": {\"Name\": \"x\", \"Extra\": 2}}", "written:x")] // a base's [JsonConverter] does not read a derived class, and writes it (RQL's ADR-0017)
        public void Answers(string tool, string json, string expected)
        {
            foreach (var accessors in new[] { AccessorMode.Compiled, AccessorMode.Reflection })
            {
                var (status, text) = EngineTypeCases.CallAsync(Tools(accessors), tool, json).GetAwaiter().GetResult();
                if (expected.StartsWith('!'))
                {
                    Assert.True(status == ResponseStatus.Error, text);
                    Assert.True(text.Contains(expected.Substring(1), StringComparison.Ordinal), text);
                }
                else
                {
                    Assert.True(status == ResponseStatus.Success, text);
                    Assert.Equal(expected, text);
                }
            }
        }

        /// <summary>No adapter of Godot's claims plain values, so such a tool works while the main thread hangs (McpPlugin.Rql).</summary>
        [Theory]
        [InlineData("Number", "{\"n\": 3, \"more\": [1, 2]}", "5")]
        [InlineData("Data", "{\"mode\": 1}", "{Mode:Slow,Points:[\"(1, 1, 1)\"],Names:{}}")]
        public void PlainValuesNeedNoMainThread(string tool, string json, string expected)
        {
            var hops = 0;
            var tools = Tools(AccessorMode.Compiled, mainThread: action => { hops++; action(); });
            hops = 0;
            var (status, text) = EngineTypeCases.CallAsync(tools, tool, json).GetAwaiter().GetResult();
            Assert.True(status == ResponseStatus.Success, text);
            Assert.Equal(expected, text);
            Assert.Equal(0, hops);
            // … and what may ask the engine does.
            EngineTypeCases.CallAsync(tools, "Required", "{\"v\": \"ref(1)\"}").GetAwaiter().GetResult();
            Assert.True(hops > 0);
        }

        [Theory]
        [InlineData("12-3", true)]
        [InlineData("2020-01-02", true)]
        [InlineData("2/1", true)]
        [InlineData("-5", false)]
        [InlineData("5", false)]
        [InlineData("[1, 2]", false)]
        [InlineData("ref(\"Node3D#12\").Health + 5", false)] // meant as an expression
        public void ANameThatReadsAsArithmeticIsText(string text, bool arithmetic) =>
            Assert.Equal(arithmetic, GodotRqlHost.IsArithmetic(JsonSerializer.SerializeToElement(text)));

        /// <summary>The editor plugin makes its reflector (prompts, resources) before its engine is installed, and again when it reconnects.</summary>
        [Fact]
        public void AReflectorMadeBeforeTheEngineIsInstalledUsesIt()
        {
            GodotToolBinding.Drop();
            try
            {
                var options = GodotToolBinding.Instance.Host.CreateReflector().JsonSerializerOptions;
                Assert.Contains("not installed", Assert.ThrowsAny<Exception>(() => JsonSerializer.Deserialize<Vector3>("\"ref(1)\"", options)).Message, StringComparison.Ordinal);
                for (var start = 0; start < 2; start++)
                {
                    var engine = GodotRqlRuntime.CreateEngine();
                    GodotToolBinding.Use(() => engine, mainThread: null);
                    Assert.Equal(new Vector3(1, 2, 3), JsonSerializer.Deserialize<Vector3>("\"(1, 2, 3)\"", options));
                    Assert.Same(options, engine.JsonOptions?.Invoke());
                    options = GodotToolBinding.Instance.Host.CreateReflector().JsonSerializerOptions; // the next start
                }
                GodotToolBinding.Drop();
                Assert.ThrowsAny<Exception>(() => JsonSerializer.Deserialize<Vector3>("\"ref(1)\"", options)); // torn down
            }
            finally { GodotToolBinding.Drop(); }
        }

        /// <summary>System.Text.Json refuses to read half a surrogate pair: it is no literal (EvaluateVariant is the editor harness's).</summary>
        [Theory]
        [InlineData("\"\\ud83d x\"")]
        [InlineData("\"{\\ud83d}\"")]
        public void HalfASurrogatePairIsNoVariantLiteral(string json) => Assert.False(GodotRqlHost.IsVariantLiteral(JsonDocument.Parse(json).RootElement));

        /// <summary>What an adapter throws for a Variant's literal is an error, not a reason to take the literal as a text (which it did silently).</summary>
        [Fact]
        public void WhatTheHostsCodeThrowsIsNoVariantText()
        {
            var engine = new RqlEngine();
            engine.AddAdapter(new SharedLayerThrowingVariant());
            var host = new GodotRqlHost(() => engine, mainThread: null);
            Assert.Equal("boom", Assert.Throws<NotSupportedException>(() => host.EvaluateVariant("[1]", out _, out _)).Message);
        }

        /// <summary>docs/migration: a converter registered on the reflector is for McpPlugin's own JSON (prompts, resources), not for tools.</summary>
        [Theory]
        [InlineData(true, "{\"w\": {\"Grams\": 5}}", "{Grams:10}")]
        [InlineData(true, "{\"w\": \"5g\"}", null)]
        [InlineData(false, "{\"w\": \"5g\"}", "10g")]
        public void ARegisteredConverterIsForPlainJson(bool binding, string json, string? expected)
        {
            var (status, text) = EngineTypeCases.CallAsync(Tools(AccessorMode.Compiled, binding, new SharedLayerWeightConverter()), "Weight", json).GetAwaiter().GetResult();
            Assert.Equal(expected != null ? ResponseStatus.Success : ResponseStatus.Error, status);
            if (expected != null) Assert.Contains(expected, text);
        }
    }
}

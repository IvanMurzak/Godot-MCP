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
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.Godot.MCP.Tests.Project.Harness;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Rql;
using Godot;
using Rql.Execution;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// Programmer tools with Godot-type parameters, called as an agent calls them (McpToolManager.RunCallTool with the RQL
    /// binding installed), over the in-game engine with both accessor modes. The same cases run in a real game and a real
    /// editor: Godot-Tests/Harness and scripts/smoke_csharp_exec.py. Serial: the tools keep what they received in a static.
    /// </summary>
    [Collection(nameof(EngineTypeBindingTests))]
    public sealed class EngineTypeBindingTests
    {
        private static McpToolManager Tools(AccessorMode accessors) => EngineTypeCases.CreateTools(tools =>
        {
            var engine = GodotRqlRuntime.CreateEngine(accessors);
            new GodotToolBinding(new GodotRqlHost(() => engine, mainThread: null)).Install(tools, ToolTextEscaping.Minimal);
        });

        private static readonly Dictionary<AccessorMode, McpToolManager> Shared = new()
        {
            [AccessorMode.Compiled] = Tools(AccessorMode.Compiled),
            [AccessorMode.Reflection] = Tools(AccessorMode.Reflection),
        };

        public static IEnumerable<object[]> Cases => EngineTypeCases.All.Where(c => !c.Live && c.KnownIssue == null).Select(c => new object[] { c.Name });

        [Theory]
        [MemberData(nameof(Cases))]
        public async Task Argument(string name)
        {
            var c = EngineTypeCases.All.Single(x => x.Name == name);
            foreach (var (accessors, tools) in Shared)
            {
                var failure = await EngineTypeCases.FailureAsync(tools, c);
                Assert.True(failure == null, accessors + ": " + failure);
            }
        }

        public static IEnumerable<object[]> KnownIssues => EngineTypeCases.All.Where(c => c.KnownIssue != null).Select(c => new object[] { c.Name });

        [Theory(Skip = "These cases do not hold today; the reason of each is in EngineTypeCases.KnownIssues")]
        [MemberData(nameof(KnownIssues))]
        public Task KnownIssue(string name) => Argument(name);

        public static IEnumerable<object[]> MatrixCells => EngineTypeMatrix.Names(live: false).Where(n => EngineTypeMatrix.KnownIssue(n) == null).Select(n => new object[] { n });

        [Theory]
        [MemberData(nameof(MatrixCells))]
        public async Task Matrix(string name)
        {
            foreach (var (accessors, tools) in Shared)
            {
                var failure = await EngineTypeMatrix.FailureAsync(tools.ToolBinding!, name);
                Assert.True(failure == null, accessors + ": " + failure);
            }
        }

        public static IEnumerable<object[]> ExoticCases => EngineTypeExotic.All.Where(c => !c.Live && c.KnownIssue == null).Select(c => new object[] { c.Name });

        [Theory]
        [MemberData(nameof(ExoticCases))]
        public async Task Exotic(string name)
        {
            var c = EngineTypeExotic.All.Single(x => x.Name == name);
            foreach (var (accessors, tools) in Shared)
            {
                var failure = await c.Run(tools.ToolBinding!);
                Assert.True(failure == null, accessors + ": " + failure);
            }
        }

        public static IEnumerable<object[]> Accessors => new[] { new object[] { AccessorMode.Compiled }, new object[] { AccessorMode.Reflection } };

        public static IEnumerable<object[]> JsonCells => EngineTypeMatrix.Names(live: false).Where(EngineTypeMatrix.IsJsonCell).Select(n => new object[] { n });

        [Theory]
        [MemberData(nameof(JsonCells))]
        public async Task MatrixWithoutTheBinding(string name)
        {
            foreach (var (accessors, tools) in Shared)
            {
                var failure = await EngineTypeMatrix.JsonFailureAsync((GodotToolBinding)tools.ToolBinding!, name);
                Assert.True(failure == null, accessors + ": " + failure);
            }
        }

        [Theory]
        [MemberData(nameof(Accessors))]
        public async Task PromptArgumentsAreConverted(AccessorMode accessors) => Assert.Null(await EngineTypeCases.PromptFailureAsync((GodotToolBinding)Tools(accessors).ToolBinding!));

        [Theory]
        [MemberData(nameof(Accessors))]
        public async Task ResourceArgumentsAreConverted(AccessorMode accessors) => Assert.Null(await EngineTypeCases.ResourceFailureAsync((GodotToolBinding)Tools(accessors).ToolBinding!));

        private sealed class OwnVector3Converter : JsonConverter<Vector3>
        {
            public override Vector3 Read(ref Utf8JsonReader reader, System.Type type, JsonSerializerOptions options) => new Vector3(reader.GetInt32(), 0, 0);
            public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options) => writer.WriteNumberValue((int)value.X);
        }

        private sealed class HoldsVector3 { public Vector3 At; }

        [Fact]
        public void TheJsonConverterClaimsGodotTypesOnlyAndYieldsToAnotherConverter()
        {
            var rql = new GodotRqlHost(() => throw new System.InvalidOperationException(), mainThread: null);
            var converter = new RqlJsonConverter(rql);
            foreach (var type in new[] { typeof(Vector3), typeof(Vector3?), typeof(Transform3D), typeof(Variant), typeof(NodePath), typeof(Node3D), typeof(global::Godot.Collections.Array<Vector3>) })
                Assert.True(converter.CanConvert(type), type.Name);
            foreach (var type in new[] { typeof(Vector3[]), typeof(List<Vector3>), typeof(HoldsVector3), typeof(Key), typeof(string), typeof(int), typeof(object) })
                Assert.False(converter.CanConvert(type), type.Name);
            var reflector = rql.CreateReflector();
            reflector.JsonSerializer.AddConverter(new OwnVector3Converter()); // an IReflectorModule's, added later
            Assert.Equal("{\"At\":7}", JsonSerializer.SerializeToNode(new HoldsVector3 { At = new Vector3(7, 8, 9) }, reflector.JsonSerializerOptions)!.ToJsonString());
        }

        [Fact]
        public void TheJsonSchemaOfAGodotTypeIsNotItsMembers()
        {
            // rql without an engine: the schema (made when a plugin is built) does not build one.
            var schema = new GodotRqlHost(() => throw new System.InvalidOperationException(), mainThread: null).CreateReflector().GetArgumentsSchema(typeof(EngineTypeTools).GetMethod(nameof(EngineTypeTools.TakeNodeAndVector))!).ToJsonString();
            Assert.Contains("Godot Vector3 as an RQL value", schema);
            Assert.DoesNotContain("properties\":{\"X", schema);
            Assert.True(schema.Length < 500, schema);
        }

        [Fact]
        public void APlainListKeepsEveryElement()
        {
            var engine = GodotRqlRuntime.CreateEngine(AccessorMode.Reflection);
            var reflector = new GodotRqlHost(() => engine, mainThread: null).CreateReflector();
            var json = JsonSerializer.SerializeToNode(Enumerable.Repeat(new Vector3(1, 2, 3), 20000).ToList(), reflector.JsonSerializerOptions)!.AsArray();
            Assert.Equal(20000, json.Count);
        }

        [Fact]
        public async Task AReferenceThatDoesNotResolveIsNotText()
        {
            const string text = " ref( \"Node3D#x\" ) ";
            foreach (var (_, tools) in Shared)
            {
                var (status, message) = await EngineTypeCases.CallAsync(tools, "TakeNodeRef", "{\"value\": " + JsonSerializer.Serialize(text) + "}");
                Assert.True(status == ResponseStatus.Error, message);
                Assert.Contains("does not resolve", message);
            }
        }

        [Fact]
        public void ValuesOfAListDoNotWaitForTheMainThread()
        {
            var engine = GodotRqlRuntime.CreateEngine(AccessorMode.Reflection);
            var hops = 0;
            var options = new GodotRqlHost(() => engine, action => { hops++; action(); }).CreateReflector().JsonSerializerOptions;
            var list = new List<Vector3> { new(1, 2, 3), new(4, 5, 6) };
            Assert.Equal(list, JsonSerializer.SerializeToNode(list, options).Deserialize<List<Vector3>>(options));
            Assert.Equal(list, JsonSerializer.Deserialize<List<Vector3>>("[[1,2,3],{\"x\":4,\"y\":5,\"z\":6}]", options));
            Assert.Equal(new[] { new Color(1, 0, 0) }, JsonSerializer.Deserialize<Color[]>("[\"#ff0000\"]", options));
            Assert.Equal(0, hops);
            // Text that may be an expression is evaluated on the main thread.
            Assert.ThrowsAny<System.Exception>(() => JsonSerializer.Deserialize<Vector3>("\"root.Position\"", options));
            Assert.True(hops > 0);
        }

        [JsonConverter(typeof(OwnVector3Converter))]
        private sealed class OwnConverterClass : global::Godot.Resource { }

        [Fact]
        public void AClassWithItsOwnConverterIsNotClaimed() => Assert.False(new RqlJsonConverter(new GodotRqlHost(() => throw new System.InvalidOperationException(), mainThread: null)).CanConvert(typeof(OwnConverterClass)));

        [Theory]
        [MemberData(nameof(Accessors))]
        public async Task ResultsAreRqlText(AccessorMode accessors) => Assert.Null(await EngineTypeCases.ResultsFailureAsync(Tools(accessors)));

        [Theory]
        [MemberData(nameof(Accessors))]
        public async Task ToolsAddedAfterTheBindingAreBound(AccessorMode accessors) => Assert.Null(await EngineTypeCases.LateToolsFailureAsync(Tools(accessors)));

        [Fact]
        public void EveryToolIsDescribedInRqlTerms()
        {
            var listed = Shared[AccessorMode.Reflection].RunListTool(new RequestListTool()).Result.Value!;
            foreach (var tool in listed)
                Assert.DoesNotContain("$defs", tool.InputSchema.GetRawText());
            Assert.Contains("Vector3: write as [x, y, z]", listed.Single(t => t.Name == nameof(EngineTypeTools.TakeVector3)).Description);
            foreach (var (tool, type) in new[]
            {
                (nameof(EngineTypeTools.TakePositionalRecord), "EngineTypePositionalRecord {Position Vector3, Tint Color}"),
                (nameof(EngineTypeTools.TakeCtorOnly), "EngineTypeCtorOnly {Position Vector3}"),
                (nameof(EngineTypeTools.TakeReadonlyStruct), "EngineTypeReadonlyStruct {Position Vector3}"),
                (nameof(EngineTypeTools.TakeReadonlyMember), "EngineTypeReadonlyMember {Name string}"),
                (nameof(EngineTypeTools.TakeSeveralConstructors), "EngineTypeSeveralConstructors {position Vector3} or {name string, count int (how many)} or {id int}"),
            })
                Assert.Contains(type + "\n", listed.Single(t => t.Name == tool).Description + "\n");
            // Two types named Vector3 in one tool: each is named so that the agent can tell them apart.
            var both = listed.Single(t => t.Name == nameof(EngineTypeTools.TakeBothVector3)).InputSchema.GetProperty("properties");
            Assert.NotEqual(both.GetProperty("engine").GetProperty("description").GetString(), both.GetProperty("own").GetProperty("description").GetString());
        }
    }
}

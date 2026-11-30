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
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.Godot.MCP.Tests.Project.Harness;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using Godot;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// A C# rebuild in the editor unloads the project's assembly, which holds the addon; RQL and McpPlugin stay (default context).
    /// This assembly holds the addon's sources too, so a copy of it in a collectible context is the project's: it describes,
    /// calls and shows its own types through the binding and the JSON converter, and must be collected after the teardown's clears.
    /// </summary>
    [Collection(RqlToolBindingCollection.Name)] // serial: other tests look at every loaded assembly
    public sealed class UnloadTests
    {
        private sealed class ProjectContext : AssemblyLoadContext
        {
            public ProjectContext() : base(nameof(UnloadTests), isCollectible: true) { }
            protected override Assembly? Load(AssemblyName name) => null; // everything else is the default context's
        }

        [Fact]
        public void TheProjectsAssemblyIsCollectedAfterItsToolsWereUsed()
        {
            var context = Use();
            for (var i = 0; i < 20 && context.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.False(context.IsAlive, "something in RQL, McpPlugin or System.Text.Json keeps the project's assembly");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference Use()
        {
            var context = new ProjectContext();
            var copy = context.LoadFromAssemblyPath(typeof(UnloadTests).Assembly.Location);
            var probe = copy.GetType(typeof(UnloadProbe).FullName!)!;
            Assert.NotSame(typeof(UnloadProbe), probe);
            Assert.Null(probe.GetMethod(nameof(UnloadProbe.Run))!.Invoke(null, null));
            context.Unload();
            return new WeakReference(context);
        }
    }

    public enum UnloadMode { Slow, Fast }

    public struct UnloadStats { public float Speed; public Vector3 At; }

    [JsonConverter(typeof(UnloadOwnConverter))]
    public sealed class UnloadOwn { public string Text = ""; }

    public sealed class UnloadOwnConverter : JsonConverter<UnloadOwn>
    {
        public override UnloadOwn Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new UnloadOwn { Text = reader.GetString() ?? "" };
        public override void Write(Utf8JsonWriter writer, UnloadOwn value, JsonSerializerOptions options) => writer.WriteStringValue(value.Text);
    }

    public sealed class UnloadItem
    {
        public string Name = "";
        public UnloadMode Mode;
        public UnloadStats Stats;
        public UnloadOwn? Own;
        public List<UnloadItem> Children = new();
        public Dictionary<string, Vector3> Points = new();
    }

    public static class UnloadProbe
    {
        public static UnloadItem Echo(UnloadItem item, UnloadMode mode = UnloadMode.Fast, UnloadStats? stats = null) => item;

        public static List<UnloadItem> All(UnloadItem[] items) => new(items);

        public static UnloadOwn Own(UnloadOwn own) => own;

        /// <summary>Null, or what did not work: a context whose tools were refused proves nothing. Ends as the plugin's teardown does.</summary>
        public static string? Run()
        {
            var engine = GodotRqlRuntime.CreateEngine();
            var binding = new GodotToolBinding(new GodotRqlHost(() => engine, mainThread: null));
            var methods = Array.ConvertAll(new[] { nameof(Echo), nameof(All), nameof(Own) }, name => typeof(UnloadProbe).GetMethod(name));
            try
            {
                foreach (var installed in new[] { binding, null })
                {
                    // With the binding, and McpPlugin's plain JSON (a tool without it, as prompts and resources convert).
                    var reflector = binding.Host.CreateReflector();
                    var tools = new McpToolManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null));
                    foreach (var method in methods) tools.AddTool(method!.Name, RunTool.CreateFromStaticMethod(reflector, null, method.Name, method));
                    installed?.Install(tools, ToolTextEscaping.Minimal);
                    _ = tools.RunListTool(new RequestListTool()).Result.Value!;
                    const string item = "{\"Name\": \"a\", \"Mode\": \"Fast\", \"Stats\": {\"Speed\": 2, \"At\": [1, 2, 3]}, \"Own\": \"x\", \"Children\": [{\"Name\": \"b\"}], \"Points\": {\"p\": [1, 2, 3]}}";
                    foreach (var (tool, json) in new[] { (nameof(Echo), "{\"item\": " + item + "}"), (nameof(All), "{\"items\": [" + item + "]}"), (nameof(Own), "{\"own\": \"x\"}") })
                    {
                        var (status, text) = EngineTypeCases.CallAsync(tools, tool, json).GetAwaiter().GetResult();
                        if (status != ResponseStatus.Success) return tool + ": " + text;
                    }
                    EngineTypeCases.CallAsync(tools, nameof(Echo), "{\"item\": {\"Nme\": 1}}").GetAwaiter().GetResult(); // a refusal names the type
                }
                return null;
            }
            finally
            {
                // What GodotMcpPlugin.ClearReflectionCaches does.
                GodotMcpStjReflectionCache.Clear();
                com.IvanMurzak.ReflectorNet.Utils.TypeMemberUtils.ClearAllCaches();
                com.IvanMurzak.ReflectorNet.Utils.TypeUtils.ClearTypeCache();
                com.IvanMurzak.ReflectorNet.Utils.TypeUtils.ClearAssemblyTypeCache();
                com.IvanMurzak.ReflectorNet.Utils.TypeUtils.ClearExactAssemblyTypeCache();
                com.IvanMurzak.ReflectorNet.Utils.TypeUtils.ClearEnumerableItemTypeCache();
            }
        }
    }
}

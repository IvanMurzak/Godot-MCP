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
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.Godot.MCP.Reflection;
using com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters;
using com.IvanMurzak.Godot.MCP.Editor.Rql.Modules;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.McpPlugin;
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    /// <summary>
    /// RQL inside a running game (<c>GodotMcpRuntime</c>): the engine and the tool binding that make every in-game tool —
    /// the addon's and the developer's own <c>[AiTool]</c> methods — take RQL values as arguments and return RQL text, as
    /// the editor's tools do. The engine has Godot's value types (<see cref="GodotValuesModule"/>), object identity
    /// (<c>ref("Node3D#12")</c>), node paths and <c>res://</c> paths where an object is expected, and <c>godot.find</c> over
    /// the running scene tree; it has no editor sources and no writes (rql-query / rql-mutate are editor tools).
    /// </summary>
    public static class GodotRqlRuntime
    {
        /// <summary>
        /// Compiled member accessors (System.Linq.Expressions) where the runtime can JIT, plain reflection where it cannot
        /// (an ahead-of-time export, e.g. iOS with NativeAOT): one build of the addon serves every Godot export target.
        /// </summary>
        public static AccessorMode Accessors => RuntimeFeature.IsDynamicCodeSupported ? AccessorMode.Compiled : AccessorMode.Reflection;

        /// <summary>A new in-game engine. Every call must run on the main thread (the binding marshals its own calls).</summary>
        /// <param name="assemblies">Where the game's own modules are looked for; null = every loaded assembly.</param>
        public static RqlEngine CreateEngine(AccessorMode? accessors = null, IEnumerable<Assembly>? assemblies = null)
        {
            var engine = new RqlEngine(accessors ?? Accessors)
            {
                RuntimeName = "godot",
                FindHint = "godot.find(\"…\")",
                TypeDisplayName = RqlHostNames.GodotClassName,
            };
            engine.ResolveStableRef = ResolveStableRef;
            foreach (var failed in engine.AddModules(GameModules(assemblies ?? GodotAssemblyUtils.AllAssemblies).Prepend(typeof(GodotValuesModule))).Where(r => !r.Ok))
                GodotMcpLog.Warning($"[Godot-MCP] RQL module skipped: {failed}");
            engine.AddAdapter(new Godot_RuntimeObject_Adapter());
            engine.AddFunction("godot.find", FindNode,
                "godot.find(name): the node with that name or path below the current scene (\"Level/Player\"), or an absolute path (\"/root/Main\")");
            return engine;
        }

        /// <summary>
        /// The game's own <see cref="IRqlModule"/>s, so an adapter for a game type holds in the editor and in the game. The addon's
        /// and its extensions' modules (all editor-only, <c>#if TOOLS</c>) are left out: a game run from the editor compiles them
        /// too, and must take and show values as the exported game does.
        /// </summary>
        internal static IEnumerable<Type> GameModules(IEnumerable<Assembly> assemblies) => assemblies
            .Where(assembly => !GodotAssemblyUtils.IsSkippedForDiscovery(assembly, typeof(GodotRqlRuntime).Assembly))
            .SelectMany(assembly => TypeModel.LoadableTypes(assembly))
            .Where(type => typeof(IRqlModule).IsAssignableFrom(type) && !(type.Namespace ?? "").StartsWith(AddonNamespace, StringComparison.Ordinal));

        private const string AddonNamespace = "com.IvanMurzak.Godot.MCP.";

        /// <summary>
        /// A tool binding over <paramref name="engine"/> whose calls run on the game's main thread (ReflectorNet's
        /// <c>MainThread</c>, which <c>GodotMcpRuntime</c> routes through its dispatcher). A call made ON Godot's main thread
        /// runs inline: <c>GodotMcpRuntime.Build</c> installs the binding (and builds every tool's signature) from
        /// <c>_Ready</c>, before the deferred dispatcher has entered the tree, so queueing it there would wait forever.
        /// </summary>
        public static RqlToolBinding CreateBinding(RqlEngine engine) =>
            new RqlToolBinding(() => engine, f => OS.GetThreadCallerId() == OS.GetMainThreadId()
                ? f()
                : com.IvanMurzak.ReflectorNet.Utils.MainThread.Instance.Run(f));

        /// <summary>Install a fresh binding as the data layer of every tool on <paramref name="tools"/>; returns it.</summary>
        public static RqlToolBinding Install(IToolManager? tools, ToolTextEscaping escaping)
        {
            var binding = CreateBinding(CreateEngine());
            binding.Install(tools, escaping);
            return binding;
        }

        /// <summary><c>Type#id</c> where id is the Godot instance id; the engine checks the type.</summary>
        internal static object? ResolveStableRef(string type, string id)
        {
            if (!ulong.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var instanceId)) return null;
            return ObjectById(instanceId);
        }

        /// <summary>
        /// The instance id as RQL shows it: a number, or text for one RQL's numbers (doubles) cannot hold exactly (every Resource's).
        /// </summary>
        internal static object ShownId(GodotObject o)
        {
            var id = o.GetInstanceId();
            return id <= 1UL << 53 ? id : id.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Why <paramref name="value"/> is no Godot object, null when it may be one: RQL makes an instance of any type a list is
        /// given for (and drops it), which for a node is a leaked one.
        /// </summary>
        internal static string? ListProblem(object? value, Type target) =>
            value is System.Collections.IEnumerable && value is not string && value is not System.Collections.IDictionary && value is not GodotObject
                ? $"expected {RqlHostNames.GodotClassName(target) ?? target.Name}, got a list" : null;

        /// <summary>The live Godot object with this instance id, or null.</summary>
        internal static GodotObject? ObjectById(ulong instanceId) =>
            GodotObject.IsInstanceIdValid(instanceId) ? GodotObject.InstanceFromId(instanceId) : null;

        private static object? FindNode(object?[] args)
        {
            if (args.Length != 1 || !(args[0] is string key) || key.Length == 0)
                return new RqlError("type-mismatch", "godot.find(name) expects a node name or a path such as \"Level/Player\"");
            return TryFindNode(key, out var node, out var reason) ? node : new RqlError("not-found", reason!);
        }

        /// <summary>
        /// The node <paramref name="key"/> names: an absolute path (<c>/root/Main/Player</c>), a path below the current scene
        /// (<c>Level/Player</c>), or the name of a node anywhere below it (the first one, depth-first).
        /// </summary>
        internal static bool TryFindNode(string key, out Node? node, out string? reason)
        {
            node = null;
            reason = null;
            if (!(global::Godot.Engine.GetMainLoop() is SceneTree tree))
            {
                reason = "there is no scene tree";
                return false;
            }
            Node scene = tree.CurrentScene ?? tree.Root;
            node = key.StartsWith("/", StringComparison.Ordinal) ? tree.Root.GetNodeOrNull(key) : scene.GetNodeOrNull(key);
            if (node == null && key.IndexOf('/') < 0)
                node = scene.FindChild(key, recursive: true, owned: false);
            if (node == null) reason = $"no node '{key}' in the running scene ({scene.Name})";
            return node != null;
        }

        /// <summary>The resource at a res:// or uid:// path (loaded with <see cref="ResourceLoader"/>), or the reason.</summary>
        internal static bool TryLoadResource(string path, out Resource? resource, out string? reason)
        {
            reason = null;
            resource = ResourceLoader.Exists(path) ? ResourceLoader.Load(path) : null;
            if (resource == null) reason = $"no resource at '{path}'";
            return resource != null;
        }
    }
}

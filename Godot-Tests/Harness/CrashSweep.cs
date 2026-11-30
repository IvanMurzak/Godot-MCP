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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Godot;
using Microsoft.Extensions.Logging.Abstractions;
using Rql;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>
    /// Every public type of GodotSharp (and GodotSharpEditor in the editor) through RQL: made, its members read and (editor)
    /// written, shown, described, recursed, freed, and used as a tool argument and result. Run by <c>scripts/crash_sweep.py</c> in
    /// child processes: every operation is named on stderr before it runs, so the last one names a native crash or a hang and the
    /// engine's error lines (also stderr) belong to the operation above them. Does nothing without GODOT_MCP_SWEEP.
    /// </summary>
    [Tool]
    public partial class CrashSweep : Node
    {
        static string Env(string name) => System.Environment.GetEnvironmentVariable(name) ?? "";

        readonly HashSet<string> _skip = new(StringComparer.Ordinal);
        RqlEngine _engine = null!;
        GodotToolBinding _binding = null!;
        bool _editor;
        int _ops;

        public override void _Ready()
        {
            if (Env("GODOT_MCP_SWEEP") == "1") _ = RunAsync();
        }

        async Task RunAsync()
        {
            _editor = Engine.IsEditorHint();
            if (_editor) for (var i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            try
            {
                if (File.Exists(Env("GODOT_MCP_SWEEP_SKIP"))) foreach (var line in File.ReadAllLines(Env("GODOT_MCP_SWEEP_SKIP"))) _skip.Add(line);
#if TOOLS
                if (_editor)
                {
                    _engine = RqlGodot.Engine;
                    _binding = GodotToolBinding.Instance;
                }
                else
#endif
                {
                    _engine = GodotRqlRuntime.CreateEngine();
                    _binding = GodotRqlRuntime.CreateBinding(_engine);
                }
                var types = Types(_editor, Env("GODOT_MCP_SWEEP_FILTER"));
                int shard = int.Parse(Env("GODOT_MCP_SWEEP_SHARD") is { Length: > 0 } s ? s : "0"), shards = int.Parse(Env("GODOT_MCP_SWEEP_SHARDS") is { Length: > 0 } n ? n : "1");
                for (var i = shard; i < types.Count; i += shards)
                {
                    if (_skip.Contains("type " + types[i].FullName)) continue; // done before the last crash
                    Say("@type " + types[i].FullName);
                    // Outside an operation: the sweep's own fault, not a crash of the last one.
                    try { await Sweep(types[i]); }
                    catch (Exception ex) { Say($"@fail type {types[i].FullName}: the sweep threw {ex.GetType().Name}: {ex.Message.Replace('\n', ' ').Replace('\r', ' ')}"); }
                    Say("@done " + types[i].FullName);
                    if (i / shards % 20 == 0)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                }
                Say($"@end types={types.Count} ops={_ops}");
            }
            catch (Exception ex) { Say("@fail harness: " + ex.ToString().Replace('\n', ' ').Replace('\r', ' ')); }
            GetTree().Quit();
        }

        // The in-process sample collects its failures instead.
        List<string>? _failures;
        string _op = "";

        void Say(string line)
        {
            if (_failures == null) Console.Error.WriteLine(line);
            else if (line.StartsWith("@op ", StringComparison.Ordinal)) _op = line[4..];
            else if (line.StartsWith("@fail ", StringComparison.Ordinal)) _failures.Add(line[6..]);
            // Every class of the sample can be made.
            else if (line.StartsWith("@note ", StringComparison.Ordinal) && _op.StartsWith("create ", StringComparison.Ordinal) && !_op.EndsWith("SignalAwaiter", StringComparison.Ordinal)) _failures.Add(_op + ": " + line[6..]);
        }

        static readonly string[] SampleTypes =
        {
            "Node", "Node2D", "Node3D", "Control", "Button", "AcceptDialog", "AnimationPlayer", "GpuParticles3D", "MeshInstance3D", "Camera3D", "RigidBody3D", "Timer",
            "Resource", "Shader", "ShaderMaterial", "StandardMaterial3D", "FontFile", "Curve", "Gradient", "PackedScene", "AudioStreamWav", "Image", "Tween", "RefCounted",
            "ENetMultiplayerPeer", "InputMapInstance", "Vector3", "Transform3D", "Color", "Rid", "Variant", "Callable", "Signal", "SignalAwaiter", "NodePath", "StringName",
            "Array", "Dictionary",
        };

        /// <summary>
        /// The sweep of a few types in this process, without writes (the always-on part; what it found is in the list): an
        /// exception, a leaked orphan node, an error that does not name the parameter and, on Godot 4.5+, an engine error.
        /// </summary>
        public static async Task<List<string>> SampleAsync(Node parent, GodotToolBinding binding, RqlEngine engine)
        {
            var sweep = new CrashSweep { _failures = new(), _engine = engine, _binding = binding, _editor = Engine.IsEditorHint() };
            parent.AddChild(sweep);
#if GODOT4_5_OR_GREATER
            using var errors = new EngineTypeErrors(message => { lock (sweep._failures) sweep._failures.Add($"{sweep._op}: engine: {message}"); });
            OS.AddLogger(errors);
#endif
            try
            {
                var types = Types(sweep._editor, string.Join(",", SampleTypes));
                foreach (var missing in SampleTypes.Where(n => types.All(t => t.Name.Split('`')[0] != n))) sweep._failures.Add("no type " + missing);
                foreach (var type in types) await sweep.Sweep(type);
            }
            finally
            {
#if GODOT4_5_OR_GREATER
                OS.RemoveLogger(errors);
#endif
                sweep.Free();
            }
            return sweep._failures;
        }

        /// <summary>The public types, the same in every process.</summary>
        static List<Type> Types(bool editor, string filter)
        {
            var assemblies = new List<Assembly> { typeof(GodotObject).Assembly };
#if TOOLS
            if (editor) assemblies.Add(typeof(EditorInterface).Assembly);
#endif
            var filters = filter.Split(',', StringSplitOptions.RemoveEmptyEntries);
            return assemblies.SelectMany(a => a.GetTypes())
                .Where(t => t.IsVisible && !(t.IsAbstract && t.IsSealed) && !typeof(Attribute).IsAssignableFrom(t) && !t.IsByRefLike
                            && t.Namespace is not ("Godot.NativeInterop" or "Godot.Bridge"))
                .Select(Close).Where(t => filters.Length == 0 || filters.Contains(t.Name.Split('`')[0]))
                .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        }

        // Array<T>, Dictionary<K, V>, IAwaiter<T> … of plain values.
        static Type Close(Type t) => !t.IsGenericTypeDefinition ? t
            : t.MakeGenericType(t.GetGenericArguments().Select((_, i) => t.GetGenericArguments().Length > 1 && i == 0 ? typeof(string) : typeof(Vector3)).ToArray());

        /// <summary>Run one named operation, unless it crashed or hung before; what it throws is a failure.</summary>
        bool Op(string name, Func<string?> body)
        {
            if (name == Env("GODOT_MCP_SWEEP_PLANT_CRASH") && !_skip.Contains(name)) { Say("@op " + name); System.Runtime.InteropServices.Marshal.WriteInt32((IntPtr)0x123456789000, 1); }
            if (name == Env("GODOT_MCP_SWEEP_PLANT_HANG") && !_skip.Contains(name)) { Say("@op " + name); System.Threading.Thread.Sleep(-1); }
            if (_skip.Contains(name)) return false;
            _ops++;
            Say("@op " + name);
            string? failure;
            try { failure = body(); }
            catch (Exception ex) { failure = "threw " + ex.GetType().Name + ": " + ex.Message; }
            if (failure != null) Say("@fail " + name + ": " + failure.Replace('\n', ' ').Replace('\r', ' '));
            return true;
        }

        async Task Sweep(Type type)
        {
            var name = type.FullName ?? type.Name;
            var orphans = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
            object? instance = null;
            Op($"create {name}", () => { instance = Create(type, out var why); if (why != null) Say("@note " + why); return null; });
            Op($"describe {name}", () => Describe(type));
            var live = instance as GodotObject;
            var singleton = live != null && IsSingleton(live);
            if (instance is Node outside)
            {
                Shown(outside, name + " out of the tree");
                Members(type, name + " out of the tree", instance, write: false);
                if (outside is not Window { Exclusive: true }) Op($"add {name}", () => { AddChild(outside); outside.Owner = this; return null; }); // a node of the edited scene
            }
            if (instance != null)
            {
                if (live is not null and not Node) Shown(live, name + " first");
                Members(type, name, instance, write: _editor && _failures == null && live != null && !singleton);
                Op($"show {name}", () => Show(instance));
                Op($"json {name}", () => { Json(instance); return null; });
                if (live != null) Op($"recurse {name}", () => Recurse(live));
            }
            await Arguments(type, name, instance);
            if (live != null && !singleton)
            {
                Op($"free {name}", () => { Free(live); return null; });
                if (live is not RefCounted && !GodotObject.IsInstanceValid(live))
                {
                    Op($"show freed {name}", () => Show(live));
                    Op($"json freed {name}", () => { Json(live); return null; });
                }
            }
            Op($"settle {name}", () => null);
            if (_editor) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); // queued frees, deferred calls
            var left = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount) - orphans;
            if (left > 0) Say($"@fail orphans {name}: {left}");
        }

        // The value in the plugin's JSON (prompts, resources, structured content).
        void Json(object value) => System.Text.Json.JsonSerializer.SerializeToNode(value, value.GetType(), _json ??= _binding.Host.CreateReflector().JsonSerializerOptions);

        System.Text.Json.JsonSerializerOptions? _json;

        // ------------------------------------------------------------ instances

        object? Create(Type type, out string? why)
        {
            why = null;
            if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
            if (typeof(Delegate).IsAssignableFrom(type)) { why = "delegate: no instance"; return null; }
            if (type == typeof(NodePath)) return new NodePath("A/B");
            if (type == typeof(StringName)) return new StringName("name");
            if (type.IsValueType) return Activator.CreateInstance(type);
            if (!typeof(GodotObject).IsAssignableFrom(type))
            {
                if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null) { why = "no parameterless constructor"; return null; }
                return Activator.CreateInstance(type);
            }
            var native = NativeName(type);
            if (NotMade.FirstOrDefault(n => n.types.IsMatch(native)) is { reason: { } reason })
            {
                why = $"{native}: {reason}";
                return null;
            }
            if (native == "Tween") return ((SceneTree)Engine.GetMainLoop()).CreateTween(); // its constructor refuses
            if (Engine.HasSingleton(native) && type.IsInstanceOfType(Engine.GetSingleton(native))) return Engine.GetSingleton(native);
            if (type.Name.EndsWith("Instance", StringComparison.Ordinal) && type.BaseType == typeof(GodotObject) && !ClassDB.ClassExists(type.Name) && Engine.HasSingleton(native = type.Name[..^"Instance".Length])) return Engine.GetSingleton(native);
#if TOOLS
            if (type == typeof(EditorInterface)) return EditorInterface.Singleton;
#endif
            var concrete = ClassDB.ClassExists(native) && !ClassDB.CanInstantiate(native)
                ? ClassDB.GetInheritersFromClass(native).FirstOrDefault(c => ClassDB.CanInstantiate(c) && !NotMade.Any(n => n.types.IsMatch(c)) && !c.StartsWith("Editor", StringComparison.Ordinal))
                : native;
            if (concrete == null || !ClassDB.ClassExists(concrete)) { why = native + ": not instantiable"; return null; }
            if (concrete != native) why = native + " as " + concrete;
            using var holder = ClassDB.Instantiate(concrete); // disposed here: the finalizer thread must not drop the last reference of an editor object
            var made = holder.AsGodotObject();
            if (made == null) { why = native + ": not instantiated"; return null; }
            if (type.IsInstanceOfType(made)) return made;
            var other = made.GetType().Name;
            Free(made);
            // An abstract class stands for its first subclass, a class that can be made for itself: the sweep must not shrink unseen.
            throw new InvalidOperationException($"{native} was made as a {other}");
        }

        // Classes whose instance means nothing (or breaks the process) when nothing but their constructor made it.
        static readonly (System.Text.RegularExpressions.Regex types, string reason)[] NotMade =
        {
            (new("^PhysicsServer[23]D(Extension)?$|^RenderingServer$|^TextServerExtension$"), "a server: a second one replaces the running one"),
            (new("Extension(Manager)?$"), "the base of a native extension, without its required methods"),
            (new("Tweener$"), "made by a Tween only"),
            (new("^SceneTree$|^MainLoop$"), "the running one is the main loop"),
            (new("EditorPlugin$"), "a second plugin of the editor"),
            (new("^OpenXRRenderModel"), "needs a running OpenXR"),
            (new("^WebRTC"), "needs the WebRTC extension"),
#if !GODOT4_5_OR_GREATER
            (new("^ThemeDB$"), "an editor of Godot 4.3 crashes when it ends once C# has read ThemeDB.FallbackStylebox (no RQL needed)"),
#endif
        };

        static string NativeName(Type type) => type.GetCustomAttribute<GodotClassNameAttribute>(inherit: false)?.Name ?? type.Name; // a class without one has GodotObject's otherwise

        static bool IsSingleton(GodotObject o) => o is MainLoop || Engine.GetSingletonList().Any(s => s != "GDScriptLanguageProtocol" && Engine.GetSingleton(s) == o) // it has no C# class
#if TOOLS
            || o is EditorInterface
#endif
            ;

        static void Free(GodotObject o)
        {
            if (o is Tween tween) tween.Kill();
            if (o is RefCounted) o.Dispose();
            else if (GodotObject.IsInstanceValid(o)) o.Free();
        }

        // ------------------------------------------------------------ members

        void Members(Type type, string name, object instance, bool write)
        {
            foreach (var member in _engine.Types.Info(instance.GetType()).Members)
            {
                object? own = null;
                var read = false;
                if (!Op($"read {name}.{member.Name}", () =>
                    {
                        try { own = member.Getter(instance); read = true; }
                        catch (Exception ex) { Say($"@note read {name}.{member.Name}: {ex.GetType().Name}: {ex.Message}"); }
                        return null;
                    }) || !read) continue;
                string? literal = null;
                Op($"encode {name}.{member.Name}", () =>
                {
                    var shown = _engine.Present(own, expand: 0);
                    literal = member.CanWrite ? Literal(own, member.Type, shown) : null;
                    return shown.Ok ? null : "not shown";
                });
#if TOOLS
                if (!write || !member.CanWrite || instance is not GodotObject o) continue;
                if (literal != null) Op($"write own {name}.{member.Name}", () => Write(o, member, literal));
                if (Default(member.Type) is { } none && none != literal)
                {
                    if (Op($"write default {name}.{member.Name}", () => Write(o, member, none)) && literal != null && GodotObject.IsInstanceValid(o))
                        Op($"write back {name}.{member.Name}", () => Write(o, member, literal));
                }
#endif
            }
        }

#if TOOLS
        string _written = "";

        string? Write(GodotObject o, MemberAccessor accessor, string literal)
        {
            var member = accessor.Name;
            _written = member;
            var result = RqlGodot.Mutate($"ref({JsonSerializer.Serialize(_engine.RefOf(o))}) | set {member} = {literal}");
            Say((result.Ok ? "@wrote " : "@refused ") + member + " " + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Code)));
            // The same without RQL: what the engine prints then is its own answer to the value.
            Say($"@plain write {_written}");
            if (result.Ok && _engine.TryEvaluateValue(literal, accessor.Type, out var value, out _) && GodotObject.IsInstanceValid(o))
                try { accessor.SetValue(o, value); }
                catch (Exception) { }
            Say("@endplain");
            return result.Diagnostics.Any(d => d.Code == "internal-error") ? string.Join("; ", result.Diagnostics.Select(d => d.Message)) : null;
        }
#endif

        /// <summary>The value as an RQL literal; null = it has none.</summary>
        string? Literal(object? value, Type type, QueryResult shown)
        {
            switch (value)
            {
                case null: return type.IsValueType ? null : "null";
                case GodotObject o: return "ref(" + JsonSerializer.Serialize(_engine.RefOf(o)) + ")";
            }
            var json = shown.HasValue ? shown.Value : _engine.Types.Info(value.GetType()).Kind == TypeKind.List ? new JsonArray(shown.Items!.Select(i => i?.DeepClone()).ToArray()) : shown.Items?.FirstOrDefault();
            var text = json?.ToJsonString() ?? "null";
            return text.Contains("$ref", StringComparison.Ordinal) || text.Contains('…') ? null : text;
        }

        string? Default(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(string) || type == typeof(StringName) || type == typeof(NodePath)) return "\"\"";
            if (!type.IsValueType) return type.IsArray || typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? "[]" : "null";
            if (type == typeof(Variant)) return "0";
            var shown = _engine.Present(Activator.CreateInstance(type), expand: 0);
            return (shown.HasValue ? shown.Value : shown.Items?.FirstOrDefault())?.ToJsonString();
        }

        // ------------------------------------------------------------ whole values

        // Shown before anything else reads it, so a getter that makes its value on demand, or changes another one, is found.
        void Shown(GodotObject o, string name)
        {
            Dictionary<string, string>? before = null;
            Op($"state {name}", () => { before = State(o); return null; });
            Op($"show {name}", () => Show(o));
            if (before != null) Op($"unchanged {name}", () => Difference(before, State(o)));
        }

        string? Show(object instance)
        {
            var result = _engine.Present(instance);
            return result.Ok ? null : AgentFormat.Render(result, OutputFormat.Table);
        }

        /// <summary>What showing an object must not change: its stored properties (an object by its id) and how many children it has.</summary>
        static Dictionary<string, string> State(GodotObject o)
        {
            var state = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var info in o.GetPropertyList())
            {
                if ((info["usage"].AsInt64() & (long)PropertyUsageFlags.Storage) == 0) continue;
                var name = info["name"].AsString();
                // Reading these makes a font's cache, which is the side effect looked for (the cache is in the list of properties).
                if (o is FontFile && name is "font_name" or "style_name" or "font_style" or "font_weight" or "font_stretch") continue;
                state[name] = o.Get(name).ToString();
            }
            if (o is Node node) state["(children)"] = node.GetChildCount(includeInternal: true).ToString();
            if (o is Node3D or CanvasItem or Resource) state["(connections)"] = o.GetIncomingConnections().Count.ToString();
            return state;
        }

        static string? Difference(Dictionary<string, string> before, Dictionary<string, string> after)
        {
            var changed = after.Keys.Union(before.Keys).Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k)).ToList();
            return changed.Count == 0 ? null : "changed by being shown: " + string.Join(", ", changed.Select(k => $"{k} {Cut(before.GetValueOrDefault(k))} -> {Cut(after.GetValueOrDefault(k))}"));
        }

        static string Cut(string? text) => text == null ? "none" : text.Length > 60 ? text[..60] + "…" : text;

        string? Recurse(GodotObject o)
        {
            var result = _engine.Execute($"ref({JsonSerializer.Serialize(_engine.RefOf(o))}) | recurse max-depth=3 | count");
            return result.Ok ? null : AgentFormat.Render(result, OutputFormat.Table);
        }

        string? Describe(Type type)
        {
#if TOOLS
            if (_editor)
            {
                RqlGodotSchema.Render(_engine, type.Name);
                return null;
            }
#endif
            _engine.LiteralShapes(type);
            return null;
        }

        // ------------------------------------------------------------ arguments and results

        static readonly MethodInfo Shapes = typeof(CrashSweep).GetMethod(nameof(ShapesOf), BindingFlags.NonPublic | BindingFlags.Static)!;
        static readonly MethodInfo VariantShapes = typeof(CrashSweep).GetMethod(nameof(VariantShapesOf), BindingFlags.NonPublic | BindingFlags.Static)!;

        /// <summary>One shape: its tools, the text of the argument for a literal of the value, and how to store the result.</summary>
        sealed record Shape(string Name, MethodInfo Take, MethodInfo Give, Func<string, string> Text, Action<object?> Store);

        static Shape Of<S>(string name, Func<string, string> text, Func<object?, S> value) =>
            new(name, ((Func<S, string>)EngineTypeSlot<S>.Take).Method, ((Func<S>)EngineTypeSlot<S>.Give).Method, text, v => EngineTypeSlot<S>.Value = value(v));

        static Shape[] ShapesOf<T>() => new[]
        {
            Of("bare", l => l, v => (T)v!),
            Of("array", l => $"[{l}]", v => new[] { (T)v! }),
            Of("list", l => $"[{l}, {l}]", v => new List<T> { (T)v!, (T)v! }),
            Of("map", l => $"{{a: {l}}}", v => new Dictionary<string, T> { ["a"] = (T)v! }),
            Of("class", l => $"{{Value: {l}}}", v => new EngineTypeBox<T> { Value = (T)v! }),
            Of("struct", l => $"{{First: {l}}}", v => new EngineTypePair<T> { First = (T)v! }),
        };

        static Shape[] VariantShapesOf<[MustBeVariant] T>() => new[]
        {
            Of("Godot array", l => $"[{l}]", v => new global::Godot.Collections.Array<T> { (T)v! }),
            Of("Godot dictionary", l => $"{{a: {l}}}", v => new global::Godot.Collections.Dictionary<string, T> { ["a"] = (T)v! }),
        };

        // The generated name classes (Node.MethodName …) are no values: the bare shape is enough.
        static bool IsName(Type type) => type.Name is "MethodName" or "PropertyName" or "SignalName";

        static bool IsVariant(Type type) => typeof(GodotObject).IsAssignableFrom(type) || type.IsEnum
            || type.Namespace == "Godot" && type.IsValueType || type == typeof(NodePath) || type == typeof(StringName)
            || type == typeof(global::Godot.Collections.Array) || type == typeof(global::Godot.Collections.Dictionary);

        async Task Arguments(Type type, string name, object? instance)
        {
            var literal = "null";
            if (instance != null)
                Op($"literal {name}", () => { literal = Literal(instance, type, _engine.Present(instance, expand: 0)) ?? "{}"; return null; });
            var shapes = (Shape[])Shapes.MakeGenericMethod(type).Invoke(null, null)!;
            if (IsName(type)) shapes = shapes[..1];
            else if (type == typeof(Signal)) { } // a Godot array takes no default Signal: its C# API throws
            else if (type.Assembly != typeof(GodotObject).Assembly) { } // one that drops an editor object frees it on the finalizer thread
            else if (IsVariant(type))
            {
                try { shapes = shapes.Concat((Shape[])VariantShapes.MakeGenericMethod(type).Invoke(null, null)!).ToArray(); }
                catch (TargetInvocationException) { }
            }
            foreach (var shape in shapes)
            {
                McpToolManager tools = null!;
                if (!Op($"tool {shape.Name} {name}", () =>
                    {
                        tools = EngineTypeCases.ToolsOf(_binding, shape.Take, shape.Give);
                        return tools.RunListTool(new RequestListTool()).Result.Value!.Any() ? null : "not listed";
                    })) continue;
                foreach (var argument in new[] { shape.Text(literal), shape.Text("{}"), shape.Text("[1, 2, 3]"), "null", "nonsense }" })
                    await Call($"take {shape.Name} {name} {Short(argument)}", tools, "Take", JsonSerializer.Serialize(argument));
                if (instance == null || instance is GodotObject o && !GodotObject.IsInstanceValid(o)) continue;
                if (!Op($"store {shape.Name} {name}", () => { shape.Store(instance); return null; })) continue;
                await Call($"give {shape.Name} {name}", tools, "Give", null);
                Op($"drop {shape.Name} {name}", () => { EngineTypeTools.Received = null; return null; });
            }
        }

        static string Short(string text) => System.Text.RegularExpressions.Regex.Replace(text.Length > 60 ? text[..60] + "…" : text, "#\\d+", "#n");

        async Task Call(string op, McpToolManager tools, string tool, string? value)
        {
            Task<ResponseData<ResponseCallTool>>? call = null;
            if (!Op(op, () =>
                {
                    var arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(value == null ? "{}" : $"{{\"value\": {value}}}")!;
                    call = tools.RunCallTool(new RequestCallTool(tool, arguments));
                    return null;
                }) || call == null) return;
            try
            {
                var response = (await call).Value!;
                var text = string.Join(" ", response.Content.Select(c => c.Text));
                if (response.Status == ResponseStatus.Error && value != null && !text.Contains("'value'", StringComparison.Ordinal) && text.Length > 0)
                    Say($"@fail {op}: the error does not name the parameter: {text.Replace('\n', ' ').Replace('\r', ' ')}");
                if (response.Status == ResponseStatus.Error && value == null) Say($"@fail {op}: {text.Replace('\n', ' ').Replace('\r', ' ')}");
            }
            catch (Exception ex) { Say($"@fail {op}: threw {ex.GetType().Name}: {ex.Message}"); }
        }
    }
}

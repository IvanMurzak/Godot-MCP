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
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Godot;
using Microsoft.Extensions.Logging.Abstractions;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>One call of a method of <see cref="EngineTypeTools"/>: its raw JSON arguments and what must happen.</summary>
    /// <param name="Expected">The exact value the method receives; null = the call must be refused.</param>
    /// <param name="Error">For a refused call: what the error text contains.</param>
    /// <param name="Live">The case needs a running Godot (a node, a native-backed value).</param>
    /// <param name="KnownIssue">Why the case does not hold today; it is skipped with it.</param>
    public sealed record EngineTypeCase(string Name, string Tool, string Json, Func<object?>? Expected, string[] Error, bool Live, string? KnownIssue);

    /// <summary>
    /// Every way an agent gives a Godot value to a programmer's tool: bare parameters, collections, defaults, mixes, custom
    /// types, and wrong values. Each accepted form is given as RQL text (a JSON string) and, where it is JSON, as raw JSON.
    /// The same cases run in xUnit (engine-free ones), in the headless game (RuntimeHarness: the in-game binding) and in the
    /// headless editor (scripts/smoke_csharp_exec.py: the editor's binding).
    /// </summary>
    public static class EngineTypeCases
    {
        public const string TargetName = "EngineTypeTarget";

        // Texts of McpPlugin's plain conversion and of System.Text.Json: an agent must never see them.
        static readonly string[] ForeignErrors =
        {
            "SerializedMember", "Unable to convert value to parameter", "Original exception", "Reflector", "System.Text.Json",
            "JsonSerializer", "The JSON value", "type mismatch. Expected '",
        };

        // Cases that do not hold today, by the start of their name, with the reason (the test is ignored with it).
        static readonly (string name, string reason)[] KnownIssues =
        {
            ("Vector3 wrong: omitted", "McpPlugin fills an omitted required struct parameter with its default; the binding is not asked (older than 0.44.0)"),
            ("Vector3 wrong: missing member", "RQL leaves the members an object literal does not name at their default (older than 0.44.0)"),
            ("Vector3 wrong: empty object", "RQL leaves the members an object literal does not name at their default (older than 0.44.0)"),
            ("Vector3I wrong: missing member", "RQL leaves the members an object literal does not name at their default (older than 0.44.0)"),
            ("Rect2 wrong: missing member", "RQL leaves the members an object literal does not name at their default (older than 0.44.0)"),
        };

        static string? KnownIssue(string name) => KnownIssues.Where(k => name.StartsWith(k.name, StringComparison.Ordinal)).Select(k => k.reason).FirstOrDefault();

        static readonly List<EngineTypeCase> _all = new List<EngineTypeCase>();

        public static IReadOnlyList<EngineTypeCase> All => _all;

        static EngineTypeCases()
        {
            WithAdapter();
            NativeBacked();
            Collections();
            CustomTypes();
            Wrong();
        }

        // ------------------------------------------------------------ running

        static MethodInfo[] ToolMethods => typeof(EngineTypeTools).GetMethods(BindingFlags.Public | BindingFlags.Static);

        /// <summary>What tools/list tells an agent, as text.</summary>
        internal static string Listed(IEnumerable<ResponseListTool> tools) => string.Join("\n", tools.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t =>
            $"{t.Name}\n  {t.Description?.Replace("\r\n", "\n").Replace("\n", "\n  ")}\n  {Pretty(t.InputSchema)}{(t.OutputSchema is { } output ? "\n  -> " + Pretty(output) : "")}"));

        static string Pretty(JsonElement json) => JsonSerializer.Serialize(json, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        /// <summary>A tool manager with the given methods, each a tool of its own name.</summary>
        internal static McpToolManager ToolsOf(IToolBinding binding, params MethodInfo?[] methods)
        {
            var reflector = new Reflector();
            var tools = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null)) { ToolBinding = binding };
            foreach (var method in methods)
                if (method != null) tools.AddTool(method.Name, RunTool.CreateFromStaticMethod(reflector, null, method.Name, method));
            return tools;
        }

        /// <summary>A tool manager with every method of <see cref="EngineTypeTools"/>, the binding under test installed on it.</summary>
        public static McpToolManager CreateTools(Action<McpToolManager> install)
        {
            var reflector = new Reflector();
            var runners = new ToolRunnerCollection(reflector, null);
            foreach (var method in ToolMethods)
                runners[method.Name] = RunTool.CreateFromStaticMethod(reflector, null, method.Name, method);
            var tools = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, runners);
            install(tools);
            return tools;
        }

        /// <summary>
        /// Run every case that has no known issue, plus the results and late tools; returns what failed. Off the main thread,
        /// as MCP calls arrive, when <paramref name="live"/>.
        /// </summary>
        public static async Task<(int run, int skipped, List<string> failures)> RunAllAsync(Action<McpToolManager> install, bool live)
        {
            // Only the cases whose name holds this, each printed before it runs (to find the one that hangs or crashes).
            var filter = System.Environment.GetEnvironmentVariable("GODOT_MCP_HARNESS_FILTER") is { Length: > 0 } text ? text : null;
            var tools = CreateTools(install);
            var failures = new List<string>();
            int run = 0, skipped = 0;
            async Task Check(string name, Func<Task<string?>> body)
            {
                if (filter != null && !name.Contains(filter, StringComparison.Ordinal)) return;
                run++;
                if (filter != null) Console.Error.WriteLine("[harness] " + name);
                string? failure;
                try { failure = await body(); }
                catch (Exception ex) { failure = "threw " + ex.GetType().Name + ": " + ex.Message; }
                if (failure != null) failures.Add(name + ": " + failure);
            }
            // A known issue that holds is no issue: the list would only hide the next regression.
            async Task Known(string name, Func<Task<string?>> body)
            {
                skipped++;
                if (filter != null && !name.Contains(filter, StringComparison.Ordinal)) return;
                try { if (await body() == null) failures.Add(name + ": a known issue that holds now"); }
                catch (Exception) { }
            }
            foreach (var c in All)
            {
                if (c.Live && !live) { skipped++; continue; }
                if (c.KnownIssue != null) await Known(c.Name, () => FailureAsync(tools, c));
                else await Check(c.Name, () => FailureAsync(tools, c));
            }
            foreach (var name in EngineTypeMatrix.Names(live))
            {
                OnMainThread = live && !IsOffThreadShape(name);
                if (EngineTypeMatrix.KnownIssue(name) != null)
                {
                    await Known("matrix " + name, () => EngineTypeMatrix.FailureAsync(tools.ToolBinding!, name));
                    continue;
                }
                await Check("matrix " + name, () => EngineTypeMatrix.FailureAsync(tools.ToolBinding!, name));
            }
            OnMainThread = live;
            foreach (var name in EngineTypeMatrix.Names(live).Where(EngineTypeMatrix.IsJsonCell))
                await Check("without the binding " + name, () => EngineTypeMatrix.JsonFailureAsync((GodotToolBinding)tools.ToolBinding!, name));
            OnMainThread = false;
            foreach (var c in EngineTypeExotic.All)
            {
                if (c.Live && !live) { skipped++; continue; }
                if (c.KnownIssue != null) await Known("exotic " + c.Name, () => c.Run(tools.ToolBinding!));
                else await Check("exotic " + c.Name, () => c.Run(tools.ToolBinding!));
            }
            await Check("prompt", () => PromptFailureAsync((GodotToolBinding)tools.ToolBinding!));
            await Check("resource", () => ResourceFailureAsync((GodotToolBinding)tools.ToolBinding!));
            if (live) await Check("sweep", async () =>
            {
                var rql = (GodotToolBinding)tools.ToolBinding!;
                return await CrashSweep.SampleAsync(Target!, rql, rql.Host.GetEngine()) is { Count: > 0 } found ? string.Join("; ", found) : null;
            });
            if (live) await Check("references", () => ReferencesFailureAsync(tools));
            await Check("results", () => ResultsFailureAsync(tools));
            await Check("late tools", () => LateToolsFailureAsync(tools));
            OnMainThread = false;
            return (run, skipped, failures);
        }

        static bool IsOffThreadShape(string cell) => cell.EndsWith(": T", StringComparison.Ordinal) || cell.EndsWith(": in a class", StringComparison.Ordinal);

#if TOOLS
        /// <summary>
        /// <see cref="RunAllAsync"/> with the editor's binding, the live cases on a node of the edited scene; called in a headless
        /// editor by scripts/smoke_csharp_exec.py. "failures=0 ..." when every case holds.
        /// </summary>
        public static async Task<string> RunInEditorAsync()
        {
            var target = new Node3D { Name = TargetName };
            EditorInterface.Singleton.GetEditedSceneRoot().AddChild(target);
            Target = target;
            EngineTypeMatrix.CreateObjects(target);
            try
            {
                var (run, skipped, failures) = await RunAllAsync(
                    tools => Editor.Rql.ToolFormat.GodotToolBinding.Instance.Install(tools, Editor.Rql.ToolFormat.GodotToolBinding.Instance.Escaping), live: true);
                return $"failures={failures.Count} run={run} skipped={skipped}\n{EngineTypeMatrix.Coverage(live: true)}\n" + string.Join("\n", failures);
            }
            finally
            {
                Target = null;
                EngineTypeMatrix.DestroyObjects();
                target.QueueFree();
            }
        }
#endif

        /// <summary>What is wrong with the outcome of <paramref name="c"/>; null = it holds.</summary>
        public static async Task<string?> FailureAsync(McpToolManager tools, EngineTypeCase c)
        {
            var (status, text) = await CallAsync(tools, c.Tool, c.Json);
            var received = EngineTypeTools.Received;
            if (c.Expected != null)
            {
                if (status != ResponseStatus.Success) return $"{c.Json} refused: {text}";
                var expected = c.Expected();
                return Same(expected, received) ? null : $"{c.Json}: expected {Show(expected)}, the method received {Show(received)}";
            }
            if (status != ResponseStatus.Error) return $"{c.Json} accepted as {Show(received)}";
            return RefusalFailure(text, c.Error) is { } unclear ? $"{c.Json}: {unclear}" : null;
        }

        /// <summary>What is wrong with the text of a refusal; null = it holds every part and speaks of RQL types only.</summary>
        internal static string? RefusalFailure(string text, params string[] parts)
        {
            if (!ReferenceEquals(EngineTypeTools.Received, EngineTypeTools.NotCalled)) return "the method ran with " + Show(EngineTypeTools.Received);
            if (ForeignErrors.FirstOrDefault(f => text.Contains(f, StringComparison.Ordinal)) is { } foreign) return $"foreign error text '{foreign}': {text}";
            return parts.FirstOrDefault(e => !text.Contains(e, StringComparison.Ordinal)) is { } missing ? $"the error does not name {missing}: {text}" : null;
        }

        /// <summary>Returned values (sync and async) reach the agent as RQL text.</summary>
        public static async Task<string?> ResultsFailureAsync(McpToolManager tools)
        {
            foreach (var expected in new[]
            {
                new[] { nameof(EngineTypeTools.GiveVector3), "{}", "(1, 2.5, -3)" },
                new[] { nameof(EngineTypeTools.GiveList), "{}", "(1, 2, 3)", "(4, 5, 6)" },
                new[] { nameof(EngineTypeTools.GiveRect2), "{}", "(1, 2, 3, 4)" },
                new[] { nameof(EngineTypeTools.GiveHolder), "{}", "(1, 2, 3)", "(4, 5, 6)" },
                new[] { nameof(EngineTypeTools.GiveVector3Async), "{\"value\": [1, 2, 3]}", "(2, 4, 6)" },
                new[] { nameof(EngineTypeTools.GiveListAsync), "{\"value\": [[1, 2, 3], [4, 5, 6]]}", "(4, 5, 6)", "(1, 2, 3)" },
            })
            {
                var (status, text) = await CallAsync(tools, expected[0], expected[1]);
                if (status != ResponseStatus.Success || expected.Skip(2).Any(e => !text.Contains(e, StringComparison.Ordinal)))
                    return $"{expected[0]}: {status}: {text}";
            }
            return null;
        }

        /// <summary>A prompt's arguments (text, as MCP sends them) of Godot types, the refused ones, and its result.</summary>
        public static async Task<string?> PromptFailureAsync(GodotToolBinding rql)
        {
            var reflector = rql.Host.CreateReflector();
            foreach (var (tool, text, expected) in new (string, string, object)[]
            {
                ("TakeVector3", "(1, 2, 3)", new Vector3(1, 2, 3)),
                ("TakeVector3", "[1, 2, 3]", new Vector3(1, 2, 3)),
                ("TakeColor", "#ff0000", new Color(1, 0, 0)),
                ("TakeList", "[[1, 2, 3], [4, 5, 6]]", new List<Vector3> { new(1, 2, 3), new(4, 5, 6) }),
                ("TakeHolder", "{\"Position\": \"(1, 2, 3)\", \"Velocity\": [4, 5, 6]}", new EngineTypeHolder { Position = new Vector3(1, 2, 3), Velocity = new Vector3(4, 5, 6) }),
            })
            {
                var prompt = new RunPrompt(reflector, tool, null, ToolMethods.Single(m => m.Name == tool));
                EngineTypeTools.Received = EngineTypeTools.NotCalled;
                var response = await Task.Run(() => prompt.Run("1", new Dictionary<string, JsonElement> { ["value"] = JsonSerializer.SerializeToElement(text) }));
                if (response.Status != ResponseStatus.Success || !Same(expected, EngineTypeTools.Received)) return $"{tool} {text}: {response.Status}: {string.Join("|", response.Messages.Select(m => m.Content.Text))} ({Show(EngineTypeTools.Received)})";
            }
            foreach (var (tool, text) in new[] { ("TakeVector3", "{\"foo\": 1}"), ("TakeVector3", "up"), ("TakeColor", "reddish"), ("TakeHolder", "{\"Position\": \"up\"}") })
            {
                var prompt = new RunPrompt(reflector, tool, null, ToolMethods.Single(m => m.Name == tool));
                EngineTypeTools.Received = EngineTypeTools.NotCalled;
                string answer;
                try
                {
                    var response = await Task.Run(() => prompt.Run("1", new Dictionary<string, JsonElement> { ["value"] = JsonSerializer.SerializeToElement(text) }));
                    answer = $"{response.Status} {response.Description}: {string.Join("|", response.Messages.Select(m => m.Content.Text))}";
                }
                catch (Exception ex) { answer = ex.Message; } // the prompt manager's answer is its text
                if (!ReferenceEquals(EngineTypeTools.Received, EngineTypeTools.NotCalled) || !answer.Contains("value", StringComparison.Ordinal)) return $"{tool} {text} is not refused: {answer} ({Show(EngineTypeTools.Received)})";
            }
            var give = new RunPrompt(reflector, "GiveVector3", null, ToolMethods.Single(m => m.Name == "GiveVector3"));
            var given = await Task.Run(() => give.Run("1", new Dictionary<string, JsonElement>()));
            return given.Messages.Single().Content.Text == "(1, 2.5, -3)" ? null : "result: " + given.Messages.Single().Content.Text;
        }

        public static class Resources
        {
            public static ResponseResourceContent[] At(Vector3 value, Color? tint = null) => new[] { ResponseResourceContent.CreateText("game://at", $"({value.X}, {value.Y}, {value.Z}) {tint?.ToHtml()}") };
            public static ResponseListResource[] List() => Array.Empty<ResponseListResource>();
        }

        /// <summary>A resource's URI parameters of Godot types.</summary>
        public static async Task<string?> ResourceFailureAsync(GodotToolBinding rql)
        {
            var reflector = rql.Host.CreateReflector();
            MethodInfo Method(string name) => typeof(Resources).GetMethod(name)!;
            var resources = new McpResourceManager(NullLogger<McpResourceManager>.Instance, reflector, new ResourceRunnerCollection(reflector, NullLogger.Instance)
            {
                ["at"] = new RunResource("game://at/{value}/{tint}", "at", RunResourceContent.CreateFromStaticMethod(reflector, NullLogger.Instance, Method(nameof(Resources.At))),
                    RunResourceList.CreateFromStaticMethod(reflector, NullLogger.Instance, Method(nameof(Resources.List)))),
            });
            foreach (var (uri, expected) in new[] { ("game://at/(1, 2, 3)/#ff0000", "(1, 2, 3) ff0000ff"), ("game://at/[1, 2, 3]/[0, 0, 1]", "(1, 2, 3) 0000ffff") })
            {
                var response = await Task.Run(() => resources.RunResourceContent(new RequestResourceContent(uri)));
                var text = response.Value == null ? response.Message : string.Join("|", response.Value.Select(c => c.Text));
                if (text != expected) return $"{uri}: {response.Status}: {text}";
            }
            foreach (var (uri, parameter) in new[] { ("game://at/up/[0, 0, 1]", "'value'"), ("game://at/[1, 2, 3]/reddish", "'tint'") })
            {
                try { return $"{uri} is not refused: " + (await Task.Run(() => resources.RunResourceContent(new RequestResourceContent(uri)))).Value?.FirstOrDefault()?.Text; }
                catch (ArgumentException ex) { if (!ex.Message.Contains(parameter, StringComparison.Ordinal)) return $"{uri}: {ex.Message}"; } // the server answers with its text
            }
            return null;
        }

        /// <summary>Every form of a NodeRef / ResourceRef argument gives the id of a live object of the right kind (or a path), or is refused.</summary>
        public static async Task<string?> ReferencesFailureAsync(McpToolManager tools)
        {
            var resource = new StandardMaterial3D();
            ulong node = Target!.GetInstanceId(), material = resource.GetInstanceId();
            var wrong = new List<string>();
            async Task Takes(string tool, string json, string expected)
            {
                var (status, text) = await CallAsync(tools, tool, Value(json));
                if (status != ResponseStatus.Success || !Equals(expected, EngineTypeTools.Received)) wrong.Add($"{tool} {json}: {status}: {text}");
            }
            async Task Refuses(string tool, string json, string error)
            {
                var (status, text) = await CallAsync(tools, tool, Value(json));
                if (status != ResponseStatus.Error || !text.Contains(error, StringComparison.Ordinal) || ForeignErrors.Any(f => text.Contains(f, StringComparison.Ordinal))) wrong.Add($"{tool} {json}: {status}: {text}");
            }
            foreach (var (tool, type, id, other, otherId) in new[] { ("TakeNodeRef", "Node3D", node, "StandardMaterial3D", material), ("TakeResourceRef", "StandardMaterial3D", material, "Node3D", node) })
            {
                foreach (var json in new[] { Text($"ref(\"{type}#{id}\")"), Text($"{type}#{id}"), Text($"\"{id}\""), $"{{\"instanceId\": \"{id}\"}}" })
                    await Takes(tool, json, "id:" + id);
                foreach (var json in new[] { Text($"ref(\"{other}#{otherId}\")"), Text($"{other}#{otherId}"), $"{{\"instanceId\": \"{otherId}\"}}" })
                    await Refuses(tool, json, $"is a {other}, not a {tool[4..^3]}");
                await Refuses(tool, Text($"ref(\"{type}#1\")"), "does not resolve");
                await Refuses(tool, "1", "no live object");
                await Refuses(tool, "{\"instanceId\": 1}", "no live object");
                await Refuses(tool, "-5", "is not an instance id");
                await Refuses(tool, "{}", "give ");
                await Refuses(tool, "{\"foo\": 1}", "'foo'");
            }
            await Takes("TakeNodeRef", node.ToString(), "id:" + node);
            await Takes("TakeNodeRef", $"{{\"instanceId\": {node}}}", "id:" + node);
            await Takes("TakeNodeRef", Text($"godot.find(\"{TargetName}\")"), "id:" + node);
            await Takes("TakeNodeRef", Text("Level/Player"), "path:Level/Player");
            await Takes("TakeNodeRef", "{\"path\": \"Level/Player\"}", "path:Level/Player");
            await Takes("TakeNodeRef", Text("12-3"), "path:12-3"); // names, no ids 9 and 2
            await Takes("TakeNodeRef", Text("2/1"), "path:2/1");
            await Refuses("TakeResourceRef", Text("12-3"), "12-3");
            await Refuses("TakeNodeRef", Text("res://a.tres"), "is a file path");
            await Takes("TakeResourceRef", Text("res://a.tres"), "path:res://a.tres");
            await Takes("TakeResourceRef", "{\"resourcePath\": \"res://a.tres\", \"instanceId\": 0}", "path:res://a.tres");
            await Takes("TakeResourceRef", material.ToString(), "id:" + material);
            await Takes("TakeResourceRef", $"{{\"instanceId\": {material}}}", "id:" + material);
            // A float has not the digits of a resource's id: never another object.
            await Refuses("TakeResourceRef", "9.223372036854776e18", "too large");
            await Refuses("TakeResourceRef", Text("Level/Player"), "is not a resource");
            await Takes("TakeResourceRef", "{\"resourcePath\": \"materials/wood.tres\"}", "path:materials/wood.tres");
            await Takes("TakeResourceRef", $"{{\"resourcePath\": \"\", \"instanceId\": \"{material}\"}}", "id:" + material);
            await Takes("TakeNodeRef", $"{{\"$ref\": \"Node3D#{node}\", \"name\": \"{TargetName}\"}}", "id:" + node);
            await Takes("TakeNodeRef", Text("Enemy#2"), "path:Enemy#2"); // a node name, unless an object has that id
            await Refuses("TakeNodeRef", "{\"instanceId\": true, \"path\": \"Level/Player\"}", "instance id");
            GC.KeepAlive(resource);
            return wrong.Count == 0 ? null : string.Join("; ", wrong);
        }

        /// <summary>Tools added after the binding was installed (static, on a live object, on an instance made per call) are bound.</summary>
        public static async Task<string?> LateToolsFailureAsync(McpToolManager tools)
        {
            var reflector = new Reflector();
            var method = typeof(EngineTypeInstanceTools).GetMethod(nameof(EngineTypeInstanceTools.Move))!;
            var take = typeof(EngineTypeTools).GetMethod(nameof(EngineTypeTools.TakeVector3))!;
            var live = new EngineTypeInstanceTools { Offset = new Vector3(10, 0, 0) };
            foreach (var (tool, runner, expected) in new (string, RunTool, Vector3)[]
            {
                ("late-static", RunTool.CreateFromStaticMethod(reflector, null, "late-static", take), new Vector3(1, 2, 3)),
                ("late-instance", RunTool.CreateFromInstanceMethod(reflector, null, "late-instance", live, method), new Vector3(11, 2, 3)),
                ("late-class", RunTool.CreateFromClassMethod(reflector, null, "late-class", typeof(EngineTypeInstanceTools), method), new Vector3(1, 2, 3)),
            })
            {
                if (!tools.AddTool(tool, runner)) return tool + " was not added";
                foreach (var form in new[] { "[1, 2, 3]", "\"(1, 2, 3)\"", "{\"X\": 1, \"Y\": 2, \"Z\": 3}" })
                {
                    var (status, text) = await CallAsync(tools, tool, Value(form));
                    if (status != ResponseStatus.Success || !Same(expected, EngineTypeTools.Received)) return $"{tool} {form}: {status}: {text} ({Show(EngineTypeTools.Received)})";
                }
            }
            return null;
        }

        /// <summary>Gets every call and its answer (<c>Goldens</c>).</summary>
        internal static Action<string>? Observe;

        /// <summary>Make the calls on the calling thread.</summary>
        internal static bool OnMainThread;

        internal static async Task<(ResponseStatus status, string text)> CallAsync(McpToolManager tools, string tool, string json)
        {
            EngineTypeTools.Received = EngineTypeTools.NotCalled;
            var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
            // Off the main thread like an MCP call: the binding marshals its engine work onto the main thread (a frame per call).
            // The matrix has thousands of calls: most of it stays on the main thread, where the binding works in place.
            var call = OnMainThread ? tools.RunCallTool(new RequestCallTool(tool, args)) : Task.Run(() => tools.RunCallTool(new RequestCallTool(tool, args)));
            if (await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(30))) != call) return (ResponseStatus.Error, "did not finish within 30 s");
            var response = (await call).Value!;
            var text = string.Join("\n", response.Content.Select(c => c.Text));
            Observe?.Invoke($"{tool} {json} -> {response.Status}: {text}");
            return (response.Status, text);
        }

        // Exact equality, member by member for the suite's classes and collections (Equals is exact, unlike IsEqualApprox).
        internal static bool Same(object? a, object? b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is GodotObject || a is string) return a.Equals(b);
            if (a is Variant v && b is Variant w) return v.VariantType == w.VariantType && Same(v.Obj, w.Obj);
            if (a is NodePath or StringName or global::Godot.Collections.Array or global::Godot.Collections.Dictionary) return a.GetType() == b.GetType() && a.ToString() == b.ToString();
            if (a is IDictionary m && b is IDictionary n)
                return m.Count == n.Count && m.Keys.Cast<object>().All(k => n.Contains(k) && Same(m[k], n[k]));
            if (a is System.Runtime.CompilerServices.ITuple s && b is System.Runtime.CompilerServices.ITuple t)
                return s.Length == t.Length && Enumerable.Range(0, s.Length).All(i => Same(s[i], t[i]));
            if (a is Array p && b is Array q && (p.Rank != q.Rank || Enumerable.Range(0, p.Rank).Any(i => p.GetLength(i) != q.GetLength(i)))) return false;
            if (a is IEnumerable x && b is IEnumerable y)
            {
                var left = x.Cast<object?>().ToList();
                var right = y.Cast<object?>().ToList();
                return left.Count == right.Count && left.Zip(right, Same).All(s => s);
            }
            if (a.GetType() != b.GetType()) return false;
            return IsSuiteType(a) ? Same(Members(a).Select(p => p.value), Members(b).Select(p => p.value)) : a.Equals(b);
        }

        static bool IsSuiteType(object o) => o is not GodotObject && !o.GetType().IsEnum && o.GetType().Namespace == typeof(EngineTypeCases).Namespace;

        static IEnumerable<(string name, object? value)> Members(object o)
        {
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;
            foreach (var f in o.GetType().GetFields(Flags).OrderBy(f => f.Name, StringComparer.Ordinal)) yield return (f.Name, f.GetValue(o));
            foreach (var p in o.GetType().GetProperties(Flags).OrderBy(p => p.Name, StringComparer.Ordinal)) yield return (p.Name, p.GetValue(o));
        }

        internal static string Show(object? value)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return s;
                case IDictionary m: return "{" + string.Join(", ", m.Keys.Cast<object>().Select(k => k + ": " + Show(m[k]))) + "}";
                case IEnumerable list when value is not GodotObject: return "[" + string.Join(", ", list.Cast<object?>().Select(Show)) + "]";
            }
            return IsSuiteType(value)
                ? value.GetType().Name + " {" + string.Join(", ", Members(value).Select(m => m.name + ": " + Show(m.value))) + "}"
                : value.GetType().Name + " " + value;
        }

        // ------------------------------------------------------------ case helpers

        static string Text(string text) => JsonSerializer.Serialize(text);

        // {"value": <json>}
        static string Value(string json) => "{\"value\": " + json + "}";

        static void Takes(string name, string tool, string json, Func<object?> expected, bool live = false) =>
            _all.Add(new EngineTypeCase(name, "Take" + tool, json, expected, Array.Empty<string>(), live, KnownIssue(name)));

        // The form as RQL text (a JSON string) and, when it is JSON, as raw JSON.
        static void Forms(string type, Func<object?> expected, params string[] forms) => Forms(type, expected, false, forms);

        static void Forms(string type, Func<object?> expected, bool live, params string[] forms)
        {
            foreach (var form in forms)
            {
                Takes($"{type} text {form}", type, Value(Text(form)), expected, live);
                if (IsJson(form)) Takes($"{type} json {form}", type, Value(form), expected, live);
            }
        }

        static bool IsJson(string form)
        {
            try { JsonDocument.Parse(form).Dispose(); return true; }
            catch (JsonException) { return false; }
        }

        // A refused value: the error names the parameter and has every part of error.
        static void Refuses(string tool, string what, string json, params string[] error) => RefusesArgs(tool, what, Value(json), error);

        static void RefusesArgs(string tool, string what, string args, params string[] error) =>
            _all.Add(new EngineTypeCase($"{tool} wrong: {what}", "Take" + tool, args, null, error.Prepend("'value'").ToArray(), false, KnownIssue($"{tool} wrong: {what}")));

        // ------------------------------------------------------------ cases

        // Every form of a numeric tuple: a list, the quoted tuple text (bare and as RQL text) and, where given, an object.
        static void Tuple(string type, Func<object?> expected, string numbers, params string[] objects) =>
            Forms(type, expected, new[] { "[" + numbers + "]", "(" + numbers + ")", "\"(" + numbers + ")\"" }.Concat(objects).ToArray());

        static void WithAdapter()
        {
            Tuple("Vector2", () => new Vector2(1, -2.5f), "1, -2.5", "{\"x\": 1, \"y\": -2.5}", "{x: 1, y: -2.5}");
            Tuple("Vector2I", () => new Vector2I(1, -2), "1, -2", "{\"X\": 1, \"Y\": -2}");
            Tuple("Vector3", () => new Vector3(1, -2.5f, 3e-3f), "1, -2.5, 0.003", "{\"x\": 1, \"y\": -2.5, \"z\": 0.003}", "{X: 1, Y: -2.5, Z: 0.003}");
            Tuple("Vector3I", () => new Vector3I(1, -2, 3), "1, -2, 3", "{\"X\": 1, \"Y\": -2, \"Z\": 3}");
            Tuple("Vector4", () => new Vector4(1, -2.5f, 3, 4), "1, -2.5, 3, 4", "{\"X\": 1, \"Y\": -2.5, \"Z\": 3, \"W\": 4}");
            Tuple("Vector4I", () => new Vector4I(1, -2, 3, 4), "1, -2, 3, 4", "{\"X\": 1, \"Y\": -2, \"Z\": 3, \"W\": 4}");
            Tuple("Color", () => new Color(1, 0.5f, 0, 0.25f), "1, 0.5, 0, 0.25", "{\"R\": 1, \"G\": 0.5, \"B\": 0, \"A\": 0.25}");
            Forms("Color", () => new Color(1, 0, 0), "[1, 0, 0]", "#FF0000", "\"#FF0000\"", "\"#FF0000FF\"");
            Forms("Color", () => new Color(1, 0, 0), "{\"R\": 1, \"G\": 0, \"B\": 0}");
            Tuple("Quaternion", () => new Quaternion(0, 0.5f, 0, 0.5f), "0, 0.5, 0, 0.5", "{\"X\": 0, \"Y\": 0.5, \"Z\": 0, \"W\": 0.5}");
            Tuple("Basis", () => new Basis(new Vector3(1, 2, 3), new Vector3(4, 5, 6), new Vector3(7, 8, 9)), "1, 2, 3, 4, 5, 6, 7, 8, 9",
                "{\"X\": [1, 2, 3], \"Y\": [4, 5, 6], \"Z\": [7, 8, 9]}");
            Tuple("Transform2D", () => new Transform2D(new Vector2(1, 2), new Vector2(3, 4), new Vector2(5, 6)), "1, 2, 3, 4, 5, 6",
                "{\"X\": [1, 2], \"Y\": [3, 4], \"Origin\": [5, 6]}");
            Tuple("Transform3D", () => new Transform3D(new Basis(new Vector3(1, 2, 3), new Vector3(4, 5, 6), new Vector3(7, 8, 9)), new Vector3(10, 11, 12)),
                "1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12", "{\"Basis\": [1, 2, 3, 4, 5, 6, 7, 8, 9], \"Origin\": [10, 11, 12]}");
            Tuple("Rect2", () => new Rect2(1, 2, 3, 4), "1, 2, 3, 4", "{\"Position\": [1, 2], \"Size\": [3, 4]}", "{position: {x: 1, y: 2}, size: \"(3, 4)\"}");
            Tuple("Rect2I", () => new Rect2I(1, 2, 3, 4), "1, 2, 3, 4", "{\"Position\": [1, 2], \"Size\": [3, 4]}");
            Tuple("Aabb", () => new Aabb(new Vector3(1, 2, 3), new Vector3(4, 5, 6)), "1, 2, 3, 4, 5, 6", "{\"Position\": [1, 2, 3], \"Size\": [4, 5, 6]}");
            Tuple("Plane", () => new Plane(0, 1, 0, 3), "0, 1, 0, 3", "{\"Normal\": [0, 1, 0], \"D\": 3}");
            Tuple("Projection", () => new Projection(new Vector4(1, 2, 3, 4), new Vector4(5, 6, 7, 8), new Vector4(9, 10, 11, 12), new Vector4(13, 14, 15, 16)),
                "1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16", "{\"X\": [1, 2, 3, 4], \"Y\": [5, 6, 7, 8], \"Z\": [9, 10, 11, 12], \"W\": [13, 14, 15, 16]}");
            Forms("Axis", () => Vector3.Axis.Z, "Z", "\"Z\"", "2");
        }

        static void NativeBacked()
        {
            Forms("StringName", () => "my_name", true, "my_name", "\"my_name\"");
            Forms("NodePath", () => "Level/Player", true, "Level/Player", "\"Level/Player\"");
            Forms("Variant", () => "Int:42", true, "42");
            Forms("Variant", () => "String:hello", true, "\"hello\"");
            Forms("TypedGodotArray", () => new List<Vector3> { new Vector3(1, 2, 3), new Vector3(4, 5, 6) }, true, "[[1, 2, 3], [4, 5, 6]]");
            var find = "{\"target\": " + Text($"godot.find(\"{TargetName}\")");
            Takes("NodeAndVector", "NodeAndVector", find + ", \"value\": [1, 2, 3]}", () => new object[] { Target!, new Vector3(1, 2, 3) }, live: true);
            Takes("NodeAndVector by name", "NodeAndVector", "{\"target\": " + Text(TargetName) + ", \"value\": {\"X\": 1, \"Y\": 2, \"Z\": 3}}", () => new object[] { Target!, new Vector3(1, 2, 3) }, live: true);
            Takes("Node3DAndVector", "Node3DAndVector", find + ", \"value\": \"(1, 2, 3)\"}", () => new object[] { Target!, new Vector3(1, 2, 3) }, live: true);
        }

        /// <summary>The live node the node cases name (<see cref="TargetName"/>), set by whoever runs them.</summary>
        public static Node3D? Target;

        static void Collections()
        {
            Vector3 a = new Vector3(1, 2, 3), b = new Vector3(4, 5, 6);
            Forms("Nullable", () => a, "[1, 2, 3]", "{\"x\": 1, \"y\": 2, \"z\": 3}", "\"(1, 2, 3)\"");
            Takes("Nullable json null", "Nullable", Value("null"), () => null);
            Takes("Nullable text null", "Nullable", Value(Text("null")), () => null);
            Takes("Nullable omitted", "Nullable", "{}", () => null);
            Takes("NullableDefault omitted", "NullableDefault", "{}", () => null);
            foreach (var list in new[] { "Array", "List", "ReadOnlyList", "Enumerable", "Params" })
            {
                Forms(list, () => new[] { a, b }, "[[1, 2, 3], [4, 5, 6]]", "[{\"x\": 1, \"y\": 2, \"z\": 3}, {\"x\": 4, \"y\": 5, \"z\": 6}]", "[\"(1, 2, 3)\", \"(4, 5, 6)\"]");
                Takes(list + " json empty", list, Value("[]"), () => Array.Empty<Vector3>());
            }
            Forms("Map", () => new Dictionary<string, Vector3> { ["start"] = a, ["the end"] = b }, "{\"start\": [1, 2, 3], \"the end\": {\"x\": 4, \"y\": 5, \"z\": 6}}");
            Forms("EnumMap", () => new Dictionary<EngineTypeMode, Vector3> { [EngineTypeMode.Run] = a }, "{\"Run\": [1, 2, 3]}", "{Run: [1, 2, 3]}");
            Forms("Nested", () => new List<Vector3[]> { new[] { a }, new[] { a, b } }, "[[[1, 2, 3]], [[1, 2, 3], [4, 5, 6]]]");
            Forms("RectArray", () => new[] { new Rect2(1, 2, 3, 4) }, "[[1, 2, 3, 4]]", "[{\"Position\": [1, 2], \"Size\": [3, 4]}]");
            Takes("Default omitted", "Default", "{}", () => Vector3.Zero);
            Takes("Default null", "Default", "{\"value\": null}", () => Vector3.Zero); // null for an optional argument is the default
            Takes("Default given", "Default", Value("[1, 2, 3]"), () => a);
            Takes("Mixed all", "Mixed", "{\"name\": \"Crate\", \"at\": [1, 2, 3], \"count\": 4, \"tint\": \"#FF0000\", \"loud\": true, \"scale\": 0.5, \"rotation\": [0, 1, 0, 0]}",
                () => new object?[] { "Crate", a, 4, new Color(1, 0, 0), true, 0.5f, new Quaternion(0, 1, 0, 0) });
            Takes("Mixed defaults omitted", "Mixed", "{\"name\": \"[1, 2, 3]\", \"at\": \"[1, 2, 3]\", \"count\": \"4\", \"tint\": [1, 0, 0], \"loud\": \"true\"}",
                () => new object?[] { "[1, 2, 3]", a, 4, new Color(1, 0, 0), true, 2f, null });
            Takes("Mixed argument names in another case", "Mixed", "{\"Name\": \"Crate\", \"AT\": [1, 2, 3], \"Count\": 4, \"Tint\": [1, 0, 0], \"Loud\": false}",
                () => new object?[] { "Crate", a, 4, new Color(1, 0, 0), false, 2f, null });
            Takes("EnumAndVector name", "EnumAndVector", "{\"mode\": \"Run\", \"value\": [1, 2, 3]}", () => new object[] { EngineTypeMode.Run, a });
            Takes("EnumAndVector number", "EnumAndVector", "{\"mode\": 1, \"value\": {\"x\": 1, \"y\": 2, \"z\": 3}}", () => new object[] { EngineTypeMode.Run, a });
        }

        static void CustomTypes()
        {
            Vector3 a = new Vector3(1, 2, 3), b = new Vector3(4, 5, 6);
            Forms("Holder", () => new EngineTypeHolder { Position = a, Tint = new Color(1, 0, 0), Pivot = b, Path = new[] { a, b }, Velocity = b },
                "{\"Position\": [1, 2, 3], \"Tint\": \"#FF0000\", \"Pivot\": [4, 5, 6], \"Path\": [[1, 2, 3], [4, 5, 6]], \"Velocity\": {\"x\": 4, \"y\": 5, \"z\": 6}}",
                "{position: \"(1, 2, 3)\", tint: [1, 0, 0], pivot: {x: 4, y: 5, z: 6}, path: [[1, 2, 3], \"(4, 5, 6)\"], velocity: [4, 5, 6]}");
            Forms("Holder", () => new EngineTypeHolder { Position = a }, "{\"Position\": [1, 2, 3]}", "{\"Position\": [1, 2, 3], \"Pivot\": null, \"Path\": null}");
            const string Leaf = "{\"Leaf\": {\"At\": [1, 2, 3], \"Area\": [1, 2, 3, 4]}}";
            EngineTypeInner Inner() => new EngineTypeInner { Leaf = new EngineTypeLeaf { At = a, Area = new Rect2(1, 2, 3, 4) } };
            Forms("Outer", () => new EngineTypeOuter { Name = "n", Inner = Inner(), Items = new List<EngineTypeInner> { Inner() }, ByName = new Dictionary<string, EngineTypeInner> { ["k"] = Inner() } },
                "{\"Name\": \"n\", \"Inner\": " + Leaf + ", \"Items\": [" + Leaf + "], \"ByName\": {\"k\": " + Leaf + "}}");
            Forms("Derived", () => new EngineTypeDerived { Position = a, Velocity = b, Cell = new Vector2I(7, 8) },
                "{\"Position\": [1, 2, 3], \"Velocity\": [4, 5, 6], \"Cell\": [7, 8]}");
            Forms("Holder", () => new EngineTypeDerived { Position = a, Cell = new Vector2I(7, 8) },
                "{\"$type\": \"EngineTypeDerived\", \"Position\": [1, 2, 3], \"Cell\": [7, 8]}");
            Forms("Box", () => a, "{\"Value\": [1, 2, 3]}", "{value: \"(1, 2, 3)\"}");
            Forms("BoxOfList", () => new[] { a, b }, "{\"Value\": [[1, 2, 3], [4, 5, 6]]}");
            Forms("Pair", () => new object[] { a, b }, "{\"First\": [1, 2, 3], \"Second\": {\"x\": 4, \"y\": 5, \"z\": 6}}");
            Forms("Record", () => new object[] { a, new Quaternion(0, 1, 0, 0) }, "{\"Position\": [1, 2, 3], \"Rotation\": [0, 1, 0, 0]}");
            Forms("PositionalRecord", () => new object[] { a, new Color(1, 0, 0) }, "{\"Position\": {\"X\": 1, \"Y\": 2, \"Z\": 3}, \"Tint\": {\"R\": 1, \"G\": 0, \"B\": 0, \"A\": 1}}");
            Forms("CtorOnly", () => a, "{\"Position\": {\"X\": 1, \"Y\": 2, \"Z\": 3}}");
            Forms("ReadonlyStruct", () => a, "{\"Position\": {\"X\": 1, \"Y\": 2, \"Z\": 3}}");
            Forms("SeveralConstructors", () => a, "{\"position\": [1, 2, 3]}", "{position: \"(1, 2, 3)\"}");
            Forms("SeveralConstructors", () => "n3", "{\"name\": \"n\"}");
            Forms("SeveralConstructors", () => "n5", "{\"name\": \"n\", \"count\": 5}");
            Forms("ReadonlyMember", () => new object[] { "n", new Vector3(7, 8, 9) }, "{\"Name\": \"n\"}");
            Forms("Span", () => new object[] { 1f, 2f, a }, "{\"Min\": 1, \"Max\": 2, \"At\": [1, 2, 3]}", "{min: 1, max: 2, at: \"(1, 2, 3)\"}");
            Forms("OwnVector3", () => new object[] { 1d, 2d, 3d }, "{\"x\": 1, \"y\": 2, \"z\": 3}", "{x: 1, y: 2, z: 3}");
            Takes("BothVector3", "BothVector3", "{\"engine\": [1, 2, 3], \"own\": {\"x\": 4, \"y\": 5, \"z\": 6}}", () => new object[] { a, 4d, 5d, 6d });
            Forms("NumericsVector3", () => new System.Numerics.Vector3(1, 2, 3), "{\"X\": 1, \"Y\": 2, \"Z\": 3}", "{X: 1, Y: 2, Z: 3}");
        }

        static void Wrong()
        {
            Refuses("Vector3", "two components in a list", "[1, 2]", "Vector3");
            Refuses("Vector3", "four components in a list", "[1, 2, 3, 4]", "Vector3");
            Refuses("Vector3", "empty list", "[]", "Vector3");
            Refuses("Vector3", "two components in a text", Text("(1, 2)"), "Vector3");
            Refuses("Vector3", "missing member in an object", "{\"x\": 1, \"y\": 2}", "Vector3");
            Refuses("Vector3", "empty object", "{}", "Vector3");
            Refuses("Vector3", "unknown member", "{\"x\": 1, \"y\": 2, \"z\": 3, \"w\": 4}", "'w'");
            Refuses("Vector3", "text", Text("up"), "Vector3");
            Refuses("Vector3", "garbage text", Text("][ not a vector"), "Vector3");
            Refuses("Vector3", "empty text", Text(""), "Vector3");
            Refuses("Vector3", "text components", "[\"a\", \"b\", \"c\"]", "Vector3");
            Refuses("Vector3", "null component", "[1, null, 3]", "Vector3");
            Refuses("Vector3", "text member", "{\"x\": \"a\", \"y\": 2, \"z\": 3}", "'X'");
            Refuses("Vector3", "number", "5", "Vector3");
            Refuses("Vector3", "bool", "true", "Vector3");
            Refuses("Vector3", "null", "null", "Vector3");
            Refuses("Vector3", "null text", Text("null"), "Vector3");
            RefusesArgs("Vector3", "omitted", "{}");
            Refuses("Vector3I", "fraction", "[1.5, 2, 3]", "Vector3I");
            Refuses("Vector3I", "missing member in an object", "{\"X\": 1, \"Y\": 2}", "Vector3I");
            Refuses("Color", "name that is no color", Text("reddish"), "Color");
            Refuses("Color", "bad hex", Text("#GG0000"), "Color");
            Refuses("Quaternion", "three components", "[0, 90, 0]", "Quaternion");
            Refuses("Rect2", "unknown member", "{\"Position\": [1, 2], \"depth\": 2}", "'depth'");
            Refuses("Rect2", "three components", "[1, 2, 3]", "Rect2");
            Refuses("Rect2", "missing member in an object", "{\"Position\": [1, 2]}", "Rect2");
            Refuses("Rect2", "null", "null", "Rect2");
            Refuses("Rid", "a number (no literal makes one)", "5", "RID");
            Refuses("Transform3D", "three components", "[1, 2, 3]", "Transform3D");
            Refuses("Array", "short element", "[[1, 2, 3], [4, 5]]", "[1]");
            Refuses("Array", "null element", "[[1, 2, 3], null]", "[1]");
            Refuses("List", "one object instead of a list", "{\"x\": 1, \"y\": 2, \"z\": 3}");
            Refuses("Map", "short value", "{\"start\": [1, 2]}", "start");
            Refuses("Holder", "short member", "{\"Position\": [1, 2]}", "Position");
            Refuses("Holder", "null member", "{\"Position\": null}", "Position");
            Refuses("Holder", "unknown member", "{\"Positon\": [1, 2, 3]}", "Positon");
            Refuses("ReadonlyMember", "read-only member", "{\"Fixed\": [1, 2, 3]}", "Fixed", "read-only");
            Refuses("CtorOnly", "unknown key", "{\"Positon\": [1, 2, 3]}", "Positon", "Expected EngineTypeCtorOnly {Position Vector3}");
            Refuses("SeveralConstructors", "keys of two constructors", "{\"position\": [1, 2, 3], \"name\": \"n\"}", "Expected EngineTypeSeveralConstructors {position Vector3} or {name string");
            Refuses("Nullable", "text", Text("up"), "Vector3");
        }
    }
}

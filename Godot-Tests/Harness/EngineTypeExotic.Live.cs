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
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using GameOfTheHarness;
using Godot;
using Rql;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>The cases that need a running Godot.</summary>
    public static partial class EngineTypeExotic
    {
        static Node Freed()
        {
            var node = new Node3D();
            node.Free();
            return node;
        }

        static Variant FreedVariant()
        {
            var node = new Node3D();
            Variant variant = node;
            node.Free();
            return variant;
        }


        static void Live()
        {
            Gives("a freed node", Freed, "null", live: true);
            Gives("a freed node in a list", () => new List<Node> { Freed() }, "1 result\nnull", live: true);
            Gives("a freed node in a class", () => new EngineTypeBox<Node> { Value = Freed() }, "{Value:null}", live: true);
            Gives("a freed node in a map", () => new Dictionary<string, Node> { ["a"] = Freed() }, "{a:null}", live: true);
            Gives<object>("a freed node as an object", Freed, "null", live: true);
            Gives("a freed node", FreedVariant, "null", live: true);
            Gives("a freed node in a Godot array", () => new global::Godot.Collections.Array { FreedVariant() }, "1 result\nnull", live: true);
            Gives("a freed node in a Godot dictionary", () => new global::Godot.Collections.Dictionary { ["a"] = FreedVariant() }, "{a:null}", live: true);
            Gives("a freed node in a class", () => new EngineTypeBox<Variant> { Value = FreedVariant() }, "{Value:null}", live: true);
            Add("Node refuses a freed node's reference", async binding =>
            {
                var (status, text) = await EngineTypeCases.CallAsync(Tools<Node>(binding), "Take", Json($"ref(\"Node3D#{FreedId()}\")"));
                return status == ResponseStatus.Error ? EngineTypeCases.RefusalFailure(text, "'value'", "does not resolve") : "accepted: " + text;
            }, live: true);

            Add("Node2D queued for deletion", async binding =>
            {
                // On the main thread, so within the frame that frees it at its end.
                var node = new Node2D { Name = "EngineTypeQueued" };
                EngineTypeCases.Target!.AddChild(node);
                node.QueueFree();
                EngineTypeSlot<Node2D>.Value = node;
                var tools = Tools<Node2D>(binding);
                var queued = await tools.RunCallTool(new RequestCallTool("Give", new Dictionary<string, System.Text.Json.JsonElement>()));
                var text = string.Join("|", queued.Value!.Content.Select(c => c.Text));
                if (!text.Contains("EngineTypeQueued", StringComparison.Ordinal)) return "queued: " + text;
                var tree = EngineTypeCases.Target!.GetTree();
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                (_, text) = await EngineTypeCases.CallAsync(tools, "Give", "{}");
                return text == "null" ? null : "freed: " + text;
            }, live: true);

            Gives("itself twice", SelfArray, "2 results\n[…,…]\n[…,…]", live: true);
            Gives<Variant>("an array in itself twice", () => SelfArray(), "[…,…]", live: true);
            Gives("a dictionary in itself twice", SelfMap, "{a:…,b:…}", live: true);
            Gives<Variant>("a dictionary in itself twice", () => SelfMap(), "{a:…,b:…}", live: true);
            // Not in itself, but the same one twice on every level, thirty levels deep; and a chain of three thousand.
            Bounded("shared arrays", () => Nested(30, inner => new global::Godot.Collections.Array { inner, inner }));
            Bounded("shared dictionaries", () => Nested(30, inner => new global::Godot.Collections.Dictionary { ["a"] = inner, ["b"] = inner }));
            Bounded("a long chain", () => Nested(3000, inner => new global::Godot.Collections.Array { inner }));
            Add("AnimationPlayer: a paused one keeps its position", async binding =>
            {
                var animation = new Animation { Length = 2 };
                var library = new AnimationLibrary();
                library.AddAnimation("walk", animation);
                var player = new AnimationPlayer();
                EngineTypeCases.Target!.AddChild(player);
                player.AddAnimationLibrary("", library);
                player.Play("walk");
                player.Seek(1.25, update: true);
                player.Pause();
                var position = $"ref(\"AnimationPlayer#{player.GetInstanceId()}\").CurrentAnimationPosition";
                var (status, text) = await EngineTypeCases.CallAsync(Tools<double>(binding), "Take", Json(position));
                var got = EngineTypeTools.Received;
                player.Free();
                // Shown whole, a stopped player would make Godot print an error for these two.
                var implicitly = ((Editor.Rql.ToolFormat.GodotToolBinding)binding).Host.GetEngine().Types.Info(typeof(AnimationPlayer)).Members
                    .Where(m => m.Name.StartsWith("CurrentAnimation", StringComparison.Ordinal) && !m.ExplicitOnly).Select(m => m.Name).ToArray();
                if (implicitly is not ["CurrentAnimation"]) return "read implicitly: " + string.Join(", ", implicitly);
                return status == ResponseStatus.Success && Equals(got, 1.25) ? null : $"{status}: {text} {EngineTypeCases.Show(got)}";
            }, live: true);
            Refuses<Variant>(true, "{variantType: \"Signal\", value: \"ready\"}", "Signal");
            Refuses<Variant>(true, "{variantType: \"Signal\", value: 5}", "Signal");

            Add("Node3D.Quaternion takes no zero quaternion", binding =>
            {
                var engine = ((Editor.Rql.ToolFormat.GodotToolBinding)binding).Host.GetEngine();
                engine.Mutations.Enabled = true; // a game's engine does not write
                var target = EngineTypeCases.Target!;
                var result = engine.Execute($"ref(\"Node3D#{target.GetInstanceId()}\") | set Quaternion = \"(0, 0, 0, 0)\"", null, new QueryOptions { AllowMutation = true });
                var text = string.Join("; ", result.Diagnostics.Select(d => d.Message));
                return Task.FromResult(!result.Ok && text.Contains("length 0 is no rotation", StringComparison.Ordinal) && target.Quaternion == Quaternion.Identity ? null : $"{result.Ok} {text} {target.Quaternion}");
            }, live: true);
            Gives("typed", () => new global::Godot.Collections.Dictionary<string, Vector3> { ["a"] = new(1, 2, 3) }, "{a:\"(1, 2, 3)\"}", live: true);
            Gives("values", () => new global::Godot.Collections.Dictionary { ["a"] = 1, [2] = new Vector2(1, 2) }, "{a:1,\"2\":\"(1, 2)\"}", live: true);

            Takes<Variant>("null", v => v.VariantType, Variant.Type.Nil, live: true);
            Takes<Variant>("{variantType: \"Nil\"}", v => v.VariantType, Variant.Type.Nil, live: true);
            Refuses<Variant>(true, "{variantType: \"Vector3\", value: [1, 2]}", "Vector3");
            Refuses<Variant>(true, "{variantType: \"Vektor3\", value: [1, 2, 3]}", "Vektor3");
            Refuses<Variant>(true, "{variantType: \"Rid\", value: 5}", "RID");
            Takes<Variant>("{variantType: \"Callable\", other: 1}", v => v.VariantType, Variant.Type.Dictionary, live: true);
            Add("Variant takes a $ref", async binding =>
            {
                // The form results have, and what main took: the object itself, also in a list; a stale one is refused.
                var target = EngineTypeCases.Target!;
                var reference = "{\"$ref\": \"Node3D#" + target.GetInstanceId() + "\", \"name\": \"" + target.Name + "\"}";
                var wrong = new List<string>();
                async Task Takes<T>(string json, Func<T, bool> holds)
                {
                    var (status, answer) = await EngineTypeCases.CallAsync(Tools<T>(binding), "Take", "{\"value\": " + json + "}");
                    if (status != ResponseStatus.Success || !holds((T)EngineTypeTools.Received!)) wrong.Add($"{json}: {status} {answer} {EngineTypeCases.Show(EngineTypeTools.Received)}");
                }
                await Takes<Variant>(reference, v => v.VariantType == Variant.Type.Object && v.AsGodotObject() == target);
                await Takes<Variant?>(reference, v => v is { VariantType: Variant.Type.Object } o && o.AsGodotObject() == target);
                await Takes<List<Variant>>("[" + reference + "]", v => v is [{ VariantType: Variant.Type.Object }] && v[0].AsGodotObject() == target);
                await Takes<Variant>("{\"a\": 1}", v => v.VariantType == Variant.Type.Dictionary);
                var (refused, why) = await EngineTypeCases.CallAsync(Tools<Variant>(binding), "Take", "{\"value\": {\"$ref\": \"Node3D#1\"}}");
                if (refused != ResponseStatus.Error || !why.Contains("does not resolve", StringComparison.Ordinal)) wrong.Add("stale: " + refused + " " + why);
                return wrong.Count == 0 ? null : string.Join("; ", wrong);
            }, live: true);
            // Text in brackets is the text unless it is a literal of a Variant.
            foreach (var text in new[] { "[not found]", "[Level-1]", "[a/b]", "[a.b]", "[x == 1]", "[Issue#12]", "{name: Sword-2}" })
                Takes<Variant>(text, v => v.VariantType == Variant.Type.String ? v.AsString() : v.VariantType.ToString(), text, live: true);
            Takes<Variant?>("null", v => v.HasValue, false, live: true);
            Add("Variant in JSON", binding =>
            {
                // Prompts, resources, a tool without the binding: nothing both ways, values as RQL has them, a refused literal is no text.
                var options = ((Editor.Rql.ToolFormat.GodotToolBinding)binding).Host.CreateReflector().JsonSerializerOptions;
                Variant Read(string json) => System.Text.Json.JsonSerializer.Deserialize<Variant>(json, options);
                var written = System.Text.Json.JsonSerializer.SerializeToNode(new Variant[] { default, 5, new Vector3(1, 2, 3), "[1" }, options)!.ToJsonString();
                if (written != "[{\"variantType\":\"Nil\"},5,\"(1, 2, 3)\",\"[1\"]") return Task.FromResult<string?>("written " + written);
                var wrong = new (string json, Variant.Type type)[]
                {
                    ("null", Variant.Type.Nil), ("{\"variantType\":\"Nil\"}", Variant.Type.Nil), ("5", Variant.Type.Int), ("\"(1, 2, 3)\"", Variant.Type.String),
                    ("{\"variantType\":\"Vector3\",\"value\":[1,2,3]}", Variant.Type.Vector3), ("\"{variantType: \\\"Vector3\\\", value: [1, 2, 3]}\"", Variant.Type.Vector3), ("\"[1\"", Variant.Type.String), ("\"2020-01-02\"", Variant.Type.String), ("\"-5\"", Variant.Type.Int),
                }.Where(c => Read(c.json).VariantType != c.type).Select(c => c.json + " is " + Read(c.json).VariantType).ToList();
                try { wrong.Add("accepted " + Read("\"{variantType: \\\"Vektor3\\\", value: 1}\"").VariantType); }
                catch (System.Text.Json.JsonException refused) { if (!refused.Message.Contains("Vektor3")) wrong.Add(refused.Message); }
                // Keys.
                var keys = new Dictionary<Variant, int> { [default] = 1, [""] = 2, [5] = 3 };
                var json = System.Text.Json.JsonSerializer.Serialize(keys, options);
                var read = System.Text.Json.JsonSerializer.Deserialize<Dictionary<Variant, int>>(json, options)!;
                if (read.Count != 3 || !read.Keys.Any(k => k.VariantType == Variant.Type.Nil)) wrong.Add("keys " + json);
                return Task.FromResult<string?>(wrong.Count == 0 ? null : string.Join("; ", wrong));
            }, live: true);
            Add("the game's own resource where JSON has a Resource", binding =>
            {
                // A game has no query to read it with, so its members; the editor's is its $ref.
                var options = ((Editor.Rql.ToolFormat.GodotToolBinding)binding).Host.CreateReflector().JsonSerializerOptions;
                var json = System.Text.Json.JsonSerializer.Serialize(new EngineTypeBox<Resource> { Value = new EngineTypeGear { Teeth = 12 } }, options);
                return Task.FromResult<string?>(json.Contains(Engine.IsEditorHint() ? "$ref" : "12", StringComparison.Ordinal) ? null : json);
            }, live: true);
            Gives<Variant>("nothing", () => default, "null", live: true);
            Gives("nothing in a class", () => new EngineTypeBox<Variant>(), "{Value:null}", live: true);
            Gives("nothing in an array", () => new global::Godot.Collections.Array { default }, "1 result\nnull", live: true);
            Gives<Variant>("nothing in an array in it", () => new global::Godot.Collections.Array { default }, "[null]", live: true);
            Gives<Variant>("a rid", () => new Rid(), "RID(0)", live: true);
            Gives<Variant>("a signal", () => new Signal(EngineTypeCases.Target!, "ready"), "{Owner:Node3D#n(EngineTypeTarget),Name:ready}", live: true);
            Gives<Variant>("a callable", () => new Callable(EngineTypeCases.Target!, "queue_free"), "{Target:Node3D#n(EngineTypeTarget),Method:queue_free}", live: true, editor: "EngineTypeTarget::queue_free");
            Gives("no rid", () => new Rid(), "RID(0)", live: true);
            Gives("a signal", () => new Signal(EngineTypeCases.Target!, "ready"), "{Owner:Node3D#n(EngineTypeTarget),Name:ready}", live: true);
            Gives("a callable", () => new Callable(EngineTypeCases.Target!, "queue_free"), "{Target:Node3D#n(EngineTypeTarget),Method:queue_free}", live: true, editor: "EngineTypeTarget::queue_free");
            Gives("a lambda", () => Callable.From(() => { }), "{Target:null,Method:null}", live: true, editor: "<delegate>");
            Gives("a callable of nothing", () => new Callable(), "{Target:null,Method:null}", live: true, editor: "{target:null,method:\"\",valid:false}");
            Gives("a callable of a freed node", FreedCallable, "{Target:null,Method:queue_free}", live: true, editor: "{target:null,method:queue_free,valid:false}");
            Gives("an awaiter", () => EngineTypeCases.Target!.ToSignal(EngineTypeCases.Target!, "renamed"), "{IsCompleted:false}", live: true);
            Refuses<Signal>(true, "{Name: \"ready\"}", "Signal");
            Refuses<Signal>(true, "{}", "engine object", "Connect(");
            Refuses<EngineTypeBox<Signal>>(true, "{Value: {}}", "excluded"); // no member type
            Refuses<global::Godot.Collections.Array<Signal>>(true, "[{}]", "excluded"); // a list of an excluded type is excluded (RQL 0.6.1)
            Refuses<Callable>(true, "queue_free", "Callable");
#if TOOLS
            if (Engine.IsEditorHint()) Refuses<EditorNode3DGizmoPlugin>(true, "{}", "EditorNode3DGizmoPlugin", "ref(");
#endif
            Refuses<SignalAwaiter>(true, "{signal: \"ready\"}", "SignalAwaiter");
            Refuses<Rid>(true, "{Id: 5}", "RID");

            Takes<Duration>("5m", v => v, new Duration(5), live: true);
            Takes<List<Duration>>("[\"5m\", \"6m\"]", v => v[1], new Duration(6), live: true);
            Takes<EngineTypeBox<Duration>>("{Value: \"7m\"}", v => v.Value, new Duration(7), live: true);
            Gives("the game's text", () => new Duration(5), "5m", live: true);
            Gives("the game's text in a class", () => new EngineTypeBox<Duration> { Value = new Duration(5) }, "{Value:\"5m\"}", live: true);
            Refuses<Duration>(true, "soon", "a duration is written as");
        }

        static Variant Nested(int levels, Func<Variant, Variant> around)
        {
            Variant value = 1;
            for (var i = 0; i < levels; i++) value = around(value);
            return value;
        }

        /// <summary>The value is shown, cut, within a few seconds.</summary>
        static void Bounded(string what, Func<Variant> value) => Add("Variant gives a part of " + what, async binding =>
        {
            EngineTypeSlot<Variant>.Value = value();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (status, text) = await EngineTypeCases.CallAsync(Tools<Variant>(binding), "Give", "{}");
            EngineTypeSlot<Variant>.Value = default;
            return status == ResponseStatus.Success && text.Contains('…') && watch.Elapsed.TotalSeconds < 10 ? null : $"{status} in {watch.Elapsed.TotalSeconds:F0} s: {text[..Math.Min(text.Length, 200)]}";
        }, live: true);

        static Callable FreedCallable()
        {
            var node = new Node3D();
            var callable = new Callable(node, "queue_free");
            node.Free();
            return callable;
        }

        static ulong FreedId()
        {
            var node = new Node3D();
            var id = node.GetInstanceId();
            node.Free();
            return id;
        }

        static global::Godot.Collections.Array SelfArray()
        {
            var array = new global::Godot.Collections.Array();
            array.Add(array);
            array.Add(array);
            return array;
        }

        static global::Godot.Collections.Dictionary SelfMap()
        {
            var map = new global::Godot.Collections.Dictionary();
            map["a"] = map;
            map["b"] = map;
            return map;
        }
    }
}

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
    /// <summary>The tools of one parameter / return type.</summary>
    public static class EngineTypeSlot<S>
    {
        public static S Value = default!;

        public static string Take(S value)
        {
            EngineTypeTools.Received = value;
            return "ok";
        }

        public static string TakeOptional(S value = default!) => Take(value);

        public static string TakeParams(params S[] value)
        {
            EngineTypeTools.Received = value;
            return "ok";
        }

        public static S Give() => Value;

        // Completed: a real wait costs Editor frames per cell (GiveVector3Async and GiveListAsync do wait).
        public static Task<S> GiveAsync() => Task.FromResult(Value);
    }

    /// <summary>The same with a nullable reference annotation (T?, List&lt;T&gt;?, T[]?).</summary>
    public static class EngineTypeNullableSlot<S> where S : class
    {
        public static string Take(S? value)
        {
            EngineTypeTools.Received = value;
            return "ok";
        }

        public static S? Give() => EngineTypeSlot<S>.Value;
    }

    /// <summary>One type in one shape: its tools, the argument, the value, and what its text must hold.</summary>
    public sealed class EngineTypeShape
    {
        public MethodInfo Take = null!;
        public MethodInfo Give = null!;
        public MethodInfo? GiveAsync;
        /// <summary>The "value" argument as raw JSON; null = the argument is left out.</summary>
        public string? Json;
        public object? Value;
        public bool Required;
        /// <summary>Every one is in the agent's text of the returned value.</summary>
        public string[] Texts = Array.Empty<string>();
        /// <summary>Set the value Give returns.</summary>
        public Action Store = () => { };
        /// <summary>The returned text is accepted back as the argument.</summary>
        public bool RoundTrip;
        /// <summary>The argument must be refused with an error that names the parameter and holds this; the result still shows the value.</summary>
        public string? Refused;
        /// <summary>The argument is not asked for: the cell is about the result.</summary>
        public bool ResultOnly;
    }

    /// <summary>One type of the matrix.</summary>
    public abstract class EngineTypeRow
    {
        protected EngineTypeRow(string type, bool live)
        {
            Type = type;
            Live = live;
        }

        public readonly string Type;
        /// <summary>The type needs a running Godot (a node, a native-backed value).</summary>
        public readonly bool Live;
        /// <summary>The instance id of a Godot object's row (its value is given as <c>ref("…")</c>); null for a value.</summary>
        public abstract string? ObjectId { get; }
        public abstract IEnumerable<string> ShapeNames { get; }
        public abstract EngineTypeShape Shape(string name);
    }

    /// <summary>The shapes every type has.</summary>
    public abstract class EngineTypeRow<T> : EngineTypeRow
    {
        /// <summary>The value, its literal and its texts while a shape is built.</summary>
        protected sealed record Context(T V, string L, string[] Texts, bool Plain);

        readonly Func<T> _value;
        readonly string? _literal;
        readonly string[] _texts;
        readonly bool _plain; // text, number, bool: the bare argument is JSON itself
        protected readonly Dictionary<string, Func<Context, EngineTypeShape>> Shapes = new();

        /// <param name="literal">The RQL literal of the value; null = a Godot object, given as <c>ref("…")</c>.</param>
        /// <param name="texts">What the agent's text of the value holds; none = the object's id.</param>
        protected EngineTypeRow(string? literal, Func<T> value, string[] texts, bool plain, bool live, string? label) : base(label ?? typeof(T).Name, live)
        {
            _value = value;
            _literal = literal;
            _texts = texts;
            _plain = plain;
            Shapes["T"] = c => Of(c.Plain ? c.L : Text(c.L), c.V, true, c.Texts, roundTrip: true);
            Shapes["T[]"] = c => Of(Text($"[{c.L}, {c.L}]"), new[] { c.V, c.V }, true, c.Texts);
            Shapes["T[] empty"] = c => Of(Text("[]"), Array.Empty<T>(), true);
            Shapes["List<T>"] = c => Of(Text($"[{c.L}]"), new List<T> { c.V }, true, c.Texts);
            Shapes["List<T> empty"] = c => Of(Text("[]"), new List<T>(), true);
            Shapes["T[]?"] = c => OfNullable(Text($"[{c.L}]"), new[] { c.V }, c.Texts);
            Shapes["T[]? null"] = c => OfNullable<T[]>("null", null);
            Shapes["T[]? omitted"] = c => OfNullable<T[]>(null, null);
            Shapes["List<T>?"] = c => OfNullable(Text($"[{c.L}]"), new List<T> { c.V }, c.Texts);
            Shapes["List<T>? null"] = c => OfNullable<List<T>>("null", null);
            Shapes["T[][]"] = c => Of(Text($"[[{c.L}], []]"), new[] { new[] { c.V }, Array.Empty<T>() }, true, c.Texts);
            Shapes["List<List<T>>"] = c => Of(Text($"[[{c.L}], []]"), new List<List<T>> { new() { c.V }, new() }, true, c.Texts);
            Shapes["Dictionary<string, T>"] = c => Of(Text($"{{\"a\": {c.L}, \"b c\": {c.L}}}"), new Dictionary<string, T> { ["a"] = c.V, ["b c"] = c.V }, true, c.Texts);
            Shapes["in a class"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypeBox<T> { Value = c.V }, true, c.Texts);
            Shapes["in a struct"] = c => Of(Text($"{{First: {c.L}, Second: {c.L}}}"), new EngineTypePair<T> { First = c.V, Second = c.V }, true, c.Texts);
            Shapes["HashSet<T>"] = c => Of(Text($"[{c.L}]"), new HashSet<T> { c.V }, true, c.Texts);
            Shapes["IReadOnlyList<T>"] = c => Of<IReadOnlyList<T>>(Text($"[{c.L}, {c.L}]"), new[] { c.V, c.V }, true, c.Texts);
            Shapes["IEnumerable<T>"] = c => Of<IEnumerable<T>>(Text($"[{c.L}]"), new List<T> { c.V }, true, c.Texts);
            Shapes["Dictionary<string, List<T>>"] = c => Of(Text($"{{\"a\": [{c.L}], \"b\": []}}"), new Dictionary<string, List<T>> { ["a"] = new() { c.V }, ["b"] = new() }, true, c.Texts);
            Shapes["params T[]"] = c =>
            {
                var shape = Of(Text($"[{c.L}, {c.L}]"), new[] { c.V, c.V }, true, c.Texts);
                shape.Take = ((Func<T[], string>)EngineTypeSlot<T>.TakeParams).Method;
                return shape;
            };
            Shapes["T[,]"] = c => Of(Text($"[[{c.L}, {c.L}]]"), new[,] { { c.V, c.V } }, true, c.Texts);
            Shapes["T[,] uneven"] = c => Refuses(Of(Text($"[[{c.L}], []]"), new[,] { { c.V } }, true), "differ in length");
            Shapes["property"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypeProperty<T> { Value = c.V }, true, c.Texts, roundTrip: !live);
            Shapes["init member"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypeInit<T> { Value = c.V }, true, c.Texts, roundTrip: !live);
            Shapes["ctor member"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypeCtor<T>(c.V), true, c.Texts, roundTrip: !live);
            Shapes["record"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypePositional<T>(c.V), true, c.Texts, roundTrip: !live);
            Shapes["record struct"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypeRecordStruct<T>(c.V), true, c.Texts, roundTrip: !live);
            Shapes["readonly struct"] = c => Of(Text($"{{Value: {c.L}}}"), new EngineTypeReadonly<T>(c.V), true, c.Texts, roundTrip: !live);
            Shapes["tuple"] = c => Of(Text($"{{Item1: {c.L}, Item2: {c.L}}}"), (c.V, c.V), true, c.Texts, roundTrip: !live);
            Shapes["struct in a struct"] = c => Of(Text($"{{First: {{First: {c.L}, Second: {c.L}}}, Second: {{First: {c.L}}}}}"), new EngineTypePair<EngineTypePair<T>>
            {
                First = new EngineTypePair<T> { First = c.V, Second = c.V },
                Second = new EngineTypePair<T> { First = c.V },
            }, true, c.Texts);
            Shapes["W<W<W<T>>>"] = c => Of(Text($"{{Value: {{Value: {{Value: {c.L}}}}}}}"), new EngineTypeBox<EngineTypeBox<EngineTypeBox<T>>> { Value = new() { Value = new() { Value = c.V } } }, true, c.Texts);
            Shapes["W<List<W<T>>>"] = c => Of(Text($"{{Value: [{{Value: {c.L}}}]}}"), new EngineTypeBox<List<EngineTypeBox<T>>> { Value = new() { new() { Value = c.V } } }, true, c.Texts);
            Shapes["object member"] = c =>
            {
                // An object member takes the RQL value as it is: an engine object is itself, the literal of a struct is a list or text.
                var shape = Of(Text($"{{Value: {c.L}}}"), new EngineTypeBox<object> { Value = c.V! }, true, c.Texts);
                shape.ResultOnly = _literal != null;
                return shape;
            };
            var takesAnything = typeof(T) == typeof(Variant);
            if (!takesAnything && typeof(T) != typeof(string) && typeof(T) != typeof(NodePath) && typeof(T) != typeof(StringName)) // any text is a value of these
                Shapes["T wrong"] = c => Refuses(Of(Text("{no_such_key: 1}"), c.V, true), "");
            if (!takesAnything) Shapes["List<T> wrong element"] = c => Refuses(Of(Text($"[{c.L}, {{no_such_key: 1}}]"), new List<T> { c.V }, true), "[1]");
            Shapes["T omitted default"] = c =>
            {
                var shape = Of<T>(null, default!, false);
                shape.Take = ((Func<T, string>)EngineTypeSlot<T>.TakeOptional).Method;
                return shape;
            };
        }

        public override IEnumerable<string> ShapeNames => Shapes.Keys;

        public override string? ObjectId => _literal == null ? (_value() as GodotObject)?.GetInstanceId().ToString() : null;

        public override EngineTypeShape Shape(string name)
        {
            var value = _value();
            var id = value is GodotObject o ? o.GetInstanceId().ToString() : null;
            return Shapes[name](new Context(value, _literal ?? $"ref(\"{value!.GetType().Name}#{id}\")", _texts.Length > 0 ? _texts : new[] { id! }, _plain));
        }

        protected static string Text(string text) => JsonSerializer.Serialize(text);

        protected static EngineTypeShape Of<S>(string? json, S value, bool required, string[]? texts = null, bool roundTrip = false) => new()
        {
            Take = ((Func<S, string>)EngineTypeSlot<S>.Take).Method,
            Give = ((Func<S>)EngineTypeSlot<S>.Give).Method,
            GiveAsync = ((Func<Task<S>>)EngineTypeSlot<S>.GiveAsync).Method,
            Json = json,
            Value = value,
            Required = required,
            Texts = texts ?? Array.Empty<string>(),
            Store = () => EngineTypeSlot<S>.Value = value,
            RoundTrip = roundTrip,
        };

        protected static EngineTypeShape Refuses(EngineTypeShape shape, string error)
        {
            shape.Refused = error;
            return shape;
        }

        protected static EngineTypeShape OfNullable<S>(string? json, S? value, string[]? texts = null) where S : class => new()
        {
            Take = ((Func<S?, string>)EngineTypeNullableSlot<S>.Take).Method,
            Give = ((Func<S?>)EngineTypeNullableSlot<S>.Give).Method,
            Json = json,
            Value = value,
            Texts = texts ?? Array.Empty<string>(),
            Store = () => EngineTypeSlot<S>.Value = value!,
        };
    }

    public sealed class EngineTypeStructRow<T> : EngineTypeRow<T> where T : struct
    {
        public EngineTypeStructRow(string literal, Func<T> value, string[] texts, bool plain, bool live = false, string? label = null) : base(literal, value, texts, plain, live, label)
        {
            Shapes["T?"] = c => Of<T?>(c.Plain ? c.L : Text(c.L), c.V, false, c.Texts);
            Shapes["T? null"] = c => Of<T?>("null", null, false);
            Shapes["T? omitted"] = c => Of<T?>(null, null, false);
            Shapes["T?[]"] = c => Of(Text($"[{c.L}, null]"), new T?[] { c.V, null }, true, c.Texts);
            Shapes["List<T?>"] = c => Of(Text($"[null, {c.L}]"), new List<T?> { null, c.V }, true, c.Texts);
        }
    }

    public sealed class EngineTypeClassRow<T> : EngineTypeRow<T> where T : class
    {
        public EngineTypeClassRow(string? literal, Func<T> value, string[] texts, bool plain, bool live, string? label = null) : base(literal, value, texts, plain, live, label)
        {
            Shapes["T?"] = c => OfNullable(c.Plain ? c.L : Text(c.L), c.V, c.Texts);
            Shapes["T? null"] = c => OfNullable<T>("null", null);
            Shapes["T? omitted"] = c => OfNullable<T>(null, null);
            Shapes["T?[]"] = c => Of(Text($"[{c.L}, null]"), new T?[] { c.V, null }, true, c.Texts);
            Shapes["List<T?>"] = c => Of(Text($"[null, {c.L}]"), new List<T?> { null, c.V }, true, c.Texts);
        }
    }

    /// <summary>Every type × shape of the matrix: T, T?, T[], T?[], List&lt;T&gt;?, nested lists, a dictionary, in a class, in a struct …</summary>
    public static class EngineTypeMatrix
    {
        const string InlineSkipsAdapter = "RQL writes an object member of a class without its type's adapter (Encoder.Inline)";

        // Cells that do not hold today, with the reason (the cell is skipped with it).
        static readonly (string name, string reason)[] KnownIssues =
        {
            ("Array: T", "a list result is rows of text (\"2 results\"), not a value an argument takes back"),
            ("Array`1: T", "a list result is rows of text (\"2 results\"), not a value an argument takes back"),
        };

        const string OutOfTree = "Node3D out of the tree";

        static readonly List<EngineTypeRow> Rows = new();
        static readonly Dictionary<string, GodotObject> Objects = new();

        /// <summary>"Type: shape" of every cell; the live ones only when asked for.</summary>
        public static IEnumerable<string> Names(bool live) =>
            Rows.Where(r => live || !r.Live).SelectMany(r => r.ShapeNames.Select(s => r.Type + ": " + s));

        // A map is refused (a clear error) where a Godot.Collections.Dictionary is expected: RQL builds generic maps only. Taking one
        // is not enough: a typed dictionary property would then drop the write silently (GodotVariants.SetProperty). Null,
        // empty and omitted arguments hold.
        static bool IsGodotMap(string name) => (name.StartsWith("Dictionary: ", StringComparison.Ordinal) || name.StartsWith("Dictionary`2: ", StringComparison.Ordinal))
            && !name.EndsWith(" null", StringComparison.Ordinal) && !name.EndsWith(" empty", StringComparison.Ordinal) && !name.Contains("omitted", StringComparison.Ordinal)
            && !name.EndsWith(": T wrong", StringComparison.Ordinal) && !name.EndsWith(": object member", StringComparison.Ordinal);

        public static string? KnownIssue(string name) => IsGodotMap(name) ? "a Godot.Collections.Dictionary takes no map" : KnownIssues.Where(k => k.name == name).Select(k => k.reason).FirstOrDefault()
            ?? ((name.StartsWith("NodePath: ", StringComparison.Ordinal) || name.StartsWith("StringName: ", StringComparison.Ordinal)) && InlineShapes.Contains(name[(name.IndexOf(": ", StringComparison.Ordinal) + 2)..]) ? InlineSkipsAdapter : null);

        // The value is an object that is a member of a class.
        static readonly HashSet<string> InlineShapes = new() { "in a class", "property", "init member", "ctor member", "record", "W<W<W<T>>>", "W<List<W<T>>>", "object member" };

        static void Struct<T>(string literal, T value, params string[] texts) where T : struct => Rows.Add(new EngineTypeStructRow<T>(literal, () => value, texts, plain: false));

        static void Control<T>(string literal, T value, params string[] texts) where T : struct => Rows.Add(new EngineTypeStructRow<T>(literal, () => value, texts, plain: true));

        // A tuple struct: its literal is the list, its text the tuple.
        static void Tuple<T>(string numbers, T value) where T : struct => Struct("[" + numbers + "]", value, "(" + numbers + ")");

        static void Native<T>(string literal, Func<T> value, params string[] texts) where T : class =>
            Rows.Add(new EngineTypeClassRow<T>(literal, value, texts, plain: false, live: true));

        // An object's text holds its id. A resource's does not in the editor (ids above 2^53 are shown rounded), so its name is looked for.
        static void Obj<T>(params string[] texts) where T : GodotObject => Labelled<T>(typeof(T).Name, texts);

        static void Labelled<T>(string label, params string[] texts) where T : GodotObject =>
            Rows.Add(new EngineTypeClassRow<T>(null, () => (T)Objects[label], texts, plain: false, live: true, label));

        // A Variant's literal is the one of the value it holds.
        static void Variant(string label, string literal, Func<Variant> value, params string[] texts) =>
            Rows.Add(new EngineTypeStructRow<Variant>(literal, value, texts, plain: false, live: true, "Variant " + label));

        static EngineTypeMatrix()
        {
            var basis = new Basis(new Vector3(1, 2, 3), new Vector3(4, 5, 6), new Vector3(7, 8, 9));
            Tuple("1, 2.5", new Vector2(1, 2.5f));
            Tuple("1, -2", new Vector2I(1, -2));
            Tuple("1, 2.5, -3", new Vector3(1, 2.5f, -3));
            Tuple("1, -2, 3", new Vector3I(1, -2, 3));
            Tuple("1, 2.5, -3, 4", new Vector4(1, 2.5f, -3, 4));
            Tuple("1, -2, 3, 4", new Vector4I(1, -2, 3, 4));
            Tuple("0, 0.5, 0, 0.25", new Quaternion(0, 0.5f, 0, 0.25f));
            Tuple("1, 2, 3, 4, 5, 6, 7, 8, 9", basis);
            Tuple("1, 2, 3, 4, 5, 6", new Transform2D(new Vector2(1, 2), new Vector2(3, 4), new Vector2(5, 6)));
            Tuple("1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12", new Transform3D(basis, new Vector3(10, 11, 12)));
            Tuple("1, 0.5, 0, 0.25", new Color(1, 0.5f, 0, 0.25f));
            Tuple("1, 2, 33, 44", new Rect2(1, 2, 33, 44));
            Tuple("1, 2, 33, 44", new Rect2I(1, 2, 33, 44));
            Tuple("1, 2, 3, 4, 5, 6", new Aabb(new Vector3(1, 2, 3), new Vector3(4, 5, 6)));
            Tuple("0, 1, 0, 3", new Plane(0, 1, 0, 3));
            Tuple("1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16",
                new Projection(new Vector4(1, 2, 3, 4), new Vector4(5, 6, 7, 8), new Vector4(9, 10, 11, 12), new Vector4(13, 14, 15, 16)));
            Control("\"Run\"", EngineTypeMode.Run, "Run");
            Control("42", 42, "42");
            Control("1.5", 1.5f, "1.5");
            Control("true", true, "true");
            Rows.Add(new EngineTypeClassRow<string>("\"some text\"", () => "some text", new[] { "some text" }, plain: true, live: false));

            Native("\"Level/Player\"", () => new NodePath("Level/Player"), "Level/Player");
            Native("\"my_name\"", () => new StringName("my_name"), "my_name");
            Native("[1.5, \"two\"]", () => new global::Godot.Collections.Array { 1.5, "two" }, "1.5", "two"); // a whole number in a list is a Float
            Native("{a: \"one\"}", () => new global::Godot.Collections.Dictionary { ["a"] = "one" }, "one");
            Obj<Node>();
            Obj<Node3D>();
            Obj<RigidBody3D>();
            Obj<Light3D>();
            Obj<Camera3D>();
            Obj<MeshInstance3D>();
            Obj<EngineTypeMatrixNode>();
            Obj<Resource>("EngineTypeResource");
            Obj<Material>("EngineTypeMaterial");
            Obj<Texture2D>("EngineTypeTexture");
            Obj<Control>();
            Obj<Sprite2D>();
            Obj<Timer>();
            Obj<AnimationPlayer>();
            Obj<Window>();
            Labelled<Node3D>(OutOfTree);
            Obj<Mesh>("EngineTypeBox");
            Obj<Curve>("EngineTypeCurve");
            Obj<Gradient>("EngineTypeGradient");
            Obj<ShaderMaterial>("EngineTypeShaderMaterial");
            Obj<PackedScene>("EngineTypeScene");
            Obj<AudioStream>("EngineTypeAudio");
            Obj<EngineTypeGear>();
            Obj<Tween>();
            Obj<SceneTree>();
            Obj<WeakRef>();

            Control("200", (byte)200, "200");
            Control("5000000000", 5000000000, "5000000000");
            Control("2.25", 2.25, "2.25");
            Control("12.5", 12.5m, "12.5");
            Control("\"Read, Write\"", ExoticFlags.Read | ExoticFlags.Write, "Read, Write");

            Variant("Bool", "true", () => true, "true");
            Variant("Int", "42", () => 42L, "42");
            Variant("Float", "1.5", () => 1.5, "1.5");
            Variant("String", "\"some text\"", () => "some text", "some text");
            Variant("Array", "[1.5, \"two\"]", () => new global::Godot.Collections.Array { 1.5, "two" }, "1.5", "two");
            Variant("Dictionary", "{a: \"one\"}", () => new global::Godot.Collections.Dictionary { ["a"] = "one" }, "one");
            Variant("Vector2", "{variantType: \"Vector2\", value: [1, 2.5]}", () => new Vector2(1, 2.5f), "(1, 2.5)");
            Variant("Vector3I", "{variantType: \"Vector3I\", value: [1, 2, 3]}", () => new Vector3I(1, 2, 3), "(1, 2, 3)");
            Variant("Color", "{variantType: \"Color\", value: [1, 0, 0, 1]}", () => new Color(1, 0, 0), "(1, 0, 0, 1)");
            Variant("Transform3D", "{variantType: \"Transform3D\", value: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]}", () => new Transform3D(basis, new Vector3(10, 11, 12)), "10, 11, 12");
            Variant("NodePath", "{variantType: \"NodePath\", value: \"Level/Player\"}", () => new NodePath("Level/Player"), "Level/Player");
            Variant("StringName", "{variantType: \"StringName\", value: \"my_name\"}", () => new StringName("my_name"), "my_name");
            Variant("PackedInt32Array", "{variantType: \"PackedInt32Array\", value: [1, 2]}", () => new[] { 1, 2 }, "1", "2");
            Variant("PackedVector3Array", "{variantType: \"PackedVector3Array\", value: [[1, 2, 3]]}", () => new[] { new Vector3(1, 2, 3) }, "(1, 2, 3)");
            Variant("PackedVector4Array", "{variantType: \"PackedVector4Array\", value: [[1, 2, 3, 4]]}", () => new[] { new Vector4(1, 2, 3, 4) }, "(1, 2, 3, 4)");
            Variant("PackedColorArray", "{variantType: \"PackedColorArray\", value: [[1, 0, 0, 1]]}", () => new[] { new Color(1, 0, 0) }, "(1, 0, 0, 1)");

            Native("[[1, 2, 3], [4, 5, 6]]", () => new global::Godot.Collections.Array<Vector3> { new(1, 2, 3), new(4, 5, 6) }, "(1, 2, 3)", "(4, 5, 6)");
            Native("{a: [1, 2, 3]}", () => new global::Godot.Collections.Dictionary<string, Vector3> { ["a"] = new(1, 2, 3) }, "(1, 2, 3)");
        }

        /// <summary>Make the nodes (below <paramref name="parent"/>) and resources the live rows name.</summary>
        public static void CreateObjects(Node parent)
        {
            T Keep<T>(T o, string? label = null) where T : GodotObject
            {
                Objects[label ?? typeof(T).Name] = o;
                if (o is Node node && label == null) parent.AddChild(node);
                return o;
            }
            Keep(new Node { Name = "EngineTypeNode" });
            Keep(new Node3D { Name = "EngineTypeNode3D" });
            Keep(new RigidBody3D { Name = "EngineTypeBody", Freeze = true });
            Keep<Light3D>(new OmniLight3D { Name = "EngineTypeLight" });
            Keep(new Camera3D { Name = "EngineTypeCamera" });
            Keep(new MeshInstance3D { Name = "EngineTypeMesh" });
            Keep(new EngineTypeMatrixNode { Name = "EngineTypeScript" });
            Keep(new Resource { ResourceName = "EngineTypeResource" });
            Keep<Material>(new StandardMaterial3D { ResourceName = "EngineTypeMaterial" });
            Keep<Texture2D>(new GradientTexture2D { ResourceName = "EngineTypeTexture" });
            Keep(new Control { Name = "EngineTypeControl" });
            Keep(new Sprite2D { Name = "EngineTypeSprite" });
            Keep(new Timer { Name = "EngineTypeTimer" });
            Keep(new AnimationPlayer { Name = "EngineTypePlayer" });
            Keep(new Window { Name = "EngineTypeWindow", Visible = false });
            Keep(new Node3D { Name = "EngineTypeOutOfTree" }, OutOfTree);
            Keep<Mesh>(new BoxMesh { ResourceName = "EngineTypeBox" });
            Keep(new Curve { ResourceName = "EngineTypeCurve" });
            Keep(new Gradient { ResourceName = "EngineTypeGradient" });
            Keep(new ShaderMaterial { ResourceName = "EngineTypeShaderMaterial" });
            Keep(new PackedScene { ResourceName = "EngineTypeScene" });
            Keep<AudioStream>(new AudioStreamWav { ResourceName = "EngineTypeAudio" });
            Keep(new EngineTypeGear { ResourceName = "EngineTypeGear", Teeth = 12 });
            Keep(parent.CreateTween()).TweenInterval(1000);
            Keep(parent.GetTree());
            Keep(GodotObject.WeakRef(parent));
        }

        public static void DestroyObjects()
        {
            foreach (var node in Objects.Values.OfType<Node>().Where(GodotObject.IsInstanceValid)) node.Free();
            (Objects[nameof(Tween)] as Tween)?.Kill();
            Objects.Clear();
        }

        /// <summary>
        /// One cell without the tool binding (<see cref="GodotJsonConverter"/>); null = it holds: the returned value is JSON that
        /// the method takes back, objects as references.
        /// </summary>
        public static async Task<string?> JsonFailureAsync(RqlToolBinding rql, string name)
        {
            var at = name.IndexOf(": ", StringComparison.Ordinal);
            var row = Rows.Single(r => r.Type == name[..at]);
            var shape = row.Shape(name[(at + 2)..]);
            var reflector = GodotJsonConverter.CreateReflector(rql);
            var tools = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null));
            foreach (var method in new[] { shape.Take, shape.Give })
                tools.AddTool(method.Name, RunTool.CreateFromStaticMethod(reflector, null, method.Name, method));
            shape.Store();
            var request = new RequestCallTool(shape.Give.Name, new Dictionary<string, JsonElement>());
            var response = (await (EngineTypeCases.OnMainThread ? tools.RunCallTool(request) : Task.Run(() => tools.RunCallTool(request)))).Value!;
            if (response.Status != ResponseStatus.Success) return "result: " + string.Join("\n", response.Content.Select(c => c.Text));
            var json = response.StructuredContent?["result"]?.ToJsonString() ?? "null";
            var texts = row.ObjectId is { } id && shape.Texts.Length > 0 ? new[] { id } : shape.Texts; // a reference names the object exactly
            if (texts.FirstOrDefault(t => !json.Contains(t, StringComparison.Ordinal)) is { } missing) return $"result: no {missing} in {json}";
            if (shape.Json?.Contains("variantType", StringComparison.Ordinal) == true) return null; // the text of the value, not its type
            if (row.ObjectId != null && json.Contains('{'))
            {
                if (json.Length > 300 && json.Contains("$ref", StringComparison.Ordinal)) return "result: more than references: " + json;
                if (!json.Contains("$ref", StringComparison.Ordinal)) // a project class in a game shows its own members
                {
                    if (!shape.RoundTrip) return null;
                    json = shape.Json!;
                }
            }
            var (status, text) = await EngineTypeCases.CallAsync(tools, shape.Take.Name, "{\"value\": " + json + "}");
            if (status != ResponseStatus.Success) return $"{json} refused: {text}";
            return EngineTypeCases.Same(shape.Value, EngineTypeTools.Received) ? null : $"{json}: the method received {EngineTypeCases.Show(EngineTypeTools.Received)}";
        }

        /// <summary>Whether <see cref="JsonFailureAsync"/> has a say in the cell: a map is no value of a Godot.Collections.Dictionary there either.</summary>
        public static bool IsJsonCell(string name) => !IsGodotMap(name) && !name.StartsWith(nameof(ExoticFlags), StringComparison.Ordinal) 
            && !(name.StartsWith("Byte: T[]", StringComparison.Ordinal)) // System.Text.Json's base64
            && !BoundOnlyShapes.Contains(name[(name.IndexOf(": ", StringComparison.Ordinal) + 2)..]);

        // Their JSON (and a [Flags] enum's, which takes one name only) is System.Text.Json's and ReflectorNet's own (tuples, sets, constructors, matrices), not this converter's.
        static readonly HashSet<string> BoundOnlyShapes = new()
        {
            "HashSet<T>", "IReadOnlyList<T>", "IEnumerable<T>", "params T[]", "T[,]", "T[,] uneven", "init member", "ctor member", "record", "record struct", "readonly struct",
            "tuple", "object member", "T wrong", "List<T> wrong element",
        };

        static (EngineTypeRow row, string shape) Cell(string name)
        {
            var at = name.IndexOf(": ", StringComparison.Ordinal);
            return (Rows.Single(r => r.Type == name[..at]), name[(at + 2)..]);
        }

        /// <summary>The counts of the table: how many cells of which kind there are.</summary>
        public static string Coverage(bool live)
        {
            var names = Names(live).ToList();
            var holding = names.Where(n => KnownIssue(n) == null).Select(n => Cell(n)).Select(c => c.row.Shape(c.shape)).ToList();
            var exotic = EngineTypeExotic.All.Where(c => live || !c.Live).ToList();
            return $"types={Rows.Count(r => live || !r.Live)} shapes={names.Select(n => Cell(n).shape).Distinct().Count()} cells={names.Count} "
                + $"(argument taken {holding.Count(s => s.Refused == null && !s.ResultOnly)}, refused {holding.Count(s => s.Refused != null)}, result {holding.Count}, round trip {holding.Count(s => s.RoundTrip)}, "
                + $"unsupported {names.Count - holding.Count}) without the binding={names.Count(IsJsonCell)} cases={EngineTypeCases.All.Count(c => live || !c.Live)} "
                + $"(unsupported {EngineTypeCases.All.Count(c => c.KnownIssue != null)}) exotic={exotic.Count} (unsupported {exotic.Count(c => c.KnownIssue != null)})";
        }

        /// <summary>The argument types of one cell as tools/list shows them.</summary>
        public static async Task<string> TypeTextAsync(IToolBinding binding, string name)
        {
            var (row, shape) = Cell(name);
            var reflector = new Reflector();
            var tools = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null)) { ToolBinding = binding };
            var take = row.Shape(shape).Take;
            tools.AddTool(take.Name, RunTool.CreateFromStaticMethod(reflector, null, take.Name, take));
            var listed = (await tools.RunListTool(new RequestListTool())).Value!.Single();
            return $"{name}\n  {listed.Description?.Replace("\r\n", "\n").Replace("\n", "\n  ")}\n  {listed.InputSchema.GetRawText()}";
        }

        /// <summary>
        /// What is wrong with one cell; null = it holds: the schema says what is required, the argument reaches the method, the
        /// result reaches the agent (sync and async), and what was returned is accepted back.
        /// </summary>
        public static async Task<string?> FailureAsync(IToolBinding binding, string name)
        {
            var at = name.IndexOf(": ", StringComparison.Ordinal);
            var shape = Rows.Single(r => r.Type == name[..at]).Shape(name[(at + 2)..]);
            var reflector = new Reflector();
            var tools = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null)) { ToolBinding = binding };
            foreach (var method in new[] { shape.Take, shape.Give, shape.GiveAsync })
                if (method != null) tools.AddTool(method.Name, RunTool.CreateFromStaticMethod(reflector, null, method.Name, method));

            var schema = tools.RunListTool(new RequestListTool()).Result.Value!.Single(t => t.Name == shape.Take.Name).InputSchema;
            var required = schema.TryGetProperty("required", out var names) && names.EnumerateArray().Any(n => n.GetString() == "value");
            if (required != shape.Required) return $"required is {required}: {schema.GetRawText()}";
            if (schema.GetProperty("properties").GetProperty("value").GetProperty("type").ValueKind != JsonValueKind.String || schema.GetRawText().Contains("\"null\"", StringComparison.Ordinal))
                return "schema type: " + schema.GetRawText();

            var json = shape.Json == null ? "{}" : "{\"value\": " + shape.Json + "}";
            var (status, text) = shape.ResultOnly ? (ResponseStatus.Success, "") : await EngineTypeCases.CallAsync(tools, shape.Take.Name, json);
            if (shape.Refused != null)
            {
                if (status != ResponseStatus.Error) return $"{json} accepted as {EngineTypeCases.Show(EngineTypeTools.Received)}";
                if (EngineTypeCases.RefusalFailure(text, "'value'", shape.Refused) is { } unclear) return $"{json}: {unclear}";
            }
            else if (!shape.ResultOnly)
            {
                if (status != ResponseStatus.Success) return $"{json} refused: {text}";
                if (!EngineTypeCases.Same(shape.Value, EngineTypeTools.Received)) return $"{json}: the method received {EngineTypeCases.Show(EngineTypeTools.Received)}";
            }

            shape.Store();
            foreach (var give in new[] { shape.Give, shape.GiveAsync })
            {
                if (give == null) continue;
                (status, text) = await EngineTypeCases.CallAsync(tools, give.Name, "{}");
                if (status != ResponseStatus.Success) return $"{give.Name} failed: {text}";
                if (shape.Texts.FirstOrDefault(t => !text.Contains(t, StringComparison.Ordinal)) is { } missing) return $"{give.Name}: no {missing} in {text}";
            }
            // The text of a Variant is its value's: which type of value it was is not in it.
            if (!shape.RoundTrip || json.Contains("variantType", StringComparison.Ordinal)) return null;
            // What the agent read, given back: an object as the $ref in it, a value as its text.
            var back = shape.Value is GodotObject o ? $"ref(\"{o.GetType().Name}#{o.GetInstanceId()}\")" : text;
            (status, text) = await EngineTypeCases.CallAsync(tools, shape.Take.Name, "{\"value\": " + JsonSerializer.Serialize(back) + "}");
            if (status != ResponseStatus.Success) return $"round trip of {back} refused: {text}";
            return EngineTypeCases.Same(shape.Value, EngineTypeTools.Received) ? null : $"round trip of {back}: the method received {EngineTypeCases.Show(EngineTypeTools.Received)}";
        }
    }
}

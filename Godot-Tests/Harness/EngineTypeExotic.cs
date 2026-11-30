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
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Godot;
using Microsoft.Extensions.Logging.Abstractions;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>A value as a tool argument or result, with the exact outcome.</summary>
    /// <param name="Run">What is wrong; null = it holds.</param>
    public sealed record EngineTypeExoticCase(string Name, bool Live, string? KnownIssue, Func<IToolBinding, Task<string?>> Run);

    public enum ExoticColor { Red, Green }
    [Flags] public enum ExoticFlags { None = 0, Read = 1, Write = 2, Run = 4 }
    public interface IExoticShape { int Sides { get; } }
    public abstract class ExoticShape : IExoticShape { public abstract int Sides { get; } public string Label = ""; }
    public class ExoticSquare : ExoticShape { public override int Sides => 4; public float Edge { get; set; } }
    public class ExoticShapes { public IExoticShape? One; public ExoticShape? Two; public List<ExoticShape>? Many; public object? Any; }
    public class ExoticWriteOnly { int _secret; public int Shown; public int Secret { set => _secret = value; } public int Read() => _secret; }
    public class ExoticReadOnly { public int Fixed { get; } = 7; public int Free; public readonly int Const = 8; }
    public class ExoticThrowingGetter { public int Good = 1; public int Bad => throw new InvalidOperationException("no value yet"); }
    public class ExoticThrowingSetter { int _v; public int Value { get => _v; set => throw new InvalidOperationException("locked"); } }
    public class ExoticThrowingCtor { public int Value; public ExoticThrowingCtor() { throw new InvalidOperationException("no instance today"); } }
    public class ExoticThrowingCtorArgument { public ExoticThrowingCtorArgument(int value) { throw new ArgumentOutOfRangeException(nameof(value), "must be more"); } public int Value => 0; }
    public class ExoticPrivateCtor { ExoticPrivateCtor() { } public int Value; public static ExoticPrivateCtor Make() => new() { Value = 3 }; }
    public class ExoticHandles { public int Good = 1; public IntPtr Handle = (IntPtr)0x1234; public UIntPtr Size; public System.Threading.CancellationToken Token; }
    public class ExoticSelf { public string Name = ""; public ExoticSelf? Next; public List<ExoticSelf>? All; }
    public class ExoticDelegates { public int Good = 1; public Action? Callback = () => { }; public Func<int, int> Twice { get; set; } = v => v * 2; public event Action? Changed; public void Raise() => Changed?.Invoke(); }
    public class ExoticBase { public int Value = 1; public string Same { get; set; } = "base"; }
    public class ExoticShadow : ExoticBase { public new string Value = "shadow"; public new int Same { get; set; } = 5; }
    public class ExoticIndexer { public int Good = 1; public int this[int i] => i; }
    public class ExoticLazy { public int Reads; public int Good => 1; [global::Rql.RqlIgnore] public int Counted => ++Reads; }
    public class ExoticMarked
    {
        public int Good = 1;
        [global::Rql.RqlIgnore] public int Ignored = 2;
        [global::Rql.RqlReadOnly] public int Locked = 3;
        [NonSerialized] public int Transient = 4;
        [Obsolete("old")] public int Old { get => OldValue; set => OldValue = value; }
        internal int OldValue = 5;
        [JsonIgnore] public int NotInJson { get; set; } = 6;
        [JsonPropertyName("renamed")] public int Named { get; set; } = 7;
    }
    [JsonConverter(typeof(ExoticTextConverter))] public class ExoticConverted { public int Minutes; }
    public sealed class ExoticTextConverter : JsonConverter<ExoticConverted>
    {
        public override ExoticConverted Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new() { Minutes = int.Parse(reader.GetString()!.TrimEnd('m')) };
        public override void Write(Utf8JsonWriter writer, ExoticConverted value, JsonSerializerOptions options) => writer.WriteStringValue(value.Minutes + "m");
    }
    public class ExoticPicky : List<int>
    {
        public new void Add(int value)
        {
            if (Count > 0) throw new InvalidOperationException("only one");
            base.Add(value);
        }
    }
    public class ExoticNotCollection : IEnumerable<int>
    {
        public int Size;
        public IEnumerator<int> GetEnumerator() { yield return 1; yield return 2; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    public record ExoticRecord(int A, Vector2 At) { public string? Note { get; init; } }
    public record struct ExoticRecordStruct(int A, Color Tint);
    public readonly struct ExoticReadonly { public ExoticReadonly(int a, Vector3 at) { A = a; At = at; } public int A { get; } public Vector3 At { get; } }
    public class ExoticMetadata { public Type Kind = typeof(string); public int Good = 1; }
    public struct ExoticEmpty { }
    public class ExoticClassEmpty { }
    public class ExoticExported { [Export] public Vector2 Spot = new(1, 2); int _hidden = 9; public int Hidden() => _hidden; }
    public class ExoticNullable { public int? Count; public Vector3? At; public ExoticColor? Tint; public string? Text; }

    /// <summary>
    /// What <see cref="EngineTypeMatrix"/> has no row for: a game's own odd types (throwing, shadowing, cyclic, without a
    /// constructor, with handles and delegates …). Every case names the exact value or text.
    /// </summary>
    public static partial class EngineTypeExotic
    {
        const string Library = "RQL: ";

        static readonly List<EngineTypeExoticCase> _all = new();

        public static IReadOnlyList<EngineTypeExoticCase> All => _all;

        static string Json(string text) => "{\"value\": " + JsonSerializer.Serialize(text) + "}";

        static McpToolManager Tools<T>(IToolBinding binding) =>
            EngineTypeCases.ToolsOf(binding, ((Func<T, string>)EngineTypeSlot<T>.Take).Method, ((Func<T>)EngineTypeSlot<T>.Give).Method);

        static void Add(string name, Func<IToolBinding, Task<string?>> run, string? known = null, bool live = false) => _all.Add(new EngineTypeExoticCase(name, live, known, run));

        /// <summary>The argument reaches the method as a value whose <paramref name="of"/> is <paramref name="expected"/>.</summary>
        static void Takes<T>(string text, Func<T, object?> of, object? expected, string? known = null, bool live = false) => Add($"{Friendly<T>()} takes {text}", async binding =>
        {
            var (status, answer) = await EngineTypeCases.CallAsync(Tools<T>(binding), "Take", Json(text));
            if (status != ResponseStatus.Success) return "refused: " + answer;
            var got = of((T)EngineTypeTools.Received!);
            return EngineTypeCases.Same(expected, got) ? null : $"expected {EngineTypeCases.Show(expected)}, got {EngineTypeCases.Show(got)}";
        }, known, live);

        /// <summary>The argument is refused: the error names the parameter and holds every part.</summary>
        static void Refuses<T>(string text, params string[] parts) => Add($"{Friendly<T>()} refuses {text}", async binding =>
        {
            var (status, answer) = await EngineTypeCases.CallAsync(Tools<T>(binding), "Take", Json(text));
            return status != ResponseStatus.Error ? "accepted as " + EngineTypeCases.Show(EngineTypeTools.Received)
                : EngineTypeCases.RefusalFailure(answer, parts.Prepend("'value'").ToArray());
        });

        /// <summary>The value is shown as exactly <paramref name="text"/>.</summary>
        static void Gives<T>(string what, Func<T> value, string text, string? known = null, bool live = false, string? editor = null) => Add($"{Friendly<T>()} gives {what}", async binding =>
        {
            var expected = editor != null && Engine.IsEditorHint() ? editor ?? text : text;
            EngineTypeSlot<T>.Value = value();
            var (status, answer) = await EngineTypeCases.CallAsync(Tools<T>(binding), "Give", "{}");
            EngineTypeSlot<T>.Value = default!;
            answer = Handles.Replace(answer.Replace("\r\n", "\n"), "$1n");
            return status == ResponseStatus.Success && answer == expected ? null : $"{status}: {answer}";
        }, known, live);

        /// <summary>The text of the value, given back, is the value.</summary>
        static void RoundTrips<T>(Func<T> value, string? known = null) => Add($"{Friendly<T>()} round trip", async binding =>
        {
            var tools = Tools<T>(binding);
            EngineTypeSlot<T>.Value = value();
            var (status, answer) = await EngineTypeCases.CallAsync(tools, "Give", "{}");
            if (status != ResponseStatus.Success) return answer;
            (status, var refused) = await EngineTypeCases.CallAsync(tools, "Take", Json(answer));
            if (status != ResponseStatus.Success) return $"{answer} refused: {refused}";
            return EngineTypeCases.Same(value(), EngineTypeTools.Received) ? null : $"{answer}: got {EngineTypeCases.Show(EngineTypeTools.Received)}";
        }, known);

        // Session handles ("ExoticSelf@12") count up, instance ids ("Node3D#26155681151") differ per run.
        static readonly System.Text.RegularExpressions.Regex Handles = new("([@#])\\d+");

        static string Friendly<T>() => TypeModel.FriendlyName(typeof(T));

        static EngineTypeExotic()
        {
            UserTypes();
            Live();
        }

        static void UserTypes()
        {
            Takes<ExoticWriteOnly>("{Shown: 1, Secret: 5}", v => v.Read(), 5);
            Refuses<ExoticWriteOnly>("{Shown: 1, Nope: 5}", "'Nope'");
            Gives("the readable part", () => new ExoticWriteOnly { Shown = 4, Secret = 5 }, "{Shown:4}");

            Takes<ExoticReadOnly>("{Free: 5}", v => new[] { v.Fixed, v.Free, v.Const }, new[] { 7, 5, 8 });
            Refuses<ExoticReadOnly>("{Fixed: 5}", "'Fixed'", "read-only");
            Refuses<ExoticReadOnly>("{Const: 5}", "'Const'", "read-only");
            Gives("all", () => new ExoticReadOnly { Free = 1 }, "{Free:1,Const:8,Fixed:7}");

            Takes<ExoticThrowingGetter>("{Good: 5}", v => v.Good, 5);
            Gives("the others", () => new ExoticThrowingGetter(), "{Good:1,Bad:error(getter-threw)}\nnote: error cell getter-threw: no value yet");
            Refuses<ExoticThrowingSetter>("{Value: 5}", "'Value'", "locked");
            Refuses<ExoticThrowingCtor>("{Value: 5}", "ExoticThrowingCtor");
            Refuses<ExoticThrowingCtorArgument>("{value: 5}", "must be more");
            Refuses<ExoticPrivateCtor>("{Value: 5}", "ExoticPrivateCtor");
            Gives("it", ExoticPrivateCtor.Make, "{Value:3}");

            Takes<ExoticHandles>("{Good: 5}", v => v.Good, 5);
            Refuses<ExoticHandles>("{Handle: 5}", "'Handle'");
            Refuses<ExoticHandles>("{Token: {}}", "'Token'");
            Gives("no handle", () => new ExoticHandles(), "{Good:1}");
            Refuses<IntPtr>("5");
            Refuses<ExoticPicky>("[1, 2]", "only one");
            Refuses<int[,,]>("[[1]]");
            Takes<ExoticPicky>("[1]", v => v[0], 1);
            Gives("a pointer", () => (IntPtr)5, "5");
            Refuses<Type>("System.String");
            Gives("a type", () => typeof(string), "System.String");

            Gives("itself", () => { var a = new ExoticSelf { Name = "a" }; a.All = new() { a }; return a; }, "{Name:a,Next:null,All:[ExoticSelf@n(a)]}");
            Gives("a cycle of two", () => { var a = new ExoticSelf { Name = "a" }; a.Next = new ExoticSelf { Name = "b", Next = a }; return a; }, "{Name:a,Next:{Name:b,Next:ExoticSelf@n(a),All:null},All:null}");
            Gives("a list in itself", () => { var a = new List<object> { 1 }; a.Add(a); return a; }, "2 results\n1\n[1,…]");
            Gives("a map in itself", () => { var a = new Dictionary<string, object> { ["x"] = 1 }; a["self"] = a; return a; }, "{x:1,self:…}");
            Takes<ExoticSelf>("{Name: \"a\", Next: {Name: \"b\", All: [{Name: \"c\"}]}}", v => v.Next!.All![0].Name, "c");

            Gives("no delegate", () => new ExoticDelegates(), "{Good:1}");
            Refuses<ExoticDelegates>("{Callback: 5}", "'Callback'");
            Refuses<ExoticDelegates>("{Changed: 5}", "'Changed'");
            Refuses<Action>("5");
            Refuses<Func<int>>("{}");
            Gives<Action>("a delegate", () => Declared, "com.IvanMurzak.Godot.MCP.Tests.Project.Harness.EngineTypeExotic.Declared");
            Gives("a method", () => ((Action)Declared).Method, "Void Declared()");
            Gives("a class of them", () => new ExoticMetadata(), "{Kind:\"System.String\",Good:1}");
            Add("ExoticMetadata is not the runtime's metadata", async binding =>
            {
                EngineTypeSlot<ExoticMetadata>.Value = new ExoticMetadata();
                var (_, text) = await EngineTypeCases.CallAsync(Tools<ExoticMetadata>(binding), "Give", "{}");
                return text.Contains("System.String", StringComparison.Ordinal) && text.Length < 100 ? null : text;
            });
            Gives("types", () => new List<Type> { typeof(string), typeof(Node3D) }, "2 results\nSystem.String\nGodot.Node3D");

            Takes<ExoticShapes>("{One: {$type: \"ExoticSquare\", Edge: 2}, Two: {$type: \"ExoticSquare\", Label: \"x\"}, Many: [{$type: \"ExoticSquare\", Edge: 3}]}",
                v => new object[] { ((ExoticSquare)v.One!).Edge, v.Two!.Label, ((ExoticSquare)v.Many![0]).Edge }, new object[] { 2f, "x", 3f });
            Takes<IExoticShape>("{$type: \"ExoticSquare\", Edge: 2}", v => ((ExoticSquare)v).Edge, 2f);
            Takes<List<IExoticShape>>("[{$type: \"ExoticSquare\", Edge: 2}]", v => ((ExoticSquare)v[0]).Edge, 2f);
            Takes<ExoticShape>("{$type: \"com.IvanMurzak.Godot.MCP.Tests.Project.Harness.ExoticSquare\", Edge: 2}", v => ((ExoticSquare)v).Edge, 2f);
            Refuses<IExoticShape>("{Edge: 2}", "IExoticShape", "$type");
            Refuses<ExoticShape>("{Label: \"x\"}", "ExoticShape", "$type");
            Refuses<ExoticShape>("{$type: \"ExoticSelf\"}", "ExoticSelf");
            Refuses<ExoticShape>("{$type: \"ExoticSquar\", Edge: 2}", "ExoticSquar");
            Gives("the concrete members", () => new ExoticShapes { One = new ExoticSquare { Edge = 2 }, Any = new Vector3(1, 2, 3) }, "{One:{$type:ExoticSquare,Label:\"\",Sides:4,Edge:2},Two:null,Many:null,Any:\"(1, 2, 3)\"}");

            Takes<ExoticShadow>("{Same: 6}", v => v.Same, 6);
            Takes<ExoticShadow>("{Value: \"x\"}", v => v.Value, "x");
            Gives("the derived members", () => new ExoticShadow(), "{Value:shadow,Same:5}");
            Gives("no indexer", () => new ExoticIndexer(), "{Good:1}");
            Add("ExoticLazy a getter with a side effect is not read", async binding =>
            {
                var lazy = EngineTypeSlot<ExoticLazy>.Value = new ExoticLazy();
                var (status, text) = await EngineTypeCases.CallAsync(Tools<ExoticLazy>(binding), "Give", "{}");
                return lazy.Reads == 0 && status == ResponseStatus.Success ? null : $"{lazy.Reads} reads: {status}: {text}";
            });

            Gives("what it may", () => new ExoticMarked(), "{Good:1,Locked:3,Named:7}");
            Takes<ExoticMarked>("{Old: 6}", v => v.OldValue, 6);
            Add("ExoticMarked is offered without what is left out", async binding =>
            {
                var listed = (await Tools<ExoticMarked>(binding).RunListTool(new RequestListTool())).Value!.Single(t => t.Name == "Take").Description!;
                return listed.Contains("{Good int, Named int}", StringComparison.Ordinal) ? null : listed;
            });
            Takes<ExoticMarked>("{Good: 5, Named: 9}", v => new[] { v.Good, v.Named }, new[] { 5, 9 });
            foreach (var hidden in new[] { "Ignored", "Locked", "Transient", "NotInJson" }) Refuses<ExoticMarked>("{" + hidden + ": 5}", $"'{hidden}'");
            Takes<ExoticConverted>("5m", v => v.Minutes, 5);
            Refuses<ExoticConverted>("{Minutes: 5}", "ExoticTextConverter");
            Gives("through its converter", () => new ExoticConverted { Minutes = 5 }, "5m");
            Gives("through its converter in a class", () => new EngineTypeBox<ExoticConverted> { Value = new ExoticConverted { Minutes = 5 } }, "{Value:\"5m\"}");

            Takes<ExoticRecord>("{A: 1, At: [2, 3], Note: \"n\"}", v => v, new ExoticRecord(1, new Vector2(2, 3)) { Note = "n" });
            RoundTrips(() => new ExoticRecord(1, new Vector2(2, 3)) { Note = "n" });
            RoundTrips(() => new ExoticRecordStruct(1, new Color(1, 0, 0)));
            RoundTrips(() => new ExoticReadonly(1, new Vector3(1, 2, 3)));
            RoundTrips(() => (1, "a", new Vector2(2, 3)));
            RoundTrips(() => Tuple.Create(1, new Vector2(2, 3)));
            Takes<KeyValuePair<string, Vector2>>("{Key: \"a\", Value: [1, 2]}", v => v.Value, new Vector2(1, 2));
            Takes<ExoticEmpty>("{}", v => v.GetType(), typeof(ExoticEmpty));
            Takes<ExoticClassEmpty>("{}", v => v.GetType(), typeof(ExoticClassEmpty));
            Gives("nothing", () => new ExoticClassEmpty(), "{}");
            Takes<ExoticExported>("{Spot: [3, 4]}", v => v.Spot, new Vector2(3, 4));
            Refuses<ExoticExported>("{_hidden: 4}", "'_hidden'");
            Takes<ExoticNullable>("{Count: 5, At: [1, 2, 3], Tint: \"Green\", Text: null}", v => new object?[] { v.Count, v.At, v.Tint, v.Text }, new object?[] { 5, new Vector3(1, 2, 3), ExoticColor.Green, null });
            Takes<ExoticNullable>("{Count: null, At: null, Tint: null}", v => new object?[] { v.Count, v.At, v.Tint }, new object?[] { null, null, null });
            Takes<ExoticNullable>("{}", v => v.Count, null);
            RoundTrips(() => new ExoticNullable { Count = 1, At = new Vector3(1, 2, 3), Tint = ExoticColor.Green, Text = "x" });

            foreach (var text in new[] { "Read, Write", "3", "\"Read, Write\"" }) Takes<ExoticFlags>(text, v => v, ExoticFlags.Read | ExoticFlags.Write);
            Refuses<ExoticFlags>("Read, Fly", "Read");
            Gives("a combination", () => ExoticFlags.Read | ExoticFlags.Write, "Read, Write");
            Gives("an unknown number", () => (ExoticFlags)64, "64");
            RoundTrips(() => ExoticFlags.Read | ExoticFlags.Run);
            RoundTrips(() => new EngineTypeBox<ExoticFlags> { Value = ExoticFlags.Read | ExoticFlags.Run });

            Takes<ExoticNotCollection>("{Size: 5}", v => v.Size, 5);
            Gives("its members", () => new ExoticNotCollection { Size = 5 }, "{Size:5}");
            Add("IEnumerable<int> gives a part of an endless sequence", async binding =>
            {
                EngineTypeSlot<IEnumerable<int>>.Value = Endless();
                var (status, text) = await EngineTypeCases.CallAsync(Tools<IEnumerable<int>>(binding), "Give", "{}");
                return status == ResponseStatus.Success && text.Contains("it may be endless", StringComparison.Ordinal) && text.Contains("\n0\n1\n2\n", StringComparison.Ordinal) && text.Length < 200_000
                    ? null : $"{status}: {text[..Math.Min(text.Length, 300)]}";
            });
        }

        static void Declared() { }

        static IEnumerable<int> Endless()
        {
            for (var i = 0; ; i++) yield return i;
        }
    }
}

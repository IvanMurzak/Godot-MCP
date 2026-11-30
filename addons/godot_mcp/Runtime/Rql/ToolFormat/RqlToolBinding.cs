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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.Godot.MCP.Data;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using MethodUtils = com.IvanMurzak.ReflectorNet.Utils.MethodUtils;
using Rql;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat
{
    /// <summary>
    /// RQL is the data layer of every tool (McpPlugin <see cref="IToolBinding"/>), in place of ReflectorNet (mirrors
    /// Unity-MCP's RqlToolBinding). One type model, one set of adapters and one literal syntax for rql-query / rql-mutate and for every
    /// other tool:
    /// <list type="bullet">
    /// <item>schema: simple parameters (text, number, bool, enum, lists of those) are plain JSON schema; every other parameter
    /// is an RQL value given as text, its type described once per tool from RQL's type model and adapters;</item>
    /// <item>arguments: evaluated by RQL (literals, <c>ref("Node3D#12")</c>, <c>godot.find("Name")</c>) and coerced with
    /// the same rules as <c>set</c>;</item>
    /// <item>results: returned values are shown as RQL query results; JSON results as compact text.</item>
    /// </list>
    /// </summary>
    public sealed class RqlToolBinding : IToolBinding
    {
        /// <summary>The editor's binding (over the editor engine, <c>RqlInstaller</c>); a game builds its own (<see cref="GodotRqlRuntime"/>).</summary>
        public static readonly RqlToolBinding Instance = new RqlToolBinding();

        public RqlToolBinding() { }

        public RqlToolBinding(Func<RqlEngine> engine, Func<Func<object?>, object?>? mainThread)
        {
            EngineProvider = engine;
            MainThreadRunner = mainThread;
        }

        /// <summary>Install the editor's binding as the data layer of every tool on <paramref name="tools"/>.</summary>
        public static void Apply(IToolManager? tools, ToolTextEscaping escaping) => Instance.Install(tools, escaping);

        /// <summary>Install this binding as the data layer of every tool on <paramref name="tools"/> (RQL is the only one).</summary>
        public void Install(IToolManager? tools, ToolTextEscaping escaping)
        {
            Escaping = escaping;
            if (tools == null) return;
            Prebuild(tools);
            tools.ToolBinding = this;
        }

        /// <summary>
        /// Build every tool's signature now, on the calling (main) thread, before the binding is installed. McpPlugin asks
        /// for a signature inside a locked Lazy, and building one waits for the main thread: a tools/list on a background
        /// thread would otherwise hold that lock while the main thread (a tools window reading the schema) waits on it.
        /// Prebuilt signatures come from the cache without touching the main thread.
        /// </summary>
        private void Prebuild(IToolManager tools)
        {
            foreach (var tool in tools.GetAllTools())
                if (tool is RunTool run && run.Method != null)
                {
                    // The class member is ReflectorNet's description, the one McpPlugin passes. A failure here is left to
                    // McpPlugin's guarded Describe (it logs and keeps ReflectorNet's signature for that tool).
                    try { Describe(run.Name, run.Method, run.Description); }
                    catch (Exception) { }
                }
        }

        private CompactText _compact = new CompactText(ToolTextEscaping.Minimal);

        /// <summary>How quoted text in results is escaped (Minimal keeps non-ASCII and most characters as they are).</summary>
        public ToolTextEscaping Escaping
        {
            get => _compact.Escaping;
            set { if (value != _compact.Escaping) _compact = new CompactText(value); }
        }

        private const string TypesHeader =
            "Argument types — give these arguments as RQL values (as in rql-mutate): {key: value, …}, [a, b], \"text\", 1.5, true, " +
            "ref(\"Node3D#12\") from a query result, godot.find(\"Name\"); leave out keys you do not need:";

        private readonly ConcurrentDictionary<MethodInfo, ToolSignature> _signatures = new ConcurrentDictionary<MethodInfo, ToolSignature>();

        /// <summary>
        /// The engine the binding evaluates arguments and presents results with: the editor assigns <c>RqlGodot.Engine</c> at
        /// install, a game its runtime engine (<see cref="GodotRqlRuntime"/>); tests assign a plain engine.
        /// </summary>
        public Func<RqlEngine>? EngineProvider { get; set; }

        /// <summary>
        /// Runs a callback on the Godot main thread (Godot objects are touched while building schemas, evaluating
        /// arguments and presenting results): the dispatcher in the editor and in a game; null = run inline (tests).
        /// </summary>
        public Func<Func<object?>, object?>? MainThreadRunner { get; set; }

        private RqlEngine Engine => (EngineProvider ?? throw new InvalidOperationException("RQL engine is not installed"))();

        private T OnMain<T>(Func<T> f) => MainThreadRunner == null ? f() : (T)MainThreadRunner(() => f())!;

        // ------------------------------------------------------------ schema

        public ToolSignature? Describe(string toolName, MethodInfo method, string? description) =>
            _signatures.GetOrAdd(method, m => OnMain(() => Build(m, description)));

        /// <summary>Forget cached signatures (after modules / adapters change).</summary>
        public void Reset()
        {
            _signatures.Clear();
        }

        private ToolSignature Build(MethodInfo method, string? description)
        {
            var writer = new TypeWriter(Engine);
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var p in AgentParameters(method))
            {
                var text = (p.GetCustomAttribute<RqlArgumentAttribute>()?.Description ?? p.GetCustomAttribute<DescriptionAttribute>()?.Description)?.Trim();
                var schema = Simple(p.ParameterType);
                if (schema == null)
                {
                    schema = new JsonObject { ["type"] = "string" };
                    text = (text == null ? "" : text + " ") + "RQL: " + writer.Ref(p.ParameterType);
                }
                if (!string.IsNullOrEmpty(text)) schema["description"] = text;
                properties[p.Name!] = schema;
                // Required = no default, not [Optional] and not nullable (int? or an NRT-annotated string? / NodeRef?),
                // the same rule as ReflectorNet's JSON layer; an omitted nullable argument reaches the method as null.
                if (!p.HasDefaultValue && !p.IsOptional && !MethodUtils.IsParameterNullable(p)) required.Add(p.Name);
            }
            var block = writer.Block();
            foreach (var kv in properties)
                if (kv.Value is JsonObject schema && schema["description"] is JsonValue d && d.TryGetValue<string>(out var text))
                    schema["description"] = writer.Resolve(text);
            var input = new JsonObject { ["type"] = "object", ["properties"] = properties };
            if (required.Count > 0) input["required"] = required;
            var full = block.Length == 0 ? description : string.IsNullOrWhiteSpace(description) ? block : description!.TrimEnd() + "\n\n" + block;
            return new ToolSignature(full, input, outputSchema: null);
        }

        private static IEnumerable<ParameterInfo> AgentParameters(MethodInfo method) =>
            method.GetParameters().Where(p => p.GetCustomAttribute<RequestIDAttribute>() == null && p.ParameterType != typeof(CancellationToken));

        private enum Scalar { None, Text, Bool, Enum, Int, Float }

        /// <summary>The scalar kind of <paramref name="t"/> (already unwrapped from Nullable), shared by the schema and the type text.</summary>
        private static Scalar ScalarOf(Type t)
        {
            if (t == typeof(string) || t == typeof(char)) return Scalar.Text;
            if (t == typeof(bool)) return Scalar.Bool;
            if (t.IsEnum) return Scalar.Enum;
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Byte: case TypeCode.SByte: case TypeCode.Int16: case TypeCode.UInt16:
                case TypeCode.Int32: case TypeCode.UInt32: case TypeCode.Int64: case TypeCode.UInt64:
                    return Scalar.Int;
                case TypeCode.Single: case TypeCode.Double: case TypeCode.Decimal:
                    return Scalar.Float;
                default:
                    return Scalar.None;
            }
        }

        /// <summary>Plain JSON schema for text, numbers, bools, enums and lists of those; null for anything else.</summary>
        private static JsonObject? Simple(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            switch (ScalarOf(t))
            {
                case Scalar.Text: return new JsonObject { ["type"] = "string" };
                case Scalar.Bool: return new JsonObject { ["type"] = "boolean" };
                case Scalar.Enum: return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Enum.GetNames(t).Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()) };
                case Scalar.Int: return new JsonObject { ["type"] = "integer" };
                case Scalar.Float: return new JsonObject { ["type"] = "number" };
            }
            var element = t.IsArray ? t.GetElementType() : t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>) ? t.GetGenericArguments()[0] : null;
            return element != null && Simple(element) is JsonObject item ? new JsonObject { ["type"] = "array", ["items"] = item } : null;
        }

        /// <summary>Types of one tool as RQL text: inline refs plus a block that describes each named type once.</summary>
        private sealed class TypeWriter
        {
            private readonly RqlEngine _engine;
            private readonly List<Type> _named = new List<Type>();
            private readonly Dictionary<Type, string> _names = new Dictionary<Type, string>();

            public TypeWriter(RqlEngine engine) { _engine = engine; }

            public string Ref(Type t, int depth = 0)
            {
                t = Nullable.GetUnderlyingType(t) ?? t;
                if (depth > 8) return "any";
                switch (ScalarOf(t))
                {
                    case Scalar.Text: return "string";
                    case Scalar.Bool: return "bool";
                    case Scalar.Enum: return string.Join("|", Enum.GetNames(t));
                    case Scalar.Int: return "int";
                    case Scalar.Float: return "float";
                }
                if (t == typeof(object) || t == typeof(JsonElement) || t == typeof(JsonNode)) return "any";
                var info = _engine.Types.Info(t);
                if (info.Description == null)
                {
                    if (info.Kind == TypeKind.List && info.ElementType != null) return "[" + Ref(info.ElementType, depth + 1) + "]";
                    if (info.Kind == TypeKind.Map && info.ElementType != null) return "{" + Ref(info.KeyType ?? typeof(string), depth + 1) + ": " + Ref(info.ElementType, depth + 1) + "}";
                }
                if (!_named.Contains(t)) _named.Add(t);
                if (info.Description == null && !typeof(global::Godot.GodotObject).IsAssignableFrom(t))
                    foreach (var type in Shapes(t, info).SelectMany(keys => keys).Select(k => k.type).Distinct()) Ref(type, depth + 1); // name the key types too
                return Placeholder(t);
            }

            // Names are final only when every type is known (clashes rename all types involved): refs use a placeholder.
            private static string Placeholder(Type t) => "\u0001" + t.AssemblyQualifiedName + "\u0002";

            /// <summary>
            /// The sets of keys an object literal of the type may name together: the writable members, or one per constructor RQL
            /// binds (<see cref="RqlEngine.LiteralShapes"/>). A type RQL builds no literal of has its writable members.
            /// </summary>
            private IEnumerable<IEnumerable<(string name, Type type, string? description)>> Shapes(Type t, global::Rql.Execution.TypeInfo info)
            {
                var shapes = _engine.LiteralShapes(t);
                if (shapes.Count == 0) return new[] { info.Members.Where(m => m.CanWrite && !m.ExplicitOnly).Select(m => (m.Name, m.Type, Description(m, null))) };
                return shapes.Select(keys => keys.Where(k => k.Parameter != null || k.Member?.ExplicitOnly != true).Select(k => (k.Name, k.Type, Description(k.Member, k.Parameter))));
            }

            private static string? Description(MemberAccessor? member, ParameterInfo? parameter) => member?.Description
                ?? member?.Member?.GetCustomAttribute<DescriptionAttribute>()?.Description
                ?? parameter?.GetCustomAttribute<DescriptionAttribute>()?.Description;

            public string Block()
            {
                var assigned = TypeNames.Assign(_named.Select(TypeNames.FullName));
                foreach (var t in _named) _names[t] = assigned[TypeNames.FullName(t)];
                if (_named.Count == 0) return "";
                var sb = new StringBuilder(TypesHeader).Append('\n');
                foreach (var t in _named.ToList())
                {
                    var info = _engine.Types.Info(t);
                    sb.Append(_names[t]);
                    if (info.Description != null) sb.Append(" — ").Append(info.Description);
                    else if (typeof(global::Godot.GodotObject).IsAssignableFrom(t))
                        sb.Append(" — ref(\"").Append(info.ShortName).Append("#12\") from a query")
                          .Append(typeof(global::Godot.Node).IsAssignableFrom(t) ? ", godot.find(\"Name\") or a node path \"Root/Child\"" : "")
                          .Append(typeof(global::Godot.Resource).IsAssignableFrom(t) ? " or a resource path \"res://…\"" : "");
                    else
                    {
                        sb.Append(' ').Append(string.Join(" or ", Shapes(t, info).Select(keys => "{" + string.Join(", ", keys.Select(k =>
                            k.name + " " + Ref(k.type, 1) + (string.IsNullOrWhiteSpace(k.description) ? "" : " (" + k.description!.Trim() + ")"))) + "}").Distinct()));
                        var typeDescription = t.GetCustomAttribute<DescriptionAttribute>()?.Description;
                        if (!string.IsNullOrWhiteSpace(typeDescription)) sb.Append(" — ").Append(typeDescription!.Trim());
                    }
                    sb.Append('\n');
                }
                return Resolve(sb.ToString().TrimEnd());
            }

            /// <summary>Text with final type names in place of the placeholders (names are final after <see cref="Block"/>).</summary>
            public string Resolve(string text)
            {
                foreach (var kv in _names) text = text.Replace(Placeholder(kv.Key), kv.Value);
                // A type first met while writing the block (beyond the discovery depth): its plain short name.
                return Regex.Replace(text, "\u0001([^\u0002]*)\u0002",
                    m => Type.GetType(m.Groups[1].Value) is Type t ? TypeModel.FriendlyName(t) : "any");
            }
        }

        // ------------------------------------------------------------ arguments

        public bool TryConvert(MethodInfo method, ParameterInfo parameter, JsonElement value, out object? converted)
        {
            converted = null;
            var type = parameter.ParameterType;
            var target = Nullable.GetUnderlyingType(type) ?? type;
            if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined)
            {
                if (target == typeof(JsonElement)) return false; // null is a value of it
                // Refused here: ReflectorNet's conversion would refuse it too, with a message about its own types.
                if (type == typeof(global::Godot.Variant))
                {
                    converted = default(global::Godot.Variant); // null is a value of it (Nil)
                    return true;
                }
                if (type.IsValueType && Nullable.GetUnderlyingType(type) == null) throw Refused(parameter, "null is not allowed", target);
                return true;
            }
            if (target == typeof(string))
            {
                converted = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
                return true;
            }
            object? result = null;
            string? error = null;
            if (!OnMain(() => TryEvaluate(value, type, out result, out error)))
                throw Refused(parameter, error, target);
            // RQL makes a T[] of a list where a T[,] is expected.
            if (result != null && !target.IsInstanceOfType(result)) throw Refused(parameter, "a " + TypeModel.FriendlyName(target) + " takes no list", target);
            converted = result;
            return true;
        }

        /// <summary>The value of <paramref name="type"/> that the agent's JSON stands for, or the reason it is none. On the main thread.</summary>
        private bool TryEvaluate(JsonElement value, Type type, out object? result, out string? error)
        {
            // A JSON string carries RQL text ("3", "Front", "{a: 1}", "ref(\"Node3D#12\")"); other JSON is RQL already.
            var isText = value.ValueKind == JsonValueKind.String;
            var text = isText ? value.GetString() ?? "" : value.GetRawText();
            // An object as a result shows it ({"$ref": "Node3D#12", "name": …}) is that object.
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("$ref", out var reference) && reference.ValueKind == JsonValueKind.String)
                text = "ref(" + JsonSerializer.Serialize(reference.GetString()) + ")";
            if (type == typeof(global::Godot.Variant) && text.Trim() == "null")
            {
                result = default(global::Godot.Variant);
                error = null;
                return true;
            }
            try
            {
                if (Engine.TryEvaluateValue(text, type, out result, out error)) return true; // the declared type: "null" is a value of a Vector3?
            }
            // A value that a collection or a setter of the engine refuses by throwing: an error of this parameter, as any refusal.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result = null;
                error = (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
                return false;
            }
            // A reference that did not resolve is an error, never a name or a path.
            if (!isText || ReferenceCall.IsMatch(text)) return false;
            // Text is a value of a Variant: a list or object literal that is refused must not become one.
            if (type == typeof(global::Godot.Variant) && text.TrimStart() is ['{' or '[', ..] && IsExpression(text)) return false;
            // Not an expression (e.g. "Root/Lamp" reads as a division): the text itself is the value.
            if (Engine.TryEvaluateValue(JsonSerializer.Serialize(text), type, out result, out var textError)) return true;
            // No expression ("res://x.tres"), or one of nothing ("Root/Lamp"): the reason is why the text is refused.
            if (text.TrimStart() is not (['{' or '[', ..]) && (error == "the value is missing" || !IsExpression(text))) error = textError;
            return false;
        }

        private static bool IsExpression(string text)
        {
            try { global::Rql.RqlParser.ParseValue(text); return true; }
            catch (Exception) { return false; }
        }

        private static readonly Regex ReferenceCall = new Regex(@"^\s*(ref|godot\.find)\s*\(\s*[""']", RegexOptions.CultureInvariant);

        private ArgumentException Refused(ParameterInfo parameter, string? error, Type target) =>
            new ArgumentException($"'{parameter.Name}': {WithExpected(error, target)}");

        private string WithExpected(string? error, Type target) => $"{error?.TrimEnd('.')}. Expected {OnMain(() => TypeText(target))}";

        // ------------------------------------------------------------ JSON of Godot values (GodotJsonConverter)

        /// <summary>The value of <paramref name="type"/> that <paramref name="json"/> stands for, converted as a tool argument is.</summary>
        internal object? FromJson(JsonElement json, Type type)
        {
            object? result = null;
            string? error = null;
            // ReflectorNet makes JSON of a prompt's text first: a number or bool may be the text of a name.
            bool Evaluate() => TryEvaluate(json, type, out result, out error)
                || json.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
                    && TryEvaluate(JsonSerializer.SerializeToElement(json.GetRawText()), type, out result, out _);
            var ok = IsPlainStruct(type) && IsPlainData(json) ? Evaluate() : OnMain(Evaluate);
            return ok ? result : throw new JsonException(WithExpected(error, type));
        }

        /// <summary>The JSON of <paramref name="value"/> as a query result shows it: "(1, 2, 3)", {"$ref": "Node3D#12", "name": …}, a list.</summary>
        internal JsonNode? ToJson(object value) => IsPlainStruct(value.GetType()) ? PresentJson(value) : OnMain(() => PresentJson(value));

        // Values of a list are converted one by one: numbers do not wait for the main thread (a frame each). The engine is thread-safe.
        private static bool IsPlainStruct(Type type) =>
            type.IsValueType && type != typeof(global::Godot.Variant) && type != typeof(global::Godot.Callable) && type != typeof(global::Godot.Signal);

        // No expression that could touch a Godot object: JSON lists and objects are literals; text is a tuple, a list or a hex color.
        private static bool IsPlainData(JsonElement json) => json.ValueKind != JsonValueKind.String || PlainData.IsMatch(json.GetString()!);

        private static readonly Regex PlainData = new Regex(@"^\s*([(\[][-+0-9.,eE\s()\[\]]*|#[0-9a-fA-F]+)$", RegexOptions.CultureInvariant);

        private JsonNode? PresentJson(object value)
        {
            if (IsNull(value)) return new JsonObject { ["variantType"] = "Nil" }; // null is no JSON of a struct
            var presented = Engine.Present(value, expand: 0); // an object is its reference, also in the editor (whole values write its members)
            // One that is no node or resource has no name to be summed up by, and its members are written instead.
            if (value is global::Godot.GodotObject && value.GetType().Assembly == typeof(global::Godot.GodotObject).Assembly
                && presented.Items is { Count: 1 } one && one[0] is JsonObject members && !members.ContainsKey("$ref"))
                return new JsonObject { ["$ref"] = Engine.RefOf(value) };
            if (!presented.Ok) throw new JsonException(Show(presented));
            if (presented.HasValue) return presented.Value;
            if (Engine.Types.Info(value.GetType()).Kind != TypeKind.List) return presented.Items?.FirstOrDefault();
            var list = new JsonArray(presented.Items!.ToArray());
            if (presented.Total > list.Count) list.Add("…+" + (presented.Total - list.Count)); // as RQL marks a shortened nested list
            return list;
        }

        /// <summary>One type as the agent sees it in a tool's schema (for error messages).</summary>
        private string TypeText(Type type)
        {
            var writer = new TypeWriter(Engine);
            var inline = writer.Ref(type);
            var block = writer.Block();
            var name = writer.Resolve(inline);
            var line = block.Split('\n').Skip(1).FirstOrDefault(l => l.StartsWith(name + " ", StringComparison.Ordinal));
            return line ?? name;
        }

        // ------------------------------------------------------------ results

        public ResponseCallTool? Result(MethodInfo method, object? value)
        {
            switch (value)
            {
                case null:
                    return null;
                case ResponseCallTool response:
                    if (response.StructuredContent == null) return null;
                    var node = response.StructuredContent is JsonObject o && o.Count == 1 && o.ContainsKey("result") ? o["result"] : response.StructuredContent;
                    response.StructuredContent = null;
                    // The rendered text replaces the text blocks only: image / audio / resource blocks are kept, in order.
                    var content = new List<ContentBlock> { Text(_compact.Render(node)) };
                    if (response.Content != null)
                        content.AddRange(response.Content.Where(c => c.Type != com.IvanMurzak.McpPlugin.Common.Consts.ContentType.Text));
                    response.Content = content;
                    return response;
                case string s:
                    return ResponseCallTool.Success(s);
                case ScriptExecuteResult script:
                    // csharp-exec: "Type: value" (the plain value presented like any result), then what the code printed.
                    var shown = script.TypeName == null ? "Success" : script.TypeName + ": " + ScriptValue(script);
                    if (script.Logs is { Count: > 0 } logs)
                        shown += "\nlogs:\n" + string.Join("\n", logs);
                    return ResponseCallTool.Success(shown);
                default:
                    return OnMain(() => Present(value, out var text) ? ResponseCallTool.Success(text) : ResponseCallTool.Error(text));
            }
        }

        /// <summary>A Variant that holds nothing (Nil, a freed object): an adapter cannot encode a value as null.</summary>
        private static bool IsNull(object value) => value is global::Godot.Variant variant && GodotVariants.ToClr(variant) == null;

        /// <summary>
        /// <paramref name="value"/> as RQL text: one object (not a list) as the object itself, without a "1 result" header;
        /// a list as rows. False (with the error text) when RQL could not present it. On the main thread.
        /// </summary>
        private bool Present(object value, out string text)
        {
            if (IsNull(value))
            {
                text = "null";
                return true;
            }
            var presented = Engine.Present(value);
            if (!presented.Ok) { text = Show(presented); return false; }
            text = Engine.Types.Info(value.GetType()).Kind != TypeKind.List && presented.Items is { Count: 1 } one
                ? AgentFormat.Cell(one[0])
                : Show(presented);
            return true;
        }

        /// <summary>A csharp-exec value: a scalar as itself, anything else presented, cut at the result's limit.</summary>
        private string ScriptValue(ScriptExecuteResult script)
        {
            var text = script.Result switch
            {
                null => "null",
                string s => s,
                bool b => b ? "true" : "false",
                IFormattable f when f.GetType().IsPrimitive || f is decimal || f.GetType().IsEnum => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                var value => OnMain(() => Present(value, out var presented) ? presented : "<" + presented + ">"),
            };
            return Clip(text, script.MaxValueChars);
        }

        /// <summary><paramref name="text"/> cut at <paramref name="limit"/> characters (0 = none), the way Code-Exec clips its output.</summary>
        internal static string Clip(string text, int limit)
        {
            if (limit <= 0 || text.Length <= limit) return text;
            var keep = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
            return text.Substring(0, keep) + "... [truncated: " + keep + " of " + text.Length + " characters shown; return a count, a summary or a slice]";
        }

        /// <summary>
        /// A presented value as text: a list of flat objects as rows ("2 results / name|count / a|1 …", like rql-query
        /// output, keys once instead of on every line); anything else in RQL's agent format.
        /// </summary>
        internal string Show(QueryResult r)
        {
            if (r.Ok && r.Items is { } items && CompactText.FlatColumns(items, v => v != null) is List<string> columns)
            {
                // One column would read like a list of plain values: keep the "{k:v}" item lines then.
                if (columns.Count < 2) return AgentFormat.Render(r, OutputFormat.Table);
                var sb = new StringBuilder();
                sb.Append(items.Count).Append(" results");
                if (r.Total is long total && total > items.Count) sb.Append(" (of ").Append(total).Append(')');
                sb.Append('\n').Append(string.Join("|", columns));
                foreach (var row in items.OfType<JsonObject>())
                    sb.Append('\n').Append(string.Join("|", columns.Select(c => row.TryGetPropertyValue(c, out var v) ? _compact.RowCell(v) : "")));
                return sb.ToString();
            }
            return AgentFormat.Render(r, OutputFormat.Table);
        }

        private static ContentBlock Text(string text) => new ContentBlock { Type = com.IvanMurzak.McpPlugin.Common.Consts.ContentType.Text, Text = text };
    }
}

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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    /// <summary>
    /// Variant ⇄ CLR value conversion for the <c>props</c> map and <c>CallMethod</c>: Godot properties (including GDScript
    /// script variables and GDExtension properties, which have no C# member) are read with <see cref="GodotObject.Get"/>
    /// and written with <see cref="GodotObject.Set"/>, so RQL sees them as typed CLR values.
    /// </summary>
    internal static class GodotVariants
    {
        /// <summary>The CLR value of a Variant (null for Nil and a freed object); a Godot array reads as a live view of the values its Variants hold.</summary>
        public static object? ToClr(Variant v) => v.VariantType switch
        {
            Variant.Type.Nil => null,
            Variant.Type.Array => Elements(v.AsGodotArray()),
#if !GODOT4_5_OR_GREATER // a wrapper around the memory of a freed object
            Variant.Type.Object when !GodotExpressions.IsValid(v) => null,
#endif
            _ => v.Obj,
        };

        /// <summary>Whether <see cref="ToClr"/> is not null, without reading a value that cannot be.</summary>
        public static bool HasValue(Variant v) => v.VariantType != Variant.Type.Nil && (v.VariantType != Variant.Type.Object || ToClr(v) != null);

        /// <summary>
        /// A Godot array as RQL lists it: the held values instead of Variant structs (whose only members are VariantType and Obj),
        /// so <c>get props["items"] | select props["name"]</c> reaches the elements (read-only: assign the whole list to change it).
        /// </summary>
        public static ConvertingList<Variant> Elements(global::Godot.Collections.Array array) => new ConvertingList<Variant>(array, ToClr);

        /// <summary>A Variant holding <paramref name="value"/>; RQL lists / object literals become Godot arrays / dictionaries.</summary>
        public static Variant ToVariant(object? value)
        {
            switch (value)
            {
                case null: return default;
                case Variant v: return v;
                case bool b: return b;
                case string s: return s;
                case int i: return i;
                case long l: return l;
                case double d: return d;
                case float f: return f;
                case byte or sbyte or short or ushort or uint: return Convert.ToInt64(value, CultureInfo.InvariantCulture);
                case ulong ul: return unchecked((long)ul);
                case decimal m: return (double)m;
                case Enum e: return Convert.ToInt64(e, CultureInfo.InvariantCulture);
                case Vector2 x: return x;
                case Vector2I x: return x;
                case Vector3 x: return x;
                case Vector3I x: return x;
                case Vector4 x: return x;
                case Vector4I x: return x;
                case Rect2 x: return x;
                case Rect2I x: return x;
                case Transform2D x: return x;
                case Plane x: return x;
                case Quaternion x: return x;
                case Aabb x: return x;
                case Basis x: return x;
                case Transform3D x: return x;
                case Projection x: return x;
                case Color x: return x;
                case Rid x: return x;
                case Callable x: return x;
                case Signal x: return x;
                case StringName x: return x;
                case NodePath x: return x;
                case GodotObject x: return x;
                case global::Godot.Collections.Array x: return x;
                case ConvertingList<Variant> { Inner: global::Godot.Collections.Array x }: return x.Duplicate();
                case global::Godot.Collections.Dictionary x: return x;
                case byte[] x: return x;
                case int[] x: return x;
                case long[] x: return x;
                case float[] x: return x;
                case double[] x: return x;
                case string[] x: return x;
                case Vector2[] x: return x;
                case Vector3[] x: return x;
                case Vector4[] x: return x;
                case Color[] x: return x;
                case IDictionary map:
                {
                    var dictionary = new global::Godot.Collections.Dictionary();
                    foreach (DictionaryEntry entry in map) dictionary[ToVariant(entry.Key)] = ToVariant(entry.Value);
                    return dictionary;
                }
                case IEnumerable list:
                {
                    var array = new global::Godot.Collections.Array();
                    foreach (var item in list) array.Add(ToVariant(item));
                    return array;
                }
                default:
                    throw new ArgumentException($"a {value.GetType().Name} cannot be stored in a Godot property");
            }
        }

        /// <summary>
        /// The CLR type RQL coerces a value to before it is written to a Godot property of <paramref name="type"/>
        /// (<paramref name="hint"/> / <paramref name="hintString"/> narrow object properties to Resource / Node).
        /// </summary>
        public static Type ClrType(Variant.Type type, PropertyHint hint = PropertyHint.None, string? hintString = null) => type switch
        {
            Variant.Type.Bool => typeof(bool),
            Variant.Type.Int => typeof(long),
            Variant.Type.Float => typeof(double),
            Variant.Type.String => typeof(string),
            Variant.Type.Vector2 => typeof(Vector2),
            Variant.Type.Vector2I => typeof(Vector2I),
            Variant.Type.Rect2 => typeof(Rect2),
            Variant.Type.Rect2I => typeof(Rect2I),
            Variant.Type.Vector3 => typeof(Vector3),
            Variant.Type.Vector3I => typeof(Vector3I),
            Variant.Type.Transform2D => typeof(Transform2D),
            Variant.Type.Vector4 => typeof(Vector4),
            Variant.Type.Vector4I => typeof(Vector4I),
            Variant.Type.Plane => typeof(Plane),
            Variant.Type.Quaternion => typeof(Quaternion),
            Variant.Type.Aabb => typeof(Aabb),
            Variant.Type.Basis => typeof(Basis),
            Variant.Type.Transform3D => typeof(Transform3D),
            Variant.Type.Projection => typeof(Projection),
            Variant.Type.Color => typeof(Color),
            Variant.Type.StringName => typeof(StringName),
            Variant.Type.NodePath => typeof(NodePath),
            Variant.Type.Rid => typeof(Rid),
            Variant.Type.Callable => typeof(Callable),
            Variant.Type.Object => hint == PropertyHint.ResourceType ? typeof(Resource)
                : hint == PropertyHint.NodeType ? typeof(Node) : typeof(GodotObject),
            Variant.Type.Dictionary => typeof(global::Godot.Collections.Dictionary),
            Variant.Type.Array => TypedArrayType(hint, hintString),
            Variant.Type.PackedByteArray => typeof(byte[]),
            Variant.Type.PackedInt32Array => typeof(int[]),
            Variant.Type.PackedInt64Array => typeof(long[]),
            Variant.Type.PackedFloat32Array => typeof(float[]),
            Variant.Type.PackedFloat64Array => typeof(double[]),
            Variant.Type.PackedStringArray => typeof(string[]),
            Variant.Type.PackedVector2Array => typeof(Vector2[]),
            Variant.Type.PackedVector3Array => typeof(Vector3[]),
            Variant.Type.PackedVector4Array => typeof(Vector4[]),
            Variant.Type.PackedColorArray => typeof(Color[]),
            Variant.Type.Signal => typeof(Signal),
            _ => typeof(object), // Nil (a Variant property)
        };

        // A typed array of resources or nodes (Array[Resource], Array[Texture2D], Array[Node3D], a script class) takes a list of
        // them: RQL then builds each object literal as a typed literal and resolves refs, which an untyped Array would keep raw.
        // Memoized: ClrType is read per row / per key / per call argument, and a hint string's answer is fixed for the session.
        private static Type TypedArrayType(PropertyHint hint, string? hintString) =>
            string.IsNullOrEmpty(hintString)
                ? typeof(global::Godot.Collections.Array)
                : _typedArrayTypes.GetOrAdd((hint, hintString!), key => ResolveTypedArrayType(key.hint, key.hintString));

        private static readonly ConcurrentDictionary<(PropertyHint hint, string hintString), Type> _typedArrayTypes = new();

        private static Type ResolveTypedArrayType(PropertyHint hint, string hintString)
        {
            if (GodotTypedArrayHint.ObjectElement((int)hint, hintString) is not { } element) return typeof(global::Godot.Collections.Array);
            // GodotTypes knows Godot classes, the project's C# script classes and extensions; a GDScript class_name resolves to
            // GodotObject and relies on the element hint.
            if (element.elementHint == (int)PropertyHint.NodeType) return typeof(List<Node>);
            if (element.elementHint == (int)PropertyHint.ResourceType) return typeof(List<Resource>);
            var type = GodotTypes.GodotObjectType(element.className);
            if (typeof(Node).IsAssignableFrom(type)) return typeof(List<Node>);
            if (typeof(Resource).IsAssignableFrom(type)) return typeof(List<Resource>);
            return typeof(global::Godot.Collections.Array);
        }

        /// <summary>
        /// The one property-usage rule: a real property (not a category / group / subgroup header) that is stored — or,
        /// unless <paramref name="storageOnly"/>, at least shown in the inspector.
        /// </summary>
        public static bool IsExposed(PropertyUsageFlags usage, bool storageOnly)
        {
            if (IsHeader(usage)) return false;
            return (usage & (storageOnly ? PropertyUsageFlags.Storage : PropertyUsageFlags.Storage | PropertyUsageFlags.Editor)) != 0;
        }

        /// <summary>A category / group / subgroup header of a property list (not a property).</summary>
        public static bool IsHeader(PropertyUsageFlags usage) =>
            (usage & (PropertyUsageFlags.Category | PropertyUsageFlags.Group | PropertyUsageFlags.Subgroup)) != 0;

        /// <summary>
        /// Write property <paramref name="key"/>. A typed array property (Array[Font], Array[Resource] …) refuses an untyped
        /// Array without an error: a copy of the current, typed one is filled instead, and an element of the wrong type (which
        /// Godot refuses) throws, so the whole write fails (rollback).
        /// </summary>
        public static void SetProperty(GodotObject o, string key, Variant variant)
        {
            var current = o.Get(key);
            if (current.VariantType == Variant.Type.Array && variant.VariantType == Variant.Type.Array)
            {
                var source = variant.AsGodotArray();
                var typed = current.AsGodotArray().Duplicate(false);
                typed.Clear();
                foreach (var element in source) typed.Add(element);
                if (typed.Count != source.Count)
                    throw new ArgumentException($"'{key}' is a typed array; an element does not match its element type");
                variant = typed;
            }
            o.Set(key, variant);
        }

        /// <summary>One Godot property of an object: its Variant type and hint.</summary>
        public readonly struct GodotProperty
        {
            public GodotProperty(Variant.Type type, PropertyHint hint, string hintString) { Type = type; Hint = hint; HintString = hintString; }
            public Variant.Type Type { get; }
            public PropertyHint Hint { get; }
            public string HintString { get; }
            public Type ClrType => ClrType(Type, Hint, HintString);
        }

        /// <summary>
        /// A property scripts can read and write that is neither stored nor shown in the inspector (usage none), such as
        /// Node3D <c>rotation_degrees</c> or <c>global_position</c>: reachable by name in <c>props["…"]</c> (not listed among its
        /// keys); null when <paramref name="o"/> has no such property.
        /// </summary>
        public static GodotProperty? ScriptOnlyProperty(GodotObject o, string name) =>
            !string.IsNullOrEmpty(name) && ScriptOnlyProperties(o).TryGetValue(name, out var info) ? info : (GodotProperty?)null;

        // Script-only properties kept out of props: node plumbing with its own checked member (name: the sibling check), or
        // none (owner, scene_file_path, multiplayer) — a raw write would skip the checks and the undo snapshot.
        private static readonly HashSet<string> ScriptOnlyExcluded = new HashSet<string>(StringComparer.Ordinal)
            { "name", "owner", "scene_file_path", "multiplayer", "unique_name_in_owner" };

        // The script-only properties of an object by name, made once per query scope (like the props table).
        private static Dictionary<string, GodotProperty> ScriptOnlyProperties(GodotObject o) => Scoped(("script-only", o.GetInstanceId()), () =>
        {
            var table = new Dictionary<string, GodotProperty>(StringComparer.Ordinal);
            foreach (var info in o.GetPropertyList())
            {
                var usage = (PropertyUsageFlags)info["usage"].AsInt64();
                var name = info["name"].AsString();
                if (name.Length == 0 || IsHeader(usage) || IsExposed(usage, storageOnly: false) || table.ContainsKey(name)
                    || ScriptOnlyExcluded.Contains(name) || name.StartsWith("process_thread_", StringComparison.Ordinal)) continue;
                table[name] = new GodotProperty((Variant.Type)info["type"].AsInt64(), (PropertyHint)info["hint"].AsInt64(), info["hint_string"].AsString());
            }
            return table;
        });

        /// <summary>The names of the properties <see cref="IsExposed"/> accepts, in the object's order.</summary>
        public static IEnumerable<string> PropertyNames(GodotObject o, bool storageOnly)
        {
            foreach (var info in o.GetPropertyList())
                if (IsExposed((PropertyUsageFlags)info["usage"].AsInt64(), storageOnly) && info["name"].AsString() is { Length: > 0 } name)
                    yield return name;
        }

        // The props table of each object (instance id -> name -> info), cached while a query scope is open: a query asks
        // for the keys, the entry type, "has" and the validation of the same object many times. Outside a scope nothing is
        // cached (a property list can change with the object's state, e.g. a ShaderMaterial's shader parameters).
        private static Dictionary<ulong, Dictionary<string, GodotProperty>>? _tables;
        private static Dictionary<object, object>? _scoped;
        private static int _scopes;

        /// <summary>Cache property tables until the returned scope is disposed (one RQL query / mutation).</summary>
        public static IDisposable QueryScope()
        {
            if (_scopes++ == 0)
            {
                _tables = new Dictionary<ulong, Dictionary<string, GodotProperty>>();
                _scoped = new Dictionary<object, object>();
            }
            return new Scope();
        }

        private sealed class Scope : IDisposable
        {
            private bool _done;
            public void Dispose()
            {
                if (_done) return;
                _done = true;
                if (--_scopes == 0) { _tables = null; _scoped = null; }
            }
        }

        /// <summary>Drop what the open query scope cached: a statement of the request changed the editor, the next one reads afresh.</summary>
        public static void ClearScope()
        {
            _tables?.Clear();
            _scoped?.Clear();
        }

        /// <summary>
        /// <paramref name="make"/>'s value for <paramref name="key"/>, made once while a query scope is open (like the property
        /// tables), every time outside one.
        /// </summary>
        public static T Scoped<T>(object key, Func<T> make) where T : class
        {
            if (_scoped == null) return make();
            if (_scoped.TryGetValue(key, out var cached) && cached is T hit) return hit;
            var made = make();
            _scoped[key] = made;
            return made;
        }

        /// <summary>The exposed (stored or inspector) properties of <paramref name="o"/>, by name, in the object's order.</summary>
        public static Dictionary<string, GodotProperty> Properties(GodotObject o)
        {
            var id = o.GetInstanceId();
            if (_tables != null && _tables.TryGetValue(id, out var cached)) return cached;
            var table = new Dictionary<string, GodotProperty>(StringComparer.Ordinal);
            foreach (var info in o.GetPropertyList())
            {
                if (!IsExposed((PropertyUsageFlags)info["usage"].AsInt64(), storageOnly: false)) continue;
                var name = info["name"].AsString();
                if (name.Length == 0 || table.ContainsKey(name)) continue;
                table[name] = new GodotProperty((Variant.Type)info["type"].AsInt64(), (PropertyHint)info["hint"].AsInt64(), info["hint_string"].AsString());
            }
            if (_tables != null) _tables[id] = table;
            return table;
        }
    }
}

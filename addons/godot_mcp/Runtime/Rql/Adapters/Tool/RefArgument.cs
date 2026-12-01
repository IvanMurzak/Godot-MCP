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
using System.Globalization;
using System.Text.RegularExpressions;
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// The id forms of a <c>NodeRef</c> / <c>ResourceRef</c> tool argument, the same in the editor and in a game: an object
    /// (<c>ref("Node3D#12")</c>), <c>Class#id</c> text, an instance id (a number, or its digits as text) and
    /// <c>{instanceId, …}</c>. The object is looked up by its id (no scan) and must be a live <typeparamref name="T"/>.
    /// </summary>
    public static class RefArgument
    {
        /// <summary>A reference to any object, as RQL's <c>$ref</c> writes it: <c>Class#instance id</c>.</summary>
        public static readonly Regex Reference = new Regex(@"^(?<type>[A-Za-z_][A-Za-z0-9_.]*)#(?<id>\d+)$", RegexOptions.CultureInvariant);

        /// <summary>The instance id of an RQL <c>$ref</c> such as "Camera3D#2990639514705"; false for any other text (or id 0).</summary>
        public static bool TryParseRef(string? text, out ulong instanceId)
        {
            instanceId = 0;
            var m = Reference.Match(text ?? "");
            return m.Success && TryParseId(m.Groups["id"].Value, out instanceId);
        }

        /// <summary>Whether <paramref name="text"/> (<c>Class#id</c> or digits) names a live object; other text may be a name or a path.</summary>
        public static bool IsLiveId(string text) => (TryParseRef(text, out var id) || TryParseId(text, out id)) && GodotRqlRuntime.ObjectById(id) != null;

        private static bool TryParseId(string text, out ulong instanceId) =>
            ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out instanceId) && instanceId != 0;

        /// <summary>
        /// The instance id <paramref name="value"/> gives: Ok, Failed (an id form that names no live <typeparamref name="T"/>,
        /// with the reason) or NotHandled (no id form).
        /// </summary>
        public static AdapterOutcome TryId<T>(object? value, out ulong instanceId, out string? reason) where T : GodotObject
        {
            instanceId = 0;
            reason = null;
            switch (value)
            {
                case GodotObject o:
                    return Check<T>(GodotObject.IsInstanceValid(o) ? o : null, "the object", ref instanceId, out reason);
                case string s when TryParseRef(s, out var id) || TryParseId(s, out id):
                    return Check<T>(GodotRqlRuntime.ObjectById(id), s, ref instanceId, out reason);
                // A whole number is exact (a Resource's id is a ulong); one written as 9.2e18 is a double, whose digits are lost.
                case ulong u when u != 0:
                    return Check<T>(GodotRqlRuntime.ObjectById(u), u.ToString(CultureInfo.InvariantCulture), ref instanceId, out reason);
                case double d when d >= 1 && d < 9007199254740992d && Math.Floor(d) == d:
                    return Check<T>(GodotRqlRuntime.ObjectById((ulong)d), d.ToString("F0", CultureInfo.InvariantCulture), ref instanceId, out reason);
                case double d:
                    reason = d >= 9007199254740992d
                        ? "this instance id is too large for a number; give it as text, or as ref(\"" + typeof(T).Name + "#<id>\")"
                        : $"{d.ToString(CultureInfo.InvariantCulture)} is not an instance id";
                    return AdapterOutcome.Failed;
                case long l when l >= 1:
                    return Check<T>(GodotRqlRuntime.ObjectById((ulong)l), l.ToString(CultureInfo.InvariantCulture), ref instanceId, out reason);
                default:
                    return AdapterOutcome.NotHandled;
            }
        }

        /// <summary>
        /// The members of a literal <c>{instanceId: …, <paramref name="pathKey"/>: "…"}</c> (either one; null when not given, an
        /// instance id 0 or an empty path included); false when the literal names another member (RQL's own error says which).
        /// </summary>
        public static bool TryMembers(ObjectValue literal, string pathKey, out object? id, out object? path)
        {
            id = path = null;
            foreach (var kv in literal)
            {
                if (string.Equals(kv.Key, "instanceId", StringComparison.OrdinalIgnoreCase)) id = kv.Value is double d && d == 0 ? null : kv.Value;
                else if (string.Equals(kv.Key, pathKey, StringComparison.OrdinalIgnoreCase)) path = kv.Value is string { Length: 0 } ? null : kv.Value;
                else return false;
            }
            return true;
        }

        private static AdapterOutcome Check<T>(GodotObject? found, string what, ref ulong instanceId, out string? reason) where T : GodotObject
        {
            reason = found == null ? $"{what}: no live object with this instance id"
                : found is T ? null
                : $"{what} is a {found.GetClass()}, not a {typeof(T).Name}";
            if (reason != null) return AdapterOutcome.Failed;
            instanceId = found!.GetInstanceId();
            return AdapterOutcome.Ok;
        }
    }
}

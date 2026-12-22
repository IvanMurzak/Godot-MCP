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
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace com.IvanMurzak.Godot.MCP.Connection
{
    /// <summary>
    /// The project's own visibility choices: <c>&lt;project&gt;/.godot-mcp/features.json</c>, written by
    /// <c>godot-cli configure</c> and meant to be committed. An entry here wins over the user's choice saved in
    /// <c>user://godot-mcp-config.json</c> (<see cref="GodotMcpFeatureStateMerge.ComputeReapply"/>); a dock toggle of an
    /// item this file decides is written back here (<see cref="SetIfDecided"/>), so the last choice holds after a restart.
    /// Mirrors <c>cli/src/utils/config.ts</c>: malformed entries are skipped, the old key <c>enabled</c> is read, and the
    /// name <see cref="GodotMcpFeatureStateMerge.AllItems"/> stands for every item without an entry of its own.
    /// Pure-managed and reflection-free (JSON DOM only), so it is unit-testable and safe in the editor's collectible context.
    /// </summary>
    public static class GodotMcpProjectFeatures
    {
        /// <summary>Absolute path of the file for a project root.</summary>
        public static string PathFor(string projectRoot) => Path.Combine(projectRoot, ".godot-mcp", "features.json");

        /// <summary>
        /// Read the file; a missing one is an empty map. Throws on malformed JSON (<see cref="JsonException"/>; the DOM's
        /// own exceptions for a repeated key) and on IO errors, so the caller can tell the user why the project's choices
        /// are not applied.
        /// </summary>
        public static GodotMcpFeatureMap Load(string path)
        {
            var map = new GodotMcpFeatureMap();
            if (!File.Exists(path))
                return map;

            var root = Parse(path);
            foreach (var kind in Enum.GetValues<GodotMcpFeatureKind>())
                map.Set(kind, Entries(root, kind).Select(e => e.State).ToList());
            return map;
        }

        /// <summary>
        /// Write a user's toggle into the file when the file decides this item (its own entry, the old id of a renamed
        /// tool, or the all-items entry), else leave the file alone. Everything else in the file is kept. Returns whether
        /// the file was written. Throws like <see cref="Load"/>.
        /// </summary>
        public static bool SetIfDecided(string path, GodotMcpFeatureKind kind, string name, bool visible)
        {
            if (!File.Exists(path))
                return false;

            var root = Parse(path);
            var entries = Entries(root, kind).ToList();
            var decided = GodotMcpFeatureStateMerge.Decide(entries.Select(e => e.State).ToList(), name);
            if (decided == null || decided == visible)
                return false;

            // The last entry of a name is the one that counts.
            var node = entries.LastOrDefault(e => e.State.Name == name).Node;
            if (node == null)
                ((JsonArray)root[Key(kind)]!).Add((JsonNode)(node = new JsonObject { ["name"] = name }));
            node.Remove("enabled");
            node["visible"] = visible;

            // A writer, not ToJsonString(options): cached JsonSerializerOptions can pin the editor's collectible context.
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
                root.WriteTo(writer);
            // LF on every OS, as godot-cli writes it: the file is committed (JsonWriterOptions.NewLine needs .NET 9).
            File.WriteAllText(path, Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n") + "\n");
            return true;
        }

        static string Key(GodotMcpFeatureKind kind) => kind switch
        {
            GodotMcpFeatureKind.Tools => "tools",
            GodotMcpFeatureKind.Prompts => "prompts",
            _ => "resources"
        };

        static JsonObject Parse(string path)
            => JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException("the root is not a JSON object");

        static IEnumerable<(JsonObject Node, GodotMcpFeatureState State)> Entries(JsonObject root, GodotMcpFeatureKind kind)
        {
            if (root[Key(kind)] is not JsonArray array)
                yield break;
            foreach (var item in array)
            {
                if (item is not JsonObject node || node["name"] is not JsonValue nameValue || !nameValue.TryGetValue(out string? name))
                    continue;
                if ((Flag(node, "visible") ?? Flag(node, "enabled")) is { } visible)
                    yield return (node, new GodotMcpFeatureState(name, visible));
            }
        }

        static bool? Flag(JsonObject node, string key)
            => node[key] is JsonValue value && value.TryGetValue(out bool flag) ? flag : null;
    }
}

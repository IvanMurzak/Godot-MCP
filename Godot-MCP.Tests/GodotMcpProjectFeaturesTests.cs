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
using System.Text.Json;
using com.IvanMurzak.Godot.MCP.Connection;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// The project's <c>.godot-mcp/features.json</c> written by <c>godot-cli configure</c> (DEV-720): how it is read, that
    /// it wins over the dock's saved choice, and that a dock toggle of an item it decides is written back.
    /// </summary>
    public class GodotMcpProjectFeaturesTests : IDisposable
    {
        readonly string _root = Directory.CreateTempSubdirectory("godot-mcp-project-features-").FullName;

        string FilePath => GodotMcpProjectFeatures.PathFor(_root);

        public void Dispose() => Directory.Delete(_root, recursive: true);

        void Write(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, json);
        }

        IReadOnlyDictionary<string, bool> Apply(string[] live, params GodotMcpFeatureState[] saved)
            => GodotMcpFeatureStateMerge.ComputeReapply(live, saved, GodotMcpProjectFeatures.Load(FilePath).Tools);

        static GodotMcpFeatureState S(string name, bool visible) => new(name, visible);

        [Fact]
        public void The_path_is_the_one_godot_cli_writes()
            => Assert.Equal(Path.Combine(_root, ".godot-mcp", "features.json"), FilePath);

        [Fact]
        public void Without_a_file_the_saved_choice_applies()
        {
            Assert.False(Apply(new[] { "a" }, S("a", false))["a"]);
            Assert.False(GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Tools, "a", true));
            Assert.False(File.Exists(FilePath));
        }

        [Fact]
        public void An_entry_of_the_project_wins_and_the_other_items_keep_the_saved_choice()
        {
            Write("""{ "tools": [{ "name": "a", "visible": false }, { "name": "b", "enabled": true }], "prompts": [], "resources": [] }""");

            var applied = Apply(new[] { "a", "b", "c", "d" }, S("a", true), S("b", false), S("c", false));

            Assert.False(applied["a"]);
            Assert.True(applied["b"]);
            Assert.False(applied["c"]);
            Assert.False(applied.ContainsKey("d"));
        }

        [Fact]
        public void The_all_items_entry_covers_the_items_without_their_own()
        {
            Write("""{ "tools": [{ "name": "*", "visible": false }, { "name": "a", "visible": true }] }""");

            var applied = Apply(new[] { "a", "b" }, S("b", true));

            Assert.True(applied["a"]);
            Assert.False(applied["b"]);
            Assert.False(applied.ContainsKey("*"));
        }

        [Fact]
        public void Malformed_entries_are_skipped_and_each_kind_has_its_own_list()
        {
            Write("""{ "tools": [null, 1, { "name": 2, "visible": true }, { "name": "x" }, { "name": "a", "visible": false }], "prompts": "no", "resources": [{ "name": "r", "visible": false }] }""");

            var map = GodotMcpProjectFeatures.Load(FilePath);

            Assert.Equal("a", Assert.Single(map.Tools).Name);
            Assert.Empty(map.Prompts);
            Assert.Equal("r", Assert.Single(map.Resources).Name);
        }

        [Theory]
        [InlineData("{ broken")]
        [InlineData("[]")]
        public void A_malformed_file_throws_and_a_toggle_never_overwrites_it(string json)
        {
            Write(json);

            Assert.ThrowsAny<JsonException>(() => GodotMcpProjectFeatures.Load(FilePath));
            Assert.ThrowsAny<JsonException>(() => GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Tools, "a", true));
            Assert.Equal(json, File.ReadAllText(FilePath));
        }

        [Fact]
        public void A_toggle_updates_a_listed_item_and_keeps_the_rest_of_the_file()
        {
            Write("""{ "note": "команда", "tools": [{ "name": "a", "enabled": false }, { "name": "b", "visible": false }] }""");

            Assert.True(GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Tools, "a", true));

            var text = File.ReadAllText(FilePath);
            Assert.Contains("команда", text);
            Assert.DoesNotContain("\r", text);
            Assert.DoesNotContain("enabled", text);
            Assert.Equal(new[] { ("a", true), ("b", false) },
                GodotMcpProjectFeatures.Load(FilePath).Tools.Select(t => (t.Name, t.Visible)));
        }

        [Fact]
        public void The_last_entry_of_a_repeated_name_counts_when_read_and_when_toggled()
        {
            Write("""{ "tools": [{ "name": "a", "visible": true }, { "name": "a", "visible": false }] }""");
            Assert.False(Apply(new[] { "a" })["a"]);

            Assert.True(GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Tools, "a", true));
            Assert.True(Apply(new[] { "a" })["a"]);
        }

        [Fact]
        public void A_toggle_of_an_unlisted_item_leaves_the_file_alone()
        {
            const string json = """{ "tools": [{ "name": "a", "visible": false }] }""";
            Write(json);

            Assert.False(GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Tools, "b", false));
            Assert.False(GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Prompts, "a", true));
            Assert.Equal(json, File.ReadAllText(FilePath));
        }

        [Theory]
        [InlineData("*")]
        [InlineData("script-execute")] // the old id of csharp-exec
        public void A_toggle_of_an_item_decided_by_another_entry_gets_its_own(string decidedBy)
        {
            Write($$"""{ "tools": [{ "name": "{{decidedBy}}", "visible": false }] }""");

            Assert.True(GodotMcpProjectFeatures.SetIfDecided(FilePath, GodotMcpFeatureKind.Tools, "csharp-exec", true));

            Assert.True(Apply(new[] { "csharp-exec" })["csharp-exec"]);
            Assert.Equal(2, GodotMcpProjectFeatures.Load(FilePath).Tools.Count);
        }
    }
}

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
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.McpPlugin;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>RQL is the only tool data layer: the escaping is persisted, an old config's toolFormat key is ignored.</summary>
    public class RqlToolDataLayerConfigTests
    {
        [Fact]
        public void MinimalEscapingIsTheDefault() => Assert.Equal(ToolTextEscaping.Minimal, new GodotMcpConfig().ToolTextEscaping);

        [Fact]
        public void TheEscapingIsPersisted()
        {
            var saved = new GodotMcpConfig { ToolTextEscaping = ToolTextEscaping.Ascii };
            var json = System.Text.Json.JsonSerializer.Serialize(saved, GodotMcpConfigJsonContext.Default.GodotMcpConfig);
            Assert.DoesNotContain("toolFormat", json);
            var loaded = System.Text.Json.JsonSerializer.Deserialize(json, GodotMcpConfigJsonContext.Default.GodotMcpConfig)!;
            Assert.Equal(ToolTextEscaping.Ascii, GodotMcpConfigStore.ApplyPersisted(new GodotMcpConfig(), loaded).ToolTextEscaping);
        }

        [Theory]
        [InlineData("Json")]
        [InlineData("Rql")]
        public void AnOldConfigWithAToolFormatStillLoads(string format)
        {
            var json = "{\"toolFormat\": \"" + format + "\", \"toolTextEscaping\": \"Ascii\"}";
            var loaded = System.Text.Json.JsonSerializer.Deserialize(json, GodotMcpConfigJsonContext.Default.GodotMcpConfig)!;
            Assert.Equal(ToolTextEscaping.Ascii, GodotMcpConfigStore.ApplyPersisted(new GodotMcpConfig(), loaded).ToolTextEscaping);
        }
    }
}

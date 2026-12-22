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
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using com.IvanMurzak.Godot.MCP.Runtime;
using com.IvanMurzak.Godot.MCP.Tools;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Xunit;
using McpVersion = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// The in-game <c>csharp-exec</c> (<see cref="Tool_GameScript"/>, <see cref="GodotMcpRuntimeBuilder.WithCsharpExec"/>):
    /// opt-in registration, no clash with the editor tool of the same name, and where <c>include</c> paths start. This
    /// suite builds with <c>GODOT_MCP_CODE_EXEC_IN_GAME</c>, i.e. as an opted-in game. Running a snippet needs the Godot
    /// main thread: that is the runtime harness (<c>Godot-Tests/Harness/RuntimeHarness.cs</c>).
    /// </summary>
    public class GameScriptExecuteTests
    {
        [Fact]
        public void WithCsharpExec_IsOffByDefault_AndNotImpliedByAnAssemblyScan()
        {
            var builder = GodotMcpRuntime.Initialize(b => b.WithToolsFromAssembly(typeof(Tool_GameScript).Assembly));

            Assert.DoesNotContain(typeof(Tool_GameScript), builder.ToolTypes);
        }

        [Fact]
        public void WithCsharpExec_RegistersTheInGameToolOnce()
        {
            var builder = GodotMcpRuntime.Initialize(b => b.WithCsharpExec().WithCsharpExec());

            Assert.Equal(new[] { typeof(Tool_GameScript) }, builder.ToolTypes);
        }

        [Fact]
        public void UnavailableWarning_ShowsTheCsprojOptIn()
        {
            Assert.Contains("<GodotMcpCodeExecInGame>true</GodotMcpCodeExecInGame>", GodotMcpRuntimeBuilder.CsharpExecUnavailableMessage);
            Assert.Contains("GODOT_MCP_CODE_EXEC_IN_GAME", GodotMcpRuntimeBuilder.CsharpExecUnavailableMessage);
        }

        [Fact]
        public void InGameTool_IsNoToolType_SoTheEditorScanNeverRegistersIt()
        {
            Assert.False(Attribute.IsDefined(typeof(Tool_GameScript), typeof(AiToolTypeAttribute)));
            var tool = typeof(Tool_GameScript).GetMethod(nameof(Tool_GameScript.Execute))!.GetCustomAttribute<AiToolAttribute>();
            Assert.Equal("csharp-exec", tool?.Name);
        }

        [Fact]
        public void EnsureRegistered_ReplacesAScannedEditorCsharpExec()
        {
            // McpPlugin processes explicit types first and the assembly scan after them; the last runner of a name wins.
            // So a game that registers the addon assembly in an editor build gets the editor csharp-exec from the scan.
            var reflector = new Reflector();
            var plugin = new McpPluginBuilder(new McpVersion())
                .WithTools(typeof(Tool_GameScript))
                .WithToolsFromAssembly(new[] { typeof(ScannedEditorScript).Assembly })
                .Build(reflector);
            var tools = plugin.McpManager.ToolManager!;
            Assert.Equal(typeof(ScannedEditorScript), Winner(tools));

            Assert.True(Tool_GameScript.EnsureRegistered(tools, reflector));
            Assert.Equal(typeof(Tool_GameScript), Winner(tools));

            // The hand-registered runner carries the attribute's title and MCP hints, as a scanned one would.
            var attribute = typeof(Tool_GameScript).GetMethod(nameof(Tool_GameScript.Execute))!.GetCustomAttribute<AiToolAttribute>()!;
            var registered = tools.GetAllTools().Single(t => t.Name == Tool_GameScript.CsharpExecToolId);
            Assert.Equal(attribute.Title, registered.Title);
            Assert.Equal(attribute.ReadOnlyHintValue, registered.ReadOnlyHint);
            Assert.Equal(attribute.DestructiveHintValue, registered.DestructiveHint);
            Assert.Equal(attribute.IdempotentHintValue, registered.IdempotentHint);
            Assert.Equal(attribute.OpenWorldHintValue, registered.OpenWorldHint);

            Assert.False(Tool_GameScript.EnsureRegistered(tools, reflector));
            Assert.Single(tools.GetAllTools(), t => t.Name == Tool_GameScript.CsharpExecToolId);
        }

        [Fact]
        public async Task OldId_IsNoToolAndAnswersTheNewId()
        {
            // script-execute (DEV-314) is renamed to csharp-exec, its hidden alias removed (DEV-716).
            var plugin = new McpPluginBuilder(new McpVersion()).WithTools(typeof(Tool_GameScript)).WithRemovedTools(RenamedTools.Hints).Build(new Reflector());
            var tools = plugin.McpManager.ToolManager!;

            var call = await tools.RunCallTool(new RequestCallTool("script-execute", new Dictionary<string, JsonElement>()));
            Assert.Equal("Tool 'script-execute' was removed; use 'csharp-exec' instead.", call.Message);
            Assert.DoesNotContain(tools.GetAllTools(), t => t.Name == "script-execute");
        }

        [Fact]
        public void EnsureRegistered_KeepsTheInGameToolWhenItAlreadyWins()
        {
            var reflector = new Reflector();
            var plugin = new McpPluginBuilder(new McpVersion()).WithTools(typeof(Tool_GameScript)).Build(reflector);
            var tools = plugin.McpManager.ToolManager!;

            Assert.False(Tool_GameScript.EnsureRegistered(tools, reflector));
            Assert.Equal(typeof(Tool_GameScript), Winner(tools));
        }

        [Fact]
        public void EnsureRegistered_ToleratesNoToolManager()
            => Assert.False(Tool_GameScript.EnsureRegistered(null, new Reflector()));

        static Type? Winner(IToolManager tools)
            => (tools.GetAllTools().Single(t => t.Name == Tool_GameScript.CsharpExecToolId) as RunTool)?.Method.DeclaringType;

        [Fact]
        public void ProjectRoot_IsTheProjectInEditorBuilds_AndTheExecutableFolderInExports()
        {
            var exe = Path.Combine(Path.GetTempPath(), "game", "MyGame.exe");

            Assert.Equal("C:/project/", ScriptExecuteSource.ProjectRoot(editorBuild: true, "C:/project/", exe));
            Assert.Equal(Path.GetDirectoryName(exe), ScriptExecuteSource.ProjectRoot(editorBuild: false, "res://", exe));
            Assert.Equal("res-root", ScriptExecuteSource.ProjectRoot(editorBuild: false, "res-root", ""));
        }
    }

    /// <summary>Stands in for the editor <c>Tool_Script.Execute</c> (<c>#if TOOLS</c>, not compiled here).</summary>
    [AiToolType]
    public class ScannedEditorScript
    {
        [AiTool("csharp-exec")]
        public string Execute(string csharpCode) => csharpCode;
    }
}

/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS
#nullable enable
using System;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    /// <summary>
    /// Wires RQL into the editor connection (the Godot counterpart of Unity-MCP's <c>ApplyToolFormat</c>). Run by the
    /// <c>configurePlugin</c> callback <c>GodotMcpPlugin</c> gives the <see cref="GodotMcpConnection"/> it creates, once per
    /// plugin the connection builds, so the runtime-agnostic connection
    /// never references editor code. For every plugin the connection builds it:
    /// <list type="bullet">
    /// <item>gives the RQL <c>tools</c> source the tool manager. The game-only tool families RQL replaces in the editor
    /// (console-* → the <c>console</c> source, reflection-method-* → <c>call</c> / <c>CallMethod</c> / rql-schema) and
    /// runtime-errors-* are <c>ToolTarget.Runtime</c>: the editor's plugin (role Editor) never registers them, the in-game runtime
    /// (<c>GodotMcpRuntime</c>, role Runtime) does, and the server sends their calls to the game while the editor is connected;</item>
    /// <item>installs RQL as the data layer of every tool (<see cref="RqlToolBinding"/>); there is no other one.</item>
    /// </list>
    /// <see cref="Uninstall"/> (plugin teardown) clears the hook and drops the engine and RQL's caches.
    /// </summary>
    internal static class RqlInstaller
    {
        /// <summary>Wire the engine and the binding to the editor; returns the plugin configuration for the connection.</summary>
        public static Action<IMcpPlugin, GodotMcpConfig> Install(Func<global::Godot.EditorUndoRedoManager?> undoRedo)
        {
            RqlGodot.UndoRedo = undoRedo;
            RqlToolBinding.Instance.EngineProvider = () => RqlGodot.Engine;
            RqlToolBinding.Instance.MainThreadRunner = f => MainThread.Instance.Run(f);
            return Configure;
        }

        public static void Uninstall()
        {
            RqlToolBinding.Instance.EngineProvider = null;
            RqlToolBinding.Instance.MainThreadRunner = null;
            RqlGodot.UndoRedo = null;
            RqlTools.Manager = null;
            var used = RqlGodot.Reset();
            GodotTypes.Reset();
            if (!used) return; // no engine was ever built: RQL's process-wide caches hold nothing of this assembly
            var cleared = RqlStaticCaches.Clear();
            GodotMcpLog.Info($"[Godot-MCP] RQL reset ({cleared} RQL caches cleared).");
        }

        /// <summary>The plugin configuration: editor tool surface, then the tool data layer.</summary>
        private static void Configure(IMcpPlugin plugin, GodotMcpConfig config)
        {
            var tools = plugin.McpManager?.ToolManager;
            if (tools == null) return;
            RqlTools.Manager = tools; // the tools source lists every tool, hidden ones included
            _ = RqlGodot.Engine; // a failing engine fails here, not silently in each tool
            // No fallback: without the binding the tools would silently take and return ReflectorNet JSON. A failure
            // propagates, and GodotMcpConnection.Start then refuses to connect (logged as an error).
            RqlToolBinding.Apply(tools, config.ToolTextEscaping);
        }
    }
}
#endif

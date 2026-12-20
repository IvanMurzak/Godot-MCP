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
using System.IO;
using System.Text;
using com.IvanMurzak.Godot.MCP.Data;
using com.IvanMurzak.Godot.MCP.Tools;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Connection
{
    /// <summary>
    /// The single capture point for the plugin's own diagnostic lines. Every <c>GD.Print</c> /
    /// <c>GD.PushWarning</c> / <c>GD.PushError</c> the addon emits routes through here so the line is BOTH
    /// (1) written to the Godot Output by severity AND (2) appended to
    /// <see cref="GodotLogCollector.Current"/>, making it retrievable via the <c>console-get-logs</c> tool.
    /// Before this helper, those ad-hoc <c>GD.Push*</c>/<c>GD.Print</c> call sites (connect/disconnect,
    /// drain-timeout, config save/load, skill-gen, dev-control, dispatcher, runtime-capture, the #171 rebind
    /// warning, …) were GD-only and therefore invisible to <c>console-get-logs</c> — this routing is the
    /// intentional behavior change of PR-2.
    ///
    /// <para>
    /// Lives OUTSIDE <c>#if TOOLS</c> (it ships into an exported game build where
    /// <see cref="Runtime.GodotMcpRuntime"/> / <c>RuntimeErrorCapture</c> /
    /// <see cref="MainThreadDispatch.MainThreadDispatcher"/> use it) and touches only the Godot runtime
    /// <see cref="GD"/> API — exactly the surface <see cref="GodotMcpConnection"/> already depends on. Not
    /// unit-tested (the <see cref="GD"/> sink faults in the binary-less xUnit host, like
    /// <c>GodotMcpConnection.RouteFrameworkLog</c> before it); its severity→sink decision is trivial and
    /// covered by the Suite-3 headless smoke.
    /// </para>
    ///
    /// <para>
    /// <see cref="Emit"/>'s internal try/catch is what lets every call site DROP its own defensive
    /// <c>try { GD.Push* } catch { }</c> wrapper: a diagnostic must never throw (GD may be unavailable mid
    /// editor-reload, and a collector append must never escape into the ALC-unloading teardown path). This
    /// subsumes the former <c>GodotMcpPlugin.TryLog</c>/<c>TryLogTeardownError</c>,
    /// <c>GodotMcpConnection.PushWarningSafe</c>, and the per-call drain-path try/catch blocks.
    /// </para>
    /// </summary>
    internal static class GodotMcpLog
    {
        /// <summary>Info-level diagnostic: <c>GD.Print</c> + collector append (never throws).</summary>
        internal static void Info(string message)
            => Emit(GodotLogType.Log, message, () => GD.Print(message));

        /// <summary>Warning-level diagnostic: <c>GD.PushWarning</c> + collector append (never throws).</summary>
        internal static void Warning(string message)
            => Emit(GodotLogType.Warning, message, () => GD.PushWarning(message));

        /// <summary>Error-level diagnostic: <c>GD.PushError</c> + collector append (never throws).</summary>
        internal static void Error(string message)
            => Emit(GodotLogType.Error, message, () => GD.PushError(message));

        /// <summary>
        /// Route an already-leveled framework line to the matching <see cref="GD"/> sink by severity AND the
        /// collector, preserving the incoming <paramref name="logType"/> on the collector append (so Debug /
        /// Trace are not flattened to Log). Replaces the former <c>GodotMcpConnection.RouteFrameworkLog</c>
        /// body, so framework logs and ad-hoc diagnostics share this one path.
        /// </summary>
        /// <param name="collect">false = printed only (the framework's tool-call echo, see <see cref="GodotMcpLogger.IsToolTraffic"/>).</param>
        internal static void Route(GodotLogType logType, string message, bool collect = true)
        {
            switch (logType)
            {
                case GodotLogType.Error:
                    Emit(logType, message, () => GD.PushError(message), collect);
                    break;
                case GodotLogType.Warning:
                    Emit(logType, message, () => GD.PushWarning(message), collect);
                    break;
                default:
                    Emit(logType, message, () => GD.Print(message), collect);
                    break;
            }
        }

        // The process's own stdout: Console.Out may be redirected (csharp-exec captures what a snippet prints).
        static readonly Lazy<Stream> Stdout = new(Console.OpenStandardOutput);

        /// <summary>
        /// Write a line to stdout only, past the editor's Output panel (<see cref="GodotMcpLogger.EchoesToGodotOutput"/>), with
        /// the severity prefix Godot itself prints. Seen in a terminal or a redirected log; never throws.
        /// </summary>
        internal static void WriteToStdout(GodotLogType logType, string message)
        {
            var prefix = logType switch
            {
                GodotLogType.Error => "ERROR: ",
                GodotLogType.Warning => "WARNING: ",
                _ => "",
            };
            // One write per line, so Godot's own output cannot land inside a long one.
            var bytes = Encoding.UTF8.GetBytes(prefix + message + System.Environment.NewLine);
            try
            {
                lock (Stdout)
                    Stdout.Value.Write(bytes, 0, bytes.Length);
            }
            catch { /* no stdout (a windowed editor), or a closed pipe */ }
        }

        // Threads inside a GD writer of Emit (keyed by managed thread id): the engine-error logger is called back
        // synchronously on that thread for a PushError / PushWarning and must not collect the same line a second time
        // (ScriptErrorCapture.Route). Deliberately NOT a thread-static field: thread statics of an assembly in Godot's reloadable
        // context can corrupt a live static of the reloaded plugin on .NET 10 (dotnet/runtime#135441).
        static readonly ConcurrentDictionary<int, byte> EmittingThreads = new();

        /// <summary>Whether this thread is inside one of the plugin's own diagnostics (its GD writer).</summary>
        internal static bool IsEmitting => !EmittingThreads.IsEmpty && EmittingThreads.ContainsKey(System.Environment.CurrentManagedThreadId);

        /// <summary>
        /// The one sanctioned native sink: invoke the <see cref="GD"/> writer, then append to the collector.
        /// BOTH steps are independently swallowed — a diagnostic must NEVER throw (GD may be unavailable mid
        /// editor-reload, and the collector append must never escape into a teardown / unload path). This
        /// internal try/catch is what lets every call site drop its own defensive wrapper.
        /// </summary>
        internal static void Emit(GodotLogType logType, string message, Action gd, bool collect = true)
        {
            // The outermost Emit of a thread owns its entry; a nested one finds it present and leaves it alone.
            var thread = System.Environment.CurrentManagedThreadId;
            var owner = EmittingThreads.TryAdd(thread, 0);
            try { gd(); }
            catch { /* GD may be unavailable mid editor-reload; swallow */ }
            finally
            {
                if (owner)
                    EmittingThreads.TryRemove(thread, out _);
            }

            if (!collect) return;
            try { GodotLogCollector.Current?.Append(logType, message); }
            catch { /* a diagnostic must never throw */ }
        }
    }
}

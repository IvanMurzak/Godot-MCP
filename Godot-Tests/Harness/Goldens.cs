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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Tests.Project.Harness
{
    /// <summary>
    /// Writes what an agent sees (tools/list, type texts, every case's and cell's answer, normalised) to
    /// <c>GODOT_MCP_GOLDENS/{editor|game}-{tools|types|answers}.txt</c>, for byte comparisons before and after a refactor.
    /// Run by <c>scripts/goldens.py</c>; does nothing without that variable.
    /// </summary>
    [Tool]
    public partial class Goldens : Node
    {
        public override void _Ready()
        {
            var folder = System.Environment.GetEnvironmentVariable("GODOT_MCP_GOLDENS");
            if (!string.IsNullOrEmpty(folder)) _ = RunAsync(folder);
        }

        async Task RunAsync(string folder)
        {
            try
            {
                for (var i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await RecordAsync(Path.Combine(folder, Engine.IsEditorHint() ? "editor" : "game"));
                Console.Error.WriteLine("@goldens written");
            }
            catch (Exception ex) { Console.Error.WriteLine("@goldens failed: " + ex); }
            GetTree().Quit();
        }

        async Task RecordAsync(string prefix)
        {
            RqlToolBinding binding;
            IToolManager? own = null;
#if TOOLS
            if (Engine.IsEditorHint())
            {
                binding = RqlToolBinding.Instance;
                own = RqlTools.Manager;
            }
            else
#endif
            {
                binding = GodotRqlRuntime.CreateBinding(GodotRqlRuntime.CreateEngine());
                // The addon's families as a game opts them in.
                own = com.IvanMurzak.Godot.MCP.Runtime.GodotMcpRuntime.Initialize(b => b.WithToolsFromAssembly(typeof(com.IvanMurzak.Godot.MCP.Tools.Tool_Ping).Assembly)).Build().Plugin.McpManager?.ToolManager;
            }
            if (own == null) throw new InvalidOperationException("the addon's plugin has no tools yet");
            Write(prefix + "-tools.txt", Listed((await own.RunListTool(new RequestListTool())).Value!));

            var target = new Node3D { Name = EngineTypeCases.TargetName };
            AddChild(target);
            EngineTypeCases.Target = target;
            EngineTypeMatrix.CreateObjects(target);
            EngineTypeCases.OnMainThread = true;
            try
            {
                var tools = EngineTypeCases.CreateTools(t => binding.Install(t, ToolTextEscaping.Minimal));
                var types = new List<string> { Listed((await tools.RunListTool(new RequestListTool())).Value!) };
                var answers = new List<string>();
                foreach (var c in EngineTypeCases.All) answers.Add($"{c.Name}\n  {c.Json} -> {Answer(await EngineTypeCases.CallAsync(tools, c.Tool, c.Json))}");
                EngineTypeCases.Observe = line => answers.Add("  " + Compact(line));
                foreach (var name in EngineTypeMatrix.Names(live: true))
                {
                    answers.Add("matrix " + name);
                    if (Regex.IsMatch(name, @": (T|T\[\]|List<T>|Dictionary<string, T>|in a class|tuple)$")) types.Add(await EngineTypeMatrix.TypeTextAsync(binding, name));
                    await EngineTypeMatrix.FailureAsync(binding, name);
                }
                foreach (var c in EngineTypeExotic.All.Where(c => !c.Name.Contains("endless", StringComparison.Ordinal)))
                {
                    answers.Add("exotic " + c.Name);
                    try { await c.Run(binding); }
                    catch (Exception ex) { answers.Add("  threw " + ex.GetType().Name); }
                }
                Write(prefix + "-types.txt", string.Join("\n", types));
                Write(prefix + "-answers.txt", string.Join("\n", answers));
            }
            finally
            {
                EngineTypeCases.Observe = null;
                EngineTypeCases.OnMainThread = false;
                EngineTypeCases.Target = null;
                EngineTypeMatrix.DestroyObjects();
                target.Free();
            }
        }

        internal static string Listed(IEnumerable<ResponseListTool> tools) => string.Join("\n", tools.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t =>
            $"{t.Name}\n  {t.Description?.Replace("\r\n", "\n").Replace("\n", "\n  ")}\n  {Pretty(t.InputSchema)}{(t.OutputSchema is { } output ? "\n  -> " + Pretty(output) : "")}"));

        static string Pretty(JsonElement json) => JsonSerializer.Serialize(json, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        static string Answer((ResponseStatus status, string text) answer) => answer.status + ": " + Compact(answer.text);

        // One line; a long text as its start and its hash.
        static string Compact(string text)
        {
            text = Normal(text).Replace("\r\n", "\n").Replace("\n", "\\n");
            return text.Length <= 400 ? text : $"{text[..200]}… ({text.Length} characters, {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16]})";
        }

        // Instance ids, session handles and generated names differ per run, the engine's version per leg.
        static string Normal(string text) => Regex.Replace(Regex.Replace(Regex.Replace(Regex.Replace(text, @"(?<=[#@])\d+", "n"), @"\b\d{9,}\b", "n"), @"(?<=id: ?"")\d+", "n"), @"Version=[\d.]+", "Version=v");

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Normal(text).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
        }
    }
}

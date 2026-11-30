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
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using com.IvanMurzak.Godot.MCP.Editor.Rql.ToolFormat;
using com.IvanMurzak.Godot.MCP.Tests.Project.Harness;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rql.Execution;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// The C# of <c>docs/custom-tools.md</c> and <c>docs/migration-reflectornet.md</c> compiles as a user's project would, its
    /// tools are called with the arguments the pages show (<c>&gt; tool json</c> lines of the text blocks) and answer what the
    /// pages show. The translations hold the same examples.
    /// </summary>
    [Collection(RqlToolBindingCollection.Name)] // serial: loads an assembly with tools and an RQL module
    public sealed class DocsExamplesTests
    {
        private static readonly string[] Pages = { "custom-tools", "migration-reflectornet" };
        private static readonly string[] Languages = { "zh-CN", "ja", "es", "fa", "hi", "ar" };

        // A block without its own usings is an excerpt of a file that has these.
        private const string ExcerptUsings = "using System.ComponentModel;\nusing com.IvanMurzak.McpPlugin;\nusing com.IvanMurzak.ReflectorNet.Utils;\n";

        private static string Read(string file) => File.ReadAllText(Path.Combine(ToolAnnotationsTests.RepoRoot(), "docs", file)).Replace("\r\n", "\n");

        private static List<string> Blocks(string markdown, string language) =>
            Regex.Matches(markdown, "^```" + language + "\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();

        private static List<string> Transcripts(string markdown) => Blocks(markdown, "text").Where(b => b.StartsWith("> ", StringComparison.Ordinal)).ToList();

        [Fact]
        public void TheExamplesCompileAndAnswerWhatThePagesShow()
        {
            var sources = Pages.SelectMany(page => Blocks(Read(page + ".md"), "csharp")).ToList();
            var transcripts = Pages.SelectMany(page => Transcripts(Read(page + ".md"))).ToList();
            Assert.True(sources.Count >= 4 && transcripts.Count >= 3, $"{sources.Count} C# blocks, {transcripts.Count} transcripts");

            var context = new AssemblyLoadContext(nameof(DocsExamplesTests), isCollectible: true);
            try
            {
                var project = context.LoadFromStream(Compile(sources));
                var engine = GodotRqlRuntime.CreateEngine();
                // Discovery leaves out other collectible contexts (a project's previous build), so the module is given here.
                var modules = project.GetExportedTypes().Where(typeof(IRqlModule).IsAssignableFrom).ToList();
                Assert.Single(modules);
                Assert.All(engine.AddModules(modules), report => Assert.True(report.Ok, report.ToString()));

                var binding = new GodotToolBinding(new GodotRqlHost(() => engine, mainThread: null));
                var reflector = binding.Host.CreateReflector();
                var tools = new McpToolManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null));
                foreach (var type in project.GetExportedTypes().Where(t => t.GetCustomAttribute<AiToolTypeAttribute>() != null))
                    foreach (var method in type.GetMethods().Where(m => m.GetCustomAttribute<AiToolAttribute>() != null))
                    {
                        var name = method.GetCustomAttribute<AiToolAttribute>()!.Name;
                        tools.AddTool(name, RunTool.CreateFromClassMethod(reflector, null, name, type, method, title: method.GetCustomAttribute<AiToolAttribute>()!.Title));
                    }
                binding.Install(tools, ToolTextEscaping.Minimal);

                var listed = tools.RunListTool(new RequestListTool()).Result.Value!;
                var wrong = transcripts.Select(shown => (shown, actual: Run(tools, listed, shown))).Where(t => t.shown != t.actual).Select(t => t.actual).ToList();
                Assert.True(wrong.Count == 0, "the examples answer:\n" + string.Join("\n", wrong)); // whole, for pasting
            }
            finally
            {
                GodotToolBinding.Drop();
                context.Unload();
            }
        }

        /// <summary>The transcript with the answers of now: <c>&gt; tool json</c> a call, <c>&gt; tool</c> the types in its description.</summary>
        private static string Run(McpToolManager tools, IEnumerable<ResponseListTool> listed, string shown)
        {
            var actual = "";
            foreach (var line in shown.Split('\n').Where(l => l.StartsWith("> ", StringComparison.Ordinal)))
            {
                var parts = line.Substring(2).Split(' ', 2);
                string answer;
                if (parts.Length == 1)
                {
                    const string preambleEnd = "do not need:\n";
                    var description = listed.Single(t => t.Name == parts[0]).Description!;
                    answer = description.Substring(description.IndexOf(preambleEnd, StringComparison.Ordinal) + preambleEnd.Length);
                }
                else
                    answer = EngineTypeCases.CallAsync(tools, parts[0], parts[1]).GetAwaiter().GetResult().Item2;
                actual += line + "\n" + answer + "\n";
            }
            return actual;
        }

        private static MemoryStream Compile(List<string> sources)
        {
            var options = new CSharpParseOptions(LanguageVersion.CSharp12, preprocessorSymbols: new[] { "GODOT", "GODOT4" });
            var compilation = CSharpCompilation.Create("DocsExamples",
                sources.Select(s => CSharpSyntaxTree.ParseText((s.StartsWith("using ", StringComparison.Ordinal) ? "" : ExcerptUsings) + s, options)),
                ImplicitUsingsAmbiguityTests.References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            var stream = new MemoryStream();
            var problems = compilation.Emit(stream).Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error || d.Severity == DiagnosticSeverity.Warning && d.Id is not ("CS1701" or "CS1702"))
                .Select(d => d.ToString()).ToList();
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            stream.Position = 0;
            return stream;
        }

        public static TheoryData<string, string> Translations()
        {
            var data = new TheoryData<string, string>();
            foreach (var page in Pages)
                foreach (var language in Languages)
                    data.Add(page, language);
            return data;
        }

        [Theory]
        [MemberData(nameof(Translations))]
        public void TranslationsHoldTheSameExamples(string page, string language)
        {
            var (english, translated) = (Read(page + ".md"), Read(page + "." + language + ".md"));
            // Excerpts have translated comments and texts; whole files (with usings), transcripts and XML are the same everywhere.
            static List<string> Files(string markdown) => Blocks(markdown, "csharp").Where(b => b.StartsWith("using ", StringComparison.Ordinal)).ToList();
            Assert.Equal(Files(english), Files(translated));
            Assert.Equal(Transcripts(english), Transcripts(translated));
            Assert.Equal(Blocks(english, "xml"), Blocks(translated, "xml"));
        }
    }
}

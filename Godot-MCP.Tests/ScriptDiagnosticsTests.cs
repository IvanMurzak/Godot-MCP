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
using System.Linq;
using System.Text.Json;
using com.IvanMurzak.Godot.MCP.Data;
using com.IvanMurzak.Godot.MCP.Tools;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// Pure-managed coverage for the <c>script-validate</c> feature: the diagnostic result models
    /// (<see cref="ScriptDiagnostic"/> / <see cref="ScriptDiagnosticsResult"/>) and the
    /// <see cref="ScriptErrorCapture"/> router (engine-error classification, passive log routing, and the
    /// validation capture-session lifecycle). None touch a live Godot scripting runtime, so they run in the
    /// plain xUnit host with no Godot binary. The editor-driving handler (<c>Tool_Script.Validate.cs</c>,
    /// <c>#if TOOLS</c>) and the 4.5 engine Logger subclass (<c>#if GODOT4_5_OR_GREATER</c>) are verified by
    /// the headless Godot smoke (test.md Suite 3).
    /// </summary>
    public class ScriptDiagnosticsTests
    {
        // ---- ScriptDiagnostic / ScriptDiagnosticsResult serialization ----------------------------

        [Fact]
        public void ScriptDiagnostic_Serializes_WithExpectedJsonNames()
        {
            var d = new ScriptDiagnostic("res://scripts/player.gd", 12, "Unexpected token",
                ScriptDiagnosticSeverity.Error);

            var json = JsonSerializer.Serialize(d);
            Assert.Contains("\"path\"", json);
            Assert.Contains("\"line\"", json);
            Assert.Contains("\"message\"", json);
            Assert.Contains("\"severity\"", json);

            var restored = JsonSerializer.Deserialize<ScriptDiagnostic>(json);
            Assert.NotNull(restored);
            Assert.Equal("res://scripts/player.gd", restored!.Path);
            Assert.Equal(12, restored.Line);
            Assert.Equal("Unexpected token", restored.Message);
            Assert.Equal(ScriptDiagnosticSeverity.Error, restored.Severity);
        }

        [Fact]
        public void ScriptDiagnostic_UnknownLine_DefaultsToMinusOne()
        {
            var d = new ScriptDiagnostic("res://x.gd", -1, "ParseError");
            Assert.Equal(-1, d.Line);
            Assert.Contains("res://x.gd", d.ToString());
        }

        [Fact]
        public void ScriptDiagnosticsResult_Serializes_WithExpectedJsonNames()
        {
            var r = new ScriptDiagnosticsResult
            {
                Ok = false,
                ScannedCount = 3,
                ErrorCount = 1,
                WarningCount = 0,
                ScannedPaths = { "res://a.gd", "res://b.gd", "res://c.gd" },
                Diagnostics = { new ScriptDiagnostic("res://a.gd", 4, "boom") },
                Fidelity = ScriptDiagnosticsFidelity.Precise,
                Note = "1 error across 3 scanned script(s).",
            };

            var json = JsonSerializer.Serialize(r);
            foreach (var key in new[] { "ok", "scannedCount", "errorCount", "warningCount",
                "scannedPaths", "diagnostics", "fidelity", "note" })
                Assert.Contains($"\"{key}\"", json);

            var restored = JsonSerializer.Deserialize<ScriptDiagnosticsResult>(json);
            Assert.NotNull(restored);
            Assert.False(restored!.Ok);
            Assert.Equal(3, restored.ScannedCount);
            Assert.Equal(1, restored.ErrorCount);
            Assert.Single(restored.Diagnostics);
            Assert.Equal(ScriptDiagnosticsFidelity.Precise, restored.Fidelity);
        }

        // ---- ScriptErrorCapture: passive log routing ---------------------------------------------

        [Fact]
        public void Route_AlwaysAppendsToLogSink_RegardlessOfSession()
        {
            var captured = new System.Collections.Generic.List<(GodotLogType, string)>();
            var capture = new ScriptErrorCapture { LogSink = (t, m) => captured.Add((t, m)) };

            capture.Route(EngineErrorKind.Script, "res://x.gd", 7, "cond", "Parse error");
            capture.Route(EngineErrorKind.Warning, "res://y.gd", 3, "cond2", "Deprecated call");

            Assert.Equal(2, captured.Count);
            Assert.Equal(GodotLogType.Error, captured[0].Item1);   // Script -> Error severity in the log
            Assert.Contains("res://x.gd:7", captured[0].Item2);
            Assert.Contains("Parse error", captured[0].Item2);
            Assert.Equal(GodotLogType.Warning, captured[1].Item1);
        }

        [Fact]
        public void Route_PrefersRationaleOverCode_FallsBackToCode()
        {
            var captured = new System.Collections.Generic.List<string>();
            var capture = new ScriptErrorCapture { LogSink = (_, m) => captured.Add(m) };

            // rationale present -> used.
            capture.Route(EngineErrorKind.Error, "res://a.gd", 1, "the C++ cond", "human rationale");
            Assert.Contains("human rationale", captured[^1]);

            // rationale empty -> fall back to code.
            capture.Route(EngineErrorKind.Error, "res://b.gd", 2, "the C++ cond", "");
            Assert.Contains("the C++ cond", captured[^1]);
        }

        // ---- ScriptErrorCapture: validation capture session --------------------------------------

        [Fact]
        public void Session_CollectsOnlyScriptErrors()
        {
            var capture = new ScriptErrorCapture();
            Assert.False(capture.SessionActive);

            capture.BeginSession();
            Assert.True(capture.SessionActive);

            capture.Route(EngineErrorKind.Script, "res://broken.gd", 9, "cond", "unexpected indent");
            capture.Route(EngineErrorKind.Error, "res://other.gd", 1, "cond", "generic error"); // not Script
            capture.Route(EngineErrorKind.Warning, "res://w.gd", 1, "cond", "warn");             // not Script

            var diags = capture.EndSession();
            Assert.False(capture.SessionActive);

            var only = Assert.Single(diags);
            Assert.Equal("res://broken.gd", only.Path);
            Assert.Equal(9, only.Line);
            Assert.Equal("unexpected indent", only.Message);
            Assert.Equal(ScriptDiagnosticSeverity.Error, only.Severity);
        }

        [Fact]
        public void Route_OutsideSession_RecordsNoDiagnostics()
        {
            var capture = new ScriptErrorCapture();
            capture.Route(EngineErrorKind.Script, "res://broken.gd", 9, "cond", "boom");
            // No session was open; EndSession on no session yields empty.
            Assert.Empty(capture.EndSession());
        }

        [Theory]
        [InlineData("res://addons/wet/light.gd", "res://addons/wet/.godot-mcp-probe-7.gd")]
        [InlineData("res://light.gd", "res://.godot-mcp-probe-7.gd")]
        public void ProbePath_IsAUniqueFileInTheTargetsFolder(string target, string expected)
        {
            Assert.Equal(expected, ScriptErrorCapture.ProbePath(target, 7));
        }

        [Fact]
        public void Route_CompiledPath_IsReportedAsTheTarget()
        {
            // The second probe of a class_name script runs as "ai.gdc": its rows and their text still name the real file.
            var capture = new ScriptErrorCapture();
            var probe = ScriptErrorCapture.CompiledPath("res://scripts/ai.gd");
            Assert.Equal("res://scripts/ai.gdc", probe);
            capture.BeginSession("res://scripts/ai.gd", probe);

            capture.Route(EngineErrorKind.Script, probe, 3, "cond", $"Parse Error: Could not parse \"{probe}\".");

            var row = Assert.Single(capture.EndSession());
            Assert.Equal("res://scripts/ai.gd", row.Path);
            Assert.Equal("Parse Error: Could not parse \"res://scripts/ai.gd\".", row.Message);
        }

        [Fact]
        public void Route_ProbePath_IsReportedAsTheTarget()
        {
            // The probe has a path next to the validated file (so its relative preload() resolves): neither the row, nor
            // its text, nor the console line may show it.
            var lines = new System.Collections.Generic.List<string>();
            var capture = new ScriptErrorCapture { LogSink = (_, m) => lines.Add(m) };
            var probe = ScriptErrorCapture.ProbePath("res://scripts/ai.gd", 7);
            capture.BeginSession("res://scripts/ai.gd", probe);

            capture.Route(EngineErrorKind.Script, probe, 3, "cond", $"Parse Error: Could not parse \"{probe}\".");
            capture.Route(EngineErrorKind.Script, probe, 4, "cond", "Class \".godot-mcp-probe-7.gd\" must implement \"f()\".");
            capture.Route(EngineErrorKind.Script, "res://scripts/other.gd", 1, "cond", "noise");

            var rows = capture.EndSession();
            Assert.Equal(2, rows.Length);
            Assert.All(rows, row => Assert.Equal("res://scripts/ai.gd", row.Path));
            Assert.Equal(3, rows[0].Line);
            Assert.Equal("Parse Error: Could not parse \"res://scripts/ai.gd\".", rows[0].Message);
            Assert.Equal("Class \"ai.gd\" must implement \"f()\".", rows[1].Message);
            Assert.DoesNotContain(lines, l => l.Contains(".godot-mcp-probe-"));
        }

        [Fact]
        public void BeginSession_DiscardsPriorBuffer()
        {
            var capture = new ScriptErrorCapture();
            capture.BeginSession();
            capture.Route(EngineErrorKind.Script, "res://1.gd", 1, "c", "first");
            capture.BeginSession(); // re-open discards the prior row
            capture.Route(EngineErrorKind.Script, "res://2.gd", 2, "c", "second");

            var diags = capture.EndSession();
            var one = Assert.Single(diags);
            Assert.Equal("res://2.gd", one.Path);
        }

        [Fact]
        public void EndSession_WithoutBegin_ReturnsEmpty_AndIsSafe()
        {
            var capture = new ScriptErrorCapture();
            Assert.Empty(capture.EndSession());
        }

        // ---- ScriptErrorCapture: path-match filter (cross-talk defense) ---------------------------

        [Fact]
        public void Session_WithTarget_DropsScriptErrorsForOtherFiles()
        {
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://under_test.gd");

            // The file under validation -> kept.
            capture.Route(EngineErrorKind.Script, "res://under_test.gd", 3, "c", "real error");
            // An off-thread reload / dependency error in ANOTHER file fires mid-session -> dropped.
            capture.Route(EngineErrorKind.Script, "res://unrelated.gd", 1, "c", "noise");
            // A dependency error touching a third file (e.g. preload target) -> dropped.
            capture.Route(EngineErrorKind.Script, "res://lib/dep.gd", 7, "c", "dep noise");

            var diags = capture.EndSession();
            var only = Assert.Single(diags);
            Assert.Equal("res://under_test.gd", only.Path);
            Assert.Equal("real error", only.Message);
        }

        [Fact]
        public void Session_WithTarget_KeepsPathlessScriptError_ForCallerToStamp()
        {
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://under_test.gd");

            // The engine occasionally omits the source path; keep it so the tool can stamp the target.
            capture.Route(EngineErrorKind.Script, "", 5, "c", "located-less error");
            capture.Route(EngineErrorKind.Script, null, 6, "c", "null-path error");

            var diags = capture.EndSession();
            Assert.Equal(2, diags.Length);
            Assert.All(diags, d => Assert.True(string.IsNullOrEmpty(d.Path)));
        }

        [Fact]
        public void Session_WithTarget_MatchesPathCaseInsensitively()
        {
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://Scripts/Player.gd");

            capture.Route(EngineErrorKind.Script, "res://scripts/player.gd", 2, "c", "case-variant");

            var only = Assert.Single(capture.EndSession());
            Assert.Equal("res://scripts/player.gd", only.Path);
        }

        [Fact]
        public void Session_WithTarget_MatchesAbsoluteEnginePath_AgainstResTarget()
        {
            // The session target is always a res:// path, but the engine logger may report an absolute path
            // for the same file. The genuine diagnostic for the file under test must NOT be dropped.
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://scripts/player.gd");

            capture.Route(EngineErrorKind.Script, @"C:\proj\scripts\player.gd", 5, "c", "absolute-path error");
            capture.Route(EngineErrorKind.Script, "/home/u/proj/scripts/other.gd", 1, "c", "absolute noise");

            var only = Assert.Single(capture.EndSession());
            Assert.Equal(@"C:\proj\scripts\player.gd", only.Path);
        }

        [Fact]
        public void Session_WithTarget_DoesNotMatchShallowerFileSharingBasename()
        {
            // Collision guard: the target is nested (res://scripts/ui/player.gd) and an UNRELATED error fires
            // for a shallower file that happens to share the basename (res://player.gd). The reversed
            // target.EndsWith("/" + engine) match would wrongly attribute the root file's error to the file
            // under validation, re-opening the cross-talk the filter exists to prevent. It must be DROPPED.
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://scripts/ui/player.gd");

            // The genuine error for the file under test -> kept (clause 1, exact after normalization).
            capture.Route(EngineErrorKind.Script, "res://scripts/ui/player.gd", 3, "c", "real error");
            // An off-thread error for the SHALLOWER same-basename file -> must be dropped (no reversed match).
            capture.Route(EngineErrorKind.Script, "res://player.gd", 1, "c", "shallow same-basename noise");

            var only = Assert.Single(capture.EndSession());
            Assert.Equal("res://scripts/ui/player.gd", only.Path);
            Assert.Equal("real error", only.Message);
        }

        [Fact]
        public void Session_WithoutTarget_CollectsAllScriptErrors_LegacyBehavior()
        {
            var capture = new ScriptErrorCapture();
            capture.BeginSession(); // no target -> no filtering

            capture.Route(EngineErrorKind.Script, "res://a.gd", 1, "c", "a");
            capture.Route(EngineErrorKind.Script, "res://b.gd", 2, "c", "b");

            Assert.Equal(2, capture.EndSession().Length);
        }

        // ---- ScriptErrorCapture: anonymous probe-path attribution (issue #194) --------------------

        [Theory]
        [InlineData("gdscript://-9223369043698707884.gd", true)]
        [InlineData("GDScript://anything.gd", true)]            // scheme is matched case-insensitively
        [InlineData("res://scripts/ai.gd", false)]
        [InlineData(@"C:\proj\scripts\ai.gd", false)]
        [InlineData("user://x.gd", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsAnonymousProbePath_DetectsSyntheticGdScriptScheme(string? path, bool expected)
        {
            Assert.Equal(expected, ScriptErrorCapture.IsAnonymousProbePath(path));
        }

        [Fact]
        public void Session_AnonymousProbePath_IsAttributedToSessionTarget()
        {
            // The validate probe is a throwaway GDScript with no ResourcePath, so Godot tags its parse error
            // with a synthetic 'gdscript://<hash>.gd' name. Before #194 the path-match filter DROPPED that row
            // (it never equals the res:// target) -> zero structured rows -> generic ParseError fallback. It
            // must now be KEPT and re-stamped with the file actually under validation.
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://scripts/ai.gd");

            capture.Route(EngineErrorKind.Script, "gdscript://-9223369043698707884.gd", 3,
                "cond", "Parse Error: Unexpected token.");

            var only = Assert.Single(capture.EndSession());
            Assert.Equal("res://scripts/ai.gd", only.Path);   // remapped to the real file, not the synthetic name
            Assert.Equal(3, only.Line);
            Assert.Equal("Parse Error: Unexpected token.", only.Message);
        }

        [Fact]
        public void Route_AnonymousProbePath_LogSink_ShowsSessionTarget_NotSyntheticName()
        {
            // console-get-logs (the passive LogSink) must surface the real res:// path during validation, not
            // the confusing throwaway 'gdscript://<hash>.gd' temp name the engine assigns the probe (#194 #3).
            var lines = new System.Collections.Generic.List<string>();
            var capture = new ScriptErrorCapture { LogSink = (_, m) => lines.Add(m) };
            capture.BeginSession("res://scripts/board.gd");

            capture.Route(EngineErrorKind.Script, "gdscript://-42.gd", 5, "cond", "boom");

            var line = Assert.Single(lines);
            Assert.Contains("res://scripts/board.gd:5", line);
            Assert.DoesNotContain("gdscript://", line);
        }

        [Fact]
        public void Route_AnonymousProbePath_NoSession_LeavesSyntheticNameInLog()
        {
            // With no validation session there is nothing to attribute the synthetic path to, so it is left as
            // reported (the remap is strictly a validation-session convenience, not a global rewrite).
            var lines = new System.Collections.Generic.List<string>();
            var capture = new ScriptErrorCapture { LogSink = (_, m) => lines.Add(m) };

            capture.Route(EngineErrorKind.Script, "gdscript://-42.gd", 5, "cond", "boom");

            var line = Assert.Single(lines);
            Assert.Contains("gdscript://-42.gd", line);
        }

        [Fact]
        public void Route_IsThreadSafe_OnlyTargetFileSurvivesConcurrentNoise()
        {
            var capture = new ScriptErrorCapture();
            capture.BeginSession("res://under_test.gd");

            // Hammer Route from many threads: one matching error per "validation" thread plus a flood of
            // off-thread noise for other files. The path-match filter + lock must yield ONLY matching rows,
            // with no torn writes / lost updates.
            const int matching = 50;
            const int noisePerThread = 50;
            var threads = new System.Collections.Generic.List<System.Threading.Thread>();
            for (int t = 0; t < 8; t++)
            {
                var thread = new System.Threading.Thread(() =>
                {
                    for (int i = 0; i < matching; i++)
                        capture.Route(EngineErrorKind.Script, "res://under_test.gd", i, "c", "match");
                    for (int i = 0; i < noisePerThread; i++)
                        capture.Route(EngineErrorKind.Script, "res://noise.gd", i, "c", "noise");
                });
                threads.Add(thread);
                thread.Start();
            }
            foreach (var thread in threads)
                thread.Join();

            var diags = capture.EndSession();
            Assert.Equal(8 * matching, diags.Length);
            Assert.All(diags, d => Assert.Equal("res://under_test.gd", d.Path));
        }

        [Fact]
        public void ScriptDiagnosticsResult_Truncated_SerializesAndDefaultsFalse()
        {
            Assert.False(new ScriptDiagnosticsResult().Truncated);

            var r = new ScriptDiagnosticsResult { Truncated = true };
            var json = JsonSerializer.Serialize(r);
            Assert.Contains("\"truncated\"", json);

            var restored = JsonSerializer.Deserialize<ScriptDiagnosticsResult>(json);
            Assert.NotNull(restored);
            Assert.True(restored!.Truncated);
        }

        // ---- FormatLogLine -----------------------------------------------------------------------

        [Theory]
        [InlineData(EngineErrorKind.Script, "res://x.gd", 5, "msg", "[Script] res://x.gd:5 — msg")]
        [InlineData(EngineErrorKind.Error, "res://x.gd", -1, "msg", "[Error] res://x.gd — msg")]
        [InlineData(EngineErrorKind.Warning, "", 5, "msg", "[Warning] — msg")]
        public void FormatLogLine_ShapesLocationPrefix(EngineErrorKind kind, string file, int line,
            string text, string expected)
        {
            Assert.Equal(expected, ScriptErrorCapture.FormatLogLine(kind, file, line, text));
        }

        [Fact]
        public void Diagnostics_SortBySeverity_ErrorsBeforeWarnings()
        {
            // Mirrors the ordering Tool_Script.Validate applies before returning.
            var list = new System.Collections.Generic.List<ScriptDiagnostic>
            {
                new("res://a.gd", 1, "w", ScriptDiagnosticSeverity.Warning),
                new("res://b.gd", 2, "e", ScriptDiagnosticSeverity.Error),
            };
            list.Sort((a, b) => a.Severity.CompareTo(b.Severity));
            Assert.Equal(ScriptDiagnosticSeverity.Error, list.First().Severity);
        }
    }

    /// <summary>
    /// Pure-managed coverage for <see cref="ScriptDiagnosticsFilter"/> (issue #194): the <c>class_name</c>
    /// extractor and the global-class self-hide false-positive predicate the editor validator uses to drop the
    /// spurious "Class X hides a global script class" row a class_name file's own probe re-declaration triggers.
    /// No Godot binary required (pure string classification), so these run in the default parallel pool.
    /// </summary>
    public class ScriptDiagnosticsFilterTests
    {
        // ---- ExtractClassNames -------------------------------------------------------------------

        [Fact]
        public void ExtractClassNames_FindsSingleDeclaration()
        {
            var names = ScriptDiagnosticsFilter.ExtractClassNames("class_name AI\nextends RefCounted\n");
            var only = Assert.Single(names);
            Assert.Equal("AI", only);
        }

        [Fact]
        public void ExtractClassNames_FindsDeclaration_AfterExtends()
        {
            // Godot 4 allows `extends` first, then `class_name` on its own line.
            var names = ScriptDiagnosticsFilter.ExtractClassNames("extends Control\nclass_name Board\n");
            Assert.Equal(new[] { "Board" }, names);
        }

        [Fact]
        public void ExtractClassNames_NoDeclaration_ReturnsEmpty()
        {
            Assert.Empty(ScriptDiagnosticsFilter.ExtractClassNames("extends Node\nfunc _ready():\n\tpass\n"));
        }

        [Fact]
        public void ExtractClassNames_IgnoresCommentedAndMidLineTokens()
        {
            // A `class_name` inside a comment, or not at line-start, is NOT a real declaration.
            var src = "# class_name Ghost\nextends Node\nvar x = \"class_name Nope\"\n";
            Assert.Empty(ScriptDiagnosticsFilter.ExtractClassNames(src));
        }

        [Fact]
        public void ExtractClassNames_FindsDeclaration_WithNonAsciiIdentifier()
        {
            // GDScript 4 permits Unicode letters in identifiers, so `class_name Αρχή` is valid. The extractor's
            // capture group is Unicode-aware (\p{L}\p{Nd}) — an ASCII-only [A-Za-z0-9_] class would return empty
            // here, leaving the #194 self-hide false positive un-suppressed for non-ASCII class_name files.
            var names = ScriptDiagnosticsFilter.ExtractClassNames("class_name Αρχή\nextends RefCounted\n");
            var only = Assert.Single(names);
            Assert.Equal("Αρχή", only);
        }

        [Fact]
        public void ExtractClassNames_NullOrEmpty_ReturnsEmpty()
        {
            Assert.Empty(ScriptDiagnosticsFilter.ExtractClassNames(null));
            Assert.Empty(ScriptDiagnosticsFilter.ExtractClassNames(""));
        }

        // ---- IsGlobalClassSelfHide ---------------------------------------------------------------

        [Theory]
        [InlineData("Class \"AI\" hides a global script class.")]
        [InlineData("Parse Error: Class \"AI\" hides a global script class.")]   // engine "Parse Error:" prefix tolerated
        [InlineData("class \"AI\" HIDES A GLOBAL SCRIPT CLASS")]                  // marker matched case-insensitively
        public void IsGlobalClassSelfHide_True_ForDeclaredClassNameHide(string message)
        {
            var declared = new[] { "AI" };
            Assert.True(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(message, declared));
        }

        [Fact]
        public void IsGlobalClassSelfHide_False_ForGenuineParseError()
        {
            var declared = new[] { "AI" };
            Assert.False(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Unexpected identifier \"asdfasdf\" in class body.", declared));
        }

        [Fact]
        public void IsGlobalClassSelfHide_False_WhenHiddenClassIsNotDeclaredByThisFile()
        {
            // A genuine conflict against ANOTHER file's global class name (not one THIS file declares) must NOT
            // be suppressed — only the file's OWN self-hide is the false positive.
            var declared = new[] { "AI" };
            Assert.False(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Class \"Board\" hides a global script class.", declared));
        }

        [Fact]
        public void IsGlobalClassSelfHide_False_WhenFileDeclaresNoClassName()
        {
            Assert.False(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Class \"AI\" hides a global script class.", System.Array.Empty<string>()));
        }

        [Fact]
        public void IsGlobalClassSelfHide_RequiresWholeIdentifierMatch_NotSubstring()
        {
            // "AI" must not match as a substring of "MAIN"/"AItem"; the message names a different class.
            var declared = new[] { "AI" };
            Assert.False(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Class \"MAIN\" hides a global script class.", declared));
        }

        [Fact]
        public void IsGlobalClassSelfHide_Overload_ExtractsFromSource()
        {
            const string source = "class_name Board\nextends RefCounted\n";
            Assert.True(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Class \"Board\" hides a global script class.", source));
            Assert.False(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Some unrelated parse error.", source));
        }

        [Fact]
        public void IsGlobalClassSelfHide_True_ForNonAsciiDeclaredClassName()
        {
            // End-to-end #194 reproduction for a non-ASCII class_name: extraction (Unicode-aware capture) AND the
            // whole-identifier match (IsIdentifierChar uses char.IsLetterOrDigit, already Unicode-aware) must agree
            // so the self-hide row is suppressed. With an ASCII-only extractor this returned false (un-suppressed).
            const string source = "class_name Αρχή\nextends RefCounted\n";
            Assert.True(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Class \"Αρχή\" hides a global script class.", source));
            // A genuine conflict against a DIFFERENT (non-ASCII) class this file does not declare is NOT suppressed.
            Assert.False(ScriptDiagnosticsFilter.IsGlobalClassSelfHide(
                "Class \"Τέλος\" hides a global script class.", source));
        }
    }

    /// <summary>
    /// The single <see cref="ScriptDiagnosticsTests"/> fact that mutates the process-wide
    /// <see cref="ScriptErrorCapture.Current"/> static — extracted here so the other ~21 facts of
    /// <see cref="ScriptDiagnosticsTests"/> (all driving LOCAL <c>new ScriptErrorCapture()</c> instances, never
    /// the static) stay in the default parallel pool. This class joins the serial
    /// <see cref="ScriptErrorCaptureCurrentCollection"/> so it can never race the
    /// <c>ScriptErrorCapture.Current</c> reads/writes in <see cref="RuntimeErrorCaptureRebindTests"/> (issue
    /// #195), and snapshots/restores <c>Current</c> in its ctor/Dispose.
    /// </summary>
    [Collection(ScriptErrorCaptureCurrentCollection.Name)]
    public class ScriptErrorCaptureCurrentTests : IDisposable
    {
        readonly ScriptErrorCapture? _savedCurrent;

        public ScriptErrorCaptureCurrentTests()
        {
            _savedCurrent = ScriptErrorCapture.Current;
        }

        public void Dispose()
        {
            ScriptErrorCapture.Current = _savedCurrent;
        }

        [Fact]
        public void Route_StaticCurrent_IsSettableAndClearable()
        {
            var c = new ScriptErrorCapture();
            ScriptErrorCapture.Current = c;
            Assert.Same(c, ScriptErrorCapture.Current);
            ScriptErrorCapture.Current = null;
            Assert.Null(ScriptErrorCapture.Current);
        }
    }

    /// <summary>
    /// Dedicated serial collection for writers of the process-wide <see cref="ScriptErrorCapture.Current"/>
    /// static (issue #195). <see cref="RuntimeErrorCaptureRebindTests"/> also writes that static, but it lives
    /// in the broader <see cref="RuntimeErrorCaptureSerialCollection"/>; since a test class can join only ONE
    /// collection, this dedicated collection serializes <see cref="ScriptErrorCaptureCurrentTests"/> on its own.
    /// The drift-guard (<c>TestIsolationGuardTests</c>) only requires SOME <c>[Collection]</c> on a static
    /// writer — both collections satisfy that.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class ScriptErrorCaptureCurrentCollection
    {
        public const string Name = "ScriptErrorCapture.Current (serial)";
    }
}

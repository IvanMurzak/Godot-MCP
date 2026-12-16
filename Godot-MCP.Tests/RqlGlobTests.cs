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
using com.IvanMurzak.Godot.MCP.Editor.Rql;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// The pure glob matcher of <c>godot.files(glob)</c> (<see cref="RqlGlob"/>): the segment rules, the
    /// zero-or-more <c>**</c> semantics, escapes, case sensitivity and the refusals.
    /// </summary>
    public class RqlGlobTests
    {
        [Theory]
        [InlineData("*.cfg", "export_presets.cfg", true)]
        [InlineData("*.cfg", "addons/x/export_presets.cfg", false)] // * stays inside a segment
        [InlineData("*.cfg", "axcfg", false)]                        // a dot is literal
        [InlineData("a.cfg", "axcfg", false)]
        [InlineData("*.cfg", "EXPORT_PRESETS.CFG", false)]           // case-sensitive
        [InlineData("*.gd", "player.gd.bak", false)]                  // the match must span the whole path ($ anchor)
        [InlineData("player?.gd", "player1.gd", true)]
        [InlineData("player?.gd", "player12.gd", false)]             // ? is exactly one character
        [InlineData("player?.gd", "player/.gd", false)]              // ? never crosses a /
        public void StarAndQuestionStayInsideASegment(string glob, string path, bool expected) =>
            Assert.Equal(expected, RqlGlob.IsMatch(path, glob));

        [Theory]
        [InlineData("**/*.gd", "player.gd", true)]                   // **/ matches zero segments
        [InlineData("**/*.gd", "actors/enemy.gd", true)]
        [InlineData("**/*.gd", "actors/boss/boss.gd", true)]
        [InlineData("**/*.gd", "actors/enemy.tscn", false)]
        [InlineData("addons/**/*.gd", "addons/plugin/plugin.gd", true)]
        [InlineData("addons/**/*.gd", "addons/plugin.gd", true)]     // zero segments after addons/
        [InlineData("addons/**/*.gd", "other/plugin.gd", false)]
        [InlineData("actors/**/boss.gd", "actors/boss.gd", true)]    // a/**/b matches a/b
        [InlineData("actors/**/boss.gd", "actors/x/boss.gd", true)]
        [InlineData("actors/**/boss.gd", "actors/x/y/boss.gd", true)]
        [InlineData("actors/**/boss.gd", "actors/x/enemy.gd", false)]
        [InlineData("actors/**", "actors/x/y.gd", true)]             // a trailing ** is everything inside …
        [InlineData("actors/**", "actorsXYZ", false)]                // … behind a slash, not a prefix
        [InlineData("actors/**", "actors", false)]                   // … not the segment itself
        [InlineData("**", "anything/at/all.gd", true)]
        public void DoubleStarCrossesSegments(string glob, string path, bool expected) =>
            Assert.Equal(expected, RqlGlob.IsMatch(path, glob));

        [Theory]
        [InlineData(@"fo\*o", "fo*o", true)]
        [InlineData(@"fo\*o", "foo", false)]
        [InlineData(@"a\?b", "a?b", true)]
        [InlineData(@"a\\b", @"a\b", true)]
        [InlineData(@"a\*b", "a*b", true)]
        [InlineData(@"a\*b", "axb", false)]
        public void BackslashEscapesTheNextCharacter(string glob, string path, bool expected) =>
            Assert.Equal(expected, RqlGlob.IsMatch(path, glob));

        [Fact]
        public void TrailingBackslashIsRefused() =>
            Assert.Throws<ArgumentException>(() => RqlGlob.Compile(@"foo\"));

        [Fact]
        public void CompileRejectsNull() =>
            Assert.Throws<ArgumentNullException>(() => RqlGlob.Compile(null!));

        [Fact]
        public void StarRunsAreOneStar() =>
            Assert.Equal(RqlGlob.Compile("a*b").ToString(), RqlGlob.Compile("a**b").ToString());

        [Fact]
        public void EmptyGlobMatchesOnlyTheEmptyPath()
        {
            Assert.True(RqlGlob.IsMatch("", ""));
            Assert.False(RqlGlob.IsMatch("res://a.cfg", ""));
        }
    }
}
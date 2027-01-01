/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS || GODOT_MCP_UNIT_TESTS
#nullable enable
using System;
using System.Text;
using System.Text.RegularExpressions;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    /// <summary>
    /// The pure glob matcher of <c>godot.files(glob)</c> (RqlGodot.FindFiles): compiles a glob to an anchored,
    /// case-sensitive, culture-invariant regex. <c>*</c> matches any run of characters inside one path segment
    /// (never across a <c>/</c>; a run of <c>*</c> is one <c>*</c>), <c>?</c> exactly one character of a segment,
    /// a <c>**</c> segment any run of whole segments — <c>**/</c> matches zero or more of them, a trailing
    /// <c>**</c> everything inside the segment before it (not that segment itself) — and <c>\</c> escapes the
    /// next character. Everything else is literal (no character classes). Unit-tested: Godot-MCP.Tests/RqlGlobTests.cs.
    /// </summary>
    public static class RqlGlob
    {
        /// <summary>Whether <paramref name="path"/> matches <paramref name="glob"/> (compiles the glob on every call).</summary>
        public static bool IsMatch(string path, string glob) => Compile(glob).IsMatch(path);

        /// <summary>The compiled form of <paramref name="glob"/>: anchored, case-sensitive, culture-invariant.</summary>
        /// <exception cref="ArgumentException">A trailing <c>\</c> escapes nothing.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="glob"/> is null.</exception>
        public static Regex Compile(string glob)
        {
            if (glob is null) throw new ArgumentNullException(nameof(glob));
            var segments = glob.Split('/');
            var pattern = new StringBuilder("^");
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                if (segment == "**")
                {
                    // Zero or more whole segments; the group carries the trailing slashes, so no separator is added after it.
                    // A separator goes before the group — unless the previous segment was also **, which already absorbed it.
                    if (i > 0 && segments[i - 1] != "**") pattern.Append('/');
                    pattern.Append(i == segments.Length - 1 ? ".*" : "(?:[^/]+/)*");
                    continue;
                }
                if (i > 0 && segments[i - 1] != "**") pattern.Append('/');
                pattern.Append(Segment(segment));
            }
            pattern.Append('$');
            return new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
        }

        private static string Segment(string segment)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < segment.Length; i++)
            {
                var c = segment[i];
                if (c == '\\')
                {
                    if (i + 1 == segment.Length) throw new ArgumentException(@"a trailing '\' escapes nothing");
                    sb.Append(Regex.Escape(segment[++i].ToString()));
                }
                else if (c == '*')
                {
                    while (i + 1 < segment.Length && segment[i + 1] == '*') i++; // a run of * is one *
                    sb.Append("[^/]*");
                }
                else if (c == '?') sb.Append("[^/]");
                else sb.Append(Regex.Escape(c.ToString()));
            }
            return sb.ToString();
        }
    }
}
#endif
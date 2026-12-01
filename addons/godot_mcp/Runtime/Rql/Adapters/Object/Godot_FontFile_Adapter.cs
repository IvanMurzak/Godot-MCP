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
using System.Linq;
using Godot;
using Rql.Execution;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters
{
    /// <summary>
    /// FontFile: reading its name, style, weight or stretch makes a glyph cache, which is saved with the font. They (and the
    /// editor's <c>props</c>, which has them too) are read only when named, never because the font is shown.
    /// </summary>
    public sealed class Godot_FontFile_Adapter : RqlTypeAdapter<FontFile>
    {
        protected override void Members(MemberTable<FontFile> m)
        {
            var table = m.Untyped;
            // A game's engine objects have no such members; "props" is the editor's.
            table.ExplicitOnly(new[] { "FontName", "StyleName", "FontStyle", "FontWeight", "FontStretch", "props" }.Where(table.Contains).ToArray());
        }
    }
}

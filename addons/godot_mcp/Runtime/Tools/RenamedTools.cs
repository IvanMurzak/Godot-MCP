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
using System.Linq;

namespace com.IvanMurzak.Godot.MCP.Tools
{
    /// <summary>
    /// Tools that changed their id. A call of the old id answers what to use instead (<see cref="Hints"/>); the map also
    /// upgrades what an older addon saved in the project under it: the show/hide choice (<c>GodotMcpFeatureStateMerge</c>: a hidden tool stays hidden)
    /// and the generated skill folder (<see cref="GodotSkillFileGenerator"/>).
    /// </summary>
    public static class RenamedTools
    {
        /// <summary>Old id → new id. <c>script-execute</c> was renamed in 0.43.0 (DEV-314), its hidden alias removed after 0.47.0 (DEV-716).</summary>
        public static readonly IReadOnlyDictionary<string, string> NewNameByOldName = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["script-execute"] = "csharp-exec",
        };

        /// <summary>Old id → what to use instead, for McpPlugin's <c>WithRemovedTools</c>.</summary>
        public static readonly IReadOnlyDictionary<string, string> Hints =
            NewNameByOldName.ToDictionary(renamed => renamed.Key, renamed => $"'{renamed.Value}'", StringComparer.Ordinal);
    }
}

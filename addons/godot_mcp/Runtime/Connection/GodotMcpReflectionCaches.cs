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
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.Godot.MCP.Connection
{
    /// <summary>The process-wide caches that keep a project's assembly (and the addon in it) from unloading on a C# rebuild.</summary>
    public static class GodotMcpReflectionCaches
    {
        /// <summary>
        /// Clear the process-wide caches (System.Text.Json, McpPlugin) that hold this collectible assembly's types.
        /// Run by the plugin's teardown, and again by the reload gate when a tool call that outlived the teardown returns
        /// (it serialized its result after the first clear). Pure-managed statics, safe on any thread; never throws.
        /// </summary>
        public static void Clear()
        {
            // Flush System.Text.Json's process-wide reflection caches — BOTH families (member-accessor AND every
            // options' type-info cache); either alone keeps the ALC pinned (godot#78513), so do NOT narrow this to
            // an accessor-only clear. Rationale: GodotMcpStjReflectionCache.
            try { GodotMcpStjReflectionCache.Clear(); } catch { /* swallow during unload */ }

            // Drop McpPlugin's process-wide static reflection caches. They live in the NON-collectible Default
            // ALC (the resolver loads McpPlugin there) but, during tool registration / parameter-schema build /
            // serialization, get populated with entries that reference THIS collectible addon assembly's types:
            //   • TypeUtils type-name caches hold resolved addon `Type` objects (a Type roots its assembly's ALC);
            //   • TypeMemberUtils field/property caches hold addon `FieldInfo`/`PropertyInfo` (a member roots its
            //     DeclaringType's ALC).
            // Either is a non-collectible→collectible strong static reference = a godot#78513 root (the "Build/
            // tool-registration FAILS while CreateDefaultReflector alone PASSES" bisection signature). McpPlugin
            // exposes the clears; the addon just has to call them on teardown (mirrors the MainThread.Instance
            // and STJ clears above). Pure-managed statics → safe on any thread; the reloaded assembly repopulates
            // lazily on next use.
            try { TypeMemberUtils.ClearAllCaches(); } catch { /* swallow during unload */ }
            try { TypeUtils.ClearTypeCache(); } catch { /* swallow during unload */ }
            try { TypeUtils.ClearAssemblyTypeCache(); } catch { /* swallow during unload */ }
            try { TypeUtils.ClearExactAssemblyTypeCache(); } catch { /* swallow during unload */ }
            try { TypeUtils.ClearEnumerableItemTypeCache(); } catch { /* swallow during unload */ }
        }
    }
}

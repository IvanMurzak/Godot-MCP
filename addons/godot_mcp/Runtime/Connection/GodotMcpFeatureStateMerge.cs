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
using System.Collections.Generic;

namespace com.IvanMurzak.Godot.MCP.Connection
{
    /// <summary>
    /// Pure-managed (no Godot native types, no <c>#if TOOLS</c>, no McpPlugin dependency) merge/capture logic
    /// for the MCP-feature visibility map. Splitting this from the live <c>IToolManager</c>/<c>IPromptManager</c>/
    /// <c>IResourceManager</c> wiring keeps the effective-state and capture rules unit-testable in the
    /// plain-xUnit <c>Godot-MCP.Tests</c> host: the editor-only code (in <c>GodotMcpConnection</c>, behind
    /// <c>#if TOOLS</c>) just supplies the live item names + a setter delegate and lets this decide WHAT to do.
    ///
    /// <para>
    /// Two operations, mirroring the two directions the dock needs:
    /// <list type="bullet">
    ///   <item><b>Reapply</b> (boot): saved-map ⊕ live-item-names → the set of explicit
    ///   <c>SetVisible(name, visible)</c> calls to make. Only saved entries whose name still exists in the
    ///   live set are applied (UNKNOWN-NAME PRUNING — a renamed/removed tool's stale entry is ignored); a
    ///   live item with NO saved entry is left at its manager default (DEFAULT-EMPTY = ALL-ENABLED).</item>
    ///   <item><b>Capture</b> (after a user toggle / for round-trip): live-item-names + their current visible
    ///   → the list of <see cref="GodotMcpFeatureState"/> entries to persist. Every live item is captured so
    ///   the on-disk map is a faithful snapshot the next reapply can restore.</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class GodotMcpFeatureStateMerge
    {
        /// <summary>The entry name that stands for every item without an entry of its own (<c>configure --disable-all-tools</c>).</summary>
        public const string AllItems = "*";

        /// <summary>
        /// Compute the explicit visibility to apply for each LIVE item given the SAVED entries. The result
        /// maps each live item name to the visibility the reapply step should push via the manager's
        /// <c>SetVisible</c>:
        /// <list type="bullet">
        ///   <item>name present in <paramref name="saved"/> → that saved <see cref="GodotMcpFeatureState.Visible"/>;</item>
        ///   <item>name NOT in <paramref name="saved"/> → omitted from the result (leave at live default —
        ///   DEFAULT-EMPTY = ALL-ENABLED, so the reapply makes no call for it).</item>
        /// </list>
        /// Saved entries whose name is not in <paramref name="liveItemNames"/> are dropped (UNKNOWN-NAME
        /// PRUNING). Last-wins on duplicate saved names (defensive against a hand-edited file). An
        /// <see cref="AllItems"/> entry covers the live items without an entry of their own.
        /// What <paramref name="project"/> (<see cref="GodotMcpProjectFeatures"/>) decides wins over
        /// <paramref name="saved"/>. The returned dictionary's key order is not significant.
        /// </summary>
        public static IReadOnlyDictionary<string, bool> ComputeReapply(
            IEnumerable<string> liveItemNames,
            IReadOnlyList<GodotMcpFeatureState> saved,
            IReadOnlyList<GodotMcpFeatureState>? project = null)
        {
            var savedByName = IndexByName(saved);
            var projectByName = IndexByName(project ?? System.Array.Empty<GodotMcpFeatureState>());

            var result = new Dictionary<string, bool>();
            foreach (var name in new HashSet<string>(liveItemNames))
            {
                // Only emit an explicit call when there is a preference for this live item;
                // otherwise leave the manager default untouched (all visible by default).
                if ((Decide(projectByName, name) ?? Decide(savedByName, name)) is { } visible)
                    result[name] = visible;
            }

            return result;
        }

        /// <summary>
        /// What <paramref name="entries"/> say about one item: its own entry (also under the old id of a renamed tool), else
        /// the <see cref="AllItems"/> entry, else null.
        /// </summary>
        public static bool? Decide(IReadOnlyList<GodotMcpFeatureState> entries, string name) => Decide(IndexByName(entries), name);

        static bool? Decide(Dictionary<string, bool> byName, string name)
            => byName.TryGetValue(name, out var visible) || byName.TryGetValue(AllItems, out visible) ? visible : null;

        /// <summary>Index entries by name (last-wins) so a duplicated / hand-edited entry resolves deterministically.</summary>
        static Dictionary<string, bool> IndexByName(IReadOnlyList<GodotMcpFeatureState> entries)
        {
            var byName = new Dictionary<string, bool>();
            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Name))
                    continue;
                byName[entry.Name] = entry.Visible;
            }
            // A choice stored under a renamed tool's old id carries over to its new id.
            foreach (var renamed in global::com.IvanMurzak.Godot.MCP.Tools.RenamedTools.NewNameByOldName)
                if (byName.TryGetValue(renamed.Key, out var oldVisible) && !byName.ContainsKey(renamed.Value))
                    byName[renamed.Value] = oldVisible;

            return byName;
        }

        /// <summary>
        /// Capture the current visible-state of every LIVE item into a persistable list. <paramref name="liveItems"/>
        /// pairs each live item name with its current visible flag (as the manager reports it). Every live item
        /// is captured (a faithful snapshot), so reapplying this exact map later restores the same state. Items
        /// with an empty name are skipped (defensive). Order follows enumeration order of <paramref name="liveItems"/>.
        /// </summary>
        public static List<GodotMcpFeatureState> Capture(IEnumerable<(string Name, bool Visible)> liveItems)
        {
            var captured = new List<GodotMcpFeatureState>();
            var seen = new HashSet<string>();
            foreach (var (name, visible) in liveItems)
            {
                if (string.IsNullOrEmpty(name) || !seen.Add(name))
                    continue;
                captured.Add(new GodotMcpFeatureState(name, visible));
            }
            return captured;
        }

        /// <summary>
        /// Update (or insert) one item's saved entry in <paramref name="saved"/>, returning the same list for
        /// fluent use. Used when the user toggles a single item in the list window: the in-memory map is patched
        /// then persisted, without recapturing the whole live set. Last-wins if the name already exists.
        /// </summary>
        public static List<GodotMcpFeatureState> Upsert(List<GodotMcpFeatureState> saved, string name, bool visible)
        {
            if (string.IsNullOrEmpty(name))
                return saved;

            for (int i = 0; i < saved.Count; i++)
            {
                if (saved[i] != null && saved[i].Name == name)
                {
                    saved[i].Visible = visible;
                    return saved;
                }
            }

            saved.Add(new GodotMcpFeatureState(name, visible));
            return saved;
        }
    }
}

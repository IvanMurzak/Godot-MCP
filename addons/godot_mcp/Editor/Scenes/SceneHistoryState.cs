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

namespace com.IvanMurzak.Godot.MCP.Editor
{
    /// <summary>
    /// What one scene's undo history says about unsaved changes, beyond Godot's own flag, which calls a changed scene saved in
    /// three cases (all seen in real editors): a change made after undoing past the last save (before 4.6), a change merged
    /// into the action that was saved (before 4.6), and a changed scene rebuilt because a scene it instances was saved, which
    /// clears its history as "saved" (4.5 and 4.8). Pure: <see cref="SceneHistoryWatch"/> feeds it the editor's signals.
    /// </summary>
    internal sealed class SceneHistoryState
    {
        // The undo history emitted version_changed and its manager has not said yet whether that was a commit or an undo / redo.
        private bool _changing;

        /// <param name="version">The version the history has now.</param>
        /// <param name="known">Whether the scene is certain to equal its file now. No version number proves that: a built-in
        /// script's text is not in the history, and Godot clears the history of a changed scene.</param>
        internal SceneHistoryState(ulong version, bool known)
        {
            Version = SavedVersion = version;
            Known = known;
        }

        /// <summary>A state kept across a C# reload; a history that moved on meanwhile is not known any more.</summary>
        internal SceneHistoryState(ulong version, ulong lastVersion, ulong savedVersion, bool known, bool lost)
        {
            Version = version;
            SavedVersion = savedVersion;
            Known = known && version == lastVersion;
            Lost = lost;
        }

        internal ulong Version { get; private set; }
        internal ulong SavedVersion { get; private set; }

        /// <summary>Whether the history was followed since a moment its scene equalled its file.</summary>
        internal bool Known { get; private set; }

        /// <summary>Changed until the next save: undo / redo cannot reach the saved state any more.</summary>
        internal bool Lost { get; private set; }

        /// <summary>The history's own <c>version_changed</c>; the manager's signal that follows tells the kind.</summary>
        internal void VersionChanged() => _changing = true;

        /// <summary>The manager's <c>version_changed</c>: an undo or a redo in some history.</summary>
        internal void UndoneOrRedone(ulong version)
        {
            _changing = false;
            Version = version;
        }

        /// <summary>
        /// The manager's <c>history_changed</c>: a commit in, or a clearing of, some history. <paramref name="markedUnsaved"/>:
        /// whether Godot still shows this scene as changed (asked only for an empty history, which may just have been cleared).
        /// </summary>
        internal void CommittedOrCleared(ulong version, int actions, Func<bool> markedUnsaved)
        {
            if (actions == 0)
            {
                // Cleared, and "saved" for Godot (closing a shader's tab clears every history, with a new version).
                if (Version != SavedVersion || markedUnsaved()) Lost = true;
                SavedVersion = version;
            }
            else if (_changing && (Version < SavedVersion || (version == Version && version == SavedVersion)))
                Lost = true; // committed below the saved state (its redo is gone), or merged into the saved action (the version stays)
            _changing = false;
            Version = version;
        }

        /// <summary>The scene has a change its history does not show (a built-in script's text).</summary>
        internal void Lose() => Lost = true;

        /// <summary>Something changed and it is not known in which scene: not known to equal its file until the next save.</summary>
        internal void Doubt() => Known = false;

        /// <summary>
        /// A save of the scene as it is now ends a change whose kind no signal of the manager has told (a commit made on the
        /// UndoRedo itself). Not for a save matched to its scene later: that can run between the two signals of a new change.
        /// </summary>
        internal void Settle() => _changing = false;

        internal void Saved(ulong version)
        {
            Version = SavedVersion = version;
            Known = true;
            Lost = false;
        }

        /// <summary>
        /// Whether the scene has unsaved changes; null when nobody can tell. <paramref name="godotSays"/>: Godot's own flag
        /// (null: not readable), trusted when it says changed, and for "unchanged" only together with a known history.
        /// </summary>
        internal static bool? IsDirty(SceneHistoryState? history, ulong version, bool? godotSays)
        {
            if (godotSays == true || history is { Lost: true } || (history is { Known: true } && version != history.SavedVersion)) return true;
            if (godotSays == null || history == null || history._changing) return null;
            return history.Known ? false : (bool?)null;
        }

        /// <summary>
        /// Godot's "(*)" mark of each open scene, read from the scene tabs; null where a tab cannot be matched to its scene.
        /// <paramref name="paths"/>: the open scenes in tab order ("" = never saved); an empty tab (no root) is not among them.
        /// </summary>
        internal static bool?[] TabMarks(IReadOnlyList<(string title, bool hasRoot)> tabs, IReadOnlyList<string> paths)
        {
            var marks = new bool?[paths.Count];
            var titles = new List<string>();
            foreach (var (title, hasRoot) in tabs)
                if (hasRoot) titles.Add(title);
            if (titles.Count != paths.Count) return marks;
            for (var i = 0; i < marks.Length; i++)
                if (titles[i].Contains(System.IO.Path.GetFileNameWithoutExtension(paths[i]), StringComparison.Ordinal))
                    marks[i] = titles[i].EndsWith("(*)", StringComparison.Ordinal);
            return marks;
        }
    }
}

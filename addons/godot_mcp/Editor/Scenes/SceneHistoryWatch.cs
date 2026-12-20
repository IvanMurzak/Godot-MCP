/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#if TOOLS
#nullable enable
using Godot;

namespace com.IvanMurzak.Godot.MCP.Editor
{
    /// <summary>
    /// Follows the undo history of one open scene for <see cref="SceneChangeTracker"/>. A node of its own, so the history's
    /// signal can be connected as object + method (a C# delegate would break the assembly reload) and still name its history.
    /// </summary>
    [Tool]
    public partial class SceneHistoryWatch : Node
    {
        internal UndoRedo History { get; private set; } = null!;
        internal SceneHistoryState State { get; private set; } = null!;

        /// <summary>The scene's root and path when it was last the edited scene.</summary>
        internal ulong RootId;
        internal string ScenePath = "";

        internal static SceneHistoryWatch Create(UndoRedo history, SceneHistoryState state)
        {
            var watch = new SceneHistoryWatch { History = history, State = state };
            history.Connect(UndoRedo.SignalName.VersionChanged, new Callable(watch, MethodName.OnVersionChanged));
            return watch;
        }

        public void OnVersionChanged() => State.VersionChanged();
    }
}
#endif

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
using System.IO;
using Godot;

namespace com.IvanMurzak.Godot.MCP.Editor
{
    /// <summary>
    /// How a scene's file must end when Godot has written all of it. Godot reports a write that broke off (a full disk, a quota) late
    /// or, before 4.5, not at all, and puts the cut file in place. Packs the live scene as the save did and reads the file as
    /// bytes, so nothing is loaded and neither the scene nor the resource cache changes. Main-thread only.
    /// </summary>
    internal sealed class ScenePrint
    {
        readonly int _nodes, _connections, _editables, _lastProperties;

        ScenePrint(int nodes, int connections, int editables, int lastProperties)
        {
            _nodes = nodes;
            _connections = connections;
            _editables = editables;
            _lastProperties = lastProperties;
        }

        /// <summary>The scene under <paramref name="root"/> as it is now (while scene_saved is emitted: as it was written); null when it cannot be packed.</summary>
        internal static ScenePrint? Of(Node root)
        {
            using var packed = new PackedScene();
            if (packed.Pack(root) != Error.Ok) return null;
            var state = packed.GetState();
            var nodes = state.GetNodeCount();
            var editables = packed.Get("_bundled").AsGodotDictionary().TryGetValue("editable_instances", out var paths) ? paths.AsGodotArray().Count : 0;
            return new ScenePrint(nodes, state.GetConnectionCount(), editables, nodes > 0 ? state.GetNodePropertyCount(nodes - 1) : 0);
        }

        /// <summary>Whether <paramref name="file"/> has the scene to its end; false also when it cannot be read.</summary>
        internal bool IsWhole(string file)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
                return SceneFileEnd.IsWhole(stream, _nodes, _connections, _editables, _lastProperties);
            }
            catch (IOException) { return false; }
            catch (System.UnauthorizedAccessException) { return false; }
        }
    }
}
#endif

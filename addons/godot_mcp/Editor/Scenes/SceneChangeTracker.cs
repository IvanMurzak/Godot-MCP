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
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using FileAccess = Godot.FileAccess;

namespace com.IvanMurzak.Godot.MCP.Editor
{
    /// <summary>
    /// Answers which open scenes have unsaved changes (the <c>scenes</c> source's <c>dirty</c>). Godot's own flag (the "(*)" of
    /// the scene tabs, <c>EditorInterface.get_unsaved_scenes</c> on 4.7+) misses some changes, see
    /// <see cref="SceneHistoryState"/>, so this node follows the undo history of every scene from the moment it is opened.
    /// It only listens and reads. A C# reload of the project hands what is known to the new instance. Main-thread only.
    /// </summary>
    [Tool]
    public partial class SceneChangeTracker : Node
    {
        const string KeptMeta = "_godot_mcp_scene_changes";

        internal static SceneChangeTracker? Current { get; private set; }

        readonly List<SceneHistoryWatch> _watches = new List<SceneHistoryWatch>();
        EditorPlugin _plugin = null!;
        EditorUndoRedoManager? _undo;
        TabBar? _tabs;
        // The roots that were open before this tracker, which may have been shown and changed.
        readonly HashSet<ulong> _openBefore = new HashSet<ulong>();
        readonly List<(ulong root, int history, ulong frame)> _shown = new List<(ulong root, int history, ulong frame)>();

        internal static SceneChangeTracker Create(EditorPlugin plugin)
        {
            // Object + method Callables only (see DockStyle): freeing this node disconnects them.
            var tracker = new SceneChangeTracker { _plugin = plugin, _undo = plugin.GetUndoRedo() };
            if (tracker._undo != null)
            {
                tracker._undo.Connect(EditorUndoRedoManager.SignalName.HistoryChanged, new Callable(tracker, MethodName.OnHistoryChanged));
                tracker._undo.Connect(EditorUndoRedoManager.SignalName.VersionChanged, new Callable(tracker, MethodName.OnVersionChanged));
            }
            // The viewport the edited scene is put in. Scenes restored at startup are all shown within one frame, and the plugin's
            // scene_changed comes after it, for the last one only.
            EditorInterface.Singleton.GetEditorViewport2D().Connect(Node.SignalName.ChildEnteredTree, new Callable(tracker, MethodName.OnSceneShown));
            plugin.Connect(EditorPlugin.SignalName.SceneSaved, new Callable(tracker, MethodName.OnSceneSaved));
            tracker.Restore();
            tracker.FollowEditedScene();
            Current = tracker;
            return tracker;
        }

        public override void _ExitTree()
        {
            if (ReferenceEquals(Current, this)) Current = null;
        }

        public override void _Process(double delta)
        {
            // Godot creates a history by the end of the frame that shows its scene; asking for a missing one prints an error.
            for (var i = _shown.Count - 1; i >= 0; i--)
            {
                var (root, history, frame) = _shown[i];
                if (frame == Engine.GetProcessFrames()) continue;
                _shown.RemoveAt(i);
                if (InstanceFromId(root) is Node scene) Follow(scene, history);
            }
        }

        public void OnSceneShown(Node node)
        {
            if (_undo != null && node == EditorInterface.Singleton.GetEditedSceneRoot())
                _shown.Add((node.GetInstanceId(), _undo.GetObjectHistoryId(node), Engine.GetProcessFrames()));
        }

        public void OnVersionChanged()
        {
            FollowEditedScene();
            foreach (var watch in _watches) watch.State.UndoneOrRedone(watch.History.GetVersion());
        }

        public void OnHistoryChanged()
        {
            FollowEditedScene();
            foreach (var watch in _watches)
                watch.State.CommittedOrCleared(watch.History.GetVersion(), watch.History.GetHistoryCount(), () => IsMarked(watch.ScenePath));
        }

        public void OnSceneSaved(string path)
        {
            FollowEditedScene();
            // Godot emits this after a failed write too: only a file just written is a save.
            if (Math.Abs(Time.GetUnixTimeFromSystem() - FileAccess.GetModifiedTime(path)) > 3) return;
            var edited = EditorInterface.Singleton.GetEditedSceneRoot();
            var watch = WatchOf(path);
            // Save As: the root gets its new path after this signal. A path that is open belongs to a scene nobody followed.
            if (watch == null && edited != null && Array.IndexOf(EditorInterface.Singleton.GetOpenScenes(), path) < 0)
                watch = WatchOf(edited);
            if (watch == null) return;
            watch.State.Saved(watch.History.GetVersion());
            watch.ScenePath = path;
        }

        /// <summary>
        /// The scenes open in the editor, in tab order, with their unsaved state: true, false, or null when it cannot be
        /// told. A scene that was never saved has the path "" and is always unsaved. An empty tab is no scene.
        /// </summary>
        internal List<(string path, bool active, bool? dirty)> OpenScenes()
        {
            var editor = EditorInterface.Singleton;
            FollowEditedScene();
            var edited = editor.GetEditedSceneRoot();
            var paths = OpenPaths(out var roots);
            var marks = TabMarks(paths, out var currentTab);
            var active = edited == null ? -1
                : roots != null ? roots.IndexOf(edited)
                : edited.SceneFilePath.Length > 0 ? Array.IndexOf(paths, edited.SceneFilePath)
                : currentTab >= 0 && paths[currentTab].Length == 0 ? currentTab : Array.IndexOf(paths, "");

            Func<string, bool?> elsewhere;
            if (editor.HasMethod("get_unsaved_scenes")) // 4.7+, covers the script and shader editors and the plugins
            {
                var unsaved = editor.Call("get_unsaved_scenes").AsStringArray();
                // Godot still names a scene by its old path after a move, and by "" after its first Save As.
                var named = editor.GetOpenScenes();
                var unmatched = unsaved.Any(u => u.Length > 0 && Array.IndexOf(paths, u) < 0)
                    || unsaved.Count(u => u.Length == 0) > paths.Count(p => p.Length == 0);
                elsewhere = path => Array.IndexOf(unsaved, path) >= 0 ? true
                    : unmatched && Array.IndexOf(named, path) < 0 ? (bool?)null : false;
            }
            else elsewhere = UnsavedInEditors(paths);

            var scenes = new List<(string, bool, bool?)>();
            for (var i = 0; i < paths.Length; i++)
            {
                bool? dirty = true; // never saved, or its file is gone: the editor has the only copy
                if (paths[i].Length > 0 && FileAccess.FileExists(paths[i]))
                {
                    var watch = roots != null ? WatchOf(roots[i]) : WatchOf(paths[i]);
                    dirty = roots != null && IsUntouched(roots[i]) ? marks[i]
                        : SceneHistoryState.IsDirty(watch?.State, watch?.History.GetVersion() ?? 0, marks[i]);
                    if (dirty != true && elsewhere(paths[i]) is var other && other != false) dirty = other;
                }
                scenes.Add((paths[i], i == active, dirty));
            }
            return scenes;
        }

        /// <summary>Follow the edited scene's history now, before it is asked about or changes further.</summary>
        void FollowEditedScene()
        {
            if (_undo != null && EditorInterface.Singleton.GetEditedSceneRoot() is { } root) Follow(root, _undo.GetObjectHistoryId(root));
        }

        /// <summary>Follow a scene's history. Its id can only be asked for while the scene is the edited one.</summary>
        void Follow(Node root, int id)
        {
            for (var i = _watches.Count - 1; i >= 0; i--)
            {
                if (IsInstanceValid(_watches[i].History)) continue;
                _watches[i].Free(); // its scene was closed
                _watches.RemoveAt(i);
            }
            if (id <= 0 || _undo?.GetHistoryUndoRedo(id) is not { } history) return; // 0 is the global history
            var watch = _watches.Find(w => w.History.GetInstanceId() == history.GetInstanceId())
                ?? Add(SceneHistoryWatch.Create(history, new SceneHistoryState(history.GetVersion())));
            if (watch.RootId == root.GetInstanceId() && watch.ScenePath == root.SceneFilePath) return;
            watch.RootId = root.GetInstanceId();
            watch.ScenePath = root.SceneFilePath;
        }

        SceneHistoryWatch Add(SceneHistoryWatch watch)
        {
            _watches.Add(watch);
            AddChild(watch);
            return watch;
        }

        SceneHistoryWatch? WatchOf(Node root) => _watches.Find(w => IsInstanceValid(w.History) && w.RootId == root.GetInstanceId());

        // Restored at startup (Godot 4.8) and not shown since: nobody could change it.
        bool IsUntouched(Node root) => WatchOf(root) == null && !_openBefore.Contains(root.GetInstanceId()) && !_shown.Any(s => s.root == root.GetInstanceId());

        // By the root's current path (a moved scene gets a new one), for Godot before 4.5, which hides background roots.
        SceneHistoryWatch? WatchOf(string path) =>
            _watches.Find(w => IsInstanceValid(w.History) && InstanceFromId(w.RootId) is Node root && root.SceneFilePath == path);

        /// <summary>
        /// The open scenes' paths in tab order ("" = never saved), and their roots where Godot tells (4.5+, by name: the addon
        /// compiles against 4.3). Before, get_open_scenes has one entry per root; newer versions list empty tabs there too,
        /// and the old path of a moved scene.
        /// </summary>
        static string[] OpenPaths(out List<Node>? roots)
        {
            var editor = EditorInterface.Singleton;
            roots = editor.HasMethod("get_open_scene_roots")
                ? editor.Call("get_open_scene_roots").AsGodotArray().Select(r => r.AsGodotObject()).OfType<Node>().ToList()
                : null;
            return roots?.Select(r => r.SceneFilePath).ToArray() ?? editor.GetOpenScenes();
        }

        /// <summary>Godot's "(*)" mark of each of <paramref name="paths"/>, and the index of the tab on screen (-1: no scene).</summary>
        bool?[] TabMarks(string[] paths, out int current)
        {
            current = -1;
            if (_tabs == null || !IsInstanceValid(_tabs))
                _tabs = EditorInterface.Singleton.GetBaseControl().FindChildren("*", "EditorSceneTabs", true, false).FirstOrDefault()
                    ?.FindChildren("*", nameof(TabBar), true, false).OfType<TabBar>().FirstOrDefault();
            if (_tabs == null) return new bool?[paths.Length];
            var tabs = new List<(string title, bool hasRoot)>();
            for (var i = 0; i < _tabs.TabCount; i++)
            {
                // Godot gives every tab its root's class icon, and an empty tab none.
                var hasRoot = _tabs.GetTabIcon(i) != null;
                if (i == _tabs.CurrentTab && hasRoot) current = tabs.Count(t => t.hasRoot);
                tabs.Add((_tabs.GetTabTitle(i), hasRoot));
            }
            if (current >= paths.Length) current = -1; // the bar has not caught up with a closed tab
            return SceneHistoryState.TabMarks(tabs, paths);
        }

        bool IsMarked(string path)
        {
            var paths = OpenPaths(out _);
            var index = Array.IndexOf(paths, path);
            return path.Length > 0 && index >= 0 && TabMarks(paths, out _)[index] == true;
        }

        /// <summary>
        /// Before Godot 4.7: whether the script editor, the shader editor or a plugin holds changes of a scene that are not in
        /// its history (the text of a built-in script or shader). Null when there are some whose scene cannot be named.
        /// </summary>
        Func<string, bool?> UnsavedInEditors(string[] open)
        {
            var editor = EditorInterface.Singleton;
            var resources = new List<string>(); // "res://scene.tscn::id" of a built-in one, "" when unknown
            var scripts = editor.GetScriptEditor().GetOpenScripts().Select(s => s.ResourcePath).ToArray();
            var editors = editor.GetScriptEditor().GetOpenScriptEditors();
            for (var i = 0; i < editors.Count; i++)
            {
                if (!IsChanged(editors[i].GetBaseEditor())) continue;
                // Both lists are in tab order, but an open text file is only among the editors.
                if (scripts.Length == editors.Count) resources.Add(scripts[i]);
                else if (scripts.Any(IsBuiltIn)) resources.Add("");
            }
            foreach (var shader in editor.GetBaseControl().FindChildren("*", "TextShaderEditor", true, false))
                if (shader.FindChildren("*", nameof(CodeEdit), true, false).Any(IsChanged))
                    resources.Add(ShaderPath(shader));
            var scenes = resources.Where(IsBuiltIn).Select(r => r.Split("::")[0]).ToArray();
            var unmatched = scenes.Any(s => s.Length == 0 || Array.IndexOf(open, s) < 0);
            var plugins = _plugin.GetParent().GetChildren().OfType<EditorPlugin>().Where(p => p.HasMethod("_get_unsaved_status")).ToArray();
            return path => Array.IndexOf(scenes, path) >= 0 || plugins.Any(p => p.Call("_get_unsaved_status", path).AsString().Length > 0) ? true
                : unmatched ? (bool?)null : false;
        }

        static bool IsBuiltIn(string resourcePath) => resourcePath.Length == 0 || resourcePath.Contains("::");

        static bool IsChanged(Node? text) => text is TextEdit edit && edit.GetVersion() != edit.GetSavedVersion();

        // The shader list beside the shader editor's tabs has one item per tab, its tooltip is the shader's path.
        static string ShaderPath(Node shader)
        {
            if (shader.GetParent() is not TabContainer tabs) return "";
            return new[] { tabs.GetParent(), tabs.GetParent()?.GetParent() }.OfType<Node>()
                .SelectMany(p => p.FindChildren("*", nameof(ItemList), true, false)).OfType<ItemList>()
                .Where(l => l.ItemCount == tabs.GetTabCount())
                .Select(l => l.GetItemTooltip(tabs.GetTabIdxFromControl((Control)shader)))
                .FirstOrDefault(path => path.StartsWith("res://", StringComparison.Ordinal)) ?? "";
        }

        /// <summary>Keep what is known for the tracker of the reloaded assembly (a plugin that is only disabled must forget it).</summary>
        internal void KeepForReload()
        {
            OpenPaths(out var roots);
            var histories = new global::Godot.Collections.Array();
            foreach (var watch in _watches.Where(w => IsInstanceValid(w.History)))
                histories.Add(new global::Godot.Collections.Array
                {
                    watch.History.GetInstanceId(), watch.State.Version, watch.State.SavedVersion, watch.State.Known, watch.State.Lost,
                    watch.RootId, watch.ScenePath
                });
            var untouched = new global::Godot.Collections.Array();
            foreach (var root in (roots ?? new List<Node>()).Where(IsUntouched)) untouched.Add(root.GetInstanceId());
            EditorInterface.Singleton.GetBaseControl().SetMeta(KeptMeta, new global::Godot.Collections.Array { histories, untouched });
        }

        void Restore()
        {
            OpenPaths(out var roots);
            var open = (roots ?? new List<Node>()).Select(r => r.GetInstanceId());
            var store = EditorInterface.Singleton.GetBaseControl();
            if (store.HasMeta(KeptMeta))
            {
                var kept = store.GetMeta(KeptMeta).AsGodotArray();
                store.RemoveMeta(KeptMeta);
                foreach (var entry in kept[0].AsGodotArray())
                {
                    var state = entry.AsGodotArray();
                    if (InstanceFromId(state[0].AsUInt64()) is not UndoRedo history) continue; // its scene was closed
                    var watch = Add(SceneHistoryWatch.Create(history, new SceneHistoryState(history.GetVersion(),
                        state[1].AsUInt64(), state[2].AsUInt64(), state[3].AsBool(), state[4].AsBool())));
                    watch.RootId = state[5].AsUInt64();
                    watch.ScenePath = state[6].AsString();
                }
                var untouched = kept[1].AsGodotArray().Select(r => r.AsUInt64()).ToHashSet();
                open = open.Where(r => !untouched.Contains(r));
            }
            _openBefore.UnionWith(open);
        }
    }
}
#endif

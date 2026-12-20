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
using com.IvanMurzak.Godot.MCP.Tools;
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
        const ulong ReloadMsec = 10_000;
        const double ScanSeconds = 0.5;
        const string UnknownPath = "?";

        internal static SceneChangeTracker? Current { get; private set; }

        readonly List<SceneHistoryWatch> _watches = new List<SceneHistoryWatch>();
        EditorPlugin _plugin = null!;
        EditorUndoRedoManager? _undo;
        TabBar? _tabs;
        // Instance ids only grow: a root with a smaller id was open before anybody followed it, and may have been changed.
        ulong _since;
        // Scenes put on screen whose history is looked up on the next frame. A scene can be rebuilt while it is shown: both roots
        // are listed then, with the same history.
        readonly List<(ulong root, int history, ulong frame, bool isNew, bool changed)> _shown = new List<(ulong, int, ulong, bool, bool)>();
        // Roots of scenes nobody follows yet (not shown since the editor restored them) with a changed built-in text.
        readonly HashSet<ulong> _changedRoots = new HashSet<ulong>();
        // The open scenes' files just before Godot writes one.
        Dictionary<string, FileStamp> _beforeSave = new Dictionary<string, FileStamp>();
        // A save that may be a Save As: the scene's root gets the path right after the signal. Before: the root that had it already.
        (string path, Node? before, ulong edited, ScenePrint? print, Dictionary<SceneHistoryWatch, ulong> versions, ulong frame)? _savedAs;
        List<CodeEdit> _codeEdits = new List<CodeEdit>();
        double _nodeCount, _sinceScan;

        internal static SceneChangeTracker Create(EditorPlugin plugin)
        {
            var tracker = new SceneChangeTracker { _plugin = plugin, _undo = plugin.GetUndoRedo() };
            try { tracker.Start(); }
            catch
            {
                tracker.Free(); // with its connections
                throw;
            }
            return Current = tracker;
        }

        void Start()
        {
            // Object + method Callables only (see DockStyle): freeing this node disconnects them.
            if (_undo != null)
            {
                _undo.Connect(EditorUndoRedoManager.SignalName.HistoryChanged, new Callable(this, MethodName.OnHistoryChanged));
                _undo.Connect(EditorUndoRedoManager.SignalName.VersionChanged, new Callable(this, MethodName.OnVersionChanged));
            }
            // The viewport the edited scene is put in. Scenes restored at startup are all shown within one frame, and the plugin's
            // scene_changed comes after it, for the last one only.
            EditorInterface.Singleton.GetEditorViewport2D().Connect(Node.SignalName.ChildEnteredTree, new Callable(this, MethodName.OnSceneShown));
            _plugin.Connect(EditorPlugin.SignalName.SceneSaved, new Callable(this, MethodName.OnSceneSaved));
            EditorInterface.Singleton.GetScriptEditor().Connect(ScriptEditor.SignalName.ScriptClose, new Callable(this, MethodName.OnScriptClosing));
            _since = GetInstanceId();
            Restore();
            FollowEditedScene();
        }

        public override void _ExitTree()
        {
            if (ReferenceEquals(Current, this)) Current = null;
        }

        public override void _Process(double delta)
        {
            // Godot creates a history by the end of the frame that shows its scene; asking for a missing one prints an error.
            for (var i = 0; i < _shown.Count; i++)
                if (_shown[i].frame != Engine.GetProcessFrames() && InstanceFromId(_shown[i].root) is Node scene)
                    Follow(scene, _shown[i].history);
            _shown.RemoveAll(s => s.frame != Engine.GetProcessFrames());
            FinishSaveAs();
            if ((_sinceScan += delta) < ScanSeconds) return;
            _sinceScan = 0;
            NoteChangedBuiltIns(exact: false);
        }

        public void OnSceneShown(Node node)
        {
            if (_undo != null && node == EditorInterface.Singleton.GetEditedSceneRoot())
                _shown.Add((node.GetInstanceId(), _undo.GetObjectHistoryId(node), Engine.GetProcessFrames(),
                    node.GetInstanceId() > _since, _changedRoots.Contains(node.GetInstanceId())));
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

        // Before the script's editor is gone: the change stays in the scene's copy of a built-in script.
        public void OnScriptClosing(Script script) => NoteChangedBuiltIns(exact: true);

        /// <summary>
        /// Godot is about to write a scene (<c>EditorPlugin._apply_changes</c>). Afterwards it takes the saved scene's built-in
        /// scripts, and every scene's built-in shaders, for saved, also when the write failed.
        /// </summary>
        internal void BeforeSave()
        {
            FollowEditedScene();
            NoteChangedBuiltIns(exact: true);
            _beforeSave = new Dictionary<string, FileStamp>();
            foreach (var path in OpenPaths(out _).Where(p => p.Length > 0))
            {
                // The content only matters for a scene this save could clear.
                var clean = WatchOf(path) is { } watch && SceneHistoryState.IsDirty(watch.State, watch.History.GetVersion(), false) == false;
                _beforeSave[path] = FileStamp.Of(ProjectSettings.GlobalizePath(path), withContent: !clean);
            }
        }

        public void OnSceneSaved(string path)
        {
            FollowEditedScene();
            path = ProjectSettings.LocalizePath(path);
            var open = OpenPaths(out _).Count(p => p == path);
            if (open > 1) return; // two tabs of one file: the signal does not say which was saved
            var root = RootsAt(path).FirstOrDefault();
            var edited = EditorInterface.Singleton.GetEditedSceneRoot();
            // Save As, of the edited scene or of a background tab (4.7+). EditorInterface.save_scene_as even takes the path of another open scene.
            if (root == null || root != edited)
                _savedAs = (path, root, edited?.GetInstanceId() ?? 0, open == 0 && edited != null ? ScenePrint.Of(edited) : null,
                    _watches.ToDictionary(w => w, w => w.History.GetVersion()), Engine.GetProcessFrames());
            // Godot emits this after a failed write too: the file must have changed. (A write of the same bytes within one tick of
            // the file clock looks the same; nothing is concluded from it.)
            if (root == null || !_beforeSave.TryGetValue(path, out var before) || !before.IsReplacedBy(ProjectSettings.GlobalizePath(path))) return;
            // The save has ended the change whose kind was still open (a commit made past the manager).
            WatchOf(root)?.State.Settle();
            Saved(root, ScenePrint.Of(root), watch => watch.History.GetVersion());
        }

        /// <summary>Find the scene that was saved under a path it did not have: its root has the path now, if Godot took the write for good.</summary>
        void FinishSaveAs()
        {
            if (_savedAs is not { } saved) return;
            var root = RootsAt(saved.path).FirstOrDefault(r => r != saved.before);
            if (root == null && saved.frame == Engine.GetProcessFrames()) return;
            _savedAs = null;
            if (root == null) return;
            if (saved.before != null && IsInstanceValid(saved.before)) Lose(saved.before); // the file has another scene now
            Saved(root, root.GetInstanceId() == saved.edited && saved.print != null ? saved.print : ScenePrint.Of(root),
                watch => saved.versions.TryGetValue(watch, out var version) ? version : null);
        }

        /// <summary>A scene's file was written: the scene is saved if the file is complete, else the editor has the only copy.</summary>
        void Saved(Node root, ScenePrint? print, Func<SceneHistoryWatch, ulong?> version)
        {
            var watch = WatchOf(root);
            if (print == null || !print.IsWhole(ProjectSettings.GlobalizePath(root.SceneFilePath))) Lose(root);
            else if (watch == null) _changedRoots.Remove(root.GetInstanceId());
            else if (version(watch) is { } saved) watch.State.Saved(saved);
            if (watch != null) watch.ScenePath = root.SceneFilePath;
        }

        void Lose(Node root)
        {
            if (WatchOf(root) is { } watch) watch.State.Lose();
            else _changedRoots.Add(root.GetInstanceId());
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
            var builtIns = NoteChangedBuiltIns(exact: true);
            var active = edited == null ? -1
                : roots != null ? roots.IndexOf(edited)
                : edited.SceneFilePath.Length > 0 ? Array.IndexOf(paths, edited.SceneFilePath)
                : currentTab >= 0 && paths[currentTab].Length == 0 ? currentTab : Array.IndexOf(paths, "");

            Func<string, bool?> elsewhere;
            if (editor.HasMethod("get_unsaved_scenes")) // 4.7+, covers the plugins
            {
                var unsaved = editor.Call("get_unsaved_scenes").AsStringArray();
                // Godot still names a scene by its old path after a move, and by "" after its first Save As.
                var named = editor.GetOpenScenes();
                var unmatched = unsaved.Any(u => u.Length > 0 && Array.IndexOf(paths, u) < 0)
                    || unsaved.Count(u => u.Length == 0) > paths.Count(p => p.Length == 0);
                elsewhere = path => Array.IndexOf(unsaved, path) >= 0 ? true
                    : unmatched && Array.IndexOf(named, path) < 0 ? (bool?)null : false;
            }
            else
            {
                var plugins = _plugin.GetParent().GetChildren().OfType<EditorPlugin>().Where(p => p.HasMethod("_get_unsaved_status")).ToArray();
                elsewhere = path => plugins.Any(p => p.Call("_get_unsaved_status", path).AsString().Length > 0);
            }
            var unnamed = builtIns.Any(scene => Array.IndexOf(paths, scene) < 0 || scene.Length == 0);

            var scenes = new List<(string, bool, bool?)>();
            for (var i = 0; i < paths.Length; i++)
            {
                // Never saved, or its file is gone: the editor has the only copy. Two tabs of one file: it is one of them at most.
                bool? dirty = true;
                if (paths[i].Length > 0 && FileAccess.FileExists(paths[i]) && paths.Count(p => p == paths[i]) == 1)
                {
                    var watch = roots != null ? WatchOf(roots[i]) : WatchOf(paths[i]);
                    dirty = watch == null && roots != null && _changedRoots.Contains(roots[i].GetInstanceId()) ? true
                        : watch == null && roots != null && IsUntouched(roots[i]) ? marks[i]
                        : SceneHistoryState.IsDirty(watch?.State, watch?.History.GetVersion() ?? 0, marks[i]);
                    if (dirty != true && elsewhere(paths[i]) is var other && other != false) dirty = other;
                    if (dirty == false && builtIns.Count > 0) dirty = builtIns.Contains(paths[i]) ? true : unnamed ? (bool?)null : false;
                }
                scenes.Add((paths[i], i == active, dirty));
            }
            return scenes;
        }

        /// <summary>Follow the edited scene's history now, before it is asked about or changes further; forget closed scenes.</summary>
        void FollowEditedScene()
        {
            for (var i = _watches.Count - 1; i >= 0; i--)
            {
                if (IsInstanceValid(_watches[i].History)) continue;
                _watches[i].Free();
                _watches.RemoveAt(i);
            }
            FinishSaveAs();
            if (_undo != null && EditorInterface.Singleton.GetEditedSceneRoot() is { } root) Follow(root, _undo.GetObjectHistoryId(root));
        }

        /// <summary>Follow a scene's history. Its id can only be asked for while the scene is the edited one.</summary>
        void Follow(Node root, int id)
        {
            if (id <= 0 || _undo?.GetHistoryUndoRedo(id) is not { } history) return; // 0 is the global history
            var rootId = root.GetInstanceId();
            var watch = _watches.Find(w => w.History.GetInstanceId() == history.GetInstanceId());
            if (watch == null)
            {
                var shown = _shown.Where(s => s.history == id).ToList();
                // A new scene has the version 1, and each action it already has adds one.
                var version = history.GetVersion();
                var known = rootId > _since && shown.All(s => s.isNew) && version <= 1 + (ulong)history.GetHistoryCount();
                watch = Add(SceneHistoryWatch.Create(history, new SceneHistoryState(version, version, known ? 1 : version, known, lost: false)));
                if (_changedRoots.Remove(rootId) | shown.Any(s => s.changed)) watch.State.Lose();
            }
            else if (watch.RootId == rootId && watch.ScenePath == root.SceneFilePath) return;
            // The tab of a new scene whose root was undone is used again, with its history, for the next scene opened. (The version
            // last seen: an action in this frame is already in the history's.) A rebuilt scene keeps its path.
            else if (watch.ScenePath.Length == 0 && root.SceneFilePath.Length > 0 && InstanceFromId(watch.RootId) == null)
                watch.State = new SceneHistoryState(watch.State.Version, known: true);
            watch.RootId = rootId;
            watch.ScenePath = root.SceneFilePath;
        }

        SceneHistoryWatch Add(SceneHistoryWatch watch)
        {
            _watches.Add(watch);
            AddChild(watch);
            return watch;
        }

        // A re-import can replace the root of a background scene: the new one has the path of the one that is gone.
        SceneHistoryWatch? WatchOf(Node root) =>
            _watches.Find(w => IsInstanceValid(w.History) && w.RootId == root.GetInstanceId())
            ?? _watches.Find(w => IsInstanceValid(w.History) && w.ScenePath.Length > 0 && w.ScenePath == root.SceneFilePath && InstanceFromId(w.RootId) == null);

        // By the root's current path (a moved scene gets a new one): the open scenes, before 4.5 only the followed ones.
        SceneHistoryWatch? WatchOf(string path) => RootsAt(path).Select(WatchOf).FirstOrDefault(w => w != null);

        List<Node> RootsAt(string path) =>
            (EditorToolGuards.OpenSceneRoots() ?? _watches.Where(w => IsInstanceValid(w.History)).Select(w => InstanceFromId(w.RootId)).OfType<Node>())
            .Where(r => r.SceneFilePath == path).ToList();

        // Restored at startup (Godot 4.8) and not shown since: only a built-in text can have been changed (_changedRoots).
        bool IsUntouched(Node root) => root.GetInstanceId() > _since && !_shown.Any(s => s.root == root.GetInstanceId());

        /// <summary>
        /// The open scenes' paths in tab order ("" = never saved), and their roots where Godot tells them. Where it does not,
        /// get_open_scenes has one entry per root; newer versions list empty tabs there too, and the old path of a moved scene.
        /// </summary>
        static string[] OpenPaths(out List<Node>? roots)
        {
            roots = EditorToolGuards.OpenSceneRoots();
            return roots?.Select(r => r.SceneFilePath).ToArray() ?? EditorInterface.Singleton.GetOpenScenes();
        }

        /// <summary>Godot's "(*)" mark of each of <paramref name="paths"/>, and the index of the tab on screen (-1: no scene).</summary>
        bool?[] TabMarks(string[] paths, out int current)
        {
            current = -1;
            if (_tabs == null || !IsInstanceValid(_tabs))
                _tabs = EditorToolGuards.SceneTabBar();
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
        /// The scenes ("" = not known which) with a built-in script, shader or JSON whose text was changed in its editor. The undo
        /// history does not have such a change, and Godot forgets it when the editor is closed or another scene is saved, so a
        /// followed scene stays changed from here until it is saved. <paramref name="exact"/>: look for new text editors even
        /// when the number of nodes is the same.
        /// </summary>
        HashSet<string> NoteChangedBuiltIns(bool exact)
        {
            var count = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
            if (exact || count != _nodeCount)
                _codeEdits = EditorInterface.Singleton.GetBaseControl().FindChildren("*", nameof(CodeEdit), true, false).OfType<CodeEdit>().ToList();
            _nodeCount = count;
            var scenes = new HashSet<string>();
            foreach (var text in _codeEdits)
            {
                if (!IsInstanceValid(text) || text.GetVersion() == text.GetSavedVersion() || ResourcePathOf(text) is not { } path) continue;
                if (path.Length > 0 && path != UnknownPath && !path.Contains("::")) continue; // a file of its own
                var scene = path.Split("::")[0];
                scenes.Add(scene);
                if (path == UnknownPath) DoubtEveryScene();
                else if (scene.Length == 0) continue; // a new one, added by an action of its scene's history
                else foreach (var root in RootsAt(scene)) Lose(root);
            }
            return scenes;
        }

        /// <summary>A built-in text of an unknown scene was changed: every open scene is unknown until it is saved or opened again.</summary>
        void DoubtEveryScene()
        {
            foreach (var watch in _watches) watch.State.Doubt();
            var newest = new Node();
            _since = newest.GetInstanceId();
            newest.Free();
        }

        /// <summary>
        /// The path of the resource edited in a tab of the script or shader editor: "" when it has none yet,
        /// <see cref="UnknownPath"/> when it cannot be told, null for other texts.
        /// </summary>
        static string? ResourcePathOf(CodeEdit text)
        {
            Node tab = text;
            while (tab.GetParent() is { } parent && parent is not TabContainer) tab = parent;
            if (tab.GetParent() is not TabContainer tabs || !(tab is ScriptEditorBase || tab.IsClass("TextShaderEditor"))) return null;
            // The list beside the tabs has the paths as tooltips. The script list is sorted and can be filtered: its items name their tab.
            var index = tabs.GetTabIdxFromControl((Control)tab);
            foreach (var list in new[] { tabs.GetParent(), tabs.GetParent()?.GetParent(), tabs.GetParent()?.GetParent()?.GetParent() }.OfType<Node>()
                         .SelectMany(p => p.FindChildren("*", nameof(ItemList), true, false)).OfType<ItemList>())
                for (var i = 0; i < list.ItemCount; i++)
                {
                    var named = list.GetItemMetadata(i).VariantType == Variant.Type.Int;
                    if ((named ? list.GetItemMetadata(i).AsInt32() : list.ItemCount == tabs.GetTabCount() ? i : -1) != index) continue;
                    return list.GetItemTooltip(i) is var path && path.StartsWith("res://", StringComparison.Ordinal) ? path : "";
                }
            // Filtered out of the list. Both of these are in tab order, but an open text file is only among the editors.
            var scripts = EditorInterface.Singleton.GetScriptEditor().GetOpenScripts();
            var editors = EditorInterface.Singleton.GetScriptEditor().GetOpenScriptEditors();
            var at = editors.ToList().FindIndex(e => e == tab);
            return at >= 0 && scripts.Count == editors.Count ? scripts[at].ResourcePath : UnknownPath;
        }

        /// <summary>Keep what is known for the tracker of the reloaded assembly (a plugin that is only disabled must forget it).</summary>
        internal void KeepForReload()
        {
            FollowEditedScene();
            var histories = new global::Godot.Collections.Array();
            foreach (var watch in _watches.Where(w => IsInstanceValid(w.History)))
                histories.Add(new global::Godot.Collections.Array
                {
                    watch.History.GetInstanceId(), watch.State.Version, watch.State.SavedVersion, watch.State.Known, watch.State.Lost,
                    watch.RootId, watch.ScenePath
                });
            var changed = new global::Godot.Collections.Array();
            foreach (var root in _changedRoots) changed.Add(root);
            // A scene shown in this very frame and left again is followed by nobody: then nothing is said about unfollowed scenes.
            var since = _shown.Count == 0 ? _since : ulong.MaxValue;
            EditorInterface.Singleton.GetBaseControl().SetMeta(KeptMeta,
                new global::Godot.Collections.Array { histories, changed, since, Time.GetTicksMsec() });
        }

        void Restore()
        {
            var store = EditorInterface.Singleton.GetBaseControl();
            var kept = store.GetMeta(KeptMeta, new global::Godot.Collections.Array()).AsGodotArray();
            store.RemoveMeta(KeptMeta);
            // After a failed reload the plugin can be away for long: what happened meanwhile is not known.
            if (kept.Count == 0 || Time.GetTicksMsec() - kept[3].AsUInt64() > ReloadMsec) return;
            _since = Math.Min(_since, kept[2].AsUInt64());
            _changedRoots.UnionWith(kept[1].AsGodotArray().Select(r => r.AsUInt64()));
            foreach (var entry in kept[0].AsGodotArray())
            {
                var state = entry.AsGodotArray();
                if (InstanceFromId(state[0].AsUInt64()) is not UndoRedo history) continue; // its scene was closed
                var watch = Add(SceneHistoryWatch.Create(history, new SceneHistoryState(history.GetVersion(),
                    state[1].AsUInt64(), state[2].AsUInt64(), state[3].AsBool(), state[4].AsBool())));
                watch.RootId = state[5].AsUInt64();
                watch.ScenePath = state[6].AsString();
            }
        }
    }
}
#endif

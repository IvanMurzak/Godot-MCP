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
using com.IvanMurzak.Godot.MCP.Editor.Rql.Adapters;
using com.IvanMurzak.Godot.MCP.Tools;
using Godot;
using FileAccess = Godot.FileAccess;
using Rql;

namespace com.IvanMurzak.Godot.MCP.Editor.Rql
{
    public sealed partial class RqlEditorApi
    {
        [RqlCallable("create a scene file (res://….tscn) with a root node of a Godot class, save it and open it; returns the new root node. " +
            "A scene path as rootClass (\"res://enemies/enemy.tscn\") makes an inherited scene of it (Scene → New Inherited Scene)")]
        public Node NewScene(string path, string rootClass = "Node", string? rootName = null)
        {
            path = NewScenePath(path);
            RequireSceneSwitchable(path, "create it");
            if (IsBaseScene(rootClass)) return NewInheritedScene(path, rootClass, rootName);
            var root = EditorToolGuards.ValidateClassDbInstantiation<Node>(RootClass(rootClass), "rootClass", requireParentClass: "Node");
            if (!string.IsNullOrEmpty(rootName)) root.Name = rootName;
            try
            {
                var packed = new PackedScene();
                var packError = packed.Pack(root);
                if (packError != Error.Ok) throw new InvalidOperationException($"could not pack the new scene: {packError}");
                EditorToolGuards.EnsureDirectoryExists(ResPathNormalizer.ParentDir(path));
                var saveError = ResourceSaver.Save(packed, path);
                if (saveError != Error.Ok) throw new InvalidOperationException($"could not save the new scene to '{path}': {saveError}");
            }
            finally { root.Free(); }
            RqlGodot.Wrote(path);
            EditorToolGuards.ReloadReplacedOpenScene(path);
            return OpenScene(path);
        }

        // An inherited scene is a scene whose root instances the base scene; the file is what the editor writes for one.
        private Node NewInheritedScene(string path, string basePath, string? rootName)
        {
            basePath = BaseScenePath(basePath, path);
            var name = string.IsNullOrWhiteSpace(rootName) ? BaseRootName(basePath) : rootName!;
            if (NodeNameRules.Problem(name, _ => false) is { } problem) throw new ArgumentException(problem, nameof(rootName));
            if (!path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"an inherited scene is written as text: give it a .tscn path, not '{path}'", nameof(path));
            var uid = RqlGodot.UidOf(basePath);
            var text = "[gd_scene load_steps=2 format=3]\n\n" +
                       $"[ext_resource type=\"PackedScene\"{(uid != null ? $" uid=\"{uid}\"" : "")} path=\"{basePath.CEscape()}\" id=\"1_base\"]\n\n" +
                       $"[node name=\"{name.CEscape()}\" instance=ExtResource(\"1_base\")]\n";
            EditorToolGuards.EnsureDirectoryExists(ResPathNormalizer.ParentDir(path));
            using (var file = FileAccess.Open(path, FileAccess.ModeFlags.Write)
                ?? throw new InvalidOperationException($"could not write '{path}': {FileAccess.GetOpenError()}"))
                file.StoreString(text);
            RqlGodot.Wrote(path);
            EditorToolGuards.ReloadReplacedOpenScene(path);
            return OpenScene(path);
        }

        private static bool IsBaseScene(string rootClass) =>
            !string.IsNullOrWhiteSpace(rootClass) && (rootClass.Contains("://") || ResPathNormalizer.IsScenePath(rootClass.Trim()));

        private static string BaseScenePath(string basePath, string path)
        {
            basePath = RequireScenePath(basePath);
            EditorToolGuards.RequireResourceExists(basePath, "rootClass", $"no scene at '{basePath}' to inherit from");
            if (basePath == path) throw new ArgumentException("a scene cannot inherit from itself", "rootClass");
            return basePath;
        }

        // The base scene's root name (what the editor names an inherited scene's root).
        private static string BaseRootName(string basePath)
        {
            var state = ResourceLoader.Load<PackedScene>(basePath)?.GetState();
            return state != null && state.GetNodeCount() > 0 ? state.GetNodeName(0).ToString() : System.IO.Path.GetFileNameWithoutExtension(basePath);
        }

        [RqlCallable("reload a scene from its file, discarding its unsaved changes (Scene → Reload Saved Scene): the edited scene, or the " +
            "scene at path (opened when it is not); returns its root node")]
        public Node ReloadScene(string? path = null)
        {
            string target;
            if (!string.IsNullOrWhiteSpace(path)) target = RequireScenePath(path!);
            else
            {
                target = RqlGodot.EditedRoot()?.SceneFilePath ?? "";
                if (target.Length == 0) throw new InvalidOperationException("no saved scene is being edited; pass a res:// scene path");
            }
            EditorToolGuards.RequireResourceExists(target, nameof(path), $"no scene at '{target}'");
            if (Array.IndexOf(Ei.GetOpenScenes(), target) < 0) return OpenScene(target);
            // Reload first (a background tab too), then switch: after a switch Godot ignores reloads for the rest of the frame.
            RequireSceneSwitchable(target, "reload it");
            if (!EditorToolGuards.ReloadReplacedOpenScene(target)) // replaces the cached PackedScene, then reloads the tab
                throw new InvalidOperationException($"'{target}' was not reloaded: its file does not load (see the editor output)");
            return OpenScene(target);
        }

        [RqlCallable("open a scene file (res://….tscn) and make it the edited scene; returns its root node")]
        public Node OpenScene(string path)
        {
            path = RequireScenePath(path);
            EditorToolGuards.RequireResourceExists(path, nameof(path), $"no scene at '{path}'");
            if (RqlGodot.EditedRoot() is { } edited && edited.SceneFilePath == path) return edited;
            var switchedBefore = EditorToolGuards.SwitchedScenesThisFrame;
            Ei.OpenSceneFromPath(path);
            EditorToolGuards.NoteSceneSwitch();
            // Ignored in the frame of an earlier switch; a scene open in a tab is selected instead.
            if (RqlGodot.EditedRoot()?.SceneFilePath != path) EditorToolGuards.SelectOpenSceneTab(path);
            if (RqlGodot.EditedRoot()?.SceneFilePath != path && OpenWithMissingDependencies(path) is { } missing)
                RqlGodot.Warn("missing-dependencies", $"'{path}' references files that no longer exist ({missing}); it was opened " +
                    "anyway (Open Anyway) and those references are empty: list them with rql-query files | where missingDeps.count() > 0");
            var root = RqlGodot.EditedRoot() ?? throw new InvalidOperationException($"opened '{path}' but the editor has no edited scene");
            if (root.SceneFilePath != path)
                throw new InvalidOperationException($"opened '{path}' but the editor shows '{root.SceneFilePath}'" + (switchedBefore
                    ? Array.IndexOf(Ei.GetOpenScenes(), path) >= 0
                        ? ": the scene tab bar had not caught up with an earlier scene change in this editor frame; open it in its own rql-mutate"
                        : ": Godot opens no scene that is not in a tab yet in the editor frame of another scene switch; open it in its own rql-mutate"
                    : ""));
            return root;
        }

        /// <summary>
        /// A scene with a missing dependency does not open in a windowed editor: Godot shows its "Error loading" dialog
        /// (<c>DependencyErrorDialog</c>) and waits for Open Anyway / Fix Dependencies. When that dialog is up for
        /// <paramref name="path"/>, press Open Anyway (the scene opens with the broken references empty) and return the missing
        /// files; null when there is no such dialog. A headless editor opens such scenes without asking.
        /// </summary>
        private static string? OpenWithMissingDependencies(string path)
        {
            var root = (Engine.GetMainLoop() as SceneTree)?.Root;
            // Only the dialog for this file ("Error loading: <file name>"), never one another open left on screen.
            var fileName = path.Substring(path.LastIndexOf('/') + 1);
            var dialog = root?.FindChildren("*", "DependencyErrorDialog", true, false).OfType<AcceptDialog>()
                .FirstOrDefault(d => d.Visible && d.Title.EndsWith(fileName, StringComparison.Ordinal));
            if (dialog == null) return null;
            var missing = string.Join(", ", new FileReferences().MissingDepsOf(path));
            dialog.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            return missing.Length > 0 ? missing : "see the editor output";
        }

        [RqlCallable("save the edited scene to its file, or to a new res://….tscn path (save as); returns the saved path")]
        public string SaveScene(string? path = null)
        {
            var root = RqlGodot.EditedRoot() ?? throw new InvalidOperationException("no scene is being edited; nothing to save");
            if (!string.IsNullOrWhiteSpace(path))
            {
                path = RequireScenePath(path!);
                // Save-as onto another file would replace that scene (Godot overwrites without asking here).
                if (path != root.SceneFilePath && FileAccess.FileExists(path))
                    throw new ArgumentException($"a file already exists at '{path}'; save to a new path, or delete that file first with DeleteResource");
                EditorToolGuards.EnsureDirectoryExists(ResPathNormalizer.ParentDir(path));
                var previousPath = root.SceneFilePath ?? "";
                Ei.SaveSceneAs(path);
                var saved = RqlGodot.EditedRoot()?.SceneFilePath;
                if (saved != path) throw new InvalidOperationException($"save-as to '{path}' did not take effect (the scene path is '{saved ?? "none"}')");
                RqlGodot.SceneSaved(path!, previousPath);
                return path!;
            }
            var existing = root.SceneFilePath;
            if (string.IsNullOrEmpty(existing)) throw new InvalidOperationException("the edited scene was never saved; pass a res:// path: SaveScene(\"res://scenes/x.tscn\")");
            // Saving back would silently recreate a scene file someone deleted (the editor keeps it open before Godot 4.5).
            if (!FileAccess.FileExists(existing))
                throw new InvalidOperationException($"the scene file '{existing}' was deleted; pass a path to save as: SaveScene(\"res://scenes/x.tscn\")");
            var error = Ei.SaveScene();
            if (error != Error.Ok) throw new InvalidOperationException($"could not save '{existing}': {error}");
            RqlGodot.SceneSaved(existing);
            return existing;
        }

        [RqlCallable("save every open scene that has a file")]
        public void SaveAllScenes()
        {
            Ei.SaveAllScenes();
            foreach (var scene in Ei.GetOpenScenes())
                RqlGodot.SceneSaved(scene);
        }

        /// <summary>The <c>scenes</c> source: the scenes open in the editor (tabs), the edited one marked active.</summary>
        public static List<RqlScene> OpenScenes()
        {
            var tracker = SceneChangeTracker.Current ?? throw new InvalidOperationException("the plugin's scene tracker did not start (see the editor output)");
            return tracker.OpenScenes().Select(s => new RqlScene(s.path, s.active, s.dirty)).ToList();
        }

        public string? ValidateReloadScene(string? path) => RqlGodot.Rejection(() =>
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (string.IsNullOrEmpty(RqlGodot.EditedRoot()?.SceneFilePath)) throw new InvalidOperationException("no saved scene is being edited; pass a res:// scene path");
                return;
            }
            var target = RequireScenePath(path!);
            EditorToolGuards.RequireResourceExists(target, nameof(path), $"no scene at '{target}'");
        });

        // Call validator (RQL 0.2, run before the call, on dry runs too): nothing is created or opened when it rejects.
        public string? ValidateNewScene(string path, string rootClass, string? rootName) => RqlGodot.Rejection(() =>
        {
            path = NewScenePath(path);
            if (IsBaseScene(rootClass))
            {
                BaseScenePath(rootClass, path);
                if (!path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"an inherited scene is written as text: give it a .tscn path, not '{path}'", nameof(path));
            }
            else EditorToolGuards.CheckClassDbInstantiation(RootClass(rootClass), "rootClass", requireParentClass: "Node");
        });

        // After a scene switch Godot ignores reloads and opening a scene not in a tab yet for the rest of the editor frame: refuse
        // before anything is written (a tab of the path would keep its old nodes, a new scene would be saved but not opened).
        private static void RequireSceneSwitchable(string path, string what)
        {
            if (!EditorToolGuards.SwitchedScenesThisFrame) return;
            throw new InvalidOperationException(Array.IndexOf(Ei.GetOpenScenes(), path) >= 0
                ? $"'{path}' is open in a tab, and Godot reloads no tab in the editor frame of an earlier scene switch (this call made " +
                  $"one); {what} in its own rql-mutate"
                : $"Godot opens no scene that is not in a tab yet in the editor frame of an earlier scene switch (this call made one); " +
                  $"{what} in its own rql-mutate");
        }

        private static string RootClass(string rootClass) => string.IsNullOrWhiteSpace(rootClass) ? "Node" : rootClass;

        private static string NewScenePath(string path)
        {
            path = RequireScenePath(path);
            if (FileAccess.FileExists(path)) throw new ArgumentException($"a file already exists at '{path}' (open it with OpenScene)");
            return path;
        }

        /// <summary>The trimmed path when it names a res:// scene file (.tscn / .scn); throws otherwise.</summary>
        private static string RequireScenePath(string path)
        {
            var p = ResPathNormalizer.RequireResFilePath(path, nameof(path));
            if (!ResPathNormalizer.IsScenePath(p)) throw new ArgumentException($"'{path}' is not a scene path ending in .tscn or .scn");
            return p.SimplifyPath(); // the form Godot stores as scene_file_path ('res://a/./b.tscn' -> 'res://a/b.tscn')
        }
    }

    /// <summary>One scene open in the editor (the <c>scenes</c> source).</summary>
    public sealed class RqlScene
    {
        public RqlScene(string path, bool active, bool? dirty) { this.path = path; this.active = active; this.dirty = dirty; }

        [RqlDescription("res:// path of the scene file (empty for a scene never saved)")]
        public string path { get; }

        [RqlDescription("file name without extension")]
        public string name => path.Length == 0 ? "[unsaved]" : System.IO.Path.GetFileNameWithoutExtension(path);

        [RqlDescription("true for the scene being edited")]
        public bool active { get; }

        [RqlDescription("true: has unsaved changes (always for a scene never saved); false: has none; null: unknown, treat it as unsaved")]
        public bool? dirty { get; }

        [RqlDescription("root node of the edited scene (null for the other open scenes)")]
        [RqlReference]
        public Node? root => active ? RqlGodot.EditedRoot() : null;

        [RqlCallable("make this the edited scene; returns its root node")]
        public Node Open() => active && RqlGodot.EditedRoot() is { } root ? root : RqlEditorApi.Instance.OpenScene(path);

        [RqlCallable("save this scene (it becomes the edited scene first); returns the saved path")]
        public string Save()
        {
            if (path.Length == 0) throw new InvalidOperationException("this scene was never saved; use editor | call SaveScene(\"res://…tscn\")");
            Open();
            return RqlEditorApi.Instance.SaveScene();
        }
    }
}
#endif

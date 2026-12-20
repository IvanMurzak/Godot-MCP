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
using Godot;

namespace com.IvanMurzak.Godot.MCP.Tools
{
    /// <summary>
    /// Shared guard helpers for the editor-only (<c>#if TOOLS</c>) tool families. These centralize the
    /// small, repeated precondition checks several <c>Tool_*</c> handlers previously performed inline:
    /// resolving the edited scene root / editor resource filesystem (throwing a consistent error when the
    /// editor is in a state that makes the operation impossible), asserting a resource exists, validating a
    /// ClassDB class name before instantiating it, and creating a target directory on demand. Behavior is
    /// identical to the inlined checks they replace — this is a pure de-duplication.
    ///
    /// <para>
    /// Every helper touches a Godot editor/native API (<see cref="EditorInterface"/>, <see cref="ClassDB"/>,
    /// <see cref="DirAccess"/>, <see cref="ResourceLoader"/>), so the whole class lives behind
    /// <c>#if TOOLS</c> and is exercised via the headless Godot smoke (test.md Suite 3), not the plain-xUnit
    /// host. Callers must already be on the editor main thread (the <c>Tool_*</c> handlers invoke these from
    /// inside their <c>MainThread.Instance.Run(...)</c> body).
    /// </para>
    /// </summary>
    internal static class EditorToolGuards
    {
        /// <summary>
        /// The currently-edited scene root, or throw when no scene is open. Pass <paramref name="message"/>
        /// to override the default "no edited scene" text for a call site with a more specific intent.
        /// Main-thread only.
        /// </summary>
        internal static Node GetEditedSceneRootOrThrow(string? message = null)
            => EditorInterface.Singleton.GetEditedSceneRoot()
                ?? throw new Exception(message ?? "No scene is currently being edited.");

        /// <summary>
        /// The editor's resource filesystem, or throw when it is unavailable. Main-thread only.
        /// </summary>
        internal static EditorFileSystem GetResourceFileSystemOrThrow()
            => EditorInterface.Singleton.GetResourceFilesystem()
                ?? throw new Exception("Editor resource filesystem is not available.");

        /// <summary>
        /// Throw an <see cref="ArgumentException"/> (attributed to <paramref name="paramName"/>) when no
        /// resource exists at <paramref name="resPath"/>. Pass <paramref name="message"/> to override the
        /// default text for a call site that phrases the miss differently. Main-thread only.
        /// </summary>
        internal static void RequireResourceExists(string resPath, string paramName, string? message = null)
        {
            if (!ResourceLoader.Exists(resPath))
                throw new ArgumentException(message ?? $"No resource exists at '{resPath}'.", paramName);
        }

        /// <summary>
        /// Validate a Godot <paramref name="className"/> and instantiate it as <typeparamref name="T"/>,
        /// throwing an <see cref="ArgumentException"/> (attributed to <paramref name="paramName"/>) when the
        /// class is unknown, cannot be instantiated, does not derive from
        /// <paramref name="requireParentClass"/> (when supplied), or does not instantiate to
        /// <typeparamref name="T"/>. Returns the validated, freshly-instantiated instance. Main-thread only.
        /// </summary>
        internal static T ValidateClassDbInstantiation<[MustBeVariant] T>(
            string className, string paramName, string? requireParentClass = null)
            where T : GodotObject
        {
            CheckClassDbInstantiation(className, paramName, requireParentClass);
            return ClassDB.Instantiate(className).As<T>()
                ?? throw new ArgumentException($"Godot class '{className}' did not instantiate to a {typeof(T).Name}.", paramName);
        }

        /// <summary>The checks of <see cref="ValidateClassDbInstantiation{T}"/> without creating an instance (call validators).</summary>
        internal static void CheckClassDbInstantiation(string className, string paramName, string? requireParentClass = null)
        {
            if (!ClassDB.ClassExists(className))
                throw new ArgumentException($"Unknown Godot class '{className}'.", paramName);
            if (!ClassDB.CanInstantiate(className))
                throw new ArgumentException($"Godot class '{className}' cannot be instantiated (abstract/virtual).", paramName);
            if (requireParentClass != null && !ClassDB.IsParentClass(className, requireParentClass))
                throw new ArgumentException($"Godot class '{className}' does not derive from {requireParentClass}.", paramName);
        }

        /// <summary>
        /// Keep Godot's resource cache in step with a file that was moved (<paramref name="newPath"/>) or deleted
        /// (<c>null</c>); otherwise a loaded instance stays bound to the old path. Main-thread only.
        /// </summary>
        internal static void RebindCachedResource(string oldPath, string? newPath)
        {
            // A C# wrapper of a cached resource that a GC has found dead, but which is not finalized yet, makes Godot print "Handle is not
            // initialized" when another resource takes over the path, and can drop the cache entry between the check and the load below.
            GC.WaitForPendingFinalizers();
            // CacheMode.Reuse returns the cached instance without touching the (moved or deleted) file.
            if (!ResourceLoader.HasCached(oldPath)
                || ResourceLoader.Load(oldPath, cacheMode: ResourceLoader.CacheMode.Reuse) is not { } cached)
                return;
            Rebind(cached, newPath);

            // Built-in sub-resources are cached as '<old>::<id>' too; carry them along (or unbind them).
            var prefix = oldPath + "::";
            var seen = new HashSet<ulong>();
            var pending = new Stack<Resource>();
            pending.Push(cached);
            while (pending.Count > 0)
            {
                var owner = pending.Pop();
                if (!seen.Add(owner.GetInstanceId()))
                    continue;
                foreach (var info in owner.GetPropertyList())
                {
                    if ((info["usage"].As<PropertyUsageFlags>() & PropertyUsageFlags.Storage) != 0)
                        CollectSubResources(owner.Get(info["name"].AsStringName()), prefix, newPath, pending);
                }
            }
        }

        static void Rebind(Resource resource, string? newPath)
        {
            if (newPath == null)
                resource.ResourcePath = string.Empty;
            else
                resource.TakeOverPath(newPath);
        }

        static void CollectSubResources(Variant value, string oldPrefix, string? newPath, Stack<Resource> pending)
        {
            switch (value.VariantType)
            {
                case Variant.Type.Object when value.AsGodotObject() is Resource sub && sub.ResourcePath.StartsWith(oldPrefix, StringComparison.Ordinal):
                    Rebind(sub, newPath == null ? null : newPath + "::" + sub.ResourcePath.Substring(oldPrefix.Length));
                    pending.Push(sub);
                    break;
                case Variant.Type.Array:
                    foreach (var item in value.AsGodotArray())
                        CollectSubResources(item, oldPrefix, newPath, pending);
                    break;
                case Variant.Type.Dictionary:
                    foreach (var entry in value.AsGodotDictionary())
                    {
                        CollectSubResources(entry.Key, oldPrefix, newPath, pending);
                        CollectSubResources(entry.Value, oldPrefix, newPath, pending);
                    }
                    break;
            }
        }

        /// <summary>The UID file Godot 4.4+ keeps next to scripts, shaders and other non-imported resources.</summary>
        internal const string UidSidecarSuffix = ".uid";

        /// <summary>Metadata files Godot keeps next to a resource file: import settings and (4.4+) its UID.</summary>
        internal static readonly string[] Sidecars = { ReimportClassifier.ImportSidecarSuffix, UidSidecarSuffix };

        /// <summary>
        /// The root of every open scene in tab order (empty tabs have none), or null where Godot does not tell them: before 4.5
        /// (<c>get_open_scene_roots</c> is called by name, the addon compiles against 4.3). Main-thread only.
        /// </summary>
        internal static List<Node>? OpenSceneRoots()
        {
            var editor = EditorInterface.Singleton;
            if (!editor.HasMethod("get_open_scene_roots")) return null;
            var roots = new List<Node>();
            foreach (var root in editor.Call("get_open_scene_roots").AsGodotArray())
                if (root.AsGodotObject() is Node node) roots.Add(node);
            return roots;
        }

        /// <summary>The tab bar of the open scenes, or null when the editor has none (a tree search: keep it when asking often).</summary>
        internal static TabBar? SceneTabBar()
        {
            var tabs = EditorInterface.Singleton.GetBaseControl().FindChildren("*", "EditorSceneTabs", true, false);
            return tabs.Count > 0 && tabs[0].FindChildren("*", nameof(TabBar), true, false) is { Count: > 0 } bars ? bars[0] as TabBar : null;
        }

        /// <summary>
        /// Point open scenes at a moved scene file: the edited scene (and, where Godot tells them, every open scene tab)
        /// whose root — or an instance inside it — still names <paramref name="oldPath"/>. The editor saves a
        /// scene to its root's <c>scene_file_path</c>, so without this the next save recreated the old file.
        /// </summary>
        internal static void RetargetOpenScenes(string oldPath, string newPath)
        {
            // scene_file_path is stored simplified; a caller path like 'res://a/./b.tscn' must still match.
            oldPath = oldPath.SimplifyPath();
            newPath = newPath.SimplifyPath();
            var editor = EditorInterface.Singleton;
            var pending = new Stack<Node>();
            if (OpenSceneRoots() is { } roots) // the edited scene included
            {
                foreach (var root in roots)
                    pending.Push(root);
            }
            else if (editor.GetEditedSceneRoot() is { } edited)
            {
                pending.Push(edited);
            }

            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node.SceneFilePath == oldPath)
                    node.SceneFilePath = newPath;
                foreach (var child in node.GetChildren())
                    pending.Push(child);
            }
        }

        /// <summary>
        /// Close the edited scene when its file was just deleted, so the next save cannot recreate it (the editor
        /// keeps the open scene's path). Uses <c>close_scene</c> (Godot 4.5+, called by name: the addon compiles
        /// against 4.3); before, and for scenes open in background tabs, nothing can be done from a tool (switching to
        /// such a tab and closing it crashed Godot 4.5 while class_name scripts were registering), see
        /// <see cref="ReloadReplacedOpenScene"/>.
        /// </summary>
        internal static void CloseDeletedScene(string deletedPath)
        {
            var editor = EditorInterface.Singleton;
            if (editor.GetEditedSceneRoot()?.SceneFilePath == deletedPath.SimplifyPath() && editor.HasMethod("close_scene"))
            {
                editor.Call("close_scene");
                NoteSceneSwitch();
            }
        }

        private static ulong _sceneSwitchFrame = ulong.MaxValue;

        /// <summary>
        /// Record that the edited scene changed (a switch, a tab reload, a close). For the rest of that editor frame Godot is
        /// "changing scenes" (until its deferred update runs) and ignores <c>EditorInterface.OpenSceneFromPath</c> and
        /// <c>ReloadSceneFromPath</c>, so a second switch in one call needs <see cref="SelectOpenSceneTab"/>, and a reload
        /// cannot happen at all (<see cref="SwitchedScenesThisFrame"/>). Main-thread only.
        /// </summary>
        internal static void NoteSceneSwitch() => _sceneSwitchFrame = Engine.GetProcessFrames();

        /// <summary>Whether this addon changed the edited scene earlier in this editor frame (see <see cref="NoteSceneSwitch"/>).</summary>
        internal static bool SwitchedScenesThisFrame => _sceneSwitchFrame == Engine.GetProcessFrames();

        /// <summary>
        /// A new file was just written at <paramref name="scenePath"/> while a scene of that path is still open in a tab
        /// (its file was deleted while another scene was edited): opening the path would switch to that tab and show the
        /// old nodes. The cached PackedScene is replaced by the new file first, or the reload would read the old one again.
        /// False when no tab has the path, or its file does not load (nothing was reloaded).
        /// </summary>
        internal static bool ReloadReplacedOpenScene(string scenePath)
        {
            var editor = EditorInterface.Singleton;
            scenePath = scenePath.SimplifyPath();
            if (Array.IndexOf(editor.GetOpenScenes(), scenePath) < 0 || !RefreshCachedResource(scenePath)) return false;
            editor.ReloadSceneFromPath(scenePath);
            NoteSceneSwitch(); // the reload re-adds the tab and selects the previous one again
            return true;
        }

        /// <summary>
        /// Make the scene open in a tab at <paramref name="scenePath"/> the edited one by selecting its tab in the scene tab bar.
        /// <c>EditorInterface.OpenSceneFromPath</c> does nothing in the frame of an earlier switch (<see cref="NoteSceneSwitch"/>);
        /// selecting the tab switches at once, like a click on it. False when the path is not open in a tab, or the tab cannot
        /// be told apart (an unsaved scene's tab makes the tab bar and the open-scene list differ). Main-thread only.
        /// </summary>
        internal static bool SelectOpenSceneTab(string scenePath)
        {
            var editor = EditorInterface.Singleton;
            var open = editor.GetOpenScenes();
            var index = Array.IndexOf(open, scenePath.SimplifyPath());
            if (index < 0) return false;
            if (SceneTabBar() is not { } bar || bar.TabCount != open.Length) return false;
            // The bar catches up with a switch only on the next frame: it may still show this tab as current (no signal then).
            if (bar.CurrentTab == index) bar.EmitSignal(TabBar.SignalName.TabChanged, index);
            else bar.CurrentTab = index;
            NoteSceneSwitch();
            return editor.GetEditedSceneRoot()?.SceneFilePath == scenePath.SimplifyPath();
        }

        /// <summary>
        /// Refresh the cached instance of <paramref name="resPath"/> in place from its file (everything holding it sees the
        /// change; unsaved edits to it are replaced). The file is parsed first: a file that does not load leaves the cached
        /// copy untouched (Replace resets the instance before filling it). False when nothing was refreshed. Main-thread only.
        /// </summary>
        internal static bool RefreshCachedResource(string resPath)
        {
            if (ResourceLoader.Load(resPath, string.Empty, ResourceLoader.CacheMode.Ignore) == null) return false;
            ResourceLoader.Load(resPath, string.Empty, ResourceLoader.CacheMode.Replace);
            return true;
        }

        /// <summary>
        /// Ensure <paramref name="absDir"/> exists, creating it recursively when missing and throwing on
        /// failure. Mirrors the "ResourceSaver/FileAccess does not create parent dirs" guard the create-style
        /// tools share. Main-thread only.
        /// </summary>
        internal static void EnsureDirectoryExists(string absDir)
        {
            if (!DirAccess.DirExistsAbsolute(absDir))
            {
                var mkErr = DirAccess.MakeDirRecursiveAbsolute(absDir);
                if (mkErr != Error.Ok)
                    throw new Exception($"Failed to create target directory '{absDir}': {mkErr}.");
            }
        }
    }
}
#endif

#!/usr/bin/env python3
"""
Live cases of the `scenes` source's `dirty`, run last by scripts/smoke_rql.py against a running editor (it leaves scenes that
were never saved open): a change, undo, save, background tabs, scenes never saved, and the changes Godot itself calls saved (a
change after undoing past the save, one merged into the saved action, a changed scene rebuilt because its sub-scene was saved),
a built-in script's text whose tab was closed, Save As of another scene, a save that failed (skipped where the file system
lets this user write a read-only file) and one that broke off midway (skipped without prlimit, which limits the editor's file size).
Changes go through the editor's undo manager, as the Inspector makes them: an rql-mutate also marks the scene unsaved. Every
read must leave files, tabs and unsaved marks alone. Pure stdlib, Python 3.8+.
"""
from __future__ import annotations

import os
import pathlib
import shutil
import subprocess
import time

from smoke_rql_lib import check, disk, must, mutate, q, query, tool

EDITOR = "var ei = EditorInterface.Singleton; "
EDIT = EDITOR + """var root = (Node3D)ei.GetEditedSceneRoot();
var undo = ei.GetBaseControl().GetTree().Root.FindChildren("*", "EditorPlugin", true, false).OfType<com.IvanMurzak.Godot.MCP.GodotMcpPlugin>().First().GetUndoRedo();
void Edit(float x, UndoRedo.MergeMode merge = UndoRedo.MergeMode.Disable) {
    undo.CreateAction("Move", merge); undo.AddDoProperty(root, "position", new Vector3(x, 0, 0));
    undo.AddUndoProperty(root, "position", root.Position); undo.CommitAction(); }
"""
TABS = EDITOR + """var bar = (TabBar)ei.GetBaseControl().FindChildren("*", "EditorSceneTabs", true, false)[0].FindChildren("*", "TabBar", true, false)[0];
"""


def run(host: str, project: pathlib.Path, d: str) -> None:
    a, b, part, level = (f"{d}/open_{name}.tscn" for name in ("a", "b", "part", "level"))
    for path in (a, b, part, level):
        must(f"O scene {path}", mutate(host, f'editor | call NewScene({q(path)}, "Node3D", "Root")'))
    must("O instance", mutate(host, f"editor | call InstantiateScene({q(part)}); editor | call SaveScene()"))

    scenes = [a, b, part, level]
    files = [disk(project, path) for path in scenes]

    def expect(name: str, *dirty: str, unsaved: int = 0) -> None:
        time.sleep(0.3)
        before = [f.read_bytes() for f in files], state(host)
        rows = [line.strip().split("|") for line in must(f"O read: {name}", query(host, "scenes | select path dirty")).splitlines()]
        found = {row[0]: row[1] for row in rows if len(row) == 2 and row[0] in scenes}
        want = {path: "true" if path in dirty else "false" for path in scenes}
        check(f"O {name}", found == want, f"{found}, expected {want}")
        never = sum(row == ['""', "true"] for row in rows)
        check(f"O {name}: {unsaved} never saved", never == unsaved, str(rows))
        check(f"O {name}: the read changed nothing", before == ([f.read_bytes() for f in files], state(host)))

    def show(path: str) -> None:
        must(f"O show {path}", mutate(host, f"editor | call OpenScene({q(path)})"))

    def edit(code: str) -> None:
        must("O edit", tool(host, "csharp-exec", {"csharpCode": EDIT + code + " return root.Position;"}))

    def save() -> None:
        must("O save", mutate(host, "editor | call SaveScene()"))

    expect("no changes")
    show(a)
    edit("Edit(1);")
    expect("a changed", a)
    show(b)
    expect("a changed, in the background", a)
    show(a)
    must("O undo", mutate(host, "editor | call Undo()"))
    expect("undone back to the saved state")
    edit("Edit(2);")
    save()
    expect("saved")
    must("O undo", mutate(host, "editor | call Undo()"))
    expect("undone past the save", a)
    edit("Edit(3);")
    expect("another change after undoing past the save", a)
    save()
    edit("Edit(4, UndoRedo.MergeMode.Ends); ei.SaveScene(); Edit(5, UndoRedo.MergeMode.Ends);")
    expect("a change merged into the saved action", a)
    save()
    show(level)
    edit("Edit(6);")
    show(part)
    edit("Edit(7);")
    save()
    time.sleep(1)
    show(level)
    expect("a changed scene whose sub-scene was saved", level)
    save()
    expect("saved again")
    built_in_text(host, project, f"{d}/open_script.tscn", scenes, expect, show, save)
    broken_off_save(host, project, f"{d}/open_big.tscn", scenes, expect, show, save, edit)
    for count in (1, 2):
        new_scene(host)
        expect(f"{count} never saved", unsaved=count)
    show(b)
    expect("2 never saved, in the background", unsaved=2)


def built_in_text(host: str, project: pathlib.Path, scene: str, scenes: list[str], expect, show, save) -> None:
    """A change of a built-in script's text is not in the undo history, and gone from the script editor with its tab."""
    a, b = scenes[0], scenes[1]
    file = disk(project, scene)
    file.write_text('[gd_scene load_steps=2 format=3]\n\n[sub_resource type="GDScript" id="1"]\nscript/source = "extends Node3D\n"\n\n'
                    '[node name="Root" type="Node3D"]\nscript = SubResource("1")\n', encoding="utf-8")

    def type_text(text: str) -> None:
        show(scene)
        must("O type", tool(host, "csharp-exec", {"csharpCode": EDITOR +
            "ei.EditScript((Script)ei.GetEditedSceneRoot().GetScript()); var tabs = ei.GetScriptEditor(); "
            f'((CodeEdit)tabs.GetCurrentEditor().GetBaseEditor()).InsertTextAtCaret("# {text}\\n"); return 1;'}))

    show(scene)
    scenes.append(scene)
    expect("a scene with a built-in script")
    type_text("first")
    expect("built-in text changed", scene)
    close_script(host)
    expect("built-in text changed, its tab closed", scene)
    show(b)
    expect("built-in text changed, in the background", scene)
    copy = a.replace("open_a", "open_a_copy")
    show(a)
    must("O save as", mutate(host, f"editor | call SaveScene({q(copy)})"))
    scenes[0] = copy
    expect("another scene saved as a new file", scene)
    show(scene)
    save()
    expect("built-in text saved")
    # Closing the tab may drop the text instead of leaving it in the scene's script: the file has what the scene has.
    in_scene = must("O the scene's script", tool(host, "csharp-exec", {"csharpCode": EDITOR +
        "return ((Script)ei.GetEditedSceneRoot().GetScript()).SourceCode;"}))
    check("O the file has the scene's text", ("# first" in in_scene) == ("# first" in file.read_text(encoding="utf-8")), in_scene)

    type_text("second")
    folder, mode = file.parent, file.parent.stat().st_mode
    os.chmod(file, 0o444)
    os.chmod(folder, 0o555)
    try:
        if os.access(file, os.W_OK) or os.access(folder, os.W_OK):
            print("[SKIP] O a failed save: this user can write read-only files", flush=True)
            return
        mutate(host, "editor | call SaveScene()")
    finally:
        os.chmod(folder, mode)
        os.chmod(file, 0o644)
        hide_dialogs(host)
    check("O the save failed", "# second" not in file.read_text(encoding="utf-8"))
    expect("a failed save right after a good one", scene)
    save()
    expect("saved after the failure")


def broken_off_save(host: str, project: pathlib.Path, scene: str, scenes: list[str], expect, show, save, edit) -> None:
    """A write that stops midway (a full disk): Godot puts the cut file in place, and 4.3 reports no error."""
    prlimit = shutil.which("prlimit")
    if prlimit is None:
        print("[SKIP] O a save that broke off: no prlimit here", flush=True)
        return
    file = disk(project, scene)
    file.write_text('[gd_scene format=3]\n\n[node name="Root" type="Node3D"]\n' + "".join(
        f'\n[node name="N{i}" type="Node3D" parent="."]\nvisible = false\n' for i in range(400)), encoding="utf-8")
    show(scene)
    scenes.append(scene)
    edit("Edit(1);")
    save()
    expect("a big scene saved")
    whole = file.stat().st_size
    pid = must("O the editor's pid", tool(host, "csharp-exec", {"csharpCode": "return OS.GetProcessId();"})).split()[-1]
    before = subprocess.run([prlimit, "--pid", pid, "--fsize", "--noheadings", "--raw", "--output", "SOFT,HARD"], capture_output=True, text=True)
    # The signal of a write past the limit would end the editor: handled, the write fails like one on a full disk.
    handled = tool(host, "csharp-exec", {"csharpCode": 'AppDomain.CurrentDomain.SetData("smoke.xfsz", System.Runtime.InteropServices.'
        "PosixSignalRegistration.Create((System.Runtime.InteropServices.PosixSignal)25, signal => signal.Cancel = true)); return 1;"})
    if before.returncode != 0 or len(before.stdout.split()) != 2 or not handled[0]:
        print(f"[SKIP] O a save that broke off: the editor's file size cannot be limited ({before.stderr.strip() or handled[1][:200]})", flush=True)
        return
    soft, hard = before.stdout.split()
    edit("Edit(2);")
    subprocess.run([prlimit, "--pid", pid, f"--fsize={whole // 2}:{hard}"], check=True)
    try:
        mutate(host, "editor | call SaveScene()")
    finally:
        subprocess.run([prlimit, "--pid", pid, f"--fsize={soft}:{hard}"], check=True)
        must("O the limit's signal", tool(host, "csharp-exec", {"csharpCode":
            '((IDisposable)AppDomain.CurrentDomain.GetData("smoke.xfsz")!).Dispose(); AppDomain.CurrentDomain.SetData("smoke.xfsz", null); return 1;'}))
        hide_dialogs(host)
    check("O the file is cut", file.stat().st_size < whole, f"{file.stat().st_size} of {whole}")
    expect("a save that broke off", scene)
    save()
    expect("saved after it")


def hide_dialogs(host: str) -> None:
    must("O close the error dialog", tool(host, "csharp-exec", {"csharpCode": EDITOR +
        'foreach (var dialog in ei.GetBaseControl().GetTree().Root.FindChildren("*", "AcceptDialog", true, false).OfType<AcceptDialog>()'
        ".Where(dialog => dialog.Visible)) dialog.Hide(); return 1;"}))


def close_script(host: str) -> None:
    """The script editor's File > Close, and "Save" in its question (Godot saves no built-in script then)."""
    must("O close the script", tool(host, "csharp-exec", {"csharpCode": EDITOR +
        'var menu = ei.GetScriptEditor().FindChildren("*", "PopupMenu", true, false).OfType<PopupMenu>().First(m => Enumerable.Range(0, m.ItemCount)'
        '.Any(i => m.GetItemText(i) == "Close")); menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(Enumerable.Range(0, menu.ItemCount)'
        '.First(i => menu.GetItemText(i) == "Close"))); return 1;'}))
    time.sleep(0.5)
    must("O confirm", tool(host, "csharp-exec", {"csharpCode": EDITOR +
        'ei.GetScriptEditor().FindChildren("*", "ConfirmationDialog", true, false).OfType<ConfirmationDialog>().FirstOrDefault(dialog => dialog.Visible)'
        "?.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed); return 1;"}))
    time.sleep(0.3)
    left = tool(host, "csharp-exec", {"csharpCode": EDITOR + "return ei.GetScriptEditor().GetOpenScriptEditors().Count;"})[1]
    check("O the script's tab is closed", left.strip().endswith("0"), left)


def state(host: str) -> str:
    """The scene tabs as the editor shows them: titles with their unsaved mark, and the current one."""
    return must("O tabs", tool(host, "csharp-exec", {"csharpCode": TABS +
        'return bar.CurrentTab + ": " + string.Join(", ", Enumerable.Range(0, bar.TabCount).Select(i => bar.GetTabTitle(i)));'}))


def new_scene(host: str) -> None:
    """Scene > New Scene (Ctrl+N), then the Scene dock's "3D Scene" button."""
    must("O new scene", tool(host, "csharp-exec", {"csharpCode":
        "foreach (var pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = Key.N, PhysicalKeycode = Key.N, "
        "CtrlPressed = true, Pressed = pressed }); return 1;"}))
    for _ in range(20):
        time.sleep(0.25)
        pressed = tool(host, "csharp-exec", {"csharpCode": EDITOR +
            'var button = ei.GetBaseControl().FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.Text == "3D Scene" '
            '&& b.IsVisibleInTree()); button?.EmitSignal(BaseButton.SignalName.Pressed); return button != null;'})
        if pressed[1].endswith("true"):
            break
    check("O new root", pressed[1].endswith("true"), pressed[1])

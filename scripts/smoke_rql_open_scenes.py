#!/usr/bin/env python3
"""
Live cases of the `scenes` source's `dirty`, run last by scripts/smoke_rql.py against a running editor (it leaves scenes that
were never saved open): a change, undo, save, background tabs, scenes never saved, and the changes Godot itself calls saved (a
change after undoing past the save, one merged into the saved action, a changed scene rebuilt because its sub-scene was saved).
Changes go through the editor's undo manager, as the Inspector makes them: an rql-mutate also marks the scene unsaved. Every
read must leave files, tabs and unsaved marks alone. Pure stdlib, Python 3.8+.
"""
from __future__ import annotations

import pathlib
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
    files = [disk(project, path) for path in (a, b, part, level)]

    def expect(name: str, *dirty: str, unsaved: int = 0) -> None:
        time.sleep(0.3)
        before = [f.read_bytes() for f in files], state(host)
        rows = [line.strip().split("|") for line in must(f"O read: {name}", query(host, "scenes | select path dirty")).splitlines()]
        found = {row[0]: row[1] for row in rows if len(row) == 2 and row[0] in (a, b, part, level)}
        want = {path: "true" if path in dirty else "false" for path in (a, b, part, level)}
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
    for count in (1, 2):
        new_scene(host)
        expect(f"{count} never saved", unsaved=count)
    show(a)
    expect("2 never saved, in the background", unsaved=2)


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

#!/usr/bin/env python3
"""
Live cases of what wave-5 agent runs (building a small game end to end) could not do, run by scripts/smoke_rql.py against a
running editor: script-validate reporting GDScript warnings (an unused variable) and resolving relative preload() / extends
paths without breaking live scripts, an autoload added with rql-mutate being known to the editor's GDScript compiler at once
(and gone again after Undo), and a clear error for a call without its query.
The C# compiler warnings of script-build are checked by scripts/smoke_reload.py. Pure stdlib, Python 3.8+.
"""
from __future__ import annotations

import pathlib

from smoke_rql_lib import check, must, mutate, q, query, tool
from smoke_rql_models import has, lacks, value_is

TAB = "\t"


def run(host: str, project: pathlib.Path, d: str) -> None:
    missing_query(host)
    gdscript_warnings(host, d)
    relative_preload(host, d)
    autoload_registry(host, d)


def missing_query(host: str) -> None:
    """A call without its query names the argument instead of an internal ArgumentNullException. A GameDev-MCP-Server that
    checks arguments against the input schema refuses it first ([invalid_params]), which is as good."""
    for name in ("rql-query", "rql-mutate"):
        ok, text = tool(host, name, {})
        check(f"W5Q {name} without a query", not ok and "query" in text and ("missing-argument" in text or "[invalid_params]" in text), text)


def gdscript_warnings(host: str, d: str) -> None:
    """script-validate lists the GDScript warnings (shown only in the script editor before) without failing ok."""
    path = f"{d}/w5_warn.gd"
    src = f"extends Node\n\nfunc _ready() -> void:\n{TAB}var unused_counter := 0\n{TAB}var unused_total := 1\n{TAB}print(1)\n"
    must("W5W script-create", tool(host, "script-create", {"scriptPath": path, "content": src}))
    text = must("W5W validate", tool(host, "script-validate", {"scriptPath": path}))
    if "Coarse" in text:
        print("[SKIP] W5W GDScript warnings need the Godot 4.5+ error hook", flush=True)
        return
    has("W5W both unused variables are warnings", text, "unused_counter", "unused_total", "Warning")
    flat = text.replace(" ", "").replace('"', "").lower()
    check("W5W ok stays true and both warnings are counted", "ok:true" in flat and "warningcount:2" in flat, text)
    lacks("W5W the probe's error marker is not shown", text, "Warning treated as error")
    level = must("W5W the warning level is restored", query(host, 'settings | where name == "debug/gdscript/warnings/unused_variable" | select value'))
    value_is("W5W unused_variable stays at Warn (1)", level, "1")


def relative_preload(host: str, d: str) -> None:
    """Relative preload() / extends paths resolve against the script's folder, in script-create's syntax check too."""
    part, user, broken = f"{d}/w5_part.gd", f"{d}/w5_relative.gd", f"{d}/w5_relative_missing.gd"
    must("W5P part script", tool(host, "script-create", {"scriptPath": part, "content": "extends Node\n\nconst VALUE := 3\n"}))
    src = 'extends "w5_part.gd"\n\nconst Part = preload("w5_part.gd")\nvar value := Part.VALUE\n'
    must("W5P script-create accepts a relative preload", tool(host, "script-create", {"scriptPath": user, "content": src}))
    text = must("W5P validate", tool(host, "script-validate", {"scriptPath": user}))
    check("W5P the relative paths resolve", "ErrorCount:0" in text, text)
    ok, text = tool(host, "script-create", {"scriptPath": broken, "content": 'extends Node\n\nconst Part = preload("w5_no_such_file.gd")\n'})
    check("W5P a missing relative preload is still an error", not ok, text)
    lacks("W5P the probe's own path is not shown", text, "godot-mcp-probe", "gdscript://")
    live_script_survives(host, d)


def live_script_survives(host: str, d: str) -> None:
    """Validating a script leaves the live instances of the scripts it preloads working (Godot 4.5 clears a freed script's preloads)."""
    live, user = f"{d}/w5_live.gd", f"{d}/w5_live_user.gd"
    must("W5L live script", tool(host, "script-create", {"scriptPath": live, "content": f"@tool\nextends Node\n\nfunc ping() -> int:\n{TAB}return 4127\n"}))
    must("W5L a script preloading it", tool(host, "script-create", {"scriptPath": user, "content": 'extends Node\n\nconst Live = preload("w5_live.gd")\n'}))
    root = "((Godot.SceneTree)Godot.Engine.GetMainLoop()).Root"
    make = f'var n = new Godot.Node {{ Name = "W5Live" }}; n.SetScript(Godot.ResourceLoader.Load({q(live)})); {root}.AddChild(n); n.Call("ping").AsInt32()'
    text = must("W5L live instance", tool(host, "csharp-exec", {"csharpCode": make}))
    check("W5L the instance answers", "4127" in text, text)
    for _ in range(3):
        must("W5L validate", tool(host, "script-validate", {"scriptPath": user}))
    call = f'var n = {root}.GetNode("W5Live"); var r = n.Call("ping").AsInt32(); n.QueueFree(); r'
    text = must("W5L call after validation", tool(host, "csharp-exec", {"csharpCode": call}))
    check("W5L the instance still answers", "4127" in text, text)


def autoload_registry(host: str, d: str) -> None:
    """An autoload added through rql-mutate is a GDScript singleton for the editor right away; Undo removes it again."""
    name = "W5SmokeAutoload"
    singleton, user = f"{d}/w5_singleton.gd", f"{d}/w5_user.gd"
    must("W5A singleton script", tool(host, "script-create", {"scriptPath": singleton, "content": f"extends Node\n\nfunc ping() -> int:\n{TAB}return 1\n"}))
    must("W5A add the autoload", mutate(host, f"project | call AddAutoload({q(name)}, {q(singleton)})"))
    must("W5A a script using it", tool(host, "script-create", {"scriptPath": user, "content": f"extends Node\n\nfunc _ready() -> void:\n{TAB}print({name}.ping())\n"}))
    text = must("W5A validate", tool(host, "script-validate", {"scriptPath": user}))
    check("W5A the singleton resolves", "ErrorCount:0" in text, text)
    must("W5A undo the autoload", mutate(host, "editor | call Undo()"))
    text = must("W5A validate after undo", tool(host, "script-validate", {"scriptPath": user}))
    # Godot < 4.5 has no error text (Coarse fidelity): the parse error itself is the evidence there.
    unknown = "not declared" in text or "not found" in text or ("Coarse" in text and "ParseError" in text)
    check("W5A undone: the singleton is unknown again", unknown, text)
    must("W5A redo", mutate(host, "editor | call Redo()"))
    text = must("W5A validate after redo", tool(host, "script-validate", {"scriptPath": user}))
    check("W5A redone: the singleton resolves again", "ErrorCount:0" in text, text)
    must("W5A remove the autoload", mutate(host, f"project | call RemoveAutoload({q(name)})"))

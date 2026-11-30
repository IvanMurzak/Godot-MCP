#!/usr/bin/env python3
"""
Goldens of what an agent sees through the addon: tools/list, the type texts and the answer of every engine-type case and cell
(results and errors), normalised (instance ids, session handles), in the editor and in a game.

    python scripts/goldens.py --godot <godot mono console binary> --project <built Godot-Tests copy>             # compare
    python scripts/goldens.py --godot … --project … --record                                                     # re-record

Compares with (or writes) `Godot-Tests/fixtures/goldens/{game,editor}-{tools,types,answers}.txt`. For the proof that a refactor
changes no byte an agent sees; not in CI (a wording change is no defect, and the texts follow the pinned RQL). Recorded on
Godot 4.5.1: another version has other members. `--project` as for scripts/crash_sweep.py. Exit code 0 = identical. Stdlib only.
"""
from __future__ import annotations

import argparse
import difflib
import os
import pathlib
import subprocess
import sys
import tempfile

GOLDENS = pathlib.Path(__file__).resolve().parent.parent / "Godot-Tests" / "fixtures" / "goldens"


def run(godot: str, project: pathlib.Path, env_name: str, out: pathlib.Path) -> str | None:
    env = dict(os.environ, GODOT_MCP_GOLDENS=str(out), GODOT_MCP_HARNESS="", GODOT_MCP_SWEEP="", GODOT_MCP_CONNECTION_MODE="Custom",
               GODOT_MCP_HOST="http://localhost:1", GODOT_MCP_START_SERVER="false")
    command = [godot, "--headless", "--path", str(project)] + (["--editor"] if env_name == "editor" else []) + ["res://Harness/Goldens.tscn"]
    process = subprocess.Popen(command, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, stdin=subprocess.DEVNULL, start_new_session=os.name != "nt")
    try:
        _, error = process.communicate(timeout=240)
    except subprocess.TimeoutExpired:
        if os.name == "nt":  # the _console binary starts the real one
            subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], capture_output=True)
        else:
            os.killpg(process.pid, 9)
        return "did not finish within 240 s"
    text = error.decode("utf-8", "replace")
    if "@goldens written" in text:
        return None
    return next((line for line in text.splitlines() if line.startswith("@goldens failed")), "ended without writing them")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--godot", required=True)
    parser.add_argument("--project", required=True, type=pathlib.Path)
    parser.add_argument("--env", choices=["game", "editor"], action="append")
    parser.add_argument("--record", action="store_true")
    args = parser.parse_args()
    failed = False
    with tempfile.TemporaryDirectory() as folder:
        out = pathlib.Path(folder)
        for env_name in args.env or ["game", "editor"]:
            problem = run(args.godot, args.project, env_name, out)
            if problem:
                print(f"FAIL {env_name}: {problem}")
                failed = True
                continue
            for kind in ("tools", "types", "answers"):
                name = f"{env_name}-{kind}.txt"
                new = (out / name).read_text(encoding="utf-8")
                golden = GOLDENS / name
                old = golden.read_text(encoding="utf-8") if golden.exists() else None
                if args.record:
                    GOLDENS.mkdir(parents=True, exist_ok=True)
                    golden.write_text(new, encoding="utf-8", newline="\n")
                    print(f"recorded {name}: {len(new.splitlines())} lines" + ("" if old is None else ", unchanged" if old == new else ", changed"))
                elif old == new:
                    print(f"PASS {name}: {len(new.splitlines())} lines, identical")
                else:
                    failed = True
                    diff = list(difflib.unified_diff((old or "").splitlines(), new.splitlines(), "golden", "now", lineterm="", n=1))
                    print(f"FAIL {name}: {sum(l[0] in '+-' for l in diff)} changed lines\n" + "\n".join(l[:300] for l in diff[:40]))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

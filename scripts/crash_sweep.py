#!/usr/bin/env python3
"""
Crash sweep: every public type of GodotSharp / GodotSharpEditor through RQL, in child processes (one command).

    python scripts/crash_sweep.py --godot <godot mono console binary> --project <built Godot-Tests copy> --env game
    python scripts/crash_sweep.py --godot … --project … --env editor --shards 6

Each type is made, its members are read (nodes also out of the tree) and, in the editor, written through rql-mutate (its own
value, a default, its own value back); it is shown, described, recursed, freed and shown again, and used as a tool argument
and result (bare, array, list, map, in a class and a struct, Godot array / dictionary). `Godot-Tests/Harness/CrashSweep.cs`
names every operation on stderr before it runs. A child that dies or makes no progress is restarted without that operation and
without the types already done, so a native crash or a hang names the exact member. Findings: a crash, a hang, an exception, an
engine error or warning line, a leaked orphan node, an error that does not name the parameter.

`--project` is a copy of Godot-Tests with the addon in addons/godot_mcp, imported and built with the Godot.NET.Sdk of the
binary (Godot-Tests/README.md). `Godot-Tests/fixtures/crash-sweep-known.json` lists findings that are the engine's own or
not ours to fix: {"pattern (a regular expression over 'env operation: finding')": "reason"}. Exit code 0 = nothing
but known findings. `--filter Node3D,Tween` sweeps some types; `--out` keeps the findings and the raw output. Stdlib only.
"""
from __future__ import annotations

import argparse
import concurrent.futures
import json
import os
import pathlib
import re
import subprocess
import sys
import threading
import time

ERROR = re.compile(r"^(?:USER |SCRIPT )?(?:ERROR|WARNING): (.*)")
FINALIZER = "Godot.GodotObject.Finalize()"  # in the C# backtrace below an error line (Godot 4.5+)
NUMBERS = re.compile(r"(?<=[#@])\d+|\d{6,}")
OWN_LOG = re.compile(r"\[(McpPlugin|Godot-MCP)\]")  # the addon's connection, which has no server here
MAX_RESTARTS = 200


def kill(process: subprocess.Popen) -> None:
    if os.name == "nt":  # the _console binary starts the real one
        subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], capture_output=True)
    else:
        os.killpg(process.pid, 9)


def launch(godot: str, project: pathlib.Path, env_name: str, scene: str, variables: dict[str, str]) -> subprocess.Popen:
    """Godot with a scene of Harness/ (its stderr piped), the addon without a server to connect to."""
    env = dict(os.environ, **{"GODOT_MCP_HARNESS": "", "GODOT_MCP_SWEEP": "", "GODOT_MCP_GOLDENS": ""}, GODOT_MCP_CONNECTION_MODE="Custom",
               GODOT_MCP_HOST="http://localhost:1", GODOT_MCP_START_SERVER="false")
    env.update(variables)
    command = [godot, "--headless", "--path", str(project)] + (["--editor"] if env_name == "editor" else []) + [f"res://Harness/{scene}.tscn"]
    return subprocess.Popen(command, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, stdin=subprocess.DEVNULL, start_new_session=os.name != "nt")


class Shard:
    def __init__(self, args: argparse.Namespace, index: int) -> None:
        self.args, self.index = args, index
        self.findings: list[tuple[str, str]] = []
        self.notes: list[str] = []
        self.done: list[str] = []
        self.skip: list[str] = []
        self.ops = 0
        self.restarts = 0
        self.engine_answers = 0
        self.ended = False
        self.failed_starts = 0

    def run(self) -> "Shard":
        for restart in range(MAX_RESTARTS):
            if not self.child(restart):
                return self
            self.restarts += 1
        self.findings.append(("harness", f"gave up after {MAX_RESTARTS} restarts"))
        return self

    def child(self, restart: int) -> bool:
        """One child process; True = it died or hung, start another one."""
        skip = self.args.out / f"skip-{self.args.env}-{self.index}.txt"
        skip.write_text("".join(line + "\n" for line in self.skip + ["type " + t for t in self.done]), encoding="utf-8")
        log = (self.args.out / f"raw-{self.args.env}-{self.index}.txt").open("a", encoding="utf-8")
        process = launch(self.args.godot, self.args.project, self.args.env, "CrashSweep", {
            "GODOT_MCP_SWEEP": "1", "GODOT_MCP_SWEEP_SKIP": str(skip), "GODOT_MCP_SWEEP_SHARD": str(self.index),
            "GODOT_MCP_SWEEP_SHARDS": str(self.args.shards), "GODOT_MCP_SWEEP_FILTER": self.args.filter})
        last = [time.monotonic()]
        hung = [False]
        stop = threading.Event()

        def watch() -> None:
            while not stop.wait(1):
                if time.monotonic() - last[0] > self.args.hang:
                    hung[0] = True
                    kill(process)
                    return

        watcher = threading.Thread(target=watch, daemon=True)
        watcher.start()
        op, current, ended, plain = None, None, False, False
        pending: list[tuple[str, str]] = []  # engine errors of the write being done, until it is known what the engine says itself
        said: set[str] = set()
        for raw in process.stderr:
            last[0] = time.monotonic()
            line = raw.decode("utf-8", "replace").rstrip("\r\n")
            log.write(line + "\n")
            if line.startswith("@plain "):
                plain, said = True, set()
            elif line == "@endplain":
                plain = False
                self.engine_answers += sum(f in said for _, f in pending)
                self.findings += [(o, f) for o, f in pending if f not in said]
                pending = []
            elif line.startswith("@op "):
                self.findings += pending
                pending = []
                op = line[4:]
                self.ops += 1
            elif line.startswith("@type "):
                current, op = line[6:], None
            elif line.startswith("@done "):
                self.done.append(line[6:])
                op = None
            elif line.startswith("@fail "):
                name, failure = (op, line[8 + len(op):]) if op and line[6:].startswith(op + ": ") else line[6:].split(": ", 1)
                self.findings.append((name, failure))
            elif line.startswith("@note "):
                self.notes.append(line[6:])
            elif line.startswith("@end "):
                ended = True
            elif FINALIZER in line:  # of the error lines just above it (several threads print: an operation's name may be between)
                for i in range(len(self.findings) - 1, max(-1, len(self.findings) - 4), -1):
                    if self.findings[i][1].startswith("engine: Caller thread") and not self.findings[i][1].endswith("[finalizer]"):
                        self.findings[i] = (self.findings[i][0], self.findings[i][1] + " [finalizer]")
            elif current and not ended and (error := ERROR.match(line)) and not OWN_LOG.match(error[1]):
                found = (op or "after " + current, "engine: " + NUMBERS.sub("#", error[1]))
                if plain:
                    said.add(found[1])
                elif op and op.startswith("write "):
                    pending.append(found)
                else:
                    self.findings.append(found)
        code = process.wait()
        stop.set()
        watcher.join()
        log.close()
        self.findings += pending
        if ended:
            self.ended = True
            if code or hung[0]:
                self.findings.append(("shutdown", "HANG" if hung[0] else f"exit {code & 0xffffffff:#x} after the sweep"))
            return False
        if op is None:
            if current is None:  # it did not start (editors that open one project at the same time get in each other's way)
                self.failed_starts += 1
                if self.failed_starts > 3:
                    self.findings.append(("start", f"the process ends before the sweep starts (exit {code})"))
                    return False
                time.sleep(3 + self.index)
                return True
            self.findings.append((current, f"the process ended between operations (exit {code})"))
            self.done.append(current)
            return True
        self.findings.append((op, "HANG" if hung[0] else f"CRASH (exit {code & 0xffffffff:#x})"))
        self.skip.append(op)
        return True


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--godot", required=True)
    parser.add_argument("--project", required=True, type=pathlib.Path)
    parser.add_argument("--env", required=True, choices=["game", "editor"])
    parser.add_argument("--shards", type=int, default=4)
    parser.add_argument("--filter", default="")
    parser.add_argument("--hang", type=float, default=45, help="seconds without progress")
    parser.add_argument("--out", type=pathlib.Path, default=pathlib.Path("crash-sweep-out"))
    args = parser.parse_args()
    args.out = args.out.resolve()
    args.out.mkdir(parents=True, exist_ok=True)
    for old in args.out.glob(f"*-{args.env}-*.txt"):
        old.unlink()
    known_file = pathlib.Path(__file__).resolve().parent.parent / "Godot-Tests" / "fixtures" / "crash-sweep-known.json"
    known = json.loads(known_file.read_text(encoding="utf-8")) if known_file.exists() else {}
    patterns = [(re.compile(p), reason) for p, reason in known.items()]
    started = time.monotonic()
    with concurrent.futures.ThreadPoolExecutor(args.shards) as pool:
        shards = list(pool.map(lambda i: Shard(args, i).run(), range(args.shards)))
    new: dict[tuple[str, str], int] = {}
    matched: dict[str, int] = {}
    for shard in shards:
        for op, finding in shard.findings:
            reason = next((r for p, r in patterns if p.search(f"{args.env} {op}: {finding}")), None)
            if reason:
                matched[reason] = matched.get(reason, 0) + 1
            else:
                new[(op, finding)] = new.get((op, finding), 0) + 1
    report = args.out / f"findings-{args.env}.txt"
    report.write_text("".join(f"{op}: {finding}" + (f" (x{n})" if n > 1 else "") + "\n" for (op, finding), n in sorted(new.items())), encoding="utf-8")
    (args.out / f"notes-{args.env}.txt").write_text("".join(n + "\n" for s in shards for n in s.notes), encoding="utf-8")
    for (op, finding), n in sorted(new.items())[:60]:
        print(f"FINDING {op}: {finding}" + (f" (x{n})" if n > 1 else ""))
    for reason, n in sorted(matched.items()):
        print(f"known x{n}: {reason}")
    if answers := sum(s.engine_answers for s in shards):
        print(f"engine's own x{answers}: an error line of a write that the same write without RQL prints too")
    ended = sum(s.ended for s in shards)
    if not any(s.done for s in shards):
        print("no type was swept")
        return 1
    print(f"{args.env}: types={sum(len(set(s.done)) for s in shards)} operations={sum(s.ops for s in shards)} "
          f"restarts={sum(s.restarts for s in shards)} shards ended={ended}/{args.shards} findings={len(new)} known={sum(matched.values())} "
          f"time={time.monotonic() - started:.0f}s report={report}")
    return 0 if not new and ended == args.shards else 1


if __name__ == "__main__":
    sys.exit(main())

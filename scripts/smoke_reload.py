#!/usr/bin/env python3
"""
Live smoke of C# assembly reloads behind the plugin's reload gate (`script-build` + tool calls in flight) against a
running Godot editor with this addon.

Godot reloads the project assembly ~0.5 s after the built DLL changes, whatever the plugin is doing; a tool call in
flight at that moment used to keep the old assembly alive ("Failed to unload assemblies ... Giving up", plugin offline
until the editor restarts). Each round here writes a new C# class with `script-create`, builds it with `script-build`
(the result arrives after Godot's reload, through the requestId) while other threads keep calling tools, then checks
that the plugin answers again and that the new class is loaded (`csharp-exec` uses it). A call answered 503 must
carry the gate's retryable message; a call lost with the connection while it goes down is only counted. Then the built DLL
is touched about 1 s after the plugin answers, three times (the later reloads land while its connect is still settling). A
broken script must come back as compiler errors without a reload. With
`--editor-log` the editor's output must show no failed unload.

A dead or frozen editor fails the run at once with a diagnosis instead of waiting for a CI limit: on Linux the editor is
the process that writes `--editor-log`, and the run stops when it exits (its exit status is printed) or when the whole run
passes `--deadline`. The diagnosis names the calls in flight and the editor's threads, and prints the end of its log.

It does NOT launch anything. Start the editor with godot-cli (it sets DOTNET_ThreadPool_ThreadsToKeepAlive=-1, the
dotnet/runtime#135441 mitigation, see docs/custom-tools.md "Known issue"), or by hand with that variable:

    godot-cli open <project> --headless
    DOTNET_ThreadPool_ThreadsToKeepAlive=-1 GODOT_MCP_CONNECTION_MODE=Custom GODOT_MCP_HOST=http://localhost:8080 \\
        godot --headless --path <project> --editor &
    python scripts/smoke_reload.py --host http://localhost:8080 --project <project> --rounds 10

`--project` gets `res://SmokeReload/*.cs` files (removed again at the end, followed by one more build unless the run is cut short). Use a
disposable project. Exit code 0 = every check passed. Stdlib only.
"""
from __future__ import annotations

import argparse
import json
import os
import pathlib
import shutil
import signal
import struct
import sys
import threading
import time
import urllib.error
import urllib.request
from typing import NoReturn

FAILURES: list[str] = []
GATE_REFUSAL = "Retry in a few seconds"
FOLDER = "SmokeReload"
BUILD_TIMEOUT = 180  # seconds; a whole healthy CI run of 5 rounds takes 1.5 to 5 minutes
LOG_TAIL_LINES = 80
# The lines of the editor's Output panel, where tool calls must not be echoed (why: GodotMcpLogger.EchoesToGodotOutput).
PANEL_LINES = """var log = Godot.EditorInterface.Singleton.GetBaseControl().FindChildren("*", "EditorLog", true, false)[0];
return ((Godot.RichTextLabel)log.FindChildren("*", "RichTextLabel", true, false)[0]).GetParagraphCount();"""
# The calls waiting for an answer, by thread: (what, since).
IN_FLIGHT: dict[int, tuple[str, float]] = {}


def call(host: str, kind: str, name: str, args: dict, timeout: float = 120) -> tuple[int, bool, str]:
    """(HTTP status, succeeded, the tool's text or error)."""
    IN_FLIGHT[threading.get_ident()] = (f"{name} {args.get('scriptPath', '')}".rstrip(), time.monotonic())
    try:
        return send(host, kind, name, args, timeout)
    finally:
        IN_FLIGHT.pop(threading.get_ident(), None)


def send(host: str, kind: str, name: str, args: dict, timeout: float) -> tuple[int, bool, str]:
    req = urllib.request.Request(f"{host}/api/{kind}/{name}", data=json.dumps(args).encode(),
                                 headers={"Content-Type": "application/json"}, method="POST")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            status, raw = resp.status, resp.read().decode()
    except urllib.error.HTTPError as e:
        status, raw = e.code, e.read().decode()
    except (OSError, ValueError) as e:
        return -1, False, repr(e)
    try:
        body = json.loads(raw or "{}")
    except json.JSONDecodeError:
        body = {"error": raw}
    if "error" in body:
        return status, False, str(body["error"])
    if "structured" in body:
        return status, True, json.dumps(body["structured"])
    return status, True, "\n".join(c.get("text", "") for c in body.get("content") or [])


def tool(host: str, name: str, args: dict, timeout: float = 120) -> tuple[bool, str]:
    _, ok, text = call(host, "tools", name, args, timeout)
    return ok, text


class EditorProcess:
    """The editor, found as the first process that writes `--editor-log` (Linux; None elsewhere or when nothing does)."""

    def __init__(self, pid: int):
        self.pid = pid
        self.fd = os.pidfd_open(pid)  # names this process even after its id is reused

    @classmethod
    def find(cls, log: pathlib.Path | None) -> "EditorProcess | None":
        if log is None or not hasattr(os, "pidfd_open"):
            return None
        writers = []
        for proc in pathlib.Path("/proc").glob("[0-9]*"):
            try:
                if os.path.samefile(proc / "fd" / "1", log):
                    writers.append((int(proc_stat(proc)[19]), int(proc.name)))  # (start time, pid)
            except OSError:
                continue  # gone, or another user's
        try:
            # The editor's children inherit its output, so the oldest writer is the editor.
            return cls(min(writers)[1]) if writers else None
        except OSError:
            return None

    def alive(self) -> bool:
        try:
            return proc_stat(pathlib.Path(f"/proc/{self.pid}"))[0] not in "ZX"
        except OSError:
            return False

    def kill(self) -> None:
        try:
            signal.pidfd_send_signal(self.fd, signal.SIGKILL)
        except OSError:
            pass  # it ended by itself

    def exit_status(self) -> str:
        """How it ended. Its parent shell has usually reaped it by now; Linux 6.15+ still tells through the pidfd."""
        import fcntl  # not on Windows, where find() returns None
        info = bytearray(64)  # struct pidfd_info, up to exit_code
        exit_flag = 1 << 3  # PIDFD_INFO_EXIT
        struct.pack_into("Q", info, 0, exit_flag)
        try:
            fcntl.ioctl(self.fd, 0xC040FF0B, info)  # PIDFD_GET_INFO
            known = struct.unpack_from("Q", info)[0] & exit_flag
        except OSError:
            known = False
        if not known:
            return "exit status unknown"
        status = struct.unpack_from("i", info, 60)[0]
        if os.WIFSIGNALED(status):
            return f"killed by signal {os.WTERMSIG(status)} ({signal.strsignal(os.WTERMSIG(status))})"
        return f"exit code {os.WEXITSTATUS(status)}"

    def threads(self) -> list[str]:
        """`<state> <name> cpu=<ticks>` per thread, busiest first: a spinning main thread leads the list."""
        rows = []
        for task in pathlib.Path(f"/proc/{self.pid}/task").glob("*"):
            try:
                stat = proc_stat(task)
                name = (task / "comm").read_text(errors="replace").strip()
            except OSError:
                continue
            rows.append((int(stat[11]) + int(stat[12]), f"{stat[0]} {name}{' (main)' if task.name == str(self.pid) else ''}"))
        return [f"{row} cpu={ticks}" for ticks, row in sorted(rows, reverse=True)]


def proc_stat(folder: pathlib.Path) -> list[str]:
    """The fields of `stat` in a /proc process or thread folder after the process name (which may hold spaces and parentheses): [0] is the state."""
    return (folder / "stat").read_text().rpartition(")")[2].split()


class Run:
    """What ending a run early needs: the editor (when found), its log and the project to clean."""

    def __init__(self, log: pathlib.Path | None, project: pathlib.Path):
        self.log, self.project = log, project
        self.editor: EditorProcess | None = None
        self.connected = False  # the editor has answered; a writer of its log found later would be a child of it
        self.done = threading.Event()
        self.ending = threading.Lock()

    def give_up(self, reason: str) -> NoReturn:
        """Print what a stuck or dead editor leaves behind and end the process (another thread may be blocked in a call)."""
        self.ending.acquire()  # never released: one diagnosis
        try:
            print(f"FAIL {reason}")
            self.diagnose()
            remove_scripts(self.project)
            sys.stdout.flush()
        finally:  # whatever the diagnosis trips over, the run ends
            os._exit(1)

    def diagnose(self) -> None:
        now = time.monotonic()
        for what, since in list(IN_FLIGHT.values()):
            print(f"  waiting {now - since:.0f} s for an answer to: {what}")
        if self.editor and self.editor.alive():
            print(f"----- editor threads (pid {self.editor.pid}) -----")
            print("\n".join(self.editor.threads()[:25]))
            if os.environ.get("CI"):
                self.editor.kill()  # a frozen editor may ignore SIGTERM, and the CI step waits for its end
        if self.log and self.log.exists():
            lines = self.log.read_text(encoding="utf-8", errors="replace").splitlines()
            print(f"----- {self.log} (last {LOG_TAIL_LINES} of {len(lines)} lines) -----")
            print("\n".join(lines[-LOG_TAIL_LINES:]))

    def watch(self, deadline: float) -> None:
        """Give up when the editor dies or the run passes `deadline` (a thread, until `done`)."""
        started = time.monotonic()
        while not self.done.wait(0.5):
            if self.editor is None and not self.connected:
                self.editor = EditorProcess.find(self.log)  # it may not have started yet
            if self.editor and not self.editor.alive():
                self.give_up(f"the editor (pid {self.editor.pid}) exited during the smoke: {self.editor.exit_status()}")
            if time.monotonic() - started > deadline:
                self.give_up(f"the smoke did not finish in {deadline:.0f} s")


def wait_connected(host: str, timeout: float) -> float | None:
    """Seconds until `ping` answers, or None."""
    start = time.monotonic()
    while (left := timeout - (time.monotonic() - start)) > 0:
        _, ok, text = call(host, "system-tools", "ping", {"message": "reload-smoke"}, timeout=min(10, left))
        if ok and "reload-smoke" in text:
            return time.monotonic() - start
        time.sleep(0.5)
    return None


def check(name: str, ok: bool, detail: str = "") -> bool:
    print(f"{'PASS' if ok else 'FAIL'} {name}{': ' + detail.splitlines()[0] if detail else ''}")
    if not ok:
        FAILURES.append(f"{name}: {detail}")
    return ok


def build(host: str, name: str, *expected: str) -> None:
    """script-build, which answers after the build (and Godot's reload when the DLL changed)."""
    started = time.monotonic()
    _, text = tool(host, "script-build", {}, timeout=BUILD_TIMEOUT)
    check(f"{name} ({time.monotonic() - started:.1f} s)", all(e in text for e in expected), text)


class Background:
    """Threads calling cheap tools (and creating C# files) for as long as the round lasts."""

    def __init__(self, host: str, workers: int, tag: str):
        self.host, self.tag = host, tag
        self.stop = threading.Event()
        self.results: list[tuple[int, bool, str]] = []
        self.lock = threading.Lock()
        self.threads = [threading.Thread(target=self.run, args=(w,), daemon=True) for w in range(workers)]

    def run(self, worker: int) -> None:
        i = 0
        while not self.stop.is_set():
            i += 1
            if worker == 0 and i <= 5:
                # A C# script-create in flight while the reload starts: the call that used to take the plugin down.
                # (A few per round: each one is compiled by every later build.)
                result = call(self.host, "tools", "script-create", {
                    "scriptPath": f"res://{FOLDER}/Bg{self.tag}_{i}.cs",
                    "content": f"public static class Bg{self.tag}_{i} {{ public const int Value = {i}; }}\n"}, timeout=60)
            else:
                result = call(self.host, "tools", "script-read", {"scriptPath": f"res://{FOLDER}/Round{self.tag}.cs"}, timeout=60)
            with self.lock:
                self.results.append(result)
            time.sleep(0.02)

    def __enter__(self) -> "Background":
        for t in self.threads:
            t.start()
        return self

    def __exit__(self, *_: object) -> None:
        self.stop.set()
        for t in self.threads:
            t.join(timeout=90)


def panel_lines(host: str) -> int:
    """The line count of the Output panel, or -1 after a failed check."""
    ok, text = tool(host, "csharp-exec", {"csharpCode": PANEL_LINES})
    # The value is the first line: an editor log line printed during the call (such as "connected.") follows it.
    count = text.strip().partition("\n")[0].rpartition(" ")[2]
    return int(count) if ok and count.isdigit() or check("the Output panel is readable", False, text) else -1


def check_output_panel(host: str, script: str, calls: int = 200) -> None:
    """Tool calls add no lines to the editor's Output panel."""
    before = panel_lines(host)
    if before < 0:
        return
    for _ in range(calls):
        tool(host, "script-read", {"scriptPath": script})
    after = panel_lines(host)
    check("tool calls stay out of the Output panel", 0 <= after < before + calls, f"{before} -> {after} lines after {calls} calls")


def remove_scripts(project: pathlib.Path) -> None:
    shutil.rmtree(project / FOLDER, ignore_errors=True)
    (project / f"{FOLDER}.uid").unlink(missing_ok=True)


def built_assembly(project: pathlib.Path) -> pathlib.Path | None:
    """The DLL the plugin's reload gate watches: `.godot/mono/temp/bin/Debug/<assembly_name>.dll`, else the newest
    configuration's (the rule of ScriptExecuteSource.BuiltAssemblyPath)."""
    text = (project / "project.godot").read_text(encoding="utf-8", errors="replace")
    values = {k: v.strip().strip('"') for k, _, v in (line.partition("=") for line in text.splitlines()) if v}
    name = values.get("project/assembly_name") or values.get("config/name") or "UnnamedProject"
    dlls = list((project / ".godot" / "mono" / "temp" / "bin").glob(f"*/{name}.dll"))
    debug = [d for d in dlls if d.parent.name == "Debug"]
    return (debug or sorted(dlls, key=lambda d: d.stat().st_mtime, reverse=True) or [None])[0]


def reload_started(host: str, timeout: float) -> bool:
    """Whether the plugin stops answering `ping` (its assembly is unloading) within `timeout` seconds."""
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        _, ok, _ = call(host, "system-tools", "ping", {"message": "reload-smoke"}, timeout=2)
        if not ok:
            return True
        time.sleep(0.1)
    return False


def reload_after_connect(host: str, project: pathlib.Path, reconnect: float, times: int = 3) -> None:
    """
    Touch the built DLL about 1 s after the plugin answers, `times` times: the first reload starts from a long-connected
    plugin, every later one ~1.5-2 s after that reload's reconnect, while McpPlugin's connect is still settling (it holds
    its connection gate; a continuation queued on the editor's main thread would deadlock the teardown) and the teardown
    must still cancel it. A failed unload shows in --editor-log.
    """
    dll = built_assembly(project)
    if not check("reload right after connect: built assembly found", dll is not None, str(project)):
        return
    for k in range(1, times + 1):
        if not check(f"reload right after connect {k}: plugin answers", wait_connected(host, reconnect) is not None):
            return
        time.sleep(1.0)
        dll.touch()
        if not check(f"reload right after connect {k}: Godot reloads", reload_started(host, 10)):
            return
    check("reload right after connect: plugin answers after the last reload", wait_connected(host, reconnect) is not None)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--host", required=True)
    parser.add_argument("--project", required=True, type=pathlib.Path)
    parser.add_argument("--rounds", type=int, default=10)
    parser.add_argument("--workers", type=int, default=3, help="threads calling tools during each build")
    parser.add_argument("--wait", type=float, default=180, help="seconds to wait for the first connection")
    parser.add_argument("--reconnect", type=float, default=60, help="seconds a round may take to answer again")
    parser.add_argument("--editor-log", type=pathlib.Path, help="the editor's output: must show no failed unload")
    parser.add_argument("--deadline", type=float, help="seconds the whole run may take before it is failed with a diagnosis "
                                                     "(default: --wait + 60 per round)")
    args = parser.parse_args()
    host = args.host.rstrip("/")
    sys.stdout.reconfigure(line_buffering=True, errors="replace")  # a run that is cut off still shows how far it got

    guard = Run(args.editor_log, args.project)
    threading.Thread(target=guard.watch, args=(args.deadline or args.wait + 60 * args.rounds,), daemon=True).start()

    if wait_connected(host, args.wait) is None:
        guard.give_up(f"the editor did not answer within {args.wait:.0f} s")
    guard.connected = True
    run = str(int(time.time()))[-6:]
    refused = transient = 0
    try:
        for n in range(1, args.rounds + 1):
            tag = f"{run}_{n}"
            ok, text = tool(host, "script-create", {
                "scriptPath": f"res://{FOLDER}/Round{tag}.cs",
                # Round 1 carries a compiler warning: a successful script-build lists it (file, line and code).
                "content": f"public static class Round{tag} {{ public const int Value = {n};"
                           + (" static void W() { int unusedLocal = 1; }" if n == 1 else "") + " }\n"})
            check(f"round {n}: script-create Round{tag}", ok, text)
            if n == 1:  # before the calls below: a panel that is already full does not grow
                check_output_panel(host, f"res://{FOLDER}/Round{tag}.cs")
            with Background(host, args.workers, tag) as background:
                time.sleep(0.3)
                build(host, f"round {n}: script-build reloads", "C# build succeeded", "Godot reloaded the C# assembly",
                      *(("Warnings:", f"Round{tag}.cs", "CS0219") if n == 1 else ()))
                time.sleep(0.5)
            for status, ok, text in background.results:
                if ok:
                    continue
                if status == 503 and GATE_REFUSAL in text:
                    refused += 1
                elif status == 503:
                    check(f"round {n}: a 503 carries the gate's retryable message", False, text)
                else:
                    transient += 1
                    print(f"  note: a call during round {n} failed ({status}): {text[:160]}")
            took = wait_connected(host, args.reconnect)
            check(f"round {n}: plugin answers after the reload", took is not None,
                  f"in {took:.1f} s" if took is not None else f"no answer in {args.reconnect:.0f} s")
            if took is None:
                guard.give_up(f"round {n}: the plugin is offline")  # every later check would only wait for its own timeout
            ok, text = tool(host, "csharp-exec", {"csharpCode": f"return Round{tag}.Value;"})
            check(f"round {n}: the class built this round is loaded", ok and text.strip().endswith(f": {n}"), text)

        reload_after_connect(host, args.project, args.reconnect)

        ok, text = tool(host, "script-create", {"scriptPath": f"res://{FOLDER}/Broken{run}.cs",
                                                "content": "public class Broken { void F() { int x = } }\n"})
        check("broken script written", ok, text)
        build(host, "script-build reports compiler errors", "C# build failed", "CS1525")
        check("plugin still answers after the failed build", wait_connected(host, args.reconnect) is not None)
    finally:
        # Leave the project as it was: no smoke scripts, and an assembly built without them.
        remove_scripts(args.project)
        if wait_connected(host, args.reconnect) is not None:
            build(host, "final build without the smoke scripts", "C# build succeeded")
            check("plugin answers after the final build", wait_connected(host, args.reconnect) is not None)

    guard.done.set()
    print(f"calls refused by the reload gate: {refused}; other failed calls during reloads: {transient}")
    if args.editor_log:
        log = args.editor_log.read_text(encoding="utf-8", errors="replace") if args.editor_log.exists() else ""
        for bad in ("Failed to unload assemblies", "Giving up on assembly reloading"):
            check(f"editor log has no '{bad}'", bad not in log)
    if FAILURES:
        print(f"\n{len(FAILURES)} check(s) failed:")
        for failure in FAILURES:
            print(f"- {failure}")
        return 1
    print("all reload checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())

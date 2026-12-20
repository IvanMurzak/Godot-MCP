"""Cases for the editor watchdog of scripts/smoke_reload.py (hermetic: a `sleep` stands in for the editor)."""
import importlib.util
import os
import signal
import subprocess
import tempfile
import unittest
from pathlib import Path

_SCRIPT = Path(__file__).resolve().parents[1] / "smoke_reload.py"
_spec = importlib.util.spec_from_file_location("smoke_reload", _SCRIPT)
smoke = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(smoke)


@unittest.skipUnless(hasattr(os, "pidfd_open"), "Linux only")
class EditorProcessTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.log = Path(folder.name) / "editor.log"

    def start(self):
        with self.log.open("ab") as out:
            process = subprocess.Popen(["sleep", "60"], stdout=out)
        self.addCleanup(process.wait)
        self.addCleanup(process.kill)
        return process

    def test_nothing_writes_the_log(self):
        self.log.touch()
        self.assertIsNone(smoke.EditorProcess.find(self.log))
        self.assertIsNone(smoke.EditorProcess.find(self.log.with_name("missing.log")))
        self.assertIsNone(smoke.EditorProcess.find(None))

    def test_the_writer_is_found_and_its_death_is_seen(self):
        process = self.start()
        editor = smoke.EditorProcess.find(self.log)
        self.assertEqual(process.pid, editor.pid)
        self.assertTrue(editor.alive())
        self.assertIn("(main)", editor.threads()[0])

        process.send_signal(signal.SIGKILL)  # not SIGSEGV: Ubuntu 26's `sleep` catches it and may exit with 0
        process.wait()
        self.assertFalse(editor.alive())
        # The kernel tells how a reaped process ended since Linux 6.15.
        self.assertRegex(editor.exit_status(), "killed by signal 9|exit status unknown")


if __name__ == "__main__":
    unittest.main()

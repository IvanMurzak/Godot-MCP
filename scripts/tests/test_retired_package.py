"""No file of the repo names the retired ReflectorNet package any more (its code is part of McpPlugin, under the same namespaces)."""
from pathlib import Path
import re
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[2]
NAME = re.compile(r"reflectornet", re.IGNORECASE)
# Code uses the namespaces, which stayed: `using com.IvanMurzak.ReflectorNet;`, `com.IvanMurzak.ReflectorNet.Utils.MainThread`.
NAMESPACE = re.compile(r"(?<![\w.])com\.IvanMurzak\.ReflectorNet(?:;|\.(?:Utils|Model|Json|Reflector)\b)")
CODE = {".cs", ".md"}

# Migration notes, history, what removes it from a project, and what is not this repo's to change.
ALLOWED = (
    re.compile(r"docs/migration-reflectornet(\.[A-Za-z-]+)?\.md"),
    re.compile(r"docs/(install|custom-tools)(\.[A-Za-z-]+)?\.md"),  # their links to that page (the links only, see below)
    re.compile(r"cli/CHANGELOG\.md"),
    re.compile(r"cli/src/utils/addon-deps\.ts"),  # RETIRED_PACKAGES
    re.compile(r"cli/tests/retired-packages\.test\.ts"),
    re.compile(r"scripts/check-export-assemblies\.py"),  # no export ships its assembly
    re.compile(r"scripts/tests/test_retired_package\.py"),
    re.compile(r"\.github/scripts/chain_feed\.py"),  # vendored: the release train still builds the forwarding package
    re.compile(r"\.github/workflows/[\w.-]+"),  # change with an owner-approved CI change
)
# The page's file name may stand anywhere; these may also link to it with its title.
LINKS_ONLY = re.compile(r"docs/(install|custom-tools)(\.[A-Za-z-]+)?\.md")
PAGE = re.compile(r"migration-reflectornet(\.[A-Za-z-]+)?(\.md)?\b")
LINK = re.compile(r"\[[^\]]*\]\(migration-reflectornet[\w.-]*\.md(#[^)]*)?\)")


def naming(path: str, text: str) -> list[str]:
    """`path:line: text` of the lines that name the package where they may not."""
    links_only = LINKS_ONLY.fullmatch(path)
    if not links_only and any(allowed.fullmatch(path) for allowed in ALLOWED):
        return []
    found = []
    for number, line in enumerate(text.splitlines(), 1):
        rest = NAMESPACE.sub("", line) if Path(path).suffix in CODE else line
        # Recorded tool texts and JSON hold the namespace of the code they show.
        if Path(path).suffix in {".txt", ".jsonl"}:
            rest = NAMESPACE.sub("", rest)
        if links_only:
            rest = LINK.sub("", rest)
        if NAME.search(PAGE.sub("", rest)):
            found.append(f"{path}:{number}: {line.strip()[:160]}")
    return found


class RetiredPackage(unittest.TestCase):
    def test_no_file_names_it(self):
        files = subprocess.run(["git", "ls-files", "-z"], cwd=ROOT, capture_output=True, check=True).stdout.decode().split("\0")
        self.assertGreater(len(files), 1000)  # really the repo
        found = []
        for path in filter(None, files):
            if NAME.search(path) and not any(allowed.fullmatch(path) for allowed in ALLOWED):
                found.append(path)
            full = ROOT / path
            if not full.is_file():
                continue
            data = full.read_bytes()
            if b"\0" not in data[:8192]:  # text
                found += naming(path, data.decode("utf-8", "replace"))
        self.assertEqual([], found)

    def test_the_rule(self):
        for path, line in (("a.cs", "using com.IvanMurzak.ReflectorNet;"), ("a.cs", "com.IvanMurzak.ReflectorNet.Utils.MainThread.Instance"),
                           ("docs/runtime.md", "using com.IvanMurzak.ReflectorNet.Utils;     // MainThread"),
                           ("docs/migration-reflectornet.ja.md", "com.IvanMurzak.ReflectorNet 5.7.0"),
                           ("a.cs", 'Pages = { "custom-tools", "migration-reflectornet" }'),
                           ("docs/install.es.md", "ver [Migrar desde ReflectorNet](migration-reflectornet.es.md)")):
            self.assertEqual([], naming(path, line), path)
        for path, line in (("a.csproj", '<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />'),
                           ("a.cs", "// converted by ReflectorNet"), ("a.cs", '"com.IvanMurzak.ReflectorNet"'), ("a.py", "reflectornet = 1"),
                           ("docs/install.md", "`com.IvanMurzak.ReflectorNet`"), ("README.md", "ReflectorNet"),
                           ("a.cs", "using com.IvanMurzak.ReflectorNet.Converter;")):  # a namespace that is gone
            self.assertEqual(1, len(naming(path, line)), path + ": " + line)


if __name__ == "__main__":
    unittest.main()

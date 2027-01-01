#!/usr/bin/env python3
"""Check an existing local editor debug session. Does not launch a scene or press gameplay keys."""
import argparse
import json
import os
from pathlib import Path
import re
import time
import urllib.request


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, required=True)
    parser.add_argument("--capture", action="store_true", help="Save a PNG and one second of game video with audio")
    args = parser.parse_args()
    client = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    headers = {"Content-Type": "application/json"}
    if os.getenv("GODOT_MCP_TOKEN"):
        headers["Authorization"] = "Bearer " + os.environ["GODOT_MCP_TOKEN"]

    def call(tool, query):
        url = f"http://localhost:{args.port}/api/tools/rql-{tool}"
        req = urllib.request.Request(url, json.dumps({"query": query}).encode(), headers)
        with client.open(req, timeout=10) as response:
            reply = json.load(response)
        if reply.get("error"):
            raise RuntimeError(reply["error"])
        return "\n".join(part["text"] for part in reply["content"])

    def probe(method, expected="ok"):
        receipt = call("mutate", "editor | call " + method)
        match = re.search(r"\|(\d+)\s*$", receipt)
        if not match:
            raise RuntimeError(receipt)
        query = f"gameProbes | where id == {match[1]} | select status result"
        deadline = time.monotonic() + 12
        while time.monotonic() < deadline:
            time.sleep(.1)
            row = call("query", query).splitlines()[-1]
            status, _, result = row.partition("|")
            if status == "pending":
                continue
            if status != expected:
                raise RuntimeError(row)
            print("PASS", method)
            return json.loads(result) if result.startswith('"') else result
        raise TimeoutError(method)

    assert "/root" in probe("InspectGame()")
    assert "/root size=" in probe("GameViews()")
    assert "p95Ms=" in probe('SampleGame("", 10)')
    assert "complete" in probe('DriveGame("none:3")')
    probe('DriveGame("none:601")', "error")
    probe('InspectGame("/root", "", 9)', "error")
    if args.capture:
        png = Path(probe("CaptureGame()"))
        movie = Path(probe('CaptureGame("/root", 1, 10)'))
        assert png.read_bytes().startswith(b"\x89PNG")
        data = movie.read_bytes()
        assert data[:4] == b"RIFF" and data[8:12] == b"AVI "
        assert all(tag in data for tag in (b"vidsMJPG", b"auds", b"01wb", b"idx1"))
        print("Captured", png, movie)


if __name__ == "__main__":
    main()

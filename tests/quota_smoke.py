"""Run python tests/quota_smoke.py [path/to/worklog.exe] on Windows.

Uses the packaged CLI, Windows Credential Manager and SQLite. All service calls
use a temporary loopback server, a generated key and a fresh WORKLOG_HOME.
"""

from concurrent.futures import ThreadPoolExecutor
import ctypes
from datetime import datetime, timedelta, timezone
from hashlib import sha256
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import secrets
import subprocess
import sys
from tempfile import TemporaryDirectory
from threading import Event, Thread
from urllib.parse import parse_qs, urlsplit


def verify_cleanup(home: Path, server: str) -> None:
    # Match QuotaClient.Target for this temporary profile and ephemeral port only.
    # A CLI crash between saving the key and committing SQLite could orphan the
    # test credential. Remove it if present, then report that as a test failure.
    scope = f"{str(home.absolute()).upper()}\n{server}".encode()
    target = "Worklog/Sub2API/" + sha256(scope).hexdigest().upper()
    delete = ctypes.WinDLL("advapi32", use_last_error=True).CredDeleteW
    delete.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32]
    delete.restype = ctypes.c_int
    if delete(target, 1, 0):
        raise AssertionError("Disconnect left a test credential behind. The test removed it.")
    code = ctypes.get_last_error()
    if code != 1168:  # ERROR_NOT_FOUND
        raise ctypes.WinError(code)


def check(exe: Path, home: Path) -> None:
    key = "adm_sc_" + secrets.token_hex(22)
    marker = "private_field_" + secrets.token_hex(14)
    reset = datetime.now(timezone.utc).replace(microsecond=0) + timedelta(hours=16)
    accounts = "/test/api/v1/admin/accounts"
    requests = []
    mode = "ok"
    blocked, release = Event(), Event()
    pages = [
        [
            {"id": 7, "name": "Mock Claude", "platform": "anthropic", "notes": marker,
             "extra": {"passive_usage_7d_utilization": 0.32, "passive_usage_7d_reset": int(reset.timestamp())}},
            {"id": 6, "name": "Mock Codex", "platform": "openai", "extra": {"codex_5h_used_percent": 33},
             "credentials": {"access_token": marker}},
        ],
        [
            {"id": 1, "name": "Mock API", "platform": "gemini", "quota_weekly_used": 0,
             "quota_weekly_limit": 500, "quota_weekly_reset_at": reset.isoformat()},
            {"id": 10, "name": "No primary window", "platform": "anthropic"},
        ],
    ]

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_args):
            pass

        def do_GET(self):
            path = urlsplit(self.path)
            query = parse_qs(path.query)
            requests.append(path.path)
            if self.headers.get("x-api-key") != key or key in self.path:
                self.send_error(401)
                return

            status = 200
            if path.path == accounts:
                assert query["lite"] == ["1"]
                page = int(query["page"][0])
                assert 1 <= page <= len(pages)
                data = {"items": pages[page - 1], "page": page, "pages": len(pages), "page_size": 2, "total": 4}
                if mode == "rate":
                    status = 429
            elif path.path == accounts + "/6/usage":
                if mode == "partial":
                    status = 403
                if mode == "wait":
                    blocked.set()
                    assert release.wait(12), "Concurrent account selection was blocked by the network request"
                data = {"seven_day": {"utilization": 89.8, "resets_at": reset.isoformat()},
                        "five_hour": {"utilization": 99}, "updated_at": datetime.now(timezone.utc).isoformat()}
            elif path.path == accounts + "/10/usage":
                assert query.get("source") == ["passive"]
                data = {"seven_day_sonnet": {"utilization": 13}, "five_hour": {"utilization": 32}}
            else:
                self.send_error(404)
                return
            body = json.dumps({"code": 0 if status == 200 else status, "data": data, "message": marker}).encode()
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

    def check_private(raw: bytes) -> None:
        for secret in (key, marker):
            for encoding in ("utf-8", "utf-16-le"):
                if secret.encode(encoding) in raw:
                    raise AssertionError("Private test material appeared in output or storage")

    def run(*args: str, error=None, profile=home):
        env = dict(os.environ, WORKLOG_HOME=str(profile), WORKLOG_NO_BACKGROUND="1",
                   NO_PROXY="127.0.0.1,localhost")
        result = subprocess.run(
            [str(exe), "quota", *args, "--json"], env=env, cwd=home,
            input=(key + "\n").encode() if args[0] == "connect" else b"",
            capture_output=True, timeout=20, check=False,
        )
        check_private(result.stdout + result.stderr)
        reply = json.loads(result.stdout)
        actual = reply.get("error", {}).get("code")
        assert actual == error, (args[0], result.returncode, actual, error)
        assert reply["ok"] == (result.returncode == 0) == (error is None), args[0]
        return reply.get("data")

    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as service:
        server = f"http://127.0.0.1:{service.server_port}/test"
        worker = Thread(target=service.serve_forever, daemon=True)
        worker.start()
        try:
            assert not run("status")["connected"]
            run("connect", "--server", server + "?invalid=1", "--key-stdin", error="INVALID_ARGUMENT")
            run("discover", error="AUTH_REQUIRED")
            run("connect", "--server", server + "/admin/accounts", "--key-stdin")
            assert not requests, "Saving a key should not initiate discovery"
            assert run("status")["connected"]
            assert not run("status", profile=home / "other")["connected"]
            assert len(run("discover")) == 4 and requests == [accounts, accounts]
            assert run("list") == [] and len(run("list", "--all")) == 4

            order = [6, 7, 1]
            assert [a["id"] for a in run("select", "6,7,1")] == order
            rows = run("refresh")
            assert [a["id"] for a in rows] == order
            assert [a["windows"][0]["used"] for a in rows] == [89.8, 32, 0]
            assert all(len(a["windows"]) == 1 and a["windows"][0]["label"] == "7d" for a in rows)
            assert all(a["windows"][0]["resetAt"] == int(reset.timestamp()) * 1000 for a in rows)
            assert requests[2:] == [accounts, accounts, accounts + "/6/usage"]
            assert run("show", "6")["name"] == "Mock Codex"

            mode = "partial"
            rows = run("refresh", error="PARTIAL_FAILURE")
            assert rows[0]["stale"] and rows[0]["error"] and rows[0]["windows"][0]["used"] == 89.8
            assert not rows[1]["stale"]
            mode = "rate"
            run("refresh", error="RATE_LIMITED")
            assert all(a["stale"] for a in run("list"))
            mode = "ok"
            run("select", "10")
            run("refresh", error="NO_DATA")

            # A late HTTP response must not overwrite a selection made in another process.
            run("select", "6")
            mode = "wait"
            with ThreadPoolExecutor(max_workers=1) as pool:
                pending = pool.submit(run, "refresh", error="VERSION_CONFLICT")
                try:
                    assert blocked.wait(6), "Refresh did not reach the usage endpoint"
                    run("select", "7")
                finally:
                    release.set()
                pending.result()
            assert run("status")["selectedAccounts"] == [7]
            run("select", "--clear")
            run("refresh", error="INVALID_STATE")
            run("disconnect", error="CONFIRM_REQUIRED")
            assert run("status")["connected"]
        finally:
            release.set()
            try:
                run("disconnect", "--yes")
                assert not run("status")["connected"]
                assert not run("list", "--all")
            finally:
                service.shutdown()
                worker.join()
                verify_cleanup(home, server)

    for path in home.rglob("*"):
        if path.is_file():
            check_private(path.read_bytes())


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Run without -O to enable test assertions.")
    exe = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path(__file__).resolve().parents[1] / "dist" / "worklog.exe"
    if not exe.is_file():
        raise SystemExit(f"CLI not found: {exe}")
    with TemporaryDirectory(prefix="worklog-quota-") as folder:
        check(exe, Path(folder))
    print("Worklog quota smoke tests passed. Loopback only. Temporary connection cleared.")

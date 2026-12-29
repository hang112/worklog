"""Exercise the packaged tray process and Windows reminder, using a clean test database."""
import ctypes as ct
from ctypes import wintypes as win
import json
import os
from pathlib import Path
import sqlite3
import subprocess
from tempfile import TemporaryDirectory
from time import monotonic, sleep

EXE = Path(__file__).resolve().parents[1] / "dist" / "worklog.exe"
USER = ct.WinDLL("user32")
Callback = ct.WINFUNCTYPE(win.BOOL, win.HWND, win.LPARAM)
USER.EnumWindows.argtypes = (Callback, win.LPARAM)
USER.IsWindowVisible.argtypes = (win.HWND,)
USER.GetWindowTextW.argtypes = (win.HWND, win.LPWSTR, ct.c_int)
USER.GetWindowThreadProcessId.argtypes = (win.HWND, ct.POINTER(win.DWORD))


def windows(title):
    found = set()

    @Callback
    def visit(hwnd, _):
        if USER.IsWindowVisible(hwnd):
            text = ct.create_unicode_buffer(100)
            if USER.GetWindowTextW(hwnd, text, len(text)) and text.value == title:
                pid = win.DWORD()
                USER.GetWindowThreadProcessId(hwnd, ct.byref(pid))
                found.add(pid.value)
        return True

    assert USER.EnumWindows(visit, 0)
    return found


def wait_for(predicate, message, timeout=8):
    deadline = monotonic() + timeout
    while monotonic() < deadline:
        value = predicate()
        if value:
            return value
        sleep(.08)
    raise AssertionError(message)


def check(home):
    env = dict(os.environ, WORKLOG_HOME=str(home))
    env.pop("WORKLOG_NO_BACKGROUND", None)

    def cli(*args):
        result = subprocess.run([str(EXE), *args], env=env, cwd=home, input=b"",
                                capture_output=True, timeout=7)
        assert result.returncode == 0, (args, result.stdout, result.stderr)
        return json.loads(result.stdout)["data"]

    def running():
        return cli("app", "status")["running"]

    def stop():
        if running():
            wait_for(lambda: cli("app", "quit", "--yes")["signaled"] or not running(), "quit signal")
            wait_for(lambda: not running(), "desktop failed to quit")

    alert = "Worklog · 计时结束"
    main = "Worklog · 当前任务"
    before = windows(alert) | windows(main)
    assert not running()
    cli("config", "set", "sound", "false")
    cli("config", "set", "notify", "false")
    try:
        timer = cli("timer", "add", "--title", "Worklog 后台提醒测试", "--seconds", "3")
        wait_for(running, "timer did not start tray")
        assert not windows(main) - before
        # Do not ask the CLI for timer state until the desktop has transitioned the timer.
        def expired():
            db = sqlite3.connect((home / "worklog.sqlite3").as_uri() + "?mode=ro", uri=True)
            try:
                raw, = db.execute("SELECT payload FROM entries WHERE id=?", (timer["id"],)).fetchone()
                state = json.loads(raw)
                return state["status"] == "finished" and state["notice"]
            finally:
                db.close()

        wait_for(expired, "tray did not finish timer")
        owners = wait_for(lambda: windows(alert) - before, "no reminder popup")
        assert len(owners) == 1
        assert cli("timer", "dismiss", timer["id"])["notice"] is False
        wait_for(lambda: not windows(alert) & owners, "dismissal did not close popup")
        assert cli("app", "show")["signaled"]
        wait_for(lambda: windows(main) - before == owners, "no main window in tray process")
        assert cli("app", "hide")["signaled"]
        wait_for(lambda: not windows(main) & owners, "hide failed")
        assert running()
        stop()
        assert cli("app", "show")["started"]
        wait_for(lambda: windows(main) - before, "cold start failed")
    finally:
        stop()
    log = home / "desktop.log"
    assert not log.exists(), log.read_text(encoding="utf-8")


if __name__ == "__main__":
    with TemporaryDirectory(prefix="worklog-tray-") as folder:
        check(Path(folder))
    print("Worklog background startup, timer, notification, show/hide and shutdown passed.")

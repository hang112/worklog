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
USER.GetWindowLongW.argtypes = (win.HWND, ct.c_int)
USER.GetWindowLongW.restype = win.LONG
USER.GetWindow.argtypes = (win.HWND, win.UINT)
USER.GetWindow.restype = win.HWND
USER.IsIconic.argtypes = (win.HWND,)
USER.PostMessageW.argtypes = (win.HWND, win.UINT, win.WPARAM, win.LPARAM)
GWL_EXSTYLE, GW_OWNER, WM_CLOSE = -20, 4, 0x0010
WS_EX_TOPMOST, WS_EX_TOOLWINDOW, WS_EX_APPWINDOW = 0x0008, 0x0080, 0x40000


def owner_pid(hwnd):
    pid = win.DWORD()
    USER.GetWindowThreadProcessId(hwnd, ct.byref(pid))
    return pid.value


def visible_windows(title=None, pid=None):
    found = {}

    @Callback
    def visit(hwnd, _):
        if not USER.IsWindowVisible(hwnd):
            return True
        owner = owner_pid(hwnd)
        if pid is not None and owner != pid:
            return True
        if title is not None:
            text = ct.create_unicode_buffer(100)
            if not USER.GetWindowTextW(hwnd, text, len(text)) or text.value != title:
                return True
        found[hwnd] = owner
        return True

    assert USER.EnumWindows(visit, 0)
    return found


def windows(title):
    return set(visible_windows(title).values())


def taskbar_window(hwnd):
    # A regular top-level application window is unowned or explicitly opts into the taskbar.
    style = USER.GetWindowLongW(hwnd, GWL_EXSTYLE)
    return not (style & WS_EX_TOOLWINDOW) and (bool(style & WS_EX_APPWINDOW) or not USER.GetWindow(hwnd, GW_OWNER))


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
    main = "Worklog"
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

        # Only target the PID that showed the isolated timer and responded to this home's IPC.
        pid, = owners

        def normal_main():
            handles = visible_windows(main, pid)
            if len(handles) != 1:
                return None
            hwnd = next(iter(handles))
            if taskbar_window(hwnd) and not USER.IsIconic(hwnd):
                return hwnd

        assert cli("app", "show")["signaled"]
        hwnd = wait_for(normal_main, "restored main window not eligible for the taskbar")
        assert not USER.GetWindowLongW(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST, "unexpected initial topmost"
        for enabled in (True, False):
            cli("config", "set", "topmost", str(enabled).lower())
            wait_for(lambda: normal_main() == hwnd and
                     bool(USER.GetWindowLongW(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) == enabled,
                     f"WS_EX_TOPMOST did not change to {enabled}")
        if owner_pid(hwnd) != pid or hwnd not in visible_windows(main, pid):
            raise AssertionError("isolated main window changed before WM_CLOSE")
        assert USER.PostMessageW(hwnd, WM_CLOSE, 0, 0), "failed to post WM_CLOSE"
        wait_for(lambda: not visible_windows(main, pid) and
                 not any(taskbar_window(w) for w in visible_windows(pid=pid)),
                 "WM_CLOSE left a visible main window or taskbar window")
        assert running(), "WM_CLOSE terminated the tray process"
        assert cli("app", "show")["signaled"]
        restored = wait_for(normal_main, "app show did not restore a normal taskbar window in the same process")
        assert not USER.GetWindowLongW(restored, GWL_EXSTYLE) & WS_EX_TOPMOST, "restore changed topmost"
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
    print("Worklog startup, timer, notification, topmost, close to tray, restore and shutdown passed.")

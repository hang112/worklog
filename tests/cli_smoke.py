"""Smoke-test the packaged Worklog CLI with an isolated database, no GUI or service calls."""

from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
from time import sleep
from tempfile import TemporaryDirectory


def check(exe: Path, home: Path) -> None:
    env = dict(os.environ, WORKLOG_HOME=str(home), WORKLOG_NO_BACKGROUND="1")

    def run(*args: str, stdin=None, expect=0):
        if isinstance(stdin, (dict, list)):
            stdin = json.dumps(stdin, ensure_ascii=False).encode("utf-8")
        result = subprocess.run(
            [str(exe), *args], env=env, cwd=home, input=stdin or b"",
            capture_output=True, timeout=20, check=False,
        )
        output = result.stdout.decode("utf-8-sig")
        if result.returncode != expect:
            raise AssertionError((args, result.returncode, output[:500], result.stderr[:500]))
        response = json.loads(output)
        assert response["ok"] == (expect == 0), (args, response)
        return response["error" if expect else "data"]

    catalog = run("schema", "--json")["commands"]
    assert catalog["task add"]["fields"]["progress"]["maximum"] == 100
    assert catalog["log update"]["fields"]["completed"]["type"] == "boolean"
    assert catalog["timer add"]["fields"]["seconds"]["minimum"] == 1
    for command in ("timer add", "timer update"):
        assert catalog[command]["fields"]["tone"]["choices"] == ["dawn", "brook", "sky", "none"]
    assert catalog["data import"]["requiresYesUnlessDryRun"]
    assert "quotaMinutes" in catalog["config set"]["fields"]["value"]["byKey"]
    statuses = {"todo", "doing", "done"}
    for command in ("task add", "task update"):
        assert set(catalog[command]["fields"]["status"]["choices"]) == statuses
    assert set(catalog["task list"]["fields"]["status"]["choices"]) == statuses | {"active", "all"}
    modes = {"manual", "priority", "due", "status", "progress", "recent"}
    assert set(catalog["task list"]["fields"]["sort"]["choices"]) == modes
    assert set(catalog["config set"]["fields"]["value"]["byKey"]["taskSort"].split(" | ")) == modes
    assert catalog["task move"]["ifVersionSource"] == "revision"
    assert catalog["task move"]["supportsBatch"] and catalog["task move"]["supportsWriteOptions"]
    assert set(catalog["task move"]["exactlyOneOf"]) == {"before", "after"}
    assert not run("app", "status")["running"]
    assert not run("--input", "-", stdin={"command": "app hide"})["signaled"]
    assert run("app", "quit", expect=2)["code"] == "CONFIRM_REQUIRED"
    assert not run("app", "quit", "--yes")["signaled"]
    run("app", "hide", "--dry-run", expect=2)
    run("quota", "--help", "--json")
    run("quota", "connect", "--input", "-", stdin={}, expect=2)
    run("quota", "status")
    run("task", "add", "--title", "x", "--priority", "P9", expect=2)
    run("task", "add", "--unknown", "x", expect=2)
    run("task", "add", "--title", "x", "--title", "y", expect=2)
    run("task", "show", "T999", expect=3)
    run("task", "add", "--input", "-", stdin=b"{", expect=2)
    run("task", "add", "--input", "-", stdin=b'{"title":"\\ud800"}', expect=2)
    run("task", "add", "--input", "-", stdin={"title": True}, expect=2)
    run("task", "add", "--input", "-", stdin=b'{"title":"a","title":"b"}', expect=2)
    run("task", "list", "--if-version", "42", expect=2)

    run("task", "add", "--title", "preview", "--dry-run")
    assert not run("task", "list")
    title = '审查日报 · 有双引号 "中文" 😃'
    description = "第一行\n第二行\t<&>\\测试 --yes"
    command = dict(command="task add", title=title, description=description, progress=40,
                   priority="P1", follow="已与小方沟通", requestId="smoke-create")
    item = run("--input", "-", stdin=command)
    task = item["id"]
    assert run("task", "show", task)["description"] == description
    assert run("--input", "-", stdin=command)["id"] == task
    assert len(run("task", "list")) == 1
    run("--input", "-", stdin={**command, "title": "不同内容"}, expect=4)
    update = ("task", "update", task, "--if-version", str(item["version"]))
    for retired in ("waiting", "tracking"):
        run("task", "add", "--title", "x", "--status", retired, expect=2)
        run(*update, "--status", retired, expect=2)
        run("task", "list", "--status", retired, expect=2)
    run(*update, "--status", "doing", "--follow", "周四确认")
    assert run(*update, "--priority", "P2", expect=4)["code"] == "VERSION_CONFLICT"
    run("task", "done", task)
    assert not run("task", "list")
    assert run("task", "reopen", task)["status"] == "doing"
    run("task", "delete", task, expect=2)

    log = run("log", "add", "--text", "日程", "--task", task, "--at", "2026-12-27T12:00")["id"]
    progress = run("log", "show", log)
    assert progress["completed"] is False
    parent = run("task", "show", task)
    logs = run("log", "list", "--task", task)
    follow = next(row for row in logs if row["text"] == "周四确认" and row["kind"] == "manual")
    auto = next(row for row in logs if row["kind"] == "auto")
    mark = ("log", "update", log, "--completed", "true", "--if-version", str(progress["version"]))
    done = run(*mark)
    assert done["completed"] and done["createdAt"] == progress["createdAt"]
    assert run(*mark, expect=4)["code"] == "VERSION_CONFLICT"
    assert run("log", "show", log) == done
    assert run("log", "list", "--task", task) == [done if row["id"] == log else row for row in logs]
    assert run("task", "show", task) == parent
    assert run("log", "update", log, "--text", "已完成")["completed"]
    assert not run("log", "update", log, "--input", "-", stdin={"completed": False})["completed"]
    assert run("batch", "--input", "-", stdin=[{"command": "log update", "id": log, "completed": True}])[0]["completed"]
    assert not run("log", "update", log, "--task=")["completed"]
    for key in [auto["id"], log]:
        assert run("log", "update", key, "--completed", "true", expect=4)["code"] == "INVALID_STATE"
    run("log", "update", log, "--task", task, "--completed", "true")
    run("log", "update", follow["id"], "--completed", "true")
    report = home / "日报.md"
    run("log", "export", "--format", "md", "--from", "2026-12-27", "--to", "2026-12-27", "--out", str(report))
    assert "- [x] 12:00" in report.read_text(encoding="utf-8") and "已完成" in report.read_text(encoding="utf-8")
    run("log", "export", "--format", "json")
    run("log", "export", "--out", str(report), expect=4)

    note = run("note", "add", "--text", "我的清单", "--pinned", "true")["id"]
    run("note", "update", note, "--title", "清单", "--pinned", "false")
    assert run("note", "show", note)["pinned"] is False
    run("note", "to-task", note)
    countdown = run("timer", "add", "--task", task, "--seconds", "900")
    timer = countdown["id"]
    assert countdown["tone"] == "brook"
    simultaneous = run("batch", "--input", "-", stdin=[
        {"command": "timer add", "at": "2099-12-30T10:30"},
        {"command": "timer add", "at": "2099-12-30T10:30", "tone": "sky"},
        {"command": "timer add", "seconds": 600, "tone": "none"}
    ])
    assert [t["tone"] for t in simultaneous] == ["dawn", "sky", "none"]
    assert simultaneous[0]["title"] == "闹钟"
    assert len(run("timer", "list", "--status", "running")) == 4
    run("timer", "add", "--seconds", "900", "--tone", "bad", expect=2)
    run("timer", "update", timer, "--tone", "file.wav", expect=2)
    retired_tones = ("drip", "cricket", "beep", "buzzer")
    for retired in retired_tones:
        run("timer", "add", "--seconds", "900", "--tone", retired, expect=2)
        run("timer", "update", timer, "--tone", retired, expect=2)
    run("batch", "--input", "-", stdin=[{"command": "timer add", "seconds": 5, "tone": "drip"}], expect=2)
    run("timer", "update", timer, "--snoozedAlarm", "true", expect=2)
    assert run("timer", "update", timer, "--title", "找项目组")["endAt"] == countdown["endAt"]
    paused = run("timer", "pause", timer)
    edit = run("timer", "update", timer, "--tone", "sky")
    assert edit["remaining"] == paused["remaining"] and edit["status"] == "paused"
    assert run("timer", "resume", timer)["tone"] == "sky"
    assert run("timer", "show", simultaneous[2]["id"])["tone"] == "none"
    run("config", "set", "priority", "P1")
    run("config", "get", "priority")

    backup = home / "备份.json"
    run("data", "status")
    run("data", "export", "--out", str(backup))
    run("data", "import", "--in", str(backup), "--dry-run")
    saved = json.loads(backup.read_bytes())
    invalid_tone = {**saved, "timers": [{**saved["timers"][0], "tone": "unknown"}]}
    run("data", "import", "--in", "-", "--dry-run", stdin=invalid_tone, expect=2)
    for invalid in (simultaneous[0], countdown):
        invalid_snooze = {**saved, "timers": [{**invalid, "snoozedAlarm": True}]}
        run("data", "import", "--in", "-", "--dry-run", stdin=invalid_snooze, expect=2)
    invalid_auto = {**saved, "logs": [{**auto, "completed": True}]}
    run("data", "import", "--in", "-", "--dry-run", stdin=invalid_auto, expect=2)
    for invalid in [
        {**saved, "Tasks": []},
        {**saved, "config": {**saved["config"], "Priority": "P0"}},
        {**saved, "counters": {"T": 999999999999}},
    ]:
        assert run("data", "import", "--in", "-", "--yes", stdin=invalid, expect=2)["code"] == "INVALID_BACKUP"
    assert run("data", "status")["revision"] == saved["revision"]
    for group, key in [("note", note), ("log", log), ("timer", timer), ("task", task)]:
        run(group, "delete", key, "--yes")
    assert not run("log", "show", follow["id"])["completed"]
    run("data", "import", "--in", "-", "--yes", stdin=backup.read_bytes())
    assert run("log", "show", log)["completed"]
    assert len(run("task", "list")) == 2
    assert run("task", "show", task)["title"] == title
    assert run("timer", "show", timer)["taskId"] == task
    assert run("timer", "show", timer)["tone"] == "sky"
    assert run("timer", "show", simultaneous[2]["id"])["tone"] == "none"
    # Load legacy rows directly as well as through the importer. A stored tone
    # can appear before the mode, and reading it must not change its version.
    old = [{"tone": tone, **{k: v for k, v in row.items() if k not in ("tone", "snoozedAlarm")}}
           for row, tone in zip(run("timer", "list"), retired_tones)]
    with sqlite3.connect(home / "worklog.sqlite3") as db:
        db.executemany("UPDATE entries SET payload=? WHERE id=?",
                       [(json.dumps(row), row["id"]) for row in old])
    db.close()
    defaults = {"alarm": "dawn", "countdown": "brook"}
    for row in old:
        loaded = run("timer", "show", row["id"])
        assert loaded["tone"] == defaults[row["mode"]] and loaded["version"] == row["version"]
    run("data", "import", "--in", "-", "--yes", stdin={**saved, "timers": old})
    assert all(t["tone"] == defaults[t["mode"]] for t in run("timer", "list"))
    for row in saved["timers"]:
        row.pop("tone")
        row.pop("snoozedAlarm")
    run("data", "import", "--in", "-", "--yes", stdin=saved)
    assert run("timer", "show", timer)["tone"] == "brook"
    assert run("timer", "show", simultaneous[1]["id"])["tone"] == "dawn"

    # Import a due alarm to test chained snoozes without waiting five minutes.
    def mark_due(row):
        due = {**row, "status": "finished", "notice": True, "remaining": 0, "finishedAt": row["endAt"]}
        other = [entry for entry in saved["timers"] if entry["id"] != row["id"]]
        run("data", "import", "--in", "-", "--yes", stdin={**saved, "timers": [due, *other]})

    due_alarm = simultaneous[1]
    mark_due(due_alarm)
    delayed = run("timer", "snooze", due_alarm["id"])
    assert delayed["tone"] == "sky" and delayed["snoozedAlarm"] and delayed["mode"] == "countdown"
    assert delayed["duration"] == 300000 and "loops" not in delayed
    assert run("timer", "pause", delayed["id"])["snoozedAlarm"]
    assert run("timer", "resume", delayed["id"])["snoozedAlarm"]
    delayed = run("timer", "update", delayed["id"], "--tone", "brook")
    assert delayed["snoozedAlarm"] and delayed["tone"] == "brook"
    mark_due(delayed)
    repeated = run("timer", "snooze", delayed["id"])
    assert repeated["snoozedAlarm"] and repeated["tone"] == "brook"
    assert not run("timer", "update", repeated["id"], "--at", "2099-12-30T12:00", "--dry-run")["snoozedAlarm"]
    assert not run("timer", "update", repeated["id"], "--seconds", "300")["snoozedAlarm"]

    # Distinct writers must not lose data. Identical retries must converge on one record.
    with ThreadPoolExecutor(max_workers=5) as pool:
        created = list(pool.map(lambda i: run("task", "add", "--title", f"并发 {i}"), range(10)))
        retries = list(pool.map(lambda _: run("task", "add", "--title", "重试",
                                             "--request-id", "concurrent-retry"), range(5)))
    assert len({row["id"] for row in created}) == 10
    assert len({row["id"] for row in retries}) == 1
    assert len(run("task", "list")) == 13

    assert run("schema", "batch")["commands"]["batch"]["inputShape"] == "array"
    batch = ("batch", "--input", "-")
    for bad in (
        [], [{"command": "task list"}] * 501,
        [{"command": "batch"}], [{"command": "log export"}],
        [{"command": "task add", "title": "x", "dryRun": True}],
        [{"command": "task add", "title": "x", "typo": 1}],
        b'[{"command":"task add","title":"a","title":"b"}]',
    ):
        run(*batch, stdin=bad, expect=2)
    rows = [{"command": "task add", "title": "批处理检查"},
            {"command": "note add", "text": "第二项", "pinned": True}]
    revision = run("data", "status")["revision"]
    preview = run(*batch, "--dry-run", stdin=rows)
    assert len(preview) == 2 and preview[1]["pinned"] is True
    # Bad priority must be rejected *inside* Core after the first item has run.
    run(*batch, stdin=[rows[0], {"command": "task add", "title": "无效", "priority": "P9"}], expect=2)
    assert run("data", "status")["revision"] == revision
    assert not run("task", "list", "--query", "批处理检查")
    batch_file = home / "批处理.json"
    batch_file.write_text(json.dumps(rows, ensure_ascii=False), encoding="utf-8")
    command = ("batch", "--input", str(batch_file), "--if-version", str(revision), "--request-id", "smoke-batch")
    added = run(*command)
    assert added[0]["title"] == "批处理检查" and added[1]["text"] == "第二项"
    assert run(*command) == added
    run(*batch, "--if-version", str(revision), stdin=rows, expect=4)
    assert len(run("task", "list")) == 14
    result = run(*batch, stdin=[
        {"command": "task update", "id": added[0]["id"], "status": "doing"},
        {"command": "task show", "id": added[0]["id"]},
        {"command": "note delete", "id": added[1]["id"], "yes": True},
    ])
    assert result[1]["status"] == "doing" and result[2]["deleted"] == added[1]["id"]
    revision = run("data", "status")["revision"]
    run(*batch, stdin=[{"command": "note list"}, {"command": "task list"}])
    assert run("data", "status")["revision"] == revision
    short = run("timer", "add", "--seconds", "1", "--tone", "dawn")
    sleep(1.1)
    preview = run("timer", "snooze", short["id"], "--dry-run")
    assert run("data", "status")["revision"] == short["version"]
    snoozed = run("timer", "snooze", short["id"])
    assert snoozed["id"] == preview["id"] and snoozed["tone"] == "dawn" and not snoozed["snoozedAlarm"]
    assert not run("timer", "show", short["id"])["notice"]

    # Work in an isolated project so the order is independent of the concurrent writers above.
    project = "手动排序验证"

    def order(*options):
        return [t["id"] for t in run("task", "list", "--project", project, *options)]

    run("config", "set", "taskSort", "manual")
    records = [run("task", "add", "--title", name, "--project", project, "--priority", priority)
               for name, priority in [("甲", "P2"), ("乙", "P0"), ("丙", "P1")]]
    a, b, c = [row["id"] for row in records]
    assert order() == [a, b, c]
    assert order("--sort", "priority") == [b, c, a]
    views = run(*batch, stdin=[{"command": "task list", "project": project, "sort": mode}
                              for mode in ("due", "status", "progress", "recent")])
    assert all({row["id"] for row in view} == {a, b, c} for view in views)
    assert run("config", "get", "taskSort")["taskSort"] == "manual"
    logs = run("log", "list")
    revision = run("data", "status")["revision"]
    assert revision != records[0]["version"]
    move = ("task", "move", a, "--after", c, "--if-version", str(revision))
    run(*move, "--dry-run")
    assert order() == [a, b, c] and run("data", "status")["revision"] == revision
    moved = run(*move, "--request-id", "move-after")
    assert moved["id"] == a and moved["sort"] == "manual" and moved["after"] == c
    assert run(*move, "--request-id", "move-after") == moved
    assert run(*move, expect=4)["code"] == "VERSION_CONFLICT"
    assert order() == [b, c, a]
    run("config", "set", "taskSort", "priority")
    result = run(*batch, stdin=[
        {"command": "task move", "id": c, "before": b},
        {"command": "task list", "project": project},
    ])
    assert result[0]["sort"] == "manual" and result[0]["before"] == b
    assert [row["id"] for row in result[1]] == [c, b, a]
    assert run("config", "get", "taskSort")["taskSort"] == "manual"
    run("config", "set", "taskSort", "priority")
    assert order() == [b, c, a] and order("--sort", "manual") == [c, b, a]
    run("config", "set", "taskSort", "manual")
    assert order() == [c, b, a]
    assert run("log", "list") == logs
    assert [run("task", "show", key) for key in (a, b, c)] == records

    for args in [(), ("--before", a), ("--after", b, "--before", c)]:
        run("task", "move", a, *args, expect=2)
    run("task", "move", a, "--before", "T999999", expect=3)
    run("task", "move", "T999999", "--after", a, expect=3)
    run("task", "list", "--sort", "unknown", expect=2)
    run("config", "set", "taskSort", "unknown", expect=2)
    run("task", "done", c)
    run("task", "move", a, "--after", c, expect=4)
    run("task", "move", c, "--before", a, expect=4)
    run("task", "reopen", c)
    assert order() == [c, b, a]
    ordered = run("data", "export")
    run("task", "delete", b, "--yes")
    assert b not in run("data", "export")["taskOrder"]
    run("data", "import", "--in", "-", "--yes", stdin=ordered)
    assert order() == [c, b, a]
    invalid = {**ordered, "taskOrder": [a, a]}
    run("data", "import", "--in", "-", "--yes", stdin=invalid, expect=2)
    assert order() == [c, b, a]
    ordered.pop("taskOrder")
    ordered["config"].pop("taskSort")
    for row in ordered["logs"]:
        row.pop("completed")
    # Old backups may also refer to retired states in a completed task's reopen fields.
    legacy = {row["id"]: row for row in ordered["tasks"]}
    legacy[a].update(status="waiting", progress=40)
    legacy[b]["status"] = "tracking"
    legacy[c].update(status="done", progress=100, prevStatus="tracking", prevProgress=35)
    run("data", "import", "--in", "-", "--yes", stdin=ordered)
    assert not run("log", "show", log)["completed"]
    assert order("--status", "doing") == [b, a]
    assert run("task", "show", a)["progress"] == 40
    assert run("task", "show", c)["status"] == "done"
    reopened = run("task", "reopen", c)
    assert reopened["status"] == "doing" and reopened["progress"] == 35
    assert order() == [b, c, a]


if __name__ == "__main__":
    exe = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path(__file__).resolve().parents[1] / "dist" / "worklog.exe"
    if not exe.is_file():
        raise SystemExit(f"CLI not found: {exe}")
    with TemporaryDirectory(prefix="worklog-cli-") as folder:
        check(exe, Path(folder))
    print("Worklog CLI smoke tests passed.")

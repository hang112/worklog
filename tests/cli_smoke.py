"""Smoke-test the packaged Worklog CLI with an isolated database, no GUI or service calls."""

from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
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
    assert catalog["timer add"]["fields"]["seconds"]["minimum"] == 1
    assert catalog["data import"]["requiresYesUnlessDryRun"]
    assert "quotaMinutes" in catalog["config set"]["fields"]["value"]["byKey"]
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
    run(*update, "--status", "waiting", "--follow", "周四确认")
    assert run(*update, "--priority", "P2", expect=4)["code"] == "VERSION_CONFLICT"
    run("task", "done", task)
    assert not run("task", "list")
    assert run("task", "reopen", task)["status"] == "waiting"
    run("task", "delete", task, expect=2)

    log = run("log", "add", "--text", "日程", "--task", task, "--at", "2026-12-27T12:00")["id"]
    run("log", "show", log)
    run("log", "update", log, "--text", "已完成")
    assert any(row["text"] == "周四确认" for row in run("log", "list", "--task", task))
    report = home / "日报.md"
    run("log", "export", "--format", "md", "--from", "2026-12-27", "--to", "2026-12-27", "--out", str(report))
    assert "已完成" in report.read_text(encoding="utf-8")
    run("log", "export", "--format", "json")
    run("log", "export", "--out", str(report), expect=4)

    note = run("note", "add", "--text", "我的清单", "--pinned", "true")["id"]
    run("note", "update", note, "--title", "清单", "--pinned", "false")
    assert run("note", "show", note)["pinned"] is False
    run("note", "to-task", note)
    timer = run("timer", "add", "--task", task, "--seconds", "90")["id"]
    run("timer", "show", timer)
    run("timer", "update", timer, "--title", "找项目组")
    run("timer", "pause", timer)
    run("timer", "resume", timer)
    run("config", "set", "priority", "P1")
    run("config", "get", "priority")

    backup = home / "备份.json"
    run("data", "status")
    run("data", "export", "--out", str(backup))
    run("data", "import", "--in", str(backup), "--dry-run")
    saved = json.loads(backup.read_bytes())
    for invalid in [
        {**saved, "Tasks": []},
        {**saved, "config": {**saved["config"], "Priority": "P0"}},
        {**saved, "counters": {"T": 999999999999}},
    ]:
        assert run("data", "import", "--in", "-", "--yes", stdin=invalid, expect=2)["code"] == "INVALID_BACKUP"
    assert run("data", "status")["revision"] == saved["revision"]
    for group, key in [("note", note), ("log", log), ("timer", timer), ("task", task)]:
        run(group, "delete", key, "--yes")
    run("data", "import", "--in", "-", "--yes", stdin=backup.read_bytes())
    assert len(run("task", "list")) == 2
    assert run("task", "show", task)["title"] == title
    assert run("timer", "show", timer)["taskId"] == task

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
        {"command": "task update", "id": added[0]["id"], "status": "tracking"},
        {"command": "task show", "id": added[0]["id"]},
        {"command": "note delete", "id": added[1]["id"], "yes": True},
    ])
    assert result[1]["status"] == "tracking" and result[2]["deleted"] == added[1]["id"]
    revision = run("data", "status")["revision"]
    run(*batch, stdin=[{"command": "note list"}, {"command": "task list"}])
    assert run("data", "status")["revision"] == revision
    alarm = run("timer", "add", "--seconds", "1")
    sleep(1.1)
    preview = run("timer", "snooze", alarm["id"], "--dry-run")
    assert run("data", "status")["revision"] == alarm["version"]
    assert run("timer", "snooze", alarm["id"])["id"] == preview["id"]
    assert not run("timer", "show", alarm["id"])["notice"]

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
    run("data", "import", "--in", "-", "--yes", stdin=ordered)
    assert order() == [b, c, a]


if __name__ == "__main__":
    exe = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path(__file__).resolve().parents[1] / "dist" / "worklog.exe"
    if not exe.is_file():
        raise SystemExit(f"CLI not found: {exe}")
    with TemporaryDirectory(prefix="worklog-cli-") as folder:
        check(exe, Path(folder))
    print("Worklog CLI smoke tests passed.")

# Worklog 命令行

在 Windows 终端里运行 `worklog.exe` 即可查询和更新桌面版的同一份本地数据。无需先打开主窗口。HTML 原型里的模拟器只读写浏览器数据，和桌面版相互独立。

## 快速上手

在工程根目录打开 PowerShell。示例用新任务返回的 ID 继续操作，避免改错其他任务。如果正在解压后的发布目录中，将第一行路径改为 `.\worklog.exe`。

```powershell
$wl = (Resolve-Path .\dist\worklog.exe).Path
& $wl --help
& $wl task list --status active --json
$result = & $wl task add --title '核对交付范围' --priority P1 --progress 40 --status doing --json | ConvertFrom-Json
if (-not $result.ok) { throw $result.error.message }
$id = $result.data.id
& $wl task update $id --progress 60 --follow '已发给产品，请对方确认范围'
& $wl timer add --task $id --title '跟进交付日期' --seconds 600
& $wl log list --task $id
& $wl task done $id
```

下文用 `worklog` 表示可执行文件。在发布目录中可以写 `.\worklog.exe`。请将示例里的 T001、N001、R001 和账号 ID 换成实际值。已建的定时器独立运行，完成任务后仍可用 `timer delete` 取消提醒。

## AI 和脚本调用

- `worklog --help` 输出简明用法。`worklog task --help` 查看一组命令。`worklog schema --json` 输出机器可读的命令、字段、类型与枚举值。可用 `worklog schema task update` 缩小范围。
- 业务命令默认向标准输出写一条 UTF-8 JSON。`--json` 也会让帮助命令返回结构化数据。标准错误用于额外诊断。调用方应检查退出码和 `ok`。
- `--input -` 读取标准输入，`--input 路径` 读取 UTF-8 JSON 文件。单条命令接收一个扁平对象，`batch` 接收数组。可将单条命令的 `command` 写在 JSON 中，也可把命令放在参数里。不要重复指定同一个字段。多行文本、空字符串和特殊字符推荐走 JSON。
- Windows PowerShell 5.1 管道处理中文时，先运行 `$OutputEncoding = [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new()`。Python 可按下面的方法直接传 UTF-8 字节。

```python
import json
import subprocess
import uuid

def call(worklog_exe, command, **fields):
    request = json.dumps({"command": command, **fields}, ensure_ascii=False)
    result = subprocess.run(
        [worklog_exe, "--input", "-", "--json"],
        input=request.encode("utf-8"), capture_output=True, timeout=30
    )
    reply = json.loads(result.stdout)
    if result.returncode or not reply["ok"]:
        raise RuntimeError(reply["error"])
    return reply["data"]

wl = r".\dist\worklog.exe"
request_id = str(uuid.uuid4())
task = call(wl, "task add", title="更新文档", priority="P1", requestId=request_id)
call(wl, "task update", id=task["id"], progress=50, follow="已补全示例", ifVersion=task["version"])
```

| 写入参数 | 作用 |
| --- | --- |
| `--dry-run` | 按当前数据校验并预览结果，不提交业务变更，也不启动通知进程。预览中的 ID 不能当作已保存记录使用。 |
| `--if-version N` | 修改单条记录时传该记录的 `version`。任务移动、新增、批处理等操作使用 `data status` 的整体 `revision`。可按 `schema` 的 `ifVersionSource` 选择版本来源。冲突后重新读取最新数据再决定如何修改。 |
| `--request-id 字符串` | 每次逻辑写入生成一个唯一值。重试同一操作时复用该值和相同参数，避免重复新增。用同一标识提交不同内容会返回冲突。 |
| `--yes` | 显式确认删除记录、导入备份、退出桌面应用或断开额度连接。命令不会等待交互式确认。 |

JSON 输入也支持 `dryRun`、`ifVersion`、`requestId`。查询命令、桌面进程控制及额度的连接、断开、发现和刷新操作不接受这三个参数。具体以 `schema` 的 `supportsWriteOptions` 为准。

## 控制桌面窗口

| 命令 | 行为 |
| --- | --- |
| `worklog app status` | 查看当前 Windows 会话里使用同一数据目录的工作台进程。返回 `data.running`，不会唤起窗口。 |
| `worklog app show` | 请求显示窗口。若进程尚未运行，从同目录启动 `Worklog.Desktop.exe`。 |
| `worklog app hide` | 隐藏窗口，后台提醒仍然有效。 |
| `worklog app quit --yes` | 请求应用正常退出。退出后后台提醒停止，记录仍保存在本机。 |

控制命令返回 `started` 和 `signaled`，分别表示启动了进程和向已有进程发出了信号。进程未运行时，隐藏或退出均返回两个 false。窗口响应有短暂延迟，需要确认退出时再次查询 `app status`。这些命令可使用 `--json` 和 `--input`，不参与批处理。

## 多条命令一次提交

使用 `worklog batch --input -` 从标准输入接收 1 到 500 个命令对象。也可以指定 UTF-8 文件路径。每项按顺序执行，后续查询能看到前面的修改。成功时 `data` 是与输入顺序对应的结果数组。任一项失败，整批操作回滚。

```json
[
  {"command":"task add","title":"整理评审反馈","priority":"P1","status":"doing"},
  {"command":"note add","text":"会议前确认验收口径","pinned":true},
  {"command":"task list","status":"doing"}
]
```

将该数组保存为 `安排.json`，可先预览，再使用新的请求标识提交。PowerShell 示例沿用上文的 `$wl`。

```powershell
$revision = (& $wl data status | ConvertFrom-Json).data.revision
$requestId = [guid]::NewGuid().ToString()
& $wl batch --input .\安排.json --dry-run --if-version $revision
if ($LASTEXITCODE -ne 0) { throw '预览失败' }
& $wl batch --input .\安排.json --if-version $revision --request-id $requestId
```

- 每项需要 `command`。操作已有记录时用 `id` 传字符串，如 `{"command":"task update","id":"T001","progress":60}`。删除还要带 `"yes":true`。
- 批内允许任务、日志、便签和定时器操作，含 `list` 和 `show`。不含 `log export`、嵌套批处理、设置、额度或备份。可在 `schema` 中检查 `supportsBatch`。
- 预览、版本校验和请求标识作用于整批，只在命令行指定。版本使用 `data status` 的整体 `revision`。重试时使用相同的原始 JSON、版本和请求标识。

## 操作速查

`task`、`log`、`note`、`timer` 都提供 `list`、`show ID`、`add`、`update ID` 和 `delete ID --yes`。更新命令只需传入要改动的字段。日期按本机时区处理，日期格式为 `YYYY-MM-DD`，日期时间为 `YYYY-MM-DDTHH:mm`。返回结果中的 `createdAt`、`endAt` 等时间戳使用 Unix 毫秒。

### 任务与跟进

```text
worklog task list --status doing --priority P1
worklog task list --due overdue
worklog task show T001
worklog task add --title "准备周报" --project "团队" --description "汇总本周产出"
worklog task update T001 --due 2027-01-08T17:30 --progress 65 --follow "补充风险清单"
worklog task update T001 --due=
worklog task done T001
worklog task reopen T001
```

任务状态只有 `todo` 待办、`doing` 进行中、`done` 已完结。读取旧数据或导入旧备份时，原来的「等反馈」和「持续跟踪」都归入「进行中」，进度和跟进记录保留。

列表默认 `active` 返回全部未完结任务，`--status all` 包含已完结。支持 `--project`、`--query` 和 `--due today|overdue|日期`。P0 优先级最高，P3 最低。进度为 0 到 100 的整数，100 自动完结。

`--follow` 随任务写入一条进展。`worklog log list --task T001` 按记录时间从新到旧返回该任务的记录。筛选 `kind` 为 `manual` 的记录即可查看所有手写进展。

```powershell
(& $wl log list --task T001 | ConvertFrom-Json).data |
    Where-Object { $_.kind -eq 'manual' } |
    Select-Object id, text, completed, version
```

用 `worklog log update L003 --completed true` 完成指定进展，传 `false` 可撤销。可用该条进展的 `version` 做 `--if-version` 校验。此操作不改变任务状态、百分比或进展顺序。旧记录默认未完成。自动日志和未关联任务的日志不支持此操作，解除任务关联后会清除完成标记。

### 手动排任务

```text
worklog config get taskSort
worklog config set taskSort manual
worklog task move T003 --before T001
worklog task move T002 --after T003
worklog task list
worklog task list --sort due
```

`task move` 的第一个 ID 是要移动的任务。`--before` 和 `--after` 二选一，分别移到目标任务的前面或后面。成功后自动切换到手动排序，返回 `id`、`before`、`after`、`sort` 和 `revision`。移动只改变列表顺序，不修改任务字段或增加工作日志。缺少目标、同时传入两个目标或移动到自身时退出码为 2，记录不存在为 3，跨已完结和未完结两组移动为 4。

排序方式包括 `manual` 手动、`priority` 优先级、`due` 截止时间、`status` 状态、`progress` 进度和 `recent` 最近更新。`config set taskSort` 保存应用排序方式。手动模式下新任务追加到末尾。切换自动排序后，重新选 `manual` 可恢复原顺序。`task list` 默认使用应用排序，`--sort` 只影响本次查询。

AI 移动任务时，可先用 `data status` 读取整体 `revision`，再将它传给 `--if-version`。移动支持 `--dry-run` 和 `--request-id`。批量操作可按下面的格式移动并立即查询结果，版本检查作用于整批。

```json
[
  {"command":"task move","id":"T003","before":"T001"},
  {"command":"task list","sort":"manual"}
]
```

### 日志、便签和定时器

```text
worklog log add --task T001 --text "确认交付日期" --at 2026-12-29T15:00
worklog log list --date 2026-12-29 --query "交付"
worklog log export --from 2026-12-21 --to 2026-12-27 --format md --out "本周.md"
worklog note add --title "评审" --text "补充口径" --color green --pinned true
worklog note to-task N001 --title "更新验收口径"
worklog timer add --title "站起来走走" --seconds 600 --tone brook
worklog timer add --title "回访" --task T001 --at 2027-01-08T16:00 --tone dawn
worklog timer update R001 --tone sky
worklog timer list --status running
worklog timer pause R001
worklog timer resume R001
worklog timer snooze R001
worklog timer dismiss R001
```

日志可单独记录，`--task` 用于关联任务，`--at` 用于补记或更改时间。查询和导出支持按任务、关键字、指定日期或日期范围筛选，`--from` 至 `--to` 包含首尾两天。导出格式可选 `md` 或 `json`。便签支持 yellow、green、blue、pink、purple，转任务会保留原便签。

倒计时使用 `--seconds` 设置 1 到 359999 个整数秒，闹钟使用未来的 `--at`，两者只能选一个。可以同时运行多个闹钟和倒计时，只有倒计时可暂停。到点后使用 `snooze` 延后 5 分钟，`dismiss` 关闭提醒。CLI 在新增、重设、恢复、延后计时器或导入活动提醒后会尝试启动同目录的 `Worklog.Desktop.exe --background`。请保留完整发布目录。

用 `--tone` 为每项单独选择铃声。可选 `dawn`（晨光，闹钟默认）、`brook`（溪石，倒计时默认）、`sky`（晴空）和 `none`（无）。旧数据中未指定或已下架的铃声按类型使用默认值，静音设置保留。单独修改铃声会保留原有时间和暂停状态。`worklog config set sound false` 关闭所有到期铃声，保留提醒弹窗。

闹钟到点后循环响铃，普通倒计时结束时只响一次。`snooze` 会新建一个 5 分钟倒计时并沿用原铃声。闹钟的延后项返回 `snoozedAlarm: true`，仍会循环响铃。重新指定 `--at` 或 `--seconds` 后按新类型提醒。

## 设置、备份与恢复

```text
worklog config get
worklog config set priority P2
worklog config set autoLog true
worklog config set quotaMinutes 15
worklog data status
worklog data export --out "备份.json"
worklog data import --in "备份.json" --dry-run
worklog data import --in "备份.json" --yes
```

- `autoLog` 自动日志、`sound` 提示音、`notify` 托盘气泡通知（到时弹窗始终保留）、`topmost` 置顶接受 true 或 false。`quotaMinutes` 设置自动刷新间隔，0 关闭，其他有效值为 5 到 1440 分钟。`quotaServer` 只读，通过额度连接命令设置。
- 导出不指定 `--out` 时，结果放在 JSON 响应的 `data` 中。指定文件时只写入导出内容，返回路径和字节数。文件已存在时停止，避免意外覆盖。
- 导入会替换本地记录，建议先导出当前状态并执行预览。`--in -` 可直接读取标准输入中的备份对象。导入前会自动备份，成功后清除旧的请求去重记录。请在导入前结束自动化任务，导入后重新查询版本，不要重放导入前的写请求。密钥不参与备份。

## Sub2API 额度

`quota connect` 使用 `--server` 指定 Sub2API 的 HTTPS 地址，用 `--key-stdin` 从标准输入接收一行密钥。仅本机回环地址允许 HTTP。请使用可信的凭据工具直接提供标准输入，不要将密钥写入命令参数、脚本或聊天。连接不接受 `--input`。密钥由 Windows 凭据管理器保存。

```text
worklog quota status
worklog quota discover
worklog quota list --all
worklog quota select 7,6
worklog quota refresh
worklog quota list
worklog quota show 7
```

`discover` 获取账号目录，保留本地选择。`select` 按顺序替换选择，JSON 输入的 `ids` 也可使用数字数组。`list` 和 `show` 查看缓存，`refresh` 读取所选账号的最新 7d 数据。请检查 `stale`、`error` 及 `sampledAt`，确认窗口有效后再使用 `windows[].used` 已用百分比。窗口缺失不能解释为已用 0%。

`quota select --clear` 清空本地选择。`quota disconnect --yes` 同时删除本机连接密钥、选择和额度缓存。两条命令都不会修改远端账号。

## 错误与退出码

```json
{"ok":false,"error":{"code":"NOT_FOUND","message":"未找到记录 T999"}}
```

| 退出码 | 含义 |
| --- | --- |
| 0 | 成功 |
| 1 | 本地 I/O 或其他异常 |
| 2 | 参数、JSON、备份无效或缺少确认 |
| 3 | 未找到记录、文件或目录 |
| 4 | 状态、版本、请求标识冲突或输出文件已存在 |
| 5 | 凭据缺失或无权访问 |
| 6 | 额度服务不可用、限流、没有有效数据、格式不兼容或部分刷新失败 |

额度部分刷新失败时会附带 `data`，请按账号检查结果。版本冲突 `VERSION_CONFLICT` 与请求标识冲突 `REQUEST_ID_CONFLICT` 都需要调查原因后再处理。

## 隔离测试

默认使用 `%LOCALAPPDATA%\Worklog\worklog.sqlite3`。使用 `WORKLOG_HOME` 指定单独的数据目录，用 `WORKLOG_NO_BACKGROUND=1` 禁止 CLI 拉起后台提醒。开发测试始终使用独立数据目录。

工程根目录运行 `python tests/cli_smoke.py` 即可在临时目录测试 `dist/worklog.exe`，也可在末尾传入其他构建产物的路径。测试覆盖中文 JSON、并发新增、手动排序、重试去重、版本冲突、计时和备份恢复，使用 Python 标准库，不访问真实额度服务。

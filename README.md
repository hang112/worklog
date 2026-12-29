# Worklog · Windows 本地工作日志

双击发布目录中的 **Worklog.Desktop.exe** 打开深色任务小窗。首次使用时任务列表为空。命令行入口是同一目录下的 **worklog.exe**。两端共享本机 SQLite 数据库，可同时运行。日常记录不需要联网。

适用 Windows 10 / 11 x64 和 [.NET 10 桌面运行时](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。压缩包请解压到普通目录，保留两个程序和所有依赖文件。无需管理员权限，不会修改 PATH 或注册开机启动。

## 任务小窗

主窗宽 300，单行高 32。按所有未完结任务计算高度，10 项以内高 400，第 11 至 15 项每项增加 32，最多 560。窗口按 Windows 显示缩放调整，工作区较矮时会进一步收缩。更多任务在列表内滚动，搜索和筛选时保持原高度。

| 操作 | 方法 |
| --- | --- |
| 新建 | 点左上角数字旁的加号或按 N，输入标题后回车。输入框右侧的省略号可填写详情。 |
| 编辑 | 点标题打开详情，查看跟进记录。直接点 P 级、进度或截止时间即可单独改动。P0 最高，P3 最低。 |
| 跟进 | 右键任务，选待办、进行中、等反馈、持续跟踪或已完结。也可记进展、设提醒。 |
| 完结与重开 | 点行首图标完结，可立即撤销。点击左上角数字筛选已完结，再点行首即可恢复。 |
| 搜索与排序 | Ctrl + K 搜索，左上角按状态或日期筛选。「…」可调整排序和自动记日志。 |
| 便签和日志 | 右上角打开对应列表。按 B 新建便签，按 L 写日志。编辑窗口用 Ctrl + Enter 保存。便签可置顶或转成任务。 |
| 提醒 | 点左下角设置倒计时或指定时刻，可关联任务。底栏优先显示最近到期的计时器。到点弹窗可延后 5 分钟。 |
| 移动 | 拖动标题栏、列表空白或底栏空白即可移动。标题栏图标可单击，也可以按住拖动。输入框保留文字选择。 |
| 置顶 | 点右上角图钉切换。图钉竖起并变为橙色时已置顶，重启后保留设置。 |
| 关闭到托盘 | 点右上角 × 或按 Alt + F4 后，主窗和任务栏按钮一起隐藏。点击 Windows 右下角的 Worklog 图标恢复。图标可能在「∧」中。右键图标可彻底退出。 |

**隐藏到托盘后仍会提醒**。从菜单选择「退出」会停止后台提醒，重新启动时补查到期项。电脑关机或睡眠期间无法弹窗。CLI 创建或恢复计时器时会自动尝试启动托盘程序。

## 给 AI 工具调用

把 `worklog.exe` 的完整路径提供给工具。下例从发布目录打开 PowerShell，前两条命令可查询能力和当前任务，第三条仅预览新增。

```powershell
.\worklog.exe schema --json
.\worklog.exe task list --json
.\worklog.exe task add --title '确认排期' --priority P1 --status waiting --dry-run
```

[完整 CLI 手册](CLI.md) 包含各组命令、退出码和 Python 示例。命令接受 UTF-8 JSON 文件或标准输入，业务结果默认返回 JSON。建议更新前读出记录的 `version`，写入时传 `--if-version`。每次逻辑写入用唯一的 `--request-id`，仅在重试同一请求时复用。多条变更可通过 `batch` 原子提交，失败整批回滚。

## 7d 额度

选好账号后，点击底栏最右侧的刷新图标即可更新所有已选账号。刷新中图标旋转，成功后短暂显示绿勾。点击额度数字可更换账号。

首次使用时，点击右下角「额度设置」，输入自己的 Sub2API 服务器 HTTPS 地址和管理员 API Key，点「保存并读取」，选择账号后「保存并刷新」。主窗显示前两个账号的 **7 天已用百分比**，其余账号可在设置中查看。默认每 15 分钟查询一次，旧数据有标记，无数据时显示「—」。密钥存入当前用户的 Windows 凭据管理器。详见 [Sub2API 接入说明](SUB2API.md)。

## 数据与恢复

- 默认数据库为 `%LOCALAPPDATA%\Worklog\worklog.sqlite3`，窗口位置记录在同目录。使用 `worklog.exe data status` 可查询实际位置和记录数。
- 「…」菜单可导出和导入 JSON 备份。导入会替换本地记录，覆盖前自动在数据目录的 `backups` 子目录保存原数据。备份不含密钥，不会改变当前信任的服务器地址。换机需重新连接并选择账号。
- 数据库和备份含有工作内容及账号元数据，保存在本地，未额外加密。请妥善保管。恢复后重新查询记录及版本，避免重放旧的 CLI 请求。

## 从源码构建

在工程根目录使用 .NET 10 SDK 和 PowerShell。首次构建由 NuGet 还原依赖。若发布目录的程序正在运行，先从托盘正常退出，或用 `-Destination` 指定另一个目录。

```powershell
dotnet build -c Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\publish.ps1
```

产物在 `dist\`。发布脚本加 `-Package` 可同时生成 ZIP。桌面端使用 WPF，命令行和桌面端均调用 `src/Core`，SQLite 使用 Windows 自带的 winsqlite3。原来的 `Worklog.html` 是独立的交互原型，浏览器数据与桌面端分开。原型说明保留在 `docs/prototype.md`。

### 验证

先发布，再运行以下命令。测试使用独立的临时数据目录。桌面测试会短暂显示测试窗口和提醒，额度测试仅访问本机回环模拟服务，结束时清理临时凭据。Python 脚本使用 Python 3 标准库。

```powershell
python tests\cli_smoke.py
python tests\desktop_smoke.py
python tests\quota_smoke.py
dotnet run --project tests\NativeChecks -c Release
```

自行调试时可将 `WORKLOG_HOME` 指向独立的绝对目录，桌面端与 CLI 需使用同一目录。设置 `WORKLOG_NO_BACKGROUND=1` 将禁止 CLI 自动拉起提醒进程。

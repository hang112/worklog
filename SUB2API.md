# 在 Worklog 查看 Sub2API 的 7d 额度

Worklog 显示账号 **7 天窗口已用百分比** 和下次重置时间。比如已用 35%，当前窗口通常还剩 65%。重置时间按电脑所在时区显示。账号没有报告使用率时，界面会显示「—」或上一次可用的读数并标记为「旧」。

## 桌面端

1. 打开「Sub2API · 7d 额度」，填写自己的服务器 HTTPS 地址和管理员 API Key。地址框中的示例只作提示，打开窗口不会向它发请求。
2. 点击「保存并读取」。若服务端支持限制权限，建议只授权所需账号的 `accounts.read` 和 `accounts.usage.read`。普通模型调用密钥无法读取管理接口。
3. 按希望显示的顺序点选账号，点击「保存并刷新」。再次点选可取消。列表中的数字表示显示顺序，账号行内显示重置时间或失败原因。
4. 主窗底栏最右侧的刷新图标可立即查询所有已选账号的 7d 额度。点击旁边的额度数字可再次进入设置。
5. 「更新列表」重新发现账号。「断开连接」会删除当前工作目录对应的本机密钥、选择和缓存。更换服务器也会清除上一个服务器的本地连接。

底栏按选择顺序展示账号。Anthropic 和 OpenAI 分别使用 [Claude 官方站点图标](https://claude.ai/favicon.svg) 和 [ChatGPT 官方站点图标](https://chatgpt.com/cdn/assets/startup-v2/optimized/assets/favicon.6a33781f61.svg)。两个图标随应用内嵌，运行时无需下载。同平台的两个账号会同时显示账号编号。

## 命令行

连接命令只从标准输入接收密钥。在 PowerShell 中运行以下命令，将示例服务器地址换成实际地址。密钥输入时不会回显。

```powershell
$secret = Read-Host 'Sub2API 管理员 API Key' -AsSecureString
try {
    [System.Net.NetworkCredential]::new('', $secret).Password |
        .\worklog.exe quota connect --server https://sub2api.example.com --key-stdin
} finally {
    $secret.Dispose()
}
.\worklog.exe quota discover
```

`quota connect` 保存本地连接信息，`quota discover` 才向服务器请求账号列表。根据返回的账号 ID 替换下例中的 `7,6`。

```powershell
.\worklog.exe quota select "7,6"
.\worklog.exe quota refresh
.\worklog.exe quota list
.\worklog.exe quota show 7
```

`quota status` 查看配置状态，`quota list --all` 查看本地账号列表，`quota select --clear` 清空选择，`quota disconnect --yes` 删除本地连接。桌面端和 CLI 使用同一 Windows 用户及同一 `WORKLOG_HOME` 时共享连接。

## 数据来源与安全

- 管理密钥保存在当前用户的 Windows 凭据管理器中。凭据名称按本地工作目录和服务器地址分别计算。工作台的 SQLite 数据中保存服务器地址、账号 ID、名称、平台、选中顺序、7d 读数、时间及本地错误提示。密钥、服务端凭证字段和原始响应不会写入数据库。
- 支持服务器根地址、反向代理路径，以及结尾含 `/admin/accounts`、`/api/v1`、`/api/v1/admin` 或 `/api/v1/admin/accounts` 的地址。请使用最终 HTTPS 地址，客户端不跟随重定向。本机回环测试可使用 HTTP。
- Worklog 仅发送带 `x-api-key` 请求头的 GET 请求。发现账号时按页读取 `/api/v1/admin/accounts?lite=1`。刷新时优先读取选中账号的有效列表快照，缺少快照才读取 `/api/v1/admin/accounts/{id}/usage`。Anthropic 使用 `source=passive`。其他平台的 Sub2API 服务端可能根据缓存状态自行查询上游并更新快照。Worklog 不请求强制刷新或重置额度。
- 只取主 7d 窗口。`data.seven_day.utilization` 和 `extra.codex_7d_used_percent` 均为百分数，`extra.passive_usage_7d_utilization` 为比例，配置周限额的账号使用 `quota_weekly_used / quota_weekly_limit`。忽略 5 小时、日、月、模型专属窗口和标为 `utilization_unknown` 的读数。服务端未提供重置时间时保留未知。
- 请求失败时保留之前的有效记录并标为旧数据。部分失败时查看对应账号的错误提示。遇到权限不足请检查密钥的账号范围和两项读取权限，遇到限流请稍后重试。

对照的上游版本为 [Wei-Shaw/sub2api 920c286](https://github.com/Wei-Shaw/sub2api/tree/920c2868da79c98f035e1a8868cab4f971726c4c)。可查阅[权限表](https://github.com/Wei-Shaw/sub2api/blob/920c2868da79c98f035e1a8868cab4f971726c4c/backend/internal/pkg/adminaccess/catalog.go#L22-L36)、[管理路由](https://github.com/Wei-Shaw/sub2api/blob/920c2868da79c98f035e1a8868cab4f971726c4c/backend/internal/server/routes/admin.go#L364-L409)和[用量字段](https://github.com/Wei-Shaw/sub2api/blob/920c2868da79c98f035e1a8868cab4f971726c4c/backend/internal/service/account_usage_service.go#L179-L237)。不同版本或自定义服务端可能缺少其中部分字段。

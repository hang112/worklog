using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Worklog.Core;

/// <summary>Sub2API account discovery and read-only 7d usage. No raw API payloads leave this type.</summary>
public static class QuotaClient
{
    private const int PageSize = 100;
    private const long WeekMs = 7 * 24 * 60 * 60 * 1000L;
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, // Never forward x-api-key to a second origin.
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 8 * 1024 * 1024
    };

    public static string NormalizeServer(string server)
    {
        var value = server?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 2048 || value.Any(char.IsControl)
            || value.IndexOfAny(['?', '#', '@', '\\']) >= 0
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)
            || uri.UserInfo.Length != 0 || uri.Port == 0
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback &&
                (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                 uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6))))
            throw new WorklogException("INVALID_ARGUMENT", "请填写 Sub2API 的 HTTPS 地址，不含登录信息、查询参数或片段。仅本机回环允许 HTTP。");

        var root = uri.AbsoluteUri.TrimEnd('/');
        foreach (var suffix in new[] { "/api/v1/admin/accounts", "/api/v1/admin", "/api/v1", "/admin/accounts" })
            if (root.EndsWith(suffix, StringComparison.Ordinal)) return root[..^suffix.Length];
        return root;
    }

    public static void SetKey(string server, string key)
    {
        var target = Target(server);
        var value = key?.Trim();
        if (!ValidKey(value)) throw new WorklogException("INVALID_ARGUMENT", "请填写有效的 Sub2API 管理员 API Key。");
        Vault.Save(target, value!);
    }

    public static void ClearKey(string server) => Vault.Delete(Target(server));
    public static bool HasKey(string server) => !string.IsNullOrWhiteSpace(server) && Vault.Exists(Target(server));

    private static bool ValidKey(string? value) =>
        value is { Length: > 0 and <= 1280 } && value.All(c => c is >= '!' and <= '~');

    private static string Target(string server)
    {
        var home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Store.Home)).ToUpperInvariant();
        var scope = Encoding.UTF8.GetBytes(home + "\n" + NormalizeServer(server));
        return "Worklog/Sub2API/" + Convert.ToHexString(SHA256.HashData(scope));
    }

    public static async Task<List<QuotaAccount>> FetchAsync(string server, IReadOnlyList<int> ids,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (ids.Any(id => id <= 0)) throw new WorklogException("INVALID_ARGUMENT", "账号 ID 必须是正整数。");
        var endpoint = NormalizeServer(server) + "/api/v1/admin/accounts";
        var key = Vault.Read(Target(server));
        if (!ValidKey(key)) throw new WorklogException("AUTH_REQUIRED", "请先在设置中保存此服务器的管理员 API Key。");

        var wanted = ids.Distinct().ToArray();
        var accounts = await DiscoverAsync(endpoint, key!, wanted.ToHashSet(), token).ConfigureAwait(false);
        if (wanted.Length == 0) return accounts.Values.ToList(); // Listing must never probe accounts.

        var result = new List<QuotaAccount>();
        WorklogException? firstFailure = null;
        WorklogException? stopRequests = null;
        foreach (var id in wanted)
        {
            token.ThrowIfCancellationRequested();
            if (!accounts.TryGetValue(id, out var account))
            {
                result.Add(new QuotaAccount { Id = id, Name = $"#{id}", Error = "账号不存在或当前密钥不可见。", Stale = true });
                continue;
            }
            result.Add(account);
            if (account.Windows.Count != 0) continue;
            try
            {
                if (stopRequests != null) throw stopRequests;
                var path = $"{endpoint}/{id}/usage";
                if (account.Platform.Equals("anthropic", StringComparison.OrdinalIgnoreCase)) path += "?source=passive";
                using var response = await RequestAsync(path, key!, token).ConfigureAwait(false);
                var data = response.RootElement.GetProperty("data");
                var window = Field(data, "seven_day");
                if (Field(window, "utilization_unknown").ValueKind is not (JsonValueKind.False or JsonValueKind.Undefined) ||
                    Number(window, "utilization") is not double used)
                    throw new WorklogException("NO_DATA", "未返回有效 7d 使用率，请检查账号套餐或等待采样。");
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var reset = Time(window, "resets_at");
                if (reset == 0 && Number(window, "remaining_seconds") is > 0 and <= 604800 and double remaining)
                    reset = now + (long)(remaining * 1000);
                if (reset > 0 && reset <= now)
                    throw new WorklogException("NO_DATA", "7d 窗口已过期，请等待 Sub2API 更新用量。");
                var sample = Time(data, "updated_at");
                account.SampledAt = sample > 0 ? sample : now;
                account.Windows.Add(new QuotaWindow { Used = used, ResetAt = reset });
                if (HasText(data, "error") || HasText(data, "error_code"))
                {
                    account.Stale = true;
                    account.Error = "Sub2API 未能更新额度，当前显示的是上次采样值。";
                }
            }
            catch (WorklogException error)
            {
                firstFailure ??= error;
                if (error.Code is "AUTH_REQUIRED" or "RATE_LIMITED" or "UNREACHABLE") stopRequests = error;
                account.Error = error.Message;
                account.Stale = true;
            }
        }
        if (result.All(a => a.Windows.Count == 0))
            throw stopRequests ?? firstFailure ?? new WorklogException("NO_DATA", "所选账号不可见，请更新账号列表。");
        return result;
    }

    private static async Task<Dictionary<int, QuotaAccount>> DiscoverAsync(string endpoint, string key,
        HashSet<int> wanted, CancellationToken token)
    {
        var found = new Dictionary<int, QuotaAccount>();
        var seen = new HashSet<int>();
        for (var page = 1; ; page++)
        {
            var path = $"{endpoint}?lite=1&page={page}&page_size={PageSize}&sort_by=id&sort_order=asc";
            using var response = await RequestAsync(path, key, token).ConfigureAwait(false);
            var data = response.RootElement.GetProperty("data");
            var items = Field(data, "items");
            if (items.ValueKind != JsonValueKind.Array) throw Schema();
            var previous = seen.Count;
            foreach (var item in items.EnumerateArray())
            {
                if (!int.TryParse(Field(item, "id").ToString(), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var id) || id <= 0) throw Schema();
                if (!seen.Add(id) || (wanted.Count != 0 && !wanted.Contains(id))) continue;
                var name = Display(item, "name", key);
                var account = new QuotaAccount
                {
                    Id = id,
                    Name = name.Length == 0 ? $"#{id}" : name,
                    Platform = Display(item, "platform", key)
                };
                ReadSnapshot(account, item);
                found.Add(id, account);
            }
            if (wanted.Count != 0 && wanted.Count == found.Count) break;
            var count = items.GetArrayLength();
            if (count == 0) break;
            if (previous == seen.Count) throw Schema(); // Server ignored page.
            if (Number(data, "pages") is double pages ? page >= pages :
                Number(data, "total") is double total ? seen.Count >= total : count < PageSize) break;
        }
        return found;
    }

    // The account table uses 3 different units. Zero must be present explicitly, never inferred.
    private static void ReadSnapshot(QuotaAccount account, JsonElement item)
    {
        var extra = Field(item, "extra");
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long reset, sample;
        double used;
        if (Number(extra, "codex_7d_used_percent") is double percent)
        {
            used = percent;
            sample = Time(extra, "codex_usage_updated_at");
            reset = Time(extra, "codex_7d_reset_at");
            if (reset == 0 && sample > 0 &&
                Number(extra, "codex_7d_reset_after_seconds") is > 0 and <= 604800 and double after)
                reset = sample + (long)(after * 1000);
        }
        else if (Number(extra, "passive_usage_7d_utilization") is double fraction)
        {
            used = fraction * 100;
            sample = Time(extra, "passive_usage_sampled_at");
            reset = Time(extra, "passive_usage_7d_reset");
        }
        else if (Number(item, "quota_weekly_limit") is > 0 and double limit &&
                 Number(item, "quota_weekly_used") is double consumed)
        {
            used = consumed / limit * 100;
            sample = now;
            reset = Time(item, "quota_weekly_reset_at");
            if (reset == 0) reset = Time(extra, "quota_weekly_reset_at");
            if (reset == 0 && Time(extra, "quota_weekly_start") is > 0 and long start)
                reset = start + WeekMs;
        }
        else return;
        if (!double.IsFinite(used) || (reset > 0 && reset <= now) || (sample > 0 && now - sample >= WeekMs)) return;
        account.SampledAt = sample > 0 ? sample : now;
        account.Windows.Add(new QuotaWindow { Used = used, ResetAt = reset });
    }

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var field) ? field : default;

    private static bool HasText(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } field && !string.IsNullOrWhiteSpace(field.GetString());

    private static double? Number(JsonElement obj, string key)
    {
        var field = Field(obj, key);
        return field.ValueKind is JsonValueKind.Number or JsonValueKind.String &&
               double.TryParse(field.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
               double.IsFinite(value) && value >= 0 ? value : null;
    }

    private static long Time(JsonElement obj, string key)
    {
        var field = Field(obj, key);
        if (field.ValueKind == JsonValueKind.String && field.TryGetDateTimeOffset(out var date))
            return Math.Max(0, date.ToUnixTimeMilliseconds());
        if (Number(obj, key) is not (> 0 and < 253402300800000 and double unix)) return 0;
        return (long)(unix < 100_000_000_000 ? unix * 1000 : unix);
    }

    private static string Display(JsonElement obj, string field, string key)
    {
        var raw = Field(obj, field);
        if (raw.ValueKind != JsonValueKind.String) return "";
        var value = raw.GetString()!.Trim();
        if (value.Contains(key, StringComparison.Ordinal)) return "";
        return new string(value.Where(c => !char.IsControl(c)).Take(128).ToArray());
    }

    private static WorklogException Schema() =>
        new("UNSUPPORTED_SCHEMA", "响应格式与 Sub2API 管理接口不符，请检查服务器地址及版本。");

    private static async Task<JsonDocument> RequestAsync(string url, string key, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("x-api-key", key);
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await Client.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw ApiError((int)response.StatusCode);
            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            var code = Field(root, "code");
            int status = code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) ? number : -1;
            if (status == 0 && Field(root, "data").ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
            throw ApiError(status);
        }
        catch (JsonException) { throw Schema(); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new WorklogException("UNREACHABLE", "Sub2API 请求超时，请稍后重试。");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new WorklogException("UNREACHABLE", "无法读取 Sub2API，请检查网络、服务器地址和 TLS 证书。");
        }
    }

    private static WorklogException ApiError(int code) => code switch
    {
        401 => new("AUTH_REQUIRED", "管理员 API Key 无效或已失效，请重新保存。"),
        403 => new("FORBIDDEN", "没有读取权限，请检查账号范围及 accounts.read、accounts.usage.read。"),
        429 => new("RATE_LIMITED", "Sub2API 限流，请稍后再试。"),
        >= 300 and < 400 => new("UNREACHABLE", "为保护密钥已拒绝重定向，请使用最终的 HTTPS 地址。"),
        >= 500 and < 600 => new("UNREACHABLE", "Sub2API 服务暂不可用，请稍后重试。"),
        _ => Schema()
    };

    private static class Vault
    {
        private const uint Generic = 1, LocalMachine = 2;
        private const int NotFound = 1168;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            public uint Flags, Type;
            public string TargetName;
            public IntPtr Comment;
            public long LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes, TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWriteW(ref Credential credential, uint flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDeleteW(string target, uint type, uint flags);
        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr credential);

        private static WorklogException Unavailable() =>
            new("AUTH_REQUIRED", "无法访问 Windows 凭据管理器，请检查当前 Windows 登录会话。");

        public static void Save(string target, string key)
        {
            var credential = new Credential
            {
                TargetName = target,
                UserName = "Sub2API",
                Type = Generic,
                Persist = LocalMachine,
                CredentialBlobSize = checked((uint)(key.Length * sizeof(char))),
                CredentialBlob = Marshal.StringToCoTaskMemUni(key)
            };
            try { if (!CredWriteW(ref credential, 0)) throw Unavailable(); }
            finally { Marshal.ZeroFreeCoTaskMemUnicode(credential.CredentialBlob); }
        }

        public static bool Exists(string target) => Read(target, checkOnly: true) != null;

        public static string? Read(string target, bool checkOnly = false)
        {
            if (!CredReadW(target, Generic, 0, out var pointer))
            {
                if (Marshal.GetLastWin32Error() == NotFound) return null;
                throw Unavailable();
            }
            try
            {
                var value = Marshal.PtrToStructure<Credential>(pointer);
                if (value.CredentialBlob == IntPtr.Zero || value.CredentialBlobSize is 0 or > 2560 ||
                    value.CredentialBlobSize % 2 != 0) return null;
                return checkOnly ? "" : Marshal.PtrToStringUni(value.CredentialBlob, (int)value.CredentialBlobSize / 2);
            }
            finally { CredFree(pointer); }
        }

        public static void Delete(string target)
        {
            if (!CredDeleteW(target, Generic, 0) && Marshal.GetLastWin32Error() != NotFound) throw Unavailable();
        }
    }
}

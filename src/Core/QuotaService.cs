namespace Worklog.Core;

public sealed partial class Store
{
    private object RemoteQuota(string command, Dictionary<string, string> args)
    {
        switch (command)
        {
            case "quota connect":
                var server = QuotaClient.NormalizeServer(args.GetValueOrDefault("server", ""));
                return UpdateQuota(state =>
                {
                    var previous = state.Config.QuotaServer;
                    QuotaClient.SetKey(server, args.GetValueOrDefault("key", ""));
                    if (server != previous)
                    {
                        if (previous.Length != 0) QuotaClient.ClearKey(previous);
                        state.Accounts.Clear();
                        state.SelectedAccounts.Clear();
                    }
                    else
                    {
                        // A replacement credential may have a different account scope.
                        foreach (var account in state.Accounts) account.Stale = true;
                    }
                    state.Config.QuotaServer = server;
                    state.QuotaCheckedAt = 0;
                    state.QuotaError = null;
                    return new { server, connected = true };
                });
            case "quota disconnect":
                if (args.GetValueOrDefault("yes") != "true")
                    throw new WorklogException("CONFIRM_REQUIRED", "断开连接会清除本机密钥、账号选择和额度缓存，请确认后使用 --yes。");
                return UpdateQuota(state =>
                {
                    if (state.Config.QuotaServer.Length != 0) QuotaClient.ClearKey(state.Config.QuotaServer);
                    state.Config.QuotaServer = "";
                    state.Accounts.Clear();
                    state.SelectedAccounts.Clear();
                    state.QuotaCheckedAt = 0;
                    state.QuotaError = null;
                    return new { server = "", connected = false };
                });
            case "quota discover":
            case "quota refresh":
                return RetrieveQuota(command == "quota refresh");
            default:
                throw new WorklogException("INVALID_ARGUMENT", "不支持此额度操作。");
        }
    }

    private object RetrieveQuota(bool refresh)
    {
        var before = Snapshot();
        var server = before.Config.QuotaServer;
        if (string.IsNullOrEmpty(server)) throw new WorklogException("AUTH_REQUIRED", "请先连接 Sub2API。");
        var ids = refresh ? before.SelectedAccounts.ToArray() : [];
        if (refresh && ids.Length == 0) throw new WorklogException("INVALID_STATE", "请先选择要刷新的账号。");

        // Neither SQLite nor an application-wide write lock should be held across HTTP.
        List<QuotaAccount> remote;
        WorklogException? failure = null;
        try
        {
            remote = Task.Run(() => QuotaClient.FetchAsync(server, ids)).GetAwaiter().GetResult();
        }
        catch (WorklogException error)
        {
            remote = [];
            failure = error;
        }

        var result = UpdateQuota(state =>
        {
            if (state.Config.QuotaServer != server || (refresh && !ids.SequenceEqual(state.SelectedAccounts)))
                throw new WorklogException("VERSION_CONFLICT", "服务器或账号选择已更改，请重新刷新。");

            var selected = state.SelectedAccounts.ToHashSet();
            if (refresh) state.QuotaCheckedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (failure != null)
            {
                state.QuotaError = failure.Message;
                foreach (var old in state.Accounts.Where(a => selected.Contains(a.Id)))
                {
                    old.Stale = true;
                    old.Error = failure.Message;
                }
                return false; // Commit the stale markers before reporting the error to the caller.
            }

            var known = state.Accounts.ToDictionary(a => a.Id);
            foreach (var row in remote)
            {
                if (row.Windows.Count == 0 && known.TryGetValue(row.Id, out var old) && old.Windows.Count > 0)
                {
                    row.Windows = old.Windows;
                    row.SampledAt = old.SampledAt;
                    row.Stale = true;
                    if (row.Platform.Length == 0)
                    {
                        row.Platform = old.Platform;
                        row.Name = old.Name;
                    }
                }
                known[row.Id] = row;
            }
            if (refresh)
            {
                state.Accounts = known.Values.ToList();
                var failed = remote.Count(a => a.Error != null || a.Stale);
                state.QuotaError = failed == 0 ? null : $"{failed} 个账号未能更新，请检查账号权限或稍后再试。";
            }
            else
            {
                // Discovery changes the available list, never the user's chosen order.
                state.Accounts = remote.ToList();
                var available = remote.Select(a => a.Id).ToHashSet();
                foreach (var id in selected.Where(id => !available.Contains(id)))
                {
                    if (!known.TryGetValue(id, out var old)) continue;
                    old.Stale = true;
                    old.Error = "账号已不可见，请检查权限或重新选择。";
                    state.Accounts.Add(old);
                }
                state.QuotaError = null;
            }
            return remote;
        });

        if (failure != null) throw failure;
        return result;
    }
}

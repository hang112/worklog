using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

internal static class QuotaDialog
{
    public static void Open(Window owner, Store store) => Editors.ShowQuotaOptions(owner, store);
}

// Reuse the same draggable window, fields and keyboard conventions as the other editors.
internal static partial class Editors
{
    internal static void ShowQuotaOptions(Window owner, Store store)
    {
        var form = new Dialog(owner, "Sub2API · 7d 额度", 335);
        var accent = Paint("#FF8150");
        var line = Paint("#35373E");
        var muted = Paint("#989CA6");
        var server = new Field("服务器地址", hint: "https://example.com");
        var password = new PasswordBox
        {
            Background = Brushes.Transparent,
            Foreground = Ink,
            CaretBrush = Ink,
            SelectionBrush = accent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MaxLength = 1280,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(password, "管理员 API Key");
        var keyHint = Label("仅保存在 Windows 凭据管理器", muted);
        keyHint.IsHitTestVisible = false;
        var keyFrame = new Border
        {
            Background = Surface,
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(6),
            Height = 31,
            Child = new Grid { Children = { password, keyHint } }
        };
        FieldFeedback(keyFrame, password);
        var connect = Btn("保存并读取", null, true);
        var discover = Btn("更新列表", null);
        var disconnect = Btn("断开连接", null, color: Danger);
        var count = Label("账号", muted);
        var clear = Btn("清空选择", null, color: muted);
        var filter = new Field("筛选账号", height: 27, hint: "搜索账号名称、平台或 ID");
        var list = new StackPanel();
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly,
            MaxHeight = 175,
            Focusable = false,
            Content = list
        };
        var hint = Label("", muted, 11.5);
        hint.TextWrapping = TextWrapping.Wrap;
        var refresh = Btn("保存并刷新", null, true);
        var close = Btn("关闭", form.Close);
        form.Add(server, "服务器地址");
        form.Add(keyFrame, "管理员 API Key");
        form.Add(Row(connect, discover, disconnect));
        form.Add(new Border { Background = line, Height = 1 });
        form.Add(Row(count, clear));
        form.Add(filter);
        form.Add(scroll);
        form.Add(hint);
        form.Add(Row(refresh, close));

        var state = new State();
        var selected = new List<int>();
        bool busy = false, connected = false;
        void Message(string text, bool error = false)
        {
            hint.Text = text;
            hint.Foreground = error ? Danger : muted;
        }

        void Enable()
        {
            using var contents = password.SecurePassword;
            bool hasKey = contents.Length != 0;
            bool same = server.Value == state.Config.QuotaServer;
            bool ready = connected && same && !hasKey && !busy;
            bool changed = !selected.SequenceEqual(state.SelectedAccounts);
            keyHint.Visibility = hasKey ? Visibility.Hidden : Visibility.Visible;
            keyHint.Text = connected && same ? "已保存 · 输入新密钥可替换" : "仅保存在 Windows 凭据管理器";
            count.Text = $"账号   {selected.Count} / {state.Accounts.Count} 已选";
            server.IsEnabled = password.IsEnabled = !busy;
            connect.IsEnabled = !busy && hasKey && server.Value.Length > 0;
            discover.IsEnabled = ready;
            disconnect.IsEnabled = !busy && state.Config.QuotaServer.Length != 0;
            filter.IsEnabled = list.IsEnabled = ready;
            clear.IsEnabled = ready && selected.Count != 0;
            refresh.Content = !changed ? "刷新额度" : selected.Count != 0 ? "保存并刷新" : "确认清空";
            refresh.IsEnabled = ready && (selected.Count != 0 || changed);
            connect.Background = connect.IsEnabled ? accent : Surface;
            connect.Foreground = connect.IsEnabled ? PanelBg : muted;
            refresh.Background = refresh.IsEnabled ? accent : Surface;
            refresh.Foreground = refresh.IsEnabled ? PanelBg : muted;
            foreach (var button in new[] { discover, disconnect, clear })
                button.Opacity = button.IsEnabled ? 1 : .48;
        }

        void Render(int? focusId = null)
        {
            list.Children.Clear();
            Button? restoreFocus = null;
            filter.Visibility = state.Accounts.Count > 5 ? Visibility.Visible : Visibility.Collapsed;
            string query = filter.IsVisible ? filter.Value : "";
            foreach (var account in state.Accounts)
            {
                var identity = $"#{account.Id}  {account.Name}  {account.Platform}";
                if (!identity.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                int position = selected.IndexOf(account.Id) + 1;
                var index = Label(position == 0 ? "＋" : position.ToString(), position == 0 ? muted : accent);
                index.Width = 22;
                var name = Label(account.Name);
                var value = account.Windows.FirstOrDefault(w => w.Label == "7d");
                var used = value == null ? "—" : $"{value.Used:0.#}%";
                if (account.Stale) used = value == null ? "无数据" : used + " · 旧";
                var usage = Label(used, account.Stale ? Danger : muted, 11.5);
                var reset = value?.ResetAt is > 0
                    ? "重置 " + DateTimeOffset.FromUnixTimeMilliseconds(value.ResetAt).ToLocalTime().ToString("MM-dd HH:mm") : "";
                var details = new StackPanel();
                details.Children.Add(Row(name, usage));
                details.Children.Add(Row(Label($"#{account.Id}  {account.Platform}", muted, 11), Label(reset, Muted, 11)));
                if (!string.IsNullOrWhiteSpace(account.Error))
                {
                    var error = Label(account.Error, Danger, 11);
                    error.TextWrapping = TextWrapping.Wrap;
                    details.Children.Add(error);
                }
                var item = new DockPanel { Children = { index, details } };
                var button = Btn("", null);
                button.Content = item;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                SetSelected(button, position != 0);
                button.Margin = new Thickness(0, 0, 0, 3);
                button.Padding = new Thickness(8, 5, 8, 5);
                AutomationProperties.SetName(button, identity + (position == 0 ? " 未选" : $" 第 {position} 位"));
                AutomationProperties.SetHelpText(button, $"7d 已用 {used} {reset} {account.Error}".Trim());
                button.Click += (_, _) =>
                {
                    if (!selected.Remove(account.Id)) selected.Add(account.Id);
                    Render(account.Id);
                };
                list.Children.Add(button);
                if (account.Id == focusId) restoreFocus = button;
            }
            if (list.Children.Count == 0)
                list.Children.Add(Label(query != "" ? "没有匹配账号" : connected ? "没有可见账号，请更新列表。" : "保存连接后可选择账号。", muted));
            Enable();
            restoreFocus?.Focus();
        }

        async Task Run(string progress, Func<string> operation, bool preserveOrder = false)
        {
            if (busy) return;
            busy = true;
            Message(progress);
            Enable();
            try
            {
                var result = await Task.Run(() =>
                {
                    string message;
                    bool failed = false;
                    try { message = operation(); }
                    catch (WorklogException ex) { message = ex.Message; failed = true; }
                    var snapshot = store.Snapshot();
                    return (snapshot, ready: QuotaClient.HasKey(snapshot.Config.QuotaServer), message, failed);
                });
                if (!form.IsVisible) return;
                bool changedServer = result.snapshot.Config.QuotaServer != state.Config.QuotaServer;
                if (!preserveOrder || changedServer)
                    selected = result.snapshot.SelectedAccounts.ToList();
                state = result.snapshot;
                connected = result.ready;
                if (!result.failed || changedServer || server.Value.Length == 0) server.Value = state.Config.QuotaServer;
                filter.Value = "";
                Render();
                string status = result.message;
                if (status == "") status = connected ? "按点选顺序显示账号，百分比为 7d 已用额度。" : "输入服务器地址和管理员密钥后保存。";
                Message(status, result.failed);
            }
            catch (Exception)
            {
                Message("无法读取本地数据或凭据，请检查工作目录及 Windows 登录状态。", true);
            }
            finally { busy = false; Enable(); }
        }

        server.Box.TextChanged += (_, _) =>
        {
            Enable();
            if (!busy && state.Config.QuotaServer.Length != 0)
                Message(server.Value == state.Config.QuotaServer ? "已恢复当前服务器地址。" : "保存新地址会清除原连接、账号选择和额度缓存。");
        };
        password.PasswordChanged += (_, _) => Enable();
        filter.Box.TextChanged += (_, _) => Render();
        clear.Click += (_, _) => { selected.Clear(); Render(); };
        form.Loaded += async (_, _) =>
        {
            await Run("正在读取本地设置…", () => "");
            if (!connected) server.Box.Focus();
        };
        connect.Click += async (_, _) =>
        {
            string address = server.Value;
            string secret = password.Password;
            password.Clear();
            await Run("正在保存并读取账号…", () =>
            {
                try { store.Execute("quota connect", null, new() { ["server"] = address, ["key"] = secret }); }
                finally { secret = ""; }
                store.Execute("quota discover", null, new());
                return "点选账号后保存，数字代表显示顺序。";
            });
        };
        discover.Click += async (_, _) => await Run("正在读取账号列表…", () =>
        {
            store.Execute("quota discover", null, new());
            return "列表已更新。按点选顺序显示账号。";
        }, preserveOrder: true);
        refresh.Click += async (_, _) =>
        {
            var ids = selected.ToArray();
            var original = state;
            await Run("正在更新 7d 额度…", () =>
            {
                var current = store.Snapshot();
                if (current.Config.QuotaServer != original.Config.QuotaServer ||
                    !current.SelectedAccounts.SequenceEqual(original.SelectedAccounts))
                    throw new WorklogException("VERSION_CONFLICT", "连接或选择已更改，请重新选择。");
                if (!ids.SequenceEqual(original.SelectedAccounts))
                {
                    if (ids.Length == 0) store.Execute("quota select", null, new() { ["clear"] = "true" }, ifVersion: current.Revision);
                    else store.Execute("quota select", string.Join(",", ids), new(), ifVersion: current.Revision);
                }
                if (ids.Length == 0) return "已清空选择。";
                store.Execute("quota refresh", null, new());
                return store.Snapshot().QuotaError ?? "已刷新，百分比为 7d 已用额度。";
            });
        };
        disconnect.Click += async (_, _) =>
        {
            var confirm = new Dialog(form, "断开 Sub2API 连接", 286);
            var text = Label("会清除本机保存的密钥、账号选择和额度缓存。");
            text.TextWrapping = TextWrapping.Wrap;
            confirm.Add(text);
            if (!confirm.ShowEditor(null, "断开", () => { })) return;
            password.Clear();
            await Run("正在清除连接…", () =>
            {
                store.Execute("quota disconnect", null, new() { ["yes"] = "true" });
                return "连接已断开。";
            });
        };
        form.Closed += (_, _) => password.Clear();
        Enable();
        form.ShowDialog();
    }
}

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    internal Func<CancellationToken, Task<UpdateResult>> CheckRelease { get; set; } = UpdateChecker.CheckAsync;
    internal Func<UpdateResult, IProgress<int>, CancellationToken, Task> InstallRelease { get; set; } = UpdateInstaller.StartAsync;

    void ShowUpdateCheck()
    {
        var content = new StackPanel { Margin = new Thickness(6, 5, 6, 4) };
        var title = GridOf(34, -1, 28);
        var icon = new Image { Source = Icon, Width = 25, Height = 25, HorizontalAlignment = HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        Place(title, 0, icon);
        var version = $"v{UpdateChecker.LocalVersion} · Windows {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
        Place(title, 1, new StackPanel { Children = { Text("Worklog", 13, Ink, true), Text(version, 11, Muted) } });

        var status = Text("", 12);
        status.TextWrapping = TextWrapping.Wrap;
        status.TextTrimming = TextTrimming.None;
        AutomationProperties.SetAutomationId(status, "UpdateStatus");
        var result = GridOf(-1, 0);
        result.MinHeight = 27;
        result.ColumnDefinitions[1].Width = GridLength.Auto;
        Place(result, 0, Gap(status, r: 6));
        var link = new Border();
        Place(result, 1, link);
        var retry = Btn(Glyph("refresh"), "重新检查", null, 28, 28);
        AutomationProperties.SetAutomationId(retry, "RetryUpdate");
        Place(title, 2, retry);
        content.Children.Add(title);
        content.Children.Add(new Border { Height = 1, Background = B("#393B42"), Margin = new Thickness(0, 10, 0, 7) });
        content.Children.Add(result);
        ShowPopup(header, content, 264);
        var surface = popup.Child;

        void Open(UpdateResult info)
        {
            if (!popup.IsOpen || popup.Child != surface || quitting || !retry.IsEnabled) return;
            popup.IsOpen = false;
            if (info.Status == UpdateStatus.Available && info.Asset != null)
            {
                if (editing || editingProgress || OwnedWindows.Count != 0) { Flash("请先完成编辑"); return; }
                InstallUpdate(info);
                return;
            }
            try { Process.Start(new ProcessStartInfo(UpdateChecker.Website + "/releases") { UseShellExecute = true }); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { Flash("无法打开浏览器"); }
        }

        void Display(UpdateResult info)
        {
            var (text, color) = info.Status switch
            {
                UpdateStatus.Available => ($"发现新版本 {info.ReleaseTag}", Accent),
                UpdateStatus.Current => ("已是最新版本", Green),
                UpdateStatus.NoRelease => ("暂无正式版", Muted),
                UpdateStatus.MissingPackage => ($"{info.ReleaseTag} 暂无适用的 ZIP", Amber),
                UpdateStatus.Unverified => ("无法验证更新包", Amber),
                UpdateStatus.AccessDenied => ("无法访问，请检查权限", Amber),
                UpdateStatus.RateLimited => ("请求过多，请稍后再试", Amber),
                UpdateStatus.Timeout => ("检查超时，请重试", Amber),
                _ => ("检查失败，请稍后重试", Amber)
            };
            status.Text = text;
            status.Foreground = B(color);
            bool available = info.Status == UpdateStatus.Available && info.Asset != null;
            var label = available ? "立即更新" : "发布页";
            var action = Btn(Row(Text(label, 11.5, available ? Accent : Muted, available),
                Gap(Glyph(available ? "download" : "right", available ? Accent : Muted, 14), 3)),
                label, () => Open(info), available ? 78 : 61, 27);
            if (available)
            {
                action.Background = B("#49332B");
                AutomationProperties.SetHelpText(action, "下载并校验更新包，完成后自动重启 Worklog");
            }
            AutomationProperties.SetAutomationId(action, available ? "InstallUpdate" : "OpenReleases");
            link.Child = action;
        }

        async void Refresh()
        {
            if (!retry.IsEnabled || !popup.IsOpen || popup.Child != surface) return;
            retry.IsEnabled = false;
            link.Child = null;
            status.Text = "正在检查更新…";
            status.Foreground = B(Muted);
            var spinner = Glyph("refresh", Accent);
            var rotation = new RotateTransform();
            spinner.RenderTransform = rotation;
            spinner.RenderTransformOrigin = new Point(.5, .5);
            retry.Content = spinner;
            if (SystemParameters.ClientAreaAnimation)
                rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(880))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                });

            using var cancel = new CancellationTokenSource();
            void Stop(object? sender, EventArgs e) => cancel.Cancel();
            popup.Closed += Stop;
            try
            {
                var info = await CheckRelease(cancel.Token);
                if (!cancel.IsCancellationRequested && popup.IsOpen && popup.Child == surface) Display(info);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            finally
            {
                popup.Closed -= Stop;
                rotation.BeginAnimation(RotateTransform.AngleProperty, null);
                retry.Content = Glyph("refresh");
                retry.IsEnabled = true;
            }
        }
        retry.Click += (_, _) => Refresh();
        Refresh();
    }

    // The final progress report is a handoff. A queued Progress<T> notification
    // could leave Cancel active after the installer has already committed.
    sealed class InstallProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    void InstallUpdate(UpdateResult info)
    {
        using var cancel = new CancellationTokenSource();
        var dialog = new Window
        {
            Owner = this, Title = "更新 Worklog", Width = 268, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, AllowsTransparency = true,
            Background = Brushes.Transparent, FontFamily = FontFamily, UseLayoutRounding = true
        };
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        var header = GridOf(-1, 48);
        var status = Text("正在下载", 12, Muted);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(status, "InstallStatus");
        var dismiss = Btn(Text("取消", 12, Muted), "取消", dialog.Close, 48);
        AutomationProperties.SetAutomationId(dismiss, "CancelUpdate");
        AutomationProperties.SetAcceleratorKey(dismiss, "Esc");
        Place(header, 0, Row(Glyph("download", Accent, 17), Gap(Text($"Worklog  {info.ReleaseTag}", 13, Ink, true), 7)));
        Place(header, 1, dismiss);
        var fill = new Border { Background = B(Accent), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Border { Background = B("#41434B"), CornerRadius = new CornerRadius(2), Height = 4, Child = fill };
        var detail = GridOf(-1, 96);
        Place(detail, 0, status);
        var note = Text("完成后自动重启", 11, Muted);
        note.HorizontalAlignment = HorizontalAlignment.Right;
        Place(detail, 1, note);
        dialog.Content = new Border
        {
            Background = B(Bar), BorderBrush = B("#41434B"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), Padding = new Thickness(14, 10, 14, 14),
            Child = new StackPanel { Children = { header, Gap(track, t: 11, b: 9), detail } }
        };

        bool running = true, installing = false;
        void Stop()
        {
            if (!running || installing || cancel.IsCancellationRequested) return;
            dismiss.IsEnabled = false;
            status.Text = "正在取消…";
            cancel.Cancel();
        }
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); } };
        dialog.Closing += (_, e) =>
        {
            if (!running) return;
            e.Cancel = !quitting;
            Stop();
        };
        dialog.Closed += (_, _) => Stop();
        dialog.Loaded += async (_, _) =>
        {
            var progress = new InstallProgress(value => Dispatcher.Invoke(() =>
            {
                cancel.Token.ThrowIfCancellationRequested();
                fill.Width = track.ActualWidth * Math.Clamp(value, 0, 100) / 100;
                status.Text = value switch
                {
                    >= 102 => "正在安装…",
                    101 => "正在校验更新包…",
                    _ => $"正在下载  {value}%"
                };
                if (value >= 102)
                {
                    installing = true;
                    dismiss.Visibility = Visibility.Hidden;
                }
            }));
            try
            {
                await InstallRelease(info, progress, cancel.Token);
            }
            catch (Exception ex)
            {
                running = false;
                if (quitting) return;
                if (cancel.IsCancellationRequested) { _ = Dispatcher.BeginInvoke(dialog.Close); return; }
                status.Text = ex switch
                {
                    InvalidDataException => "更新包校验失败，请重新检查更新",
                    OperationCanceledException or TimeoutException or
                        HttpRequestException { StatusCode: System.Net.HttpStatusCode.RequestTimeout } => "下载超时，请重试",
                    HttpRequestException => "下载失败，请检查网络或访问权限",
                    UnauthorizedAccessException => "无法写入，请检查程序目录权限",
                    IOException => "无法写入，请检查空间和文件占用",
                    Win32Exception => "无法启动更新程序",
                    _ => "更新失败，请稍后重试"
                };
                status.Foreground = B(Amber);
                Grid.SetColumnSpan(status, 2);
                note.Visibility = track.Visibility = Visibility.Collapsed;
                detail.Margin = new Thickness(0, 8, 0, 0);
                dismiss.Visibility = Visibility.Visible;
                dismiss.Content = Text("关闭");
                AutomationProperties.SetName(dismiss, "关闭");
                return;
            }
            running = false;
            // End the nested ShowDialog loop before shutting down its owner.
            dialog.Close();
            Quit();
        };

        // ShowDialog blocks the editor, but tray shortcuts can still open a new draft.
        var menu = tray.ContextMenuStrip!;
        menu.Enabled = false;
        try { dialog.ShowDialog(); }
        finally { if (!quitting) menu.Enabled = true; }
    }
}

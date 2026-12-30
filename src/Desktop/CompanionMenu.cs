using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    void CompanionMenu()
    {
        var skins = CompanionSkin.Discover(out int skipped);
        var panel = new StackPanel { Margin = new Thickness(4, 3, 4, 0) };
        var heading = GridOf(-1, 84);
        Place(heading, 0, Text("桌面伙伴", 13, Ink, true));
        var current = Text(companion.Enabled ? companion.Selected.Name : "已隐藏", 11.5, Muted);
        current.HorizontalAlignment = HorizontalAlignment.Right;
        Place(heading, 1, current);
        panel.Children.Add(Gap(heading, 5, 5, 0, 6));
        bool twoByTwo = skins.Count == 4;
        var cards = new UniformGrid { Columns = twoByTwo ? 2 : 3 };
        foreach (var skin in skins)
        {
            bool selected = companion.Enabled && companion.Selected.Id == skin.Id;
            var thumb = new CompanionView(skin)
            {
                Width = twoByTwo ? 64 : 50, Height = twoByTwo ? 52 : 41
            };
            var label = Text(skin.Name, 11.5, selected ? Accent : Ink, selected);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MaxWidth = 66;
            var content = new StackPanel { Children = { thumb, Gap(label, t: 4) } };
            var button = Btn(content, skin.Name, () =>
            {
                popup.IsOpen = false;
                ActionSafe(() => { companion.Apply(skin); Fit(); });
            }, height: twoByTwo ? 82 : 70);
            if (selected) button.Background = B("#463028");
            AutomationProperties.SetItemStatus(button, selected ? "已选中" : "");
            cards.Children.Add(new Border
            {
                Margin = new Thickness(3), BorderThickness = new Thickness(1),
                BorderBrush = B(selected ? Accent : "#3D3F48"), CornerRadius = new CornerRadius(7),
                Background = B("#292A31"), Child = button
            });
        }
        panel.Children.Add(new ScrollViewer
        {
            Content = cards, MaxHeight = 234, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        });
        panel.Children.Add(Gap(Text("响应其他应用的按键和点击，不记录内容", 11, Muted), 5, 0, 5, 5));
        if (skipped != 0) panel.Children.Add(Gap(Text($"已跳过 {skipped} 个无效或重名的皮肤", 11, Amber), 5, b: 5));
        panel.Children.Add(new Border { Background = B("#3D3F48"), Height = 1, Margin = new Thickness(3, 3, 3, 4) });
        var commands = GridOf(-1, -1);
        Place(commands, 0, Btn(Text("皮肤目录", 11.5, Muted), "皮肤目录", () =>
        {
            popup.IsOpen = false;
            ActionSafe(() =>
            {
                Directory.CreateDirectory(CompanionSkin.Folder);
                try { Process.Start(new ProcessStartInfo(CompanionSkin.Folder) { UseShellExecute = true }); }
                catch (Win32Exception) { Flash("无法打开皮肤目录"); }
            });
        }));
        string toggle = companion.Enabled ? "隐藏伙伴" : "显示伙伴";
        Place(commands, 1, Btn(Text(toggle, 11.5), toggle, () =>
        {
            popup.IsOpen = false;
            ActionSafe(() => { companion.Apply(companion.Selected, !companion.Enabled); Fit(); });
        }));
        panel.Children.Add(commands);
        ShowPopup(header, panel, 266);
        // Release unselected bitmap layers when the picker closes.
        popup.Closed += ReleaseCards;
        void ReleaseCards(object? sender, EventArgs e)
        {
            popup.Closed -= ReleaseCards;
            cards.Children.Clear();
        }
    }
}

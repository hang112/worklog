using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Worklog.Core;
using Worklog.Desktop;

static class TimerChecks
{
    static IEnumerable<T> All<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T target) yield return target;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            foreach (var child in All<T>(VisualTreeHelper.GetChild(element, i))) yield return child;
    }

    static Button Button(DependencyObject view, string id) => All<Button>(view).Single(b =>
        b.IsVisible && AutomationProperties.GetAutomationId(b) == id);
    static TextBox Name(Window w) => All<TextBox>(w).Single(b => AutomationProperties.GetAutomationId(b) == "TimerName");
    static TimeWheel Wheel(Window w) => All<TimeWheel>(w).Single(b => b.IsVisible);
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    static void Choose(Window w, string label) => Click(All<Button>(w).Single(b => b.IsVisible && Equals(b.Content, label)));
    static Editors.TimerPanel? Panel(DependencyObject view) => All<Editors.TimerPanel>(view)
        .SingleOrDefault(p => p.IsVisible && AutomationProperties.GetAutomationId(p) == "TimerListPanel");
    static ScrollViewer Scroll(Editors.TimerPanel panel) => All<ScrollViewer>(panel)
        .Single(s => s.IsVisible && AutomationProperties.GetAutomationId(s) == "TimerListScroll");
    static Rect Bounds(FrameworkElement child, FrameworkElement ancestor) =>
        child.TransformToAncestor(ancestor).TransformBounds(new Rect(child.RenderSize));

    public static void Check(MainWindow main, Store store, Action<FrameworkElement, string> capture, Action pump, Action tick)
    {
        AlarmPlaybackChecks.Check();
        var resourceNames = typeof(TimerSounds).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("Worklog.TimerSounds.")).OrderBy(name => name);
        string[] tones = ["brook", "dawn", "sky"];
        if (!resourceNames.SequenceEqual(tones.Select(key => $"Worklog.TimerSounds.{key}.wav")) ||
            !Store.ToneNames.Keys.OrderBy(key => key).SequenceEqual(["brook", "dawn", "none", "sky"]))
            throw new Exception("Unexpected tone catalog or bundled audio");
        var root = (FrameworkElement)main.Content;
        void Shot(Window w, string file)
        {
            pump();
            if (Panel(w)?.Parent is FrameworkElement card && card.RenderTransform is TranslateTransform offset)
            {
                var limit = Environment.TickCount64 + 600;
                while (offset.Y > 0 && Environment.TickCount64 < limit) { Thread.Sleep(10); pump(); }
            }
            capture((FrameworkElement)w.Content, file);
        }
        void Inspect(Window owner, Action open, Action<Window> test)
        {
            bool shown = false;
            Exception? failure = null;
            owner.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var w = owner.OwnedWindows.Cast<Window>().Single();
                try { shown = true; test(w); }
                catch (Exception e) { failure = e; }
                finally { if (w.IsVisible) w.Close(); }
            }));
            open(); pump();
            if (!shown || failure != null) throw new Exception("Timer dialog check failed", failure);
        }
        TimerItem[] Timers() => MainWindow.ActiveTimers(store.Snapshot()).ToArray();
        void Press(DependencyObject view, string id) { Click(Button(view, id)); pump(); }
        void CheckRows(Editors.TimerPanel panel)
        {
            var expected = Timers();
            var ids = All<Button>(panel).Where(b => b.IsVisible).Select(AutomationProperties.GetAutomationId).ToArray();
            if (!ids.Where(s => s.StartsWith("EditTimer_")).SequenceEqual(expected.Select(t => "EditTimer_" + t.Id)) ||
                !ids.Where(s => s.StartsWith("MoreTimer_")).SequenceEqual(expected.Select(t => "MoreTimer_" + t.Id)) ||
                !ids.Where(s => s.StartsWith("PauseTimer_")).SequenceEqual(expected.Where(t => t.Mode == "countdown")
                    .Select(t => "PauseTimer_" + t.Id)) || ids.Any(s => s.StartsWith("RemoveTimer_")))
                throw new Exception("Timer order, pause controls or menu-only removal are incorrect");
            var scroll = Scroll(panel);
            if (scroll.ScrollableWidth > 1 || (scroll.ScrollableHeight > 3) != (expected.Length > 4))
                throw new Exception("Only lists longer than four rows should need scrolling");
            foreach (var item in expected)
            {
                var edit = Button(panel, "EditTimer_" + item.Id);
                var menu = Button(panel, "MoreTimer_" + item.Id);
                var editBox = Bounds(edit, panel);
                var menuBox = Bounds(menu, panel);
                var labels = All<TextBlock>(edit).ToArray();
                if (editBox.Width < 120 || editBox.Height < 24 || menuBox.Width < 16 ||
                    editBox.Right > menuBox.Left + 1 || menuBox.Right > panel.ActualWidth + 1 ||
                    !labels.Any(t => t.Text == item.Title))
                    throw new Exception("Timer text or actions do not fit in a row: " + item.Id);
                var time = labels.Single(t => t.FontSize >= 14);
                bool highlighted = item == expected[0] && item.Status == "running";
                if ((time.Foreground == Ui.B(Ui.Accent)) != highlighted ||
                    All<TimerDial>(edit).Any() != (item.Mode == "alarm"))
                    throw new Exception("Highlight the nearest running time and draw dials for alarms only");
                if (item.Mode == "alarm")
                {
                    var end = DateTimeOffset.FromUnixTimeMilliseconds(item.EndAt).LocalDateTime;
                    if (time.Text != end.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ||
                        !labels.Any(t => t.Text == (end.Date == DateTime.Today ? "今天" : "明天")))
                        throw new Exception("Alarm did not show its day and wall clock time");
                }
                else
                {
                    var toggle = Bounds(Button(panel, "PauseTimer_" + item.Id), panel);
                    if (editBox.Right > toggle.Left + 1 || toggle.Right > menuBox.Left + 1 ||
                        !time.Text.Contains(':') || time.Text.Length is not (5 or 8) ||
                        time.Text.Length == 8 && time.Text.StartsWith("00:"))
                        throw new Exception("Countdown or pause control layout is incorrect");
                }
            }
        }
        Editors.TimerPanel MainPanel()
        {
            pump();
            var panel = Panel(root) ?? throw new Exception("Timer list should stay open inside the main window");
            var footer = Button(root, "FooterTimer");
            var box = Bounds(panel, root);
            var anchor = Bounds(footer, root);
            var add = Bounds(Button(root, "NewTimer"), root);
            int count = Timers().Length;
            if (!main.IsVisible || Window.GetWindow(panel) != main || main.OwnedWindows.Count != 0 ||
                box.Width < 250 || box.Left < 1 || box.Right > root.ActualWidth - 1 || box.Top < 44 ||
                box.Bottom > anchor.Top + 1 || box.Bottom < anchor.Top - 32 ||
                box.Height < Math.Min(count, 4) * 37 || box.Height > Math.Min(count, 4) * 46 + 18 ||
                add.Left < anchor.Right - 1 || Math.Abs(add.Top - anchor.Top) > 8 ||
                !All<TextBlock>(footer).Any(t => t.Text == count.ToString()))
                throw new Exception($"Timer panel should sit directly above the count and add buttons: {box}, {anchor}, {add}");
            CheckRows(panel);
            return panel;
        }
        void Collapsed()
        {
            if (Panel(root) != null || !main.IsVisible || All<Button>(root).Any(b =>
                b.IsVisible && AutomationProperties.GetAutomationId(b) == "NewTimer"))
                throw new Exception("Collapsing the timer panel should leave the main window visible");
        }
        FrameworkElement Menu(string id)
        {
            var panel = MainPanel();
            Press(panel, "MoreTimer_" + id);
            if (!panel.Options.IsOpen || panel.Options.Child is not FrameworkElement menu)
                throw new Exception("Missing inline timer menu");
            _ = Button(menu, "MenuEditTimer_" + id);
            _ = Button(menu, "RemoveTimer_" + id);
            return menu;
        }
        void Remove(string id)
        {
            Press(Menu(id), "RemoveTimer_" + id);
            if (Timers().Any(t => t.Id == id)) throw new Exception("Failed to remove " + id);
            if (Timers().Length == 0) Collapsed();
            else MainPanel();
        }
        void Escape(FrameworkElement target)
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!,
                Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(key);
            if (!key.Handled)
            {
                key.RoutedEvent = Keyboard.KeyDownEvent;
                target.RaiseEvent(key);
            }
            pump();
            if (!key.Handled) throw new Exception("Timer Escape was not handled");
        }
        var original = Timers().Single();
        var task = store.Snapshot().Tasks.First();
        foreach (string key in Store.ToneNames.Keys.Where(n => n != "none"))
        {
            using var input = typeof(TimerSounds).Assembly.GetManifestResourceStream($"Worklog.TimerSounds.{key}.wav");
            if (input == null || input.Length < 1000) throw new Exception("Missing tone " + key);
            using var player = new System.Media.SoundPlayer(input);
            player.Load();
        }
        Inspect(main, () => Editors.TimerForm(main, store), w =>
        {
            if (w.Width != 300 || Wheel(w).Value != 1500) throw new Exception("Incorrect countdown defaults");
            Name(w).Text = "专注时段";
            Shot(w, "timer-countdown");
            TimeWheelChecks.Check(Wheel(w), pump);
            Wheel(w).Value = 1573;
            Press(w, "AllTimers");
            var inForm = Panel(w) ?? throw new Exception("The list must appear inside the existing timer form");
            if (w.OwnedWindows.Count != 0 || Window.GetWindow(inForm) != w || Name(w).IsEnabled)
                throw new Exception("Viewing timers opened another window");
            CheckRows(inForm);
            Shot(w, "timer-list-in-form");
            Press(w, "NewTimer");
            if (!w.IsVisible || Panel(w) != null || Name(w).Text != "专注时段" || Wheel(w).Value != 1573)
                throw new Exception("Navigating to the list lost the draft");
            Press(w, "AllTimers");
            Escape(w);
            if (!w.IsVisible || Panel(w) != null || !Name(w).IsEnabled || Wheel(w).Value != 1573)
                throw new Exception("Esc must dismiss only the list overlay and re-enable the draft");
            Wheel(w).Value = 0;
            Choose(w, "开始倒计时");
            if (!w.IsVisible || Timers().Length != 1) throw new Exception("Accepted a zero countdown");
            Choose(w, "5 分钟");
            Choose(w, "开始倒计时");
        });
        var focus = Timers().First();
        if (focus.Title != "专注时段" || focus.Duration != 300000 || focus.Tone != "brook" || focus.Loops)
            throw new Exception("Countdown preset or tone failed");

        Inspect(main, () => Editors.TimerForm(main, store, task.Id), w =>
        {
            if (!Button(w, "AlarmDate").IsVisible) throw new Exception("Task reminder should open the alarm");
            TimeWheelChecks.Check(Wheel(w), pump);
            Inspect(w, () => Click(Button(w, "AlarmDate")), cal =>
            {
                Shot(cal, "timer-calendar");
                Click(Button(cal, "NextMonth"));
                Click(Button(cal, "PrevMonth"));
                Choose(cal, "明天");
            });
            Wheel(w).Value = 14 * 3600 + 1800;
            Name(w).Text = "产品评审";
            Shot(w, "timer-alarm");
            Inspect(w, () => Click(Button(w, "TimerTone")), tones =>
            {
                if (AutomationProperties.GetItemStatus(Button(tones, "Tone_dawn")) != "已选" ||
                    All<Button>(tones).Count(b => b.IsVisible && AutomationProperties.GetAutomationId(b).StartsWith("Preview_")) != 3)
                    throw new Exception("Expected three previews and a silent option");
                Shot(tones, "timer-tones");
                Click(Button(tones, "Tone_sky"));
            });
            Choose(w, "添加闹钟");
        });
        var alarm = Timers().Single(t => t.Title == "产品评审");
        if (alarm.Tone != "sky" || !alarm.Loops || alarm.TaskId != task.Id ||
            DateTimeOffset.FromUnixTimeMilliseconds(alarm.EndAt).LocalDateTime != DateTime.Today.AddDays(1).AddHours(14).AddMinutes(30))
            throw new Exception("Alarm date, time, task or tone did not persist");
        Inspect(main, () => Editors.TimerForm(main, store), w =>
        {
            Choose(w, "闹钟"); pump();
            Choose(w, "15 分钟后");
            Name(w).Text = "科技部长";
            Choose(w, "添加闹钟");
        });
        var meeting = Timers().Single(t => t.Title == "科技部长");
        if (meeting.Tone != "dawn" || !meeting.Loops || meeting.EndAt <= Store.Now || meeting.EndAt > Store.Now + 900000 ||
            Timers().Length != 4 || Timers()[0].Id != focus.Id)
            throw new Exception("Expected two simultaneous countdowns and alarms");
        tick(); pump();
        var size = root.RenderSize;
        Press(root, "FooterTimer");
        Press(MainPanel(), "PauseTimer_" + focus.Id);
        var list = MainPanel();
        if (Timers().Last().Status != "paused" || root.RenderSize != size)
            throw new Exception("Pausing should sort the row last without resizing the window");
        Press(root, "FooterTimer");
        Collapsed();
        var btn = Button(root, "FooterTimer");
        if (All<TimerDial>(btn).Count() != 1 || All<TextBlock>(btn).Single().Text != meeting.Title)
            throw new Exception("Expected only an alarm dial and its name");
        // Display the quota controls beside the dial, using only synthetic values.
        void MockQuota(string alarmId)
        {
            var state = (State)typeof(MainWindow).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
            state.Accounts = [
                new(){Id=1,Name="A",Platform="anthropic",Windows=[new(){Used=82}]},
                new(){Id=2,Name="B",Platform="openai",Windows=[new(){Used=1}]}
            ];
            state.SelectedAccounts = [1,2];
            state.Timers.Single(t => t.Id == alarmId).Duration *= 3;
            typeof(MainWindow).GetMethod("DrawFooter", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null);
        }
        MockQuota(meeting.Id);
        Shot(main, "timer-main");
        Press(root, "FooterTimer");
        list = MainPanel();
        Shot(main, "timer-list");
        var menu = Menu(meeting.Id);
        capture(menu, "timer-list-menu");
        Escape(menu);
        if (list.Options.IsOpen) throw new Exception("Esc must close the options first");
        MainPanel();
        Escape(main);
        Collapsed();

        Press(root, "FooterTimer");
        menu = Menu(meeting.Id);
        Inspect(main, () => Click(Button(menu, "MenuEditTimer_" + meeting.Id)), w =>
        {
            Name(w).Text = "准备下午联调会议的演示材料";
            Inspect(w, () => Click(Button(w, "TimerTone")), picker => Click(Button(picker, "Tone_none")));
            Choose(w, "保存修改");
        });
        var edited = Timers().First();
        if (edited.EndAt != meeting.EndAt || edited.Duration != meeting.Duration || edited.Tone != "none")
            throw new Exception("Editing an alarm changed its deadline");
        list = MainPanel();
        long remaining = Timers().Last().Remaining;
        Inspect(main, () => Click(Button(list, "EditTimer_" + focus.Id)), w =>
        {
            Inspect(w, () => Click(Button(w, "TimerTone")), picker => Click(Button(picker, "Tone_sky")));
            Choose(w, "保存修改");
        });
        var paused = Timers().Last();
        if (paused.Id != focus.Id || paused.Status != "paused" || paused.Remaining != remaining || paused.Tone != "sky" || paused.Loops)
            throw new Exception("Changing a paused timer's tone altered its state");
        MainPanel();
        Press(root, "FooterTimer");
        Collapsed();
        if (Button(root, "FooterTimer").ActualWidth > 106) throw new Exception("Long title overlapped quota controls");
        Press(root, "FooterTimer");
        Press(MainPanel(), "PauseTimer_" + focus.Id);
        MainPanel();
        Press(root, "FooterTimer");
        if (All<TimerDial>(Button(root, "FooterTimer")).Any() || Timers().First().Id != focus.Id)
            throw new Exception("Resuming the shortest timer did not restore the countdown footer");

        // A second writer can add, rename or delete timers while the panel is in use.
        Press(root, "FooterTimer");
        var other = new Store();
        var extra = (TimerItem)other.Execute("timer add", null, new() { ["seconds"] = "3600", ["title"] = "外部倒计时" });
        tick(); pump();
        list = MainPanel();
        var scroll = Scroll(list);
        scroll.ScrollToBottom(); pump();
        if (scroll.VerticalOffset < 35 || Bounds(Button(list, "EditTimer_" + alarm.Id), scroll).Bottom > scroll.ActualHeight + 1)
            throw new Exception("Fifth row cannot be reached inside the panel");
        Shot(main, "timer-list-scrolled");
        other.Execute("timer update", extra.Id, new() { ["title"] = "外部重命名" });
        tick(); pump();
        MainPanel();
        other.Execute("timer delete", extra.Id, new() { ["yes"] = "true" });
        tick(); pump();
        MainPanel();
        foreach (var item in Timers().Where(t => t.Id != original.Id)) Remove(item.Id);
        if (Timers().Single().Id != original.Id) throw new Exception("Deleting one timer affected another");
        Inspect(main, () => Click(Button(root, "NewTimer")), w =>
        {
            if (Name(w).Text.Length != 0 || Wheel(w).Value != 1500)
                throw new Exception("Footer plus should open a new timer");
        });
        MainPanel();
        Remove(original.Id);
        Inspect(main, () => Click(Button(root, "FooterTimer")), w =>
        {
            Choose(w, "闹钟"); pump();
            Choose(w, "15 分钟后");
            Name(w).Text = "科技部长";
            Choose(w, "添加闹钟");
        });
        tick(); pump();
        var single = Timers().Single();
        MockQuota(single.Id);
        Press(root, "FooterTimer");
        MainPanel();
        Shot(main, "timer-list-single");
        // A click outside collapses the panel without consuming the original action.
        var outside = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
            { RoutedEvent = Mouse.PreviewMouseDownEvent };
        Button(root, "PinWindow").RaiseEvent(outside);
        pump();
        Collapsed();
        if (outside.Handled) throw new Exception("Timer panel swallowed an outside click");
        Press(root, "FooterTimer");
        Remove(single.Id);
        if (Timers().Length != 0 || AutomationProperties.GetName(Button(root, "FooterTimer")) != "定时器")
            throw new Exception("Removing the last timer did not restore the idle clock");
    }
}

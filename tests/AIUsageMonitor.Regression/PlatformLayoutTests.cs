using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AIUsageMonitor.Core;
using AIUsageMonitor.UI;

namespace AIUsageMonitor.Regression;

internal static partial class Program
{
    static void TestPlatformLayout()
    {
        TestCharacterPlacement();
        TestCharacterLayers();
        TestAnnouncementPresentation();

        var vm = PlatformViewModel(4);
        var window = new MainWindow(vm, new AppSettings { ShowCharacters = true, Topmost = false }, _ => { })
        {
            Opacity = 0, ShowActivated = false, ShowInTaskbar = false, AllowClose = true,
        };
        try
        {
            window.Show();
            PumpDisplay();
            var root = FindNamed<Grid>(window, "Root");
            var field = FindNamed<Canvas>(window, "CharacterField");
            var items = FindNamed<ItemsControl>(window, "PlatformItems");
            var scroll = FindNamed<ScrollViewer>(window, "PlatformScroll");
            var area = WorkArea(window);
            var fourBounds = MainWindow.DockBounds(area, 4);

            Check("platform fixture has transparent root and four named character stages",
                window.AllowsTransparency && window.Background is SolidColorBrush brush && brush.Color == Colors.Transparent &&
                root.Background == null && field.Background == null &&
                new[] { window.Claude, window.Gpt, window.Gemini, window.Grok }.All(stage =>
                    stage.Width == 144 && stage.Height == 178 && stage.FigureHeight == 106 && stage.IsVisible),
                $"window={window.AllowsTransparency}, root={root.Background}, field={field.Background}");

            var fourSlots = items.Items.OfType<AccountUsageSlot>().ToList();
            var fourRects = PlatformRects(items, window);
            Check("four registered accounts render four non-empty platform blocks",
                fourSlots.Count == 4 && fourSlots.All(slot => !slot.IsEmpty) && fourRects.Count == 4,
                $"items={fourSlots.Count}, rects={fourRects.Count}, empty={fourSlots.Count(slot => slot.IsEmpty)}");
            var stages = new[] { window.Claude, window.Gpt, window.Gemini, window.Grok };
            window.AdvanceCharacters(.1);
            var extent = Math.Max(0, field.ActualWidth - 144);
            var initial = stages.Select(stage => new Point(Canvas.GetLeft(stage), Canvas.GetTop(stage))).ToArray();
            for (int i = 0; i < 250; i++) window.AdvanceCharacters(.1);
            Check("separated characters stand still over repeated ticks", stages.Select(stage => new Point(Canvas.GetLeft(stage), Canvas.GetTop(stage))).SequenceEqual(initial) &&
                stages.All(stage => !stage.IsWalking), "fixed positions");
            Check("four characters stay within the resized canvas",
                stages.All(stage => Canvas.GetLeft(stage) is var left && double.IsFinite(left) && left >= -0.5 && left <= extent + 0.5 &&
                    Canvas.GetTop(stage) >= -0.5 && Canvas.GetTop(stage) + stage.Height <= field.ActualHeight + 0.5),
                string.Join(",", stages.Select(stage => $"{stage.Character}:{Canvas.GetLeft(stage):0.#}")));
            Check("four-account platform blocks are contiguous and right anchored",
                window.Width == fourBounds.Width && Math.Abs(window.Left - fourBounds.Left) < 1 &&
                fourRects.All(rect => rect.Width is >= 145 and <= 147 && rect.Left >= -1 && rect.Right <= root.ActualWidth + 1) &&
                fourRects.Zip(fourRects.Skip(1)).All(pair => Math.Abs(pair.Second.Left - pair.First.Right) <= 2) &&
                Math.Abs(fourRects[^1].Right - BoundsIn(scroll, window).Right) <= 2,
                $"window={window.Left}/{window.Width}, bounds={fourBounds}, blocks={string.Join(";", fourRects)}");

            var before = new Rect(window.Left, window.Top, window.Width, window.Height);
            SetPlatformAccounts(vm, 6);
            PumpDisplay();
            var sixBounds = MainWindow.DockBounds(area, 6);
            var sixRects = PlatformRects(items, window);
            Check("adding registered accounts grows the stage to the left",
                items.Items.Count == 6 && window.Width == sixBounds.Width &&
                Math.Abs((window.Left + window.Width) - (sixBounds.Left + sixBounds.Width)) < 1 &&
                (sixBounds.Width > fourBounds.Width ? window.Left < before.Left : window.Left == before.Left),
                $"before={before.Left}/{before.Width}, after={window.Left}/{window.Width}, expected={sixBounds}");
            Check("added accounts replace the fixture without empty placeholders",
                items.Items.OfType<AccountUsageSlot>().Count() == 6 && items.Items.OfType<AccountUsageSlot>().All(slot => !slot.IsEmpty) &&
                sixRects.Count == 6,
                $"items={items.Items.Count}, rects={sixRects.Count}");

            int overflowCount = (int)Math.Ceiling(area.Width / MainWindow.PlatformWidth) + 2;
            SetPlatformAccounts(vm, overflowCount);
            PumpDisplay(250);
            var overflowBounds = MainWindow.DockBounds(area, overflowCount);
            Check("many registered accounts clamp to the screen and expose horizontal overflow",
                items.Items.Count == overflowCount && window.Width == overflowBounds.Width && scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto &&
                scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled && scroll.ScrollableWidth > 0 &&
                window.Height >= MainWindow.DefaultHeight,
                $"items={items.Items.Count}, window={window.Width}x{window.Height}, expected={overflowBounds}, scroll={scroll.ScrollableWidth}");
            RenderFixture(window, "platform-overflow");

            window.ApplyCharacters([]);
            PumpDisplay();
            Check("reduced character visibility does not resize the platform stage",
                !window.CharactersShown && window.Width == overflowBounds.Width && window.Height == overflowBounds.Height &&
                !window.Claude.IsVisible && !window.Grok.IsVisible,
                $"shown={window.CharactersShown}, size={window.Width}x{window.Height}, expected={overflowBounds.Width}x{overflowBounds.Height}");
            window.ApplyCharacters(AIUsageMonitor.Core.CharacterSelection.Legacy);
        }
        finally { window.Close(); }
    }

    static void TestActivityAvatars()
    {
        var now = DateTimeOffset.Now;
        var vm = PlatformViewModel(4);
        HostedRole[] roles = [new("3:w1", false), new("3:orch", true), new("4:w1", false), new("5:w1", false), new("5:w2", false)];
        void Update(string? account)
        {
            HostedAccount Row(string id) => new(id, "Codex", id, true, false, "authenticated", account == id ? 6 : 0,
                now, null, null, new HostedWindow(10, now.AddDays(1)), null, account == id ? roles : []);
            var card = Presenter.Hosted(PlatformCard("Codex", 4), [Row("gpt-2"), Row("gpt-3")], true);
            vm.Update(vm.Claude!, card, vm.Grok, "");
        }

        Update("gpt-2");
        var window = new MainWindow(vm, new AppSettings { ShowCharacters = true }, hostedActivity: true)
            { Opacity = 0, ShowActivated = false, ShowInTaskbar = false, AllowClose = true };
        try
        {
            window.Show();
            PumpDisplay(2300);
            var layer = FindNamed<ActivityCharacters>(window, "ActivityLayer");
            Image[] Images() => layer.Children.OfType<Image>().OrderBy(Canvas.GetLeft).ToArray();
            var before = Images();
            Check("hosted monitor replaces the roaming characters with five non-overlapping avatars", before.Length == 5 &&
                window.Stages.All(stage => !stage.IsVisible) && before.Zip(before.Skip(1)).All(pair => Canvas.GetLeft(pair.First) + pair.First.Width <= Canvas.GetLeft(pair.Second) + .1), $"avatars={before.Length}");
            Check("master is the leftmost avatar and extra workers are counted", ReferenceEquals(before.FirstOrDefault(), layer.Anchor("orch")) &&
                layer.Children.OfType<TextBlock>().SingleOrDefault()?.Text == "+1", "master and overflow");
            var master = before.First();
            var oldLeft = Canvas.GetLeft(master);
            Update("gpt-3");
            PumpDisplay(1600);
            Check("account transfers retain the same avatar and land it on the next card", ReferenceEquals(master, layer.Anchor("orch")) &&
                Math.Abs(Canvas.GetLeft(master) - oldLeft - MainWindow.PlatformWidth) < 2, $"shift={Canvas.GetLeft(master) - oldLeft:F1}");
            RenderFixture(window, "activity-avatars");
            Update(null);
            PumpDisplay(2400);
            Check("inactive avatars leave the screen", Images().Length == 0, $"avatars={Images().Length}");
            window.ApplyCharacters([]);
            Update("gpt-2");
            PumpDisplay();
            Check("the global Off setting suppresses activity avatars", Images().Length == 0 && !layer.IsVisible, "hidden");
        }
        finally { window.Close(); }
    }

    static void TestAnnouncementPresentation()
    {
        var stage = new CharacterStage { Character = "claude" };
        stage.Measure(new Size(144, 178));
        stage.Arrange(new Rect(0, 0, 144, 178));
        var frame = PrivateMethod<CharacterStage>("Frame");
        var shown = PrivateField<CharacterStage>("_bubbleShown");
        var content = PrivateField<CharacterStage>("_bubbleContent");

        stage.SetMood(Mood.Idle, ["일상 대사"]);
        stage.ShowAnnouncement("리셋 완료");
        stage.SetMood(Mood.Working, ["작업 중"]);
        bool held = true;
        for (int i = 0; i < 75; i++)
        {
            frame.Invoke(stage, null);
            held &= (bool)shown.GetValue(stage)! && (string)content.GetValue(stage)! == "리셋 완료";
        }

        bool expired = false;
        for (int i = 0; i < 60; i++)
        {
            frame.Invoke(stage, null);
            if (!(bool)shown.GetValue(stage)! || (string)content.GetValue(stage)! != "리셋 완료")
            {
                expired = true;
                break;
            }
        }

        bool normalSeen = false, announcementReplayed = false;
        for (int i = 0; i < 600; i++)
        {
            frame.Invoke(stage, null);
            bool isShown = (bool)shown.GetValue(stage)!;
            string text = (string)content.GetValue(stage)!;
            if (isShown && text == "작업 중") normalSeen = true;
            if (normalSeen && isShown && text == "리셋 완료") announcementReplayed = true;
        }
        Check("announcement survives mood updates, expires once, and yields to normal dialogue",
            held && expired && normalSeen && !announcementReplayed,
            $"held={held}, expired={expired}, normal={normalSeen}, replayed={announcementReplayed}");
    }

    static void TestCharacterPlacement()
    {
        var body = new Rect(32, 112, 66, 66);
        var limits = new Rect(0, 2, 220, 0);
        var destination = new Point(80, 2);
        Rect obstacle = CharacterPlacement.At(body, destination);
        var stationary = new Point(8, 2);
        Check("a character with space stays in place", CharacterPlacement.Separate(stationary, body, limits, [obstacle]) == stationary, "stationary");
        var separated = CharacterPlacement.Separate(destination, body, limits, [obstacle]);
        Check("an overlap triggers only the nearest move needed to clear it", (separated - destination).Length == 66, separated.ToString());
        var outside = CharacterPlacement.Clamp(new Point(-30, -500), limits);
        Check("a manual move is kept inside the field", outside == limits.TopLeft, outside.ToString());
        Check("manual drag moves only horizontally and is bounded by the edge",
            CharacterPlacement.Drag(destination, new Vector(0, -500), limits) == destination &&
            CharacterPlacement.Drag(destination, new Vector(37, -50), limits) == new Point(destination.X + 37, destination.Y) &&
            CharacterPlacement.Drag(destination, new Vector(500, 50), limits) == limits.BottomRight, "horizontal drag");
        var narrow = new Rect(0, 2, 20, 0);
        var sameFloor = CharacterPlacement.Separate(new Point(10, 2), body, narrow, [CharacterPlacement.At(body, narrow.BottomLeft)]);
        Check("even in a narrow field collisions never send characters above the floor", sameFloor.Y == narrow.Bottom, sameFloor.ToString());
    }

    static MainViewModel PlatformViewModel(int count)
    {
        var slots = Enumerable.Range(0, count).Select(i => PlatformSlot((i % 3) switch
        {
            0 => "Claude",
            1 => "Codex",
            _ => "Grok",
        }, i)).ToList();
        ProviderCard Card(string provider) => new()
        {
            Name = provider,
            Accent = provider switch { "Claude" => Palette.Claude, "Codex" => Palette.Codex, _ => Palette.Grok },
            Account = provider + " main",
            AppStatus = "fixture",
            AppStatusBrush = Palette.Muted,
            Footnote = "fixture",
            SessionsHeader = "fixture",
            Status = new StatusChip(StatusKind.None, DateTimeOffset.Now, TimeSpan.FromMinutes(5), false),
            Usage = [],
            AccountSlots = slots.Where(slot => slot.Provider == provider).ToList(),
        };
        var vm = new MainViewModel();
        vm.Update(Card("Claude"), Card("Codex"), Card("Grok"), "");
        return vm;
    }

    static AccountUsageSlot PlatformSlot(string provider, int index)
    {
        var now = DateTimeOffset.Now;
        var usage = Presenter.DisplayUsage([new UsageWindow("seven_day", "주간 한도", 25, now.AddDays(2))], now).First();
        return new AccountUsageSlot
        {
            Role = index < 4 ? "메인" : $"서브{index - 3}",
            Id = $"platform-{provider}-{index}",
            Provider = provider,
            Account = $"{provider.ToUpperInvariant()}_{index}",
            Plan = "fixture",
            Usage = usage,
            Status = "fixture",
        };
    }

    static void SetPlatformAccounts(MainViewModel vm, int count) =>
        vm.Update(PlatformCard("Claude", count), PlatformCard("Codex", count), PlatformCard("Grok", count), "");

    static ProviderCard PlatformCard(string provider, int count)
    {
        var slots = Enumerable.Range(0, count)
            .Select(i => PlatformSlot((i % 3) switch { 0 => "Claude", 1 => "Codex", _ => "Grok" }, i))
            .Where(slot => slot.Provider == provider).ToList();
        return new ProviderCard
        {
            Name = provider,
            Accent = provider switch { "Claude" => Palette.Claude, "Codex" => Palette.Codex, _ => Palette.Grok },
            Account = provider + " main", AppStatus = "fixture", AppStatusBrush = Palette.Muted,
            Footnote = "fixture", SessionsHeader = "fixture", Status = new StatusChip(StatusKind.None, DateTimeOffset.Now, TimeSpan.FromMinutes(5), false),
            Usage = [], AccountSlots = slots,
        };
    }

    static List<Rect> PlatformRects(ItemsControl items, Visual ancestor) => Enumerable.Range(0, items.Items.Count)
        .Select(i => items.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement)
        .Where(container => container != null)
        .Select(container => BoundsIn(container!, ancestor)).ToList();

    static Rect WorkArea(MainWindow window) => (Rect)typeof(MainWindow).GetMethod("CurrentWorkArea",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, null)!;
}

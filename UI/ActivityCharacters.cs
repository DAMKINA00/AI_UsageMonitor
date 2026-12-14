using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AIUsageMonitor.UI;

/// <summary>Live, account-aligned avatars over the usage cards.</summary>
public sealed class ActivityCharacters : Canvas
{
    internal const int Slots = 5;
    const double AvatarWidth = 25, AvatarHeight = 33, SlotWidth = 26, LeftPad = 3;
    const double JumpHeight = 15, JumpSeconds = .33, DropSeconds = .29;
    readonly Dictionary<string, Sprite> _sprites = new(StringComparer.Ordinal);
    readonly List<TextBlock> _overflow = [];
    readonly DispatcherTimer _clock;

    internal record Card(AccountUsageSlot Slot, Point Origin);
    readonly record struct Target(string Account, string Character, Point Feet);
    readonly record struct Leg(Point From, Point To, double Seconds, bool Jump);

    sealed class Sprite(Image image, Target target, Point feet)
    {
        public Image Image { get; } = image;
        public Target Target = target;
        public Point Feet = feet;
        public double StartsAt;
        public Leg[] Route = [];
        public bool Leaving;
    }

    public bool AskEnabled { get; set; }
    public event Action<string, FrameworkElement>? AvatarClicked;

    public ActivityCharacters()
    {
        _clock = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(17) };
        _clock.Tick += (_, _) => Animate(Now);
    }

    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Clear()
    {
        _clock.Stop();
        _sprites.Clear();
        _overflow.Clear();
        Children.Clear();
    }

    public FrameworkElement? Anchor(string character) => _sprites.Values
        .FirstOrDefault(s => !s.Leaving && s.Target.Character == character && new Rect(RenderSize).Contains(s.Feet))?.Image;

    internal void Update(IReadOnlyList<Card> cards)
    {
        double now = Now;
        var targets = new Dictionary<string, Target>(StringComparer.Ordinal);
        foreach (var badge in _overflow) Children.Remove(badge);
        _overflow.Clear();
        foreach (var (slot, origin) in cards)
        {
            var roles = slot.RunningRoles.OrderByDescending(role => role.Master).Take(Slots).ToArray();
            for (int i = 0; i < roles.Length; i++)
            {
                var role = roles[i];
                string character = role.Master ? "orch" : slot.Provider switch
                {
                    "Codex" => "gpt", "Antigravity" or "Gemini" => "gemini", "Grok" => "grok", _ => "claude",
                };
                targets.TryAdd(role.Id, new Target(slot.Id, character, new Point(origin.X + LeftPad + (i + .5) * SlotWidth, origin.Y - 1)));
            }
            if (slot.RunningWorkers > roles.Length) AddOverflow(origin, slot.RunningWorkers - roles.Length);
        }

        Animate(now);
        double floor = Math.Min(ActualHeight, MainWindow.HostedHeight) - 2;
        foreach (var (id, sprite) in _sprites)
        {
            if (targets.ContainsKey(id) || sprite.Leaving) continue;
            var offscreen = new Point(Math.Max(ActualWidth + AvatarWidth, sprite.Feet.X), floor);
            var below = new Point(sprite.Feet.X + 10, floor);
            Route(sprite, true, now, (below, DropSeconds, true), (offscreen, WalkSeconds(below, offscreen), false));
        }

        int arriving = 0;
        foreach (var (id, target) in targets)
        {
            if (_sprites.TryGetValue(id, out var sprite))
            {
                if (!sprite.Leaving && sprite.Target == target) continue;
                bool sameCard = !sprite.Leaving && sprite.Target.Account == target.Account;
                sprite.Target = target;
                if (sameCard && sprite.Route.Length == 0)
                {
                    sprite.Feet = target.Feet;
                    Paint(sprite, -1, false);
                    continue;
                }
                var step = new Point(sprite.Feet.X + Math.Sign(target.Feet.X - sprite.Feet.X) * 10, floor);
                Travel(sprite, step, now);
                continue;
            }
            var image = new Image { SnapsToDevicePixels = true, Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var created = new Sprite(image, target, new Point(ActualWidth + AvatarWidth + arriving * SlotWidth, floor));
            image.MouseLeftButtonUp += (_, e) =>
            {
                if (!AskEnabled || created.Leaving) return;
                AvatarClicked?.Invoke(created.Target.Character, image);
                e.Handled = true;
            };
            _sprites.Add(id, created);
            Children.Add(image);
            Travel(created, created.Feet, now + Math.Min(arriving++, Slots - 1) * .055);
        }
        Animate(now);
        if (_sprites.Values.Any(s => s.Route.Length > 0)) _clock.Start();
    }

    void AddOverflow(Point origin, int count)
    {
        var badge = new TextBlock { Text = $"+{count}", FontSize = 8, Foreground = Palette.Muted, IsHitTestVisible = false };
        SetLeft(badge, origin.X + LeftPad + Slots * SlotWidth);
        SetTop(badge, origin.Y - 14);
        _overflow.Add(badge);
        Children.Add(badge);
    }

    void Travel(Sprite sprite, Point floorStart, double now)
    {
        var feet = sprite.Target.Feet;
        var approach = new Point(feet.X + Math.Sign(floorStart.X - feet.X) * 10, floorStart.Y);
        Route(sprite, false, now, (floorStart, DropSeconds, true),
            (approach, WalkSeconds(floorStart, approach), false), (feet, JumpSeconds, true));
    }

    static double WalkSeconds(Point a, Point b) => Math.Clamp(Math.Abs(a.X - b.X) / 620, .09, 1.9);

    static void Route(Sprite sprite, bool leaving, double now, params (Point To, double Seconds, bool Jump)[] waypoints)
    {
        sprite.StartsAt = now;
        sprite.Leaving = leaving;
        var from = sprite.Feet;
        var legs = new List<Leg>();
        foreach (var (to, seconds, jump) in waypoints)
        {
            if ((to - from).Length < 1) continue;
            legs.Add(new Leg(from, to, seconds, jump));
            from = to;
        }
        sprite.Route = legs.ToArray();
    }

    void Animate(double now)
    {
        bool active = false;
        foreach (var (id, sprite) in _sprites.ToArray())
        {
            double elapsed = Math.Max(0, now - sprite.StartsAt);
            bool moving = false;
            if (SystemParameters.ClientAreaAnimation)
                foreach (var leg in sprite.Route)
                {
                    if (elapsed >= leg.Seconds) { elapsed -= leg.Seconds; continue; }
                    double progress = elapsed / leg.Seconds;
                    double eased = progress * progress * (3 - 2 * progress);
                    sprite.Feet = leg.From + (leg.To - leg.From) * (leg.Jump ? eased : progress);
                    if (leg.Jump) sprite.Feet.Y -= Math.Sin(progress * Math.PI) * JumpHeight;
                    int frame = leg.Jump ? 10 + Math.Min(9, (int)(progress * 10)) : (int)(elapsed * 23) % 10;
                    Paint(sprite, frame, leg.To.X > leg.From.X);
                    moving = true;
                    active = true;
                    break;
                }
            if (moving) continue;
            if (sprite.Leaving)
            {
                Children.Remove(sprite.Image);
                _sprites.Remove(id);
                continue;
            }
            sprite.Feet = sprite.Target.Feet;
            sprite.Route = [];
            Paint(sprite, -1, false);
        }
        if (!active) _clock.Stop();
    }

    static void Paint(Sprite sprite, int frame, bool facingRight)
    {
        var image = sprite.Image;
        var (source, naturalSize) = ActivitySprites.Get(sprite.Target.Character, frame);
        if (!ReferenceEquals(source, image.Source)) image.Source = source;
        double scale = Math.Min(AvatarWidth / naturalSize.Width, AvatarHeight / naturalSize.Height);
        image.Width = source.PixelWidth * scale;
        image.Height = source.PixelHeight * scale;
        if (image.RenderTransform is not ScaleTransform transform)
        {
            transform = new ScaleTransform(1, 1);
            image.RenderTransformOrigin = new Point(.5, .5);
            image.RenderTransform = transform;
        }
        transform.ScaleX = facingRight ? -1 : 1;
        SetLeft(image, sprite.Feet.X - image.Width / 2);
        SetTop(image, sprite.Feet.Y - image.Height);
        image.IsHitTestVisible = frame < 0;
        image.Cursor = frame < 0 ? Cursors.Hand : null;
    }
}

static class ActivitySprites
{
    const int Columns = 5, Rows = 4;
    sealed record Set(BitmapSource Idle, BitmapSource[] Motion, Size MotionSize);
    static readonly Dictionary<string, Set> Frames = new(StringComparer.Ordinal);

    public static (BitmapSource Image, Size NaturalSize) Get(string character, int frame)
    {
        if (!Frames.TryGetValue(character, out var frames)) Frames.Add(character, frames = Load(character));
        return frame >= 0 && frames.Motion.Length > 0 ? (frames.Motion[frame], frames.MotionSize)
            : (frames.Idle, new Size(frames.Idle.PixelWidth, frames.Idle.PixelHeight));
    }

    static Set Load(string character)
    {
        var idle = Crop(new BitmapImage(CharacterTheme.StandingUri(character)));
        if (CharacterTheme.ActivityUri(character) is not { } atlasUri || Application.GetResourceStream(atlasUri) is not { } asset) return new(idle, [], Size.Empty);
        using var stream = asset.Stream;
        var atlas = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frames = new BitmapSource[Columns * Rows];
        for (int i = 0; i < Columns * Rows; i++)
        {
            int x = i % Columns * atlas.PixelWidth / Columns, right = (i % Columns + 1) * atlas.PixelWidth / Columns;
            int y = i / Columns * atlas.PixelHeight / Rows, bottom = (i / Columns + 1) * atlas.PixelHeight / Rows;
            frames[i] = Crop(new CroppedBitmap(atlas, new Int32Rect(x, y, right - x, bottom - y)));
        }
        return new(idle, frames, new Size(frames.Max(frame => frame.PixelWidth), frames.Max(frame => frame.PixelHeight)));
    }

    static BitmapSource Crop(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        int left = bgra.PixelWidth, top = bgra.PixelHeight, right = -1, bottom = -1;
        for (int y = 0; y < bgra.PixelHeight; y++) for (int x = 0; x < bgra.PixelWidth; x++)
            if (pixels[y * stride + x * 4 + 3] > 32)
            {
                left = Math.Min(left, x); top = Math.Min(top, y);
                right = Math.Max(right, x); bottom = Math.Max(bottom, y);
            }
        if (right < left || bottom < top) return source;
        var result = new CroppedBitmap(source, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        result.Freeze();
        return result;
    }
}

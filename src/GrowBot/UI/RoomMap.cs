using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>What the map shows of the bot. The main window and the overlay draw the same one.</summary>
internal sealed class RoomState
{
    public Profile? Profile;
    public readonly HashSet<int> Harvesting = [];
    public bool SafeBusy;
    public int At = Game.Board;
    public (int From, int To)? Leg;
    public double Progress;

    public bool Moving => Leg is not null || SafeBusy || Harvesting.Count > 0;

    public void Reset(Profile p)
    {
        (Profile, SafeBusy, At, Leg, Progress) = (p, false, Game.Board, null, 0);
        Harvesting.Clear();
    }
}

/// <summary>The grow room from above, with a timer on every table and you in it.</summary>
internal sealed class RoomMap : Control
{
    const double AisleX = 836;
    static readonly IBrush TagBack = new SolidColorBrush(Color.Parse("#e6111518")), Here = new SolidColorBrush(Color.Parse("#7fb4ff")),
        PathBlue = new SolidColorBrush(Color.Parse("#9cc4ff")), You = new SolidColorBrush(Color.Parse("#468cff")), Shade = new SolidColorBrush(Color.Parse("#b0000000"));
    static readonly IBrush Glow = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.Parse("#965aa0ff"), 0), new GradientStop(Color.Parse("#785aa0ff"), 0.6), new GradientStop(Color.Parse("#005aa0ff"), 1) },
    };
    static readonly Typeface Regular = new("fonts:Inter#Inter"), Bold = new("fonts:Inter#Inter", weight: FontWeight.SemiBold);

    static readonly Cursor Hand = new(StandardCursorType.Hand);

    readonly RoomState _state;
    readonly bool _compact;
    Bitmap? _picture;
    string _pictureKey = "", _wantedKey = "";
    bool _painting, _frameAsked;
    double _k, _ox, _oy;

    /// <summary>Double-click on a table, the safe or the board.</summary>
    public event Action<int>? Opened;

    public RoomMap(RoomState state, bool compact = false)
    {
        (_state, _compact, ClipToBounds) = (state, compact, true);
        DoubleTapped += (_, e) =>
        {
            if (StopAt(e.GetPosition(this)) is { } s) Opened?.Invoke(s);
        };
        PointerMoved += (_, e) => Cursor = StopAt(e.GetPosition(this)) is null ? Cursor.Default : Hand;
    }

    /// <summary>The picture is up to date with the profile (it's painted in the background).</summary>
    internal bool Settled => _picture is not null && _pictureKey == _wantedKey && !_painting;

    Point Q(double x, double y) => new(_ox + x * _k, _oy + y * _k);
    Rect Q(Rect r) => new(Q(r.X, r.Y), Q(r.Right, r.Bottom));

    int? StopAt(Point p)
    {
        if (_k == 0) return null;
        for (var i = 0; i < RoomArt.Tables.Length; i++)
            if (Q(RoomArt.Tables[i]).Contains(p)) return i;
        return Q(RoomArt.Safe).Contains(p) ? Game.Safe : Q(RoomArt.Board).Contains(p) ? Game.Board : null;
    }

    static Point Stand(int stop) => stop switch
    {
        Game.Board => new(831, 222),
        Game.Safe => new(465, 246),
        _ => new(stop % 2 == 0 ? RoomArt.Tables[stop].Right + 52 : RoomArt.Tables[stop].X - 52, RoomArt.Tables[stop].Center.Y),
    };

    // -- the picture ---------------------------------------------------------------

    void WantPicture(Profile p, double now, int width)
    {
        var looks = p.Tables.Select(t => RoomArt.Look(t, now)).ToArray();
        _wantedKey = $"{width}:{string.Join(";", looks)}";
        if (_painting || _wantedKey == _pictureKey) return;
        _painting = true;
        var key = _wantedKey;
        Task.Run(() => RoomArt.Paint(looks, width)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _painting = false;
            if (t.IsFaulted) Log.Error("room picture", t.Exception!);
            else _picture = t.Result; // the old one stays up until now, so the room never blinks
            _pictureKey = key;
            InvalidateVisual();
        }));
    }

    // -- drawing -------------------------------------------------------------------

    static FormattedText T(string text, double size, IBrush color, bool bold = true) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Bold : Regular, size, color);

    static void Centre(DrawingContext g, FormattedText t, Point at) => g.DrawText(t, new Point(at.X - t.Width / 2, at.Y - t.Height / 2));

    public override void Render(DrawingContext g)
    {
        if (_state.Profile is not { } p || Bounds.Width < 100 || Bounds.Height < 60) return;
        g.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // so clicks land everywhere
        var view = RoomArt.View;
        double pad = _compact ? 0 : 6;
        _k = Math.Min((Bounds.Width - 2 * pad) / view.Width, (Bounds.Height - 2 * pad) / view.Height);
        _ox = (Bounds.Width - view.Width * _k) / 2 - view.X * _k;
        _oy = (Bounds.Height - view.Height * _k) / 2 - view.Y * _k;

        var now = Clock.Now;
        WantPicture(p, now, Math.Max(1, (int)Math.Round(view.Width * _k * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1))));
        if (_picture is not null) g.DrawImage(_picture, Q(new Rect(view.X, view.Y, view.Width, view.Height)));

        var pulse = (Math.Sin(Clock.Mono * 5) + 1) / 2;
        for (var i = 0; i < RoomArt.Tables.Length; i++) DrawTable(g, p, i, now, pulse);
        DrawSafe(g, pulse);
        if (_state.At == Game.Board && _state.Leg is null) Frame(g, RoomArt.Board, Here, 2);
        DrawYou(g);
        if (_state.Moving) NextFrame();
    }

    /// <summary>While something moves, draws again with every screen refresh.</summary>
    void NextFrame()
    {
        if (_frameAsked || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameAsked = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameAsked = false;
            InvalidateVisual();
        });
    }

    void Frame(DrawingContext g, Rect spot, IBrush color, double width) => g.DrawRectangle(null, new Pen(color, width), Q(spot).Inflate(4), 6, 6);

    void DrawTable(DrawingContext g, Profile p, int i, double now, double pulse)
    {
        var t = p.Tables[i];
        var r = Q(RoomArt.Tables[i]);
        if (!t.Active)
        {
            if (_compact) return;
            var name = T($"T{i + 1}", 11, C.Muted);
            var why = T(t.Owned ? "Empty" : "Not owned", 11, C.Muted, bold: false);
            var w = name.Width + why.Width + 22;
            var tag = new Rect(r.Center.X - w / 2, r.Center.Y + 4 * _k - 10, w, 20);
            g.DrawRectangle(TagBack, new Pen(C.Line), tag, 5, 5);
            g.DrawText(name, new Point(tag.X + 8, tag.Center.Y - name.Height / 2));
            g.DrawText(why, new Point(tag.X + 14 + name.Width, tag.Center.Y - why.Height / 2));
            return;
        }
        var busy = _state.Harvesting.Contains(i);
        var ready = t.IsReady(now);
        if (busy) Frame(g, RoomArt.Tables[i], C.Leaf, 2 + pulse * 2);
        else if (_state.At == i && _state.Leg is null) Frame(g, RoomArt.Tables[i], Here, 2);

        var (text, color) = busy ? ("Harvesting", C.Leaf) : ready ? ("Ready", C.Leaf) : (Fmt.Duration(t.SecondsLeft(now), true), C.Text);
        var at = new Point(r.Center.X, r.Bottom + 16 * _k);
        var edge = new Pen(ready || busy ? C.Leaf : C.Line);
        if (_compact)
        {
            var small = T(text, 12, color);
            g.DrawRectangle(TagBack, edge, new Rect(at.X - small.Width / 2 - 8, at.Y - 9, small.Width + 16, 18), 7, 7);
            Centre(g, small, at);
            return;
        }
        var big = T(text, 14, color);
        var half = text.Length > 7 ? 66 : 56;
        var box = new Rect(at.X - half, at.Y - 12, 2 * half, 24);
        g.DrawRectangle(TagBack, edge, box, 6, 6);
        var label = T($"T{i + 1}", 11, C.Muted);
        g.DrawText(label, new Point(box.X + 9, at.Y - label.Height / 2));
        Centre(g, big, new Point(at.X + 10, at.Y - (ready || busy ? 0 : 1)));
        var full = t.GrowMinutes(p.GrowMin) * 60;
        if (ready || busy || full <= 0) return;
        var line = (box.Width - 16) * Math.Clamp(1 - t.SecondsLeft(now) / full, 0, 1);
        g.DrawRectangle(C.Leaf, null, new Rect(box.X + 8, box.Bottom - 4, line, 2), 1, 1);
    }

    void DrawSafe(DrawingContext g, double pulse)
    {
        if (_state.SafeBusy) Frame(g, RoomArt.Safe, C.Leaf, 2 + pulse * 2);
        else if (_state.At == Game.Safe && _state.Leg is null) Frame(g, RoomArt.Safe, Here, 2);
        if (!_state.SafeBusy) return;
        var r = Q(RoomArt.Safe);
        var text = T("Moving bags in", _compact ? 10 : 12, C.Leaf);
        var at = new Point(r.Center.X, r.Bottom + 12);
        g.DrawRectangle(TagBack, null, new Rect(at.X - text.Width / 2 - 6, at.Y - 9, text.Width + 12, 18), 5, 5);
        Centre(g, text, at);
    }

    void DrawYou(DrawingContext g)
    {
        var at = Stand(_state.At);
        if (_state.Leg is { } leg)
        {
            Point a = Stand(leg.From), b = Stand(leg.To);
            Point[] path = [a, new(AisleX, a.Y), new(AisleX, b.Y), b];
            var goal = _state.Progress * path.Zip(path.Skip(1), Point.Distance).Sum();
            var next = 1;
            while (next < path.Length - 1 && goal > Point.Distance(path[next - 1], path[next])) goal -= Point.Distance(path[next - 1], path[next++]);
            var length = Point.Distance(path[next - 1], path[next]);
            at = length > 0 ? path[next - 1] + (path[next] - path[next - 1]) * Math.Min(1, goal / length) : path[next];

            var dashes = new Pen(PathBlue, 2, new DashStyle([3, 3], 0));
            var from = at;
            foreach (var to in path.Skip(next))
            {
                g.DrawLine(dashes, Q(from.X, from.Y), Q(to.X, to.Y));
                from = to;
            }
            g.DrawEllipse(null, new Pen(PathBlue, 2), Q(b.X, b.Y), 5, 5);
        }
        var you = Q(at.X, at.Y);
        var size = Math.Max(11, 30 * _k);
        g.DrawEllipse(Glow, null, you, size, size);
        g.DrawEllipse(You, new Pen(C.Text, Math.Max(1.5, size * 0.09)), you, size * 0.4, size * 0.4);
        var name = new Point(you.X, you.Y + size + 5);
        Centre(g, T("You", 12, Shade), name + new Point(1, 1));
        Centre(g, T("You", 12, C.Text), name);
    }
}

using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>La scheda e le immagini TMDB di un titolo, chieste una volta sola; quelle di un titolo di Jellyfin arrivano già da lì.</summary>
internal static class TitleArt
{
    private static readonly Dictionary<string, Task<Tmdb.Card?>> Cards = [];
    private static readonly Dictionary<string, Task<Tmdb.Art>> Arts = [];
    private static string? _key;

    private static bool Ready()
    {
        var k = MainViewModel.TmdbKeyNow;
        if (k != _key) { _key = k; Cards.Clear(); Arts.Clear(); }
        return !string.IsNullOrEmpty(k);
    }

    public static Task<Tmdb.Card?> CardOf(Title t)
    {
        if (t.Card != null) return Task.FromResult<Tmdb.Card?>(t.Card);
        if (t.Item.OnJellyfin) return Task.FromResult(Jellyfin.CardOf(t.Key));
        if (!Ready()) return Task.FromResult<Tmdb.Card?>(null);
        var k = $"{t.Kind}|{t.Name}|{t.Year}";
        return Cards.TryGetValue(k, out var c) ? c : Cards[k] = Tmdb.Lookup(_key!, t.Kind, t.Name, t.Year);
    }

    public static Task<Tmdb.Art> ArtOf(Tmdb.Card? c)
    {
        if (c?.Art is { } own) return Task.FromResult(own);
        if (c == null || !Ready()) return Task.FromResult(new Tmdb.Art(null, null));
        var k = $"{c.Kind}{c.Id}";
        return Arts.TryGetValue(k, out var a) ? a : Arts[k] = Tmdb.Images(_key!, c);
    }
}

/// <summary>Riquadro che chiede le immagini solo quando sta per vedersi.</summary>
internal abstract class CardBase : Grid
{
    private bool _loaded;

    protected CardBase(double w, double h, double radius)
    {
        (Width, Height) = (w, h);
        Clip = Nx.Rounded(w, h, radius);
        Background = Nx.Surface;
        Cursor = Cursors.Hand;
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Left;
    }

    public void Load()
    {
        if (_loaded) return;
        _loaded = true;
        Fill();
    }

    protected abstract void Fill();

    public Action? Click { get; set; }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TapPeer(this, () => Click?.Invoke());
}

/// <summary>La figura di un titolo: la scena col titolo scritto sopra, se no la scena, se no la locandina sulla sua sfocatura.</summary>
internal class TitlePicture : CardBase
{
    protected readonly Title Title;
    public Tmdb.Card? Card { get; private set; }

    public TitlePicture(Title t, double w, double radius) : base(w, Math.Round(w * .5625), radius)
    {
        Title = t;
        Card = t.Card;
    }

    protected override async void Fill()
    {
        try
        {
            Card = await TitleArt.CardOf(Title);
            var art = await TitleArt.ArtOf(Card);
            var scene = Tmdb.Img(art.Card ?? Card?.Backdrop, "w500");
            if (scene != null) Children.Insert(0, Nx.Pic(scene, Width));
            else
            {
                var poster = Title.Poster ?? Tmdb.Img(Card?.Poster);
                Children.Insert(0, Nx.Blurred(poster));
                Children.Insert(1, Nx.Pic(poster, Height * .67, Stretch.Uniform));
            }
            if (art.Card != null) return;
            var name = Nx.T(Card?.Title is { Length: > 0 } s ? s : Title.Name, 17, FontWeights.ExtraBold, line: 19, clamp: 3);
            Children.Insert(scene != null ? 1 : 2, new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(12, 34, 12, 12), Child = name,
                Background = Nx.Linear(180, Width, 80, ("#00000000", 0), ("#D9000000", 1)),
            });
        }
        catch (Exception ex) { Log.Write("Copertina non composta", ex); }
    }
}

internal sealed class TitleCard : TitlePicture
{
    /// <param name="play">Parte subito invece di aprire la scheda ("Continua a guardare").</param>
    /// <param name="onRemove">Toglie il titolo dalla riga.</param>
    public TitleCard(BrowseView v, Title t, double w, bool play = false, string? badge = null, bool top = false, Action? onRemove = null, bool still = false) : base(t, w, still ? 0 : 12)
    {
        if (top)
            Children.Add(new Border
            {
                Background = Nx.Accent, CornerRadius = new CornerRadius(0, 0, 4, 0), Padding = new Thickness(4, 3, 4, 3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = Nx.Column(Center(Nx.T("TOP", 8, FontWeights.Black, Nx.OnAccent, 9)), Center(Nx.T("10", 12, FontWeights.Black, Nx.OnAccent, 11))),
            });
        var p = t.Progress;
        if (badge != null && p <= 0) Children.Add(Ribbon(badge));
        if (p is > 0 and < 1) Children.Add(Nx.Line(p));
        if (still) { IsHitTestVisible = false; return; }
        v.Bind(this, t.Name, () => { if (play) v.Play(t); else v.Open(t.Item, this); }, () => v.TitlePreview(t, Card, onRemove), onRemove);
    }

    private static TextBlock Center(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; return t; }

    public static Border Ribbon(string text) => new()
    {
        Background = Nx.Accent, CornerRadius = new CornerRadius(3, 3, 0, 0), Padding = new Thickness(7, 2, 7, 2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Child = Nx.T(text, 11, FontWeights.Bold, Nx.OnAccent, 14),
    };
}

/// <summary>Una collezione: la sua scena, il nome e quanti titoli ha; si apre come una categoria.</summary>
internal sealed class SagaCard : CardBase
{
    private readonly Saga _s;
    private readonly bool _found;

    /// <param name="found">Tra i risultati della ricerca, dove va distinta da un film.</param>
    public SagaCard(BrowseView v, Saga s, double w, string open, bool found = false) : base(w, Math.Round(w * .5625), 12)
    {
        (_s, _found) = (s, found);
        v.Bind(this, $"Collezione {s.Row.Title}, {s.Count} titoli", () => v.Vm.OpenSaga(open), null, null);
    }

    protected override void Fill()
    {
        Children.Add(Nx.Pic(_s.Backdrop("w500"), Width));
        Children.Add(new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(12, 34, 12, 10), Background = Nx.Linear(180, Width, 90, ("#00000000", 0), ("#D9000000", 1)),
            Child = Nx.Column(Nx.T(_s.Row.Title, 17, FontWeights.ExtraBold, line: 19, clamp: 2), Nx.T(_found ? _s.Size : $"{_s.Count} titoli", 12, FontWeights.Medium, Nx.Text2, margin: new Thickness(0, 3, 0, 0))),
        });
        if (_found) Light(this, 12);
    }

    /// <summary>Bordo acceso ed etichetta: tra i risultati della ricerca una collezione non si confonde con un film.</summary>
    internal static void Light(Panel card, double radius)
    {
        foreach (var (size, opacity) in new[] { (8d, .3), (3d, 1d) })
            card.Children.Add(new Border { BorderBrush = Nx.Accent, BorderThickness = new Thickness(size), CornerRadius = new CornerRadius(radius), Opacity = opacity, IsHitTestVisible = false });
        card.Children.Add(new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Nx.Accent, CornerRadius = new CornerRadius(radius, 0, 6, 0), Padding = new Thickness(9, 4, 8, 4), IsHitTestVisible = false,
            Child = Nx.T("COLLEZIONE", 10, FontWeights.Black, Nx.OnAccent),
        });
    }
}

/// <summary>Top 10: il numero grande a contorno con la locandina accanto.</summary>
internal sealed class RankCard : CardBase
{
    private readonly Title _t;

    public RankCard(BrowseView v, Title t, int n, double w) : base(w, Math.Round(w * 5 / 7), 0)
    {
        _t = t;
        Background = Brushes.Transparent;
        Clip = null;
        var k = Math.Min(w * .62 / 100, Height / 114);
        var text = new FormattedText(n.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Nx.Display, FontStyles.Normal, FontWeights.Black, FontStretches.Normal), 148 * k, Brushes.Black, 1);
        var g = text.BuildGeometry(new Point());
        var b = g.Bounds;
        // Il 10 si stringe per stare nello stesso posto.
        var sx = Math.Min(1, (n == 10 ? 112 : 96) * k / b.Width);
        g.Transform = new MatrixTransform(sx, 0, 0, 1, w * .62 - 4 * k - b.Right * sx, Height - 4 * k - b.Bottom);
        Children.Add(new Path { Data = g, Fill = Nx.Bg, Stroke = Nx.Text3, StrokeThickness = 2.5 * k, StrokeLineJoin = PenLineJoin.Round });
        v.Bind(this, $"{n}. {t.Name}", () => v.Open(t.Item, this), () => v.TitlePreview(t, t.Card, null), null);
    }

    protected override void Fill()
    {
        var w = Width / 2;
        var box = new Grid { Width = w, Height = Height, HorizontalAlignment = HorizontalAlignment.Right, Background = Nx.Surface, Clip = Nx.Rounded(w, Height, 4) };
        box.Children.Add(Nx.Pic(_t.Poster ?? Tmdb.Img(_t.Card?.Poster), w));
        Children.Add(box);
    }
}

/// <summary>Il riquadro di un canale: il logo sul fondo oro scuro, e cosa va in onda.</summary>
internal sealed class ChannelCard : CardBase
{
    private readonly Channel _ch;

    public ChannelCard(BrowseView v, Channel ch, double w, IReadOnlyList<Channel> playlist, bool still = false) : base(w, Math.Round(w * .5625), still ? 0 : 12)
    {
        _ch = ch;
        Background = Nx.ChannelBg(w, Height);
        Children.Add(Logo(ch, new Thickness(w * .22, Height * (still ? .16 : .13), w * .22, Height * (still ? .16 : .36)), 26));
        if (still) { Children.Add(TitleCard.Ribbon("In diretta")); return; }

        if (ch.Num > 0) Children.Add(Nx.T(ch.Num.ToString(), 12, FontWeights.Bold, Nx.Soft, 16, margin: new Thickness(10, 8, 0, 0)));
        var star = new Glyph("star", 16, Nx.Accent) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), DataContext = ch };
        star.SetBinding(VisibilityProperty, new Binding(nameof(Channel.IsFavorite)) { Converter = new BooleanToVisibilityConverter() });
        Children.Add(star);

        // I programmi cambiano mentre la pagina è aperta: legati al canale.
        var now = Nx.T(null, 12, color: Nx.Soft, line: 15);
        now.SetBinding(TextBlock.TextProperty, new Binding(nameof(Channel.NowTitle)) { Source = ch, TargetNullValue = "In diretta" });
        Children.Add(new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(12, 22, 12, 11), Child = Nx.Column(Nx.T(ch.Name, 14, FontWeights.Bold, line: 18), now),
            Background = Nx.Linear(180, w, 66, ("#00000000", 0), ("#73000000", 1)),
        });
        var bar = new Border { Background = Nx.Accent, HorizontalAlignment = HorizontalAlignment.Left };
        var track = new Grid { Height = 4, Background = Nx.Track, VerticalAlignment = VerticalAlignment.Bottom, Children = { bar } };
        void Progress() { bar.Width = w * Math.Clamp(ch.NowProgress, 0, 1); track.Visibility = ch.NowTitle != null ? Visibility.Visible : Visibility.Collapsed; }
        Progress();
        PropertyChangedEventManager.AddHandler(ch, (_, _) => Progress(), nameof(Channel.NowProgress));
        track.Tag = (Action)Progress;
        Children.Add(track);
        if (v.Vm.IsLast(ch)) Children.Add(new Border { BorderBrush = Nx.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12) });
        v.Bind(this, ch.Name, () => v.Play(ch, playlist), () => v.ChannelPreview(ch, playlist), () => v.OpenChannel(ch, playlist, this));
    }

    protected override void Fill() { }

    /// <summary>Il logo copre le iniziali solo quando è arrivato.</summary>
    public static Grid Logo(Channel ch, Thickness inset, double size)
    {
        var initials = Nx.T(ch.Initials, size, FontWeights.Black, Nx.Soft);
        initials.HorizontalAlignment = HorizontalAlignment.Center;
        initials.VerticalAlignment = VerticalAlignment.Center;
        var g = new Grid { Margin = inset, Children = { initials } };
        if (!string.IsNullOrWhiteSpace(ch.Data.Logo)) g.Children.Add(Nx.Pic(ch.Data.Logo, 200, Stretch.Uniform, _ => initials.Visibility = Visibility.Hidden));
        return g;
    }
}

/// <summary>Una riga di riquadri che volta pagina; dopo l'ultima ricomincia.</summary>
internal sealed class RowView : Grid
{
    public const double HeaderHeight = 41, Gap = 8;
    private static readonly Dictionary<string, double> Offsets = [];

    private readonly Canvas _track = new();
    private readonly TranslateTransform _x = new();
    private readonly List<CardBase> _cards;
    private readonly string _id;
    private readonly double _w, _step, _max, _pad;
    private readonly BrowseView _v;
    private readonly Tap? _prev, _next;
    private double _at;

    public RowView(BrowseView v, string id, string title, List<CardBase> cards, Action? onAll = null, Action? onEdit = null)
    {
        (_v, _id, _cards, _w, _pad) = (v, id, cards, v.W, v.Pad);
        Background = Brushes.Transparent;
        var cw = cards[0].Width;
        var ch = cards[0].Height;
        _step = cw + Gap;
        _max = Math.Max(0, 2 * _pad + cards.Count * _step - Gap - _w);
        var all = Header(v, title, onAll, onEdit);
        Children.Add(all.Row);

        var clip = new Grid { Margin = new Thickness(0, 32 + HeaderHeight, 0, 0), Height = ch + 8, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Top };
        _track.RenderTransform = _x;
        for (var i = 0; i < cards.Count; i++)
        {
            Canvas.SetLeft(cards[i], _pad + i * _step);
            Canvas.SetTop(cards[i], 4);
            _track.Children.Add(cards[i]);
        }
        clip.Children.Add(_track);
        if (_max > 4)
        {
            clip.Children.Add(_prev = Arrow("chevron_left", "Indietro", HorizontalAlignment.Left, -1));
            clip.Children.Add(_next = Arrow("chevron_right", "Avanti", HorizontalAlignment.Right, 1));
        }
        Children.Add(clip);
        MouseEnter += (_, _) => Show(true, all.All);
        MouseLeave += (_, _) => Show(false, all.All);
        // Col Tab il riquadro scelto deve vedersi.
        AddHandler(GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is not CardBase c || InputManager.Current.MostRecentInputDevice is not KeyboardDevice) return;
            var left = Canvas.GetLeft(c) - _at;
            if (left < _pad - 1 || left + c.Width > _w - _pad + 1) Go(Canvas.GetLeft(c) - _pad);
        }));
        _at = Math.Min(_max, Offsets.GetValueOrDefault(id));
        _x.X = -_at;
        Ask(_at);
    }

    public static double HeightFor(double card) => 32 + HeaderHeight + card + 8;

    public static (StackPanel Row, Tap? All) Header(BrowseView v, string title, Action? onAll, Action? onEdit = null)
    {
        var h = new StackPanel { Orientation = Orientation.Horizontal, Height = 31, Margin = new Thickness(v.Pad, 32, v.Pad, 0), VerticalAlignment = VerticalAlignment.Top };
        h.Children.Add(Nx.T(title, 24, FontWeights.Medium, line: 31));
        if (onEdit != null) h.Children.Add(new Tap(onEdit, "Modifica playlist " + title) { Width = 31, CornerRadius = new CornerRadius(16), Margin = new Thickness(6, 0, 0, 0), Hover = Nx.Glass, ToolTip = "Modifica playlist", Child = new Glyph("edit", 18, Nx.Text2) { HorizontalAlignment = HorizontalAlignment.Center } });
        if (onAll == null) return (h, null);
        var row = Nx.Row(0, Nx.T("Esplora tutti", 14, FontWeights.Medium, Nx.Accent), new Glyph("chevron_right", 20, Nx.Accent));
        foreach (FrameworkElement e in row.Children) e.VerticalAlignment = VerticalAlignment.Center;
        var all = new Tap(onAll, "Esplora tutti: " + title) { Child = row, Opacity = 0, Margin = new Thickness(8, 0, 0, 0), RenderTransform = new TranslateTransform(-10, 0) };
        all.GotKeyboardFocus += (_, _) => all.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.Zero));
        h.Children.Add(all);
        return (h, all);
    }

    private void Show(bool on, Tap? all)
    {
        foreach (var a in new[] { _prev, _next }) if (a != null) Nx.Anim(a, OpacityProperty, null, on ? 1 : 0, .25);
        if (all == null) return;
        Nx.Anim(all, OpacityProperty, null, on ? 1 : 0, .3);
        Nx.Anim((TranslateTransform)all.RenderTransform, TranslateTransform.XProperty, null, on ? 0 : -10, .3);
    }

    private Tap Arrow(string icon, string name, HorizontalAlignment side, int d)
    {
        var b = new Tap(() => Page(d), name)
        {
            Width = 28, Height = 56, CornerRadius = new CornerRadius(14), Normal = Nx.B("#A6000000"), Hover = Brushes.Black, Opacity = 0, Focusable = false,
            HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(_pad - 14, 0, _pad - 14, 0), Child = new Glyph(icon, 24) { HorizontalAlignment = HorizontalAlignment.Center },
        };
        if (d < 0) b.Visibility = Offsets.GetValueOrDefault(_id) > 4 ? Visibility.Visible : Visibility.Collapsed;
        return b;
    }

    private void Page(int d)
    {
        var by = Math.Max(1, Math.Round((_w - 2 * _pad) / _step)) * _step;
        Go(d > 0 && _at >= _max - 4 ? 0 : Math.Round((_at + d * by) / _step) * _step);
    }

    private void Go(double to)
    {
        _v.ClosePreview();
        to = Math.Clamp(to, 0, _max);
        Ask(Math.Min(_at, to), Math.Max(_at, to));
        _at = Offsets[_id] = to;
        Nx.Anim(_x, TranslateTransform.XProperty, null, -to, .75, Nx.PageEase);
        if (_prev != null) _prev.Visibility = to > 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Ask(double from, double? to = null)
    {
        for (var i = 0; i < _cards.Count; i++)
        {
            var left = _pad + i * _step;
            if (left + _step > from - 400 && left < (to ?? from) + _w + 400) _cards[i].Load();
        }
    }
}

/// <summary>Il pulsante che apre un elenco ("Generi", "Categorie", "Stagione 2").</summary>
internal sealed class DropMenu : Grid
{
    private readonly Popup _pop;
    private DateTime _closed;

    public DropMenu(string label, IReadOnlyList<(string Id, string Name, bool On)> items, Action<string> pick, bool season = false, double maxHeight = 612)
    {
        VerticalAlignment = VerticalAlignment.Center;
        var arrow = new Glyph("arrow_drop_down", 24) { RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform() };
        var text = Nx.T(label, season ? 18 : 16, FontWeights.Medium);
        text.VerticalAlignment = VerticalAlignment.Center;
        var b = new Tap(() => { }, label)
        {
            Height = season ? 43 : 40, CornerRadius = new CornerRadius(season ? 4 : 20), Padding = new Thickness(16, 0, 12, 0), BorderThickness = new Thickness(1),
            BorderBrush = season ? Nx.Stroke : Nx.Glass, Normal = season ? Nx.SurfaceHover : Nx.B("#1A000000"), Hover = season ? Nx.SurfacePressed : Nx.Glass, Child = Nx.Row(8, text, arrow),
        };
        Children.Add(b);
        _pop = new Popup
        {
            PlacementTarget = b, AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.Fade, VerticalOffset = 6,
            Placement = season ? PlacementMode.Custom : PlacementMode.Bottom,
        };
        if (season) _pop.CustomPopupPlacementCallback = (p, t, _) => [new CustomPopupPlacement(new Point(t.Width - p.Width, t.Height + 6), PopupPrimaryAxis.Horizontal)];
        _pop.Closed += (_, _) => { _closed = DateTime.UtcNow; ((RotateTransform)arrow.RenderTransform).Angle = 0; };
        b.Click = () =>
        {
            // Il clic che chiude il menu arriva anche al pulsante: non deve riaprirlo.
            if ((DateTime.UtcNow - _closed).TotalMilliseconds < 250) return;
            _pop.Child ??= List(items, pick, season, maxHeight);
            _pop.IsOpen = true;
            ((RotateTransform)arrow.RenderTransform).Angle = 180;
        };
        Unloaded += (_, _) => _pop.IsOpen = false;
    }

    private Border List(IReadOnlyList<(string Id, string Name, bool On)> items, Action<string> pick, bool season, double maxHeight)
    {
        var list = new StackPanel();
        foreach (var (id, name, on) in items)
        {
            var t = Nx.T(name, 16, FontWeights.Medium, on ? Nx.Accent : Nx.Text);
            t.VerticalAlignment = VerticalAlignment.Center;
            list.Children.Add(new Tap(() => { _pop.IsOpen = false; pick(id); }, name) { MinHeight = 52, Padding = new Thickness(16, 10, 16, 10), Hover = Nx.SurfacePressed, Child = t });
        }
        return new Border
        {
            Width = season ? 220 : 308, MaxHeight = maxHeight, Background = Nx.SurfaceHover, CornerRadius = new CornerRadius(season ? 4 : 12), Padding = new Thickness(0, 14, 0, 14),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false },
        }.WithText();
    }
}

internal static class PopupText
{
    /// <summary>I popup sono finestre a parte: carattere e colore vanno ripetuti.</summary>
    public static Border WithText(this Border b)
    {
        System.Windows.Documents.TextElement.SetFontFamily(b, Nx.Inter);
        System.Windows.Documents.TextElement.SetForeground(b, Nx.Text);
        return b;
    }
}

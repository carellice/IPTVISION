using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

// La modalità TV: pagine, misure e movimenti presi da Netflix per TV, uguali alla versione Android TV
// (android/.../ui/Tv*.kt), disegnati su un foglio di 960 x 540 ingrandito fino a riempire lo schermo.
// Il telecomando non sposta il focus di WPF: ogni pagina sa a che punto è e muove il contenuto sotto un riquadro fermo.

/// <summary>Misure, colori e pezzi comuni della modalità TV.</summary>
internal static class Tv
{
    public const double Edge = 23, Poster = 157, Wide = 460, CardH = 259, Gap = 8;
    /// <summary>Da una riga alla successiva; il titolo grande occupa la prima.</summary>
    public const double Pitch = 406;
    public static readonly Brush Bg = Nx.B("#0B0A08"), Plot = Nx.B("#D9D0BD"), Here = Nx.B("#40FFFAF0"), Key = Nx.B("#3A3527"), KeyOn = Nx.B("#8A7F66");

    /// <summary>Il foglio su cui si disegna e quanto è ingrandito: 960 x 540 sugli schermi 16:9, di più sugli altri.</summary>
    public static double W { get; private set; } = 960;
    public static double H { get; private set; } = 540;
    public static double Scale { get; private set; } = 1;

    public static void Fit(double w, double h)
    {
        Scale = Math.Max(.1, Math.Min(w / 960, h / 540));
        (W, H) = (Math.Max(960, w / Scale), Math.Max(540, h / Scale));
    }

    /// <summary>Dove si era in ogni pagina: tornando dalla scheda o dal player si riparte da lì.</summary>
    public static readonly Dictionary<string, string> Row = [];
    public static readonly Dictionary<string, int> Col = [];
    public static void Forget(string page)
    {
        Row.Remove(page);
        foreach (var k in Col.Keys.Where(k => k.StartsWith(page + "|", StringComparison.Ordinal)).ToList()) Col.Remove(k);
    }

    public static T At<T>(this T el, double x, double y) where T : UIElement { Canvas.SetLeft(el, x); Canvas.SetTop(el, y); return el; }

    public static TextBlock T(string? text, double size, int weight = 400, Brush? color = null, int lines = 1, double height = 1.25, double width = double.NaN, double top = 0)
    {
        var t = Nx.T(text, size, FontWeight.FromOpenTypeWeight(weight), color, Math.Round(size * height, 1), lines, new Thickness(0, top, 0, 0));
        t.Width = width;
        return t;
    }

    public static Image Pic(string? url, double width, Stretch stretch = Stretch.UniformToFill) => Nx.Pic(url, width * Scale, stretch);

    /// <summary>Una figura che riempie il riquadro partendo dall'alto.</summary>
    public static Grid Crop(string? url, double w, double h, double radius = 0)
    {
        var pic = Pic(url, w);
        pic.VerticalAlignment = VerticalAlignment.Top;
        var g = new Grid { Width = w, Height = h, ClipToBounds = true, Background = Nx.Surface, Children = { pic } };
        if (radius > 0) g.Clip = Nx.Rounded(w, h, radius);
        return g;
    }

    /// <summary>Il logo del titolo, appoggiato in basso a sinistra; se manca, il suo nome.</summary>
    public static FrameworkElement Logo(Tmdb.Art? art, string name, double w, double h, double size)
    {
        if (art?.Logo != null)
        {
            var pic = Pic(Tmdb.Img(art.Logo, "w500"), w, Stretch.Uniform);
            (pic.MaxWidth, pic.Height, pic.HorizontalAlignment, pic.VerticalAlignment) = (w, h, HorizontalAlignment.Left, VerticalAlignment.Bottom);
            return pic;
        }
        var t = Nx.Big(name, size, 2);
        t.LineHeight = size * 1.08;
        t.VerticalAlignment = VerticalAlignment.Bottom;
        return t;
    }

    public static Grid ChannelArt(Channel ch, double w, double h, double size, double radius = 0)
    {
        var g = new Grid { Width = w, Height = h, ClipToBounds = true, Background = Nx.ChannelBg(w, h), Children = { ChannelCard.Logo(ch, new Thickness(w * .2, h * .2, w * .2, h * .2), size) } };
        if (radius > 0) g.Clip = Nx.Rounded(w, h, radius);
        return g;
    }

    public static Border Frame(double w, double h) => new() { Width = w, Height = h, BorderBrush = Nx.Text, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6), IsHitTestVisible = false, Opacity = 0 };

    /// <summary>Sfumatura che copre tutto il riquadro: da sinistra a destra, o dall'alto in basso.</summary>
    public static Border Shade(bool across, params (string Color, double At)[] stops) => new() { IsHitTestVisible = false, Background = Nx.Linear(across ? 90 : 180, 1, 1, stops) is LinearGradientBrush b ? Relative(b) : null };

    private static Brush Relative(LinearGradientBrush b) { b = b.Clone(); b.MappingMode = BrushMappingMode.RelativeToBoundingBox; b.Freeze(); return b; }

    public static TextBlock Mark(double size) => new() { Text = "D", FontFamily = Nx.Display, FontWeight = FontWeights.Black, FontSize = size, Foreground = Nx.Accent };

    /// <summary>"Oggi al n° 3", "Aggiunto di recente".</summary>
    public static StackPanel Tags(IEnumerable<string> tags)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var s in tags)
        {
            var t = T(s, 11, 700);
            t.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement? top = s.StartsWith("Oggi", StringComparison.Ordinal) ? new Border
            {
                Background = Nx.Accent, CornerRadius = new CornerRadius(1.5), Width = 14, Height = 15, VerticalAlignment = VerticalAlignment.Center,
                Child = Nx.Column(Mid(T("TOP", 5, 900, Nx.OnAccent, height: 1.1)), Mid(T("10", 8, 900, Nx.OnAccent, height: .9))),
            } : null;
            p.Children.Add(new Border { Height = 25, CornerRadius = new CornerRadius(4), Background = Nx.B("#CC0B0A08"), Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(6, 0, 0, 0), Child = Nx.Row(5, top, t) });
        }
        return p;

        static TextBlock Mid(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; return t; }
    }

    public static string Minutes(double min) => Math.Max(1, (int)min) is var m && m >= 60 ? $"{m / 60}h {m % 60}m" : $"{m}m";

    /// <summary>"Ancora 1h 20m", dal punto raggiunto e dalla parte già vista.</summary>
    public static string? Left(long at, double p) => at > 0 && p > 0 ? "Ancora " + Minutes((at / p - at) / 60000) : null;

    public static string Dots(params string?[] parts) => string.Join("  •  ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    public static string? Stars(double r) => r > 0 ? $"★ {r:0.0}" : null;

    public static string Meta(MainViewModel vm, object o, string? genre = null) => o switch
    {
        Title t => Dots(t.IsSeries ? "Serie" : "Film", genre, (t.Year ?? t.Card?.Year) is { Length: >= 4 } y ? y[..4] : null, Stars(t.Rating)),
        Channel c => vm.GuideOf(c).Now is var now ? Dots("In diretta", now != null ? c.Name : null, now?.TimeRange) : "",
        Saga s => Dots("Collezione", $"{s.Count} titoli"),
        _ => "",
    };

    public static string NameOf(object? o) => o switch { Title t => t.Name, Channel c => c.Name, Saga s => s.Row.Title, Episode e => e.DisplayTitle, Programme p => p.Title, SeeAll => "Vedi tutto", _ => "" };

    /// <summary>La locandina di un riquadro; per un canale il logo, per l'ultimo la freccia.</summary>
    public static FrameworkElement Face(object o, double w, double h, double size = 14, bool named = false)
    {
        if (o is Channel c)
        {
            var art = ChannelArt(c, w, h, size + 2);
            if (!named) return art;
            // Dal solo logo non sempre si capisce che canale è.
            var label = Nx.T(c.Name, 12, FontWeights.SemiBold, line: 15, clamp: 2);
            label.TextAlignment = TextAlignment.Center;
            art.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Background = Nx.B("#99000000"), Padding = new Thickness(8, 7, 8, 7), Child = label });
            return art;
        }
        if (o is Saga s)
        {
            var cover = Crop(s.Poster, w, h);
            cover.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(7, 34, 7, 7), Child = Nx.Column(T(s.Row.Title, 13, 700, lines: 3, height: 1.15), T(named ? s.Size : $"{s.Count} titoli", 11, color: Nx.Soft, top: 2)),
                Background = Shade(false, ("#00000000", 0), ("#B3000000", .45), ("#F2000000", 1)).Background,
            });
            return cover;
        }
        if (o is not Title t)
        {
            var g = Nx.Column(new Glyph("arrow_forward", 30), T("Vedi tutto", 14, 600, top: 10));
            foreach (FrameworkElement e in g.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
            g.VerticalAlignment = VerticalAlignment.Center;
            return new Grid { Width = w, Height = h, Background = Nx.SurfaceHover, Children = { g } };
        }
        var name = T(t.Name, size, 700, Nx.Soft, 4);
        (name.TextAlignment, name.VerticalAlignment, name.Margin) = (TextAlignment.Center, VerticalAlignment.Center, new Thickness(10));
        var box = new Grid { Width = w, Height = h, ClipToBounds = true, Background = Nx.Surface, Children = { name } };
        if (t.Poster != null) box.Children.Add(Pic(t.Poster, w));
        else Fill();
        return box;

        async void Fill()
        {
            try { if (await TitleArt.CardOf(t) is { Poster: { } p }) box.Children.Add(Pic(Tmdb.Img(p), w)); }
            catch (Exception ex) { Log.Write("Locandina non caricata", ex); }
        }
    }

    /// <summary>I tasti di una griglia; null = non è cosa sua.</summary>
    public static int? Step(Key k, int at, int cols, int count) => k switch
    {
        System.Windows.Input.Key.Right => at % cols < cols - 1 && at < count - 1 ? at + 1 : at,
        System.Windows.Input.Key.Left => at % cols > 0 ? at - 1 : null,
        System.Windows.Input.Key.Down => at / cols < (count - 1) / cols ? Math.Min(at + cols, count - 1) : at,
        System.Windows.Input.Key.Up => at >= cols ? at - cols : null,
        _ => null,
    };

    /// <summary>Chi usa un lettore di schermo sente dove si trova.</summary>
    public static void Say(TextBlock el, string text)
    {
        if (el.Text == text) return;
        el.Text = text;
        AutomationProperties.SetLiveSetting(el, AutomationLiveSetting.Polite);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            (UIElementAutomationPeer.FromElement(el) ?? UIElementAutomationPeer.CreatePeerForElement(el))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Anche col mouse: un clic sul riquadro.</summary>
    public static T Tap<T>(this T el, Action click) where T : UIElement
    {
        el.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return el;
    }
}

internal sealed class SeeAll { public static readonly SeeAll One = new(); }

/// <summary>Il movimento di Netflix per TV: una molla senza rimbalzo, che cambia meta senza scatti.</summary>
internal sealed class Spring(double at, Action move)
{
    private const double Omega = 22.8;
    private double _v;
    private long _t;
    private bool _on;

    public double At { get; private set; } = at;
    public double To { get; private set; } = at;

    public void Go(double to, bool jump = false)
    {
        To = to;
        if (jump) { At = to; _v = 0; return; }
        if (_on || At == to) return;
        _on = true;
        _t = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += Step;
    }

    private void Step(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Min(.05, Stopwatch.GetElapsedTime(_t, now).TotalSeconds);
        _t = now;
        var d = At - To;
        var c = _v + Omega * d;
        var k = Math.Exp(-Omega * dt);
        At = To + (d + c * dt) * k;
        _v = (c - Omega * (d + c * dt)) * k;
        if (Math.Abs(At - To) < .0008 && Math.Abs(_v) < .01)
        {
            (At, _v, _on) = (To, 0, false);
            CompositionTarget.Rendering -= Step;
        }
        move();
    }
}

/// <summary>Una voce che si sceglie: il fondo chiaro compare e il testo diventa nero.</summary>
internal sealed class Choice : Grid
{
    private readonly Border _base, _fill;
    /// <summary>Il fondo quando non è scelta.</summary>
    public Brush Normal { set => _base.Background = value; }

    public Choice(UIElement content, double height, double radius, Brush? normal = null, double pad = 14, double width = double.NaN, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        (Height, Width) = (height, width);
        HorizontalAlignment = HorizontalAlignment.Left;
        var r = new CornerRadius(radius);
        Children.Add(_base = new Border { CornerRadius = r, Background = normal ?? Brushes.Transparent });
        Children.Add(_fill = new Border { CornerRadius = r, Background = Nx.Text, Opacity = 0 });
        Children.Add(new Border { Padding = new Thickness(pad, 0, pad, 0), Child = content });
        if (content is FrameworkElement f) (f.HorizontalAlignment, f.VerticalAlignment) = (align, VerticalAlignment.Center);
    }

    public Choice Set(bool on, double strength = 1, bool ink = true)
    {
        Nx.Anim(_fill, OpacityProperty, null, on ? strength : 0, .14);
        TextElement.SetForeground(this, on && ink ? Brushes.Black : Nx.Text);
        return this;
    }

    public static Choice Pill(string text, string? icon, double h = 43, double size = 14) =>
        new(Nx.Row(8, icon == null ? null : new Glyph(icon, h > 40 ? 24 : 16), Centered(Tv.T(text, size, 600))), h, h / 2, Nx.B(h > 40 ? "#CC6B6350" : "#806B6350"), h > 40 ? 18 : 14);

    /// <summary>Riga di un elenco: icona, testo, nota a destra.</summary>
    public static Choice Line(string text, string? sub, string? icon, double w)
    {
        var g = new DockPanel { Width = w - 28 };
        if (icon != null) { var i = new Glyph(icon, 20) { Margin = new Thickness(0, 0, 12, 0) }; g.Children.Add(i); }
        if (sub != null) { var s = Centered(Tv.T(sub, 12)); DockPanel.SetDock(s, Dock.Right); g.Children.Add(s); }
        g.Children.Add(Centered(Tv.T(text, 14, 600)));
        return new Choice(g, 35, 17.5, width: w);
    }

    public static TextBlock Centered(TextBlock t) { t.VerticalAlignment = VerticalAlignment.Center; return t; }
}

/// <summary>Voci in colonna: quando sono tante scorrono tenendo in vista quella scelta. Costruisce solo le vicine.</summary>
internal sealed class TvColumn : Canvas
{
    private readonly int _count, _lead;
    private readonly double _step;
    private readonly Func<int, Choice> _make;
    private readonly Dictionary<int, Choice> _made = [];
    private readonly Spring _top;
    private (int At, bool On, double Strength, bool Ink) _now = (-1, false, 1, true);

    public TvColumn(int count, double step, int lead, int at, Func<int, Choice> make)
    {
        (_count, _step, _lead, _make) = (count, step, lead, make);
        ClipToBounds = true;
        _top = new Spring(Math.Max(0, at - lead), Place);
    }

    public void Set(int at, bool on, double strength = 1, bool ink = true)
    {
        if (_now == (at, on, strength, ink)) return;
        var from = Math.Max(0, Math.Min(at, (int)_top.At) - _lead - 6);
        var to = Math.Min(_count - 1, Math.Max(at, (int)_top.At) + 16);
        foreach (var i in _made.Keys.Where(i => i < from || i > to).ToList()) { Children.Remove(_made[i]); _made.Remove(i); }
        for (var i = from; i <= to; i++)
        {
            if (!_made.TryGetValue(i, out var c)) { _made[i] = c = _make(i); Children.Add(c); }
            else if (i != at && i != _now.At) continue;
            c.Set(i == at && on, strength, ink);
        }
        _now = (at, on, strength, ink);
        _top.Go(Math.Max(0, at - _lead));
        Place();
    }

    private void Place() { foreach (var (i, c) in _made) SetTop(c, _step * (i - _top.At)); }
}

/// <summary>Riquadri tutti uguali; la riga scelta sta sempre in alto.</summary>
internal sealed class TvGrid : Canvas
{
    private readonly IReadOnlyList<object> _items;
    private readonly int _cols;
    private readonly double _w, _step;
    private readonly Func<object, FrameworkElement> _cell;
    private readonly Action<int>? _click;
    private readonly Dictionary<int, FrameworkElement> _made = [];
    private readonly Spring _row, _x;
    private readonly Border _frame;

    public TvGrid(IReadOnlyList<object> items, int at, int cols, double w, double h, double step, Func<object, FrameworkElement> cell, Action<int>? click = null)
    {
        (_items, _cols, _w, _step, _cell, _click) = (items, cols, w, step, cell, click);
        ClipToBounds = true;
        _row = new Spring(at / cols, Place);
        _x = new Spring(at % cols, Place);
        Children.Add(_frame = Tv.Frame(w, h));
        SetZIndex(_frame, 1);
    }

    public void Set(int at, bool on)
    {
        var row = at / _cols;
        var from = Math.Max(0, Math.Min(row, (int)_row.At) - 2) * _cols;
        var to = Math.Min(_items.Count - 1, (Math.Max(row, (int)_row.At) + 5) * _cols - 1);
        foreach (var i in _made.Keys.Where(i => i < from || i > to).ToList()) { Children.Remove(_made[i]); _made.Remove(i); }
        for (var i = from; i <= to; i++)
        {
            if (_made.ContainsKey(i)) continue;
            var n = i;
            _made[i] = _cell(_items[i]).Tap(() => _click?.Invoke(n));
            Children.Add(_made[i]);
        }
        _row.Go(row);
        _x.Go(at % _cols);
        Nx.Anim(_frame, OpacityProperty, null, on && _items.Count > 0 ? 1 : 0, .14);
        Place();
    }

    private void Place()
    {
        foreach (var (i, c) in _made) c.At((_w + 5) * (i % _cols), 6 + _step * (i / _cols - _row.At));
        _frame.At((_w + 5) * _x.At, 6);
    }
}

/// <summary>Una pagina della modalità TV: riceve i tasti quando è in primo piano.</summary>
internal abstract class TvPage(TvView v) : Canvas
{
    protected TvView V { get; } = v;
    protected MainViewModel Vm => V.Vm;
    /// <summary>I tasti arrivano qui: non è il menu ad averli, e nessuna scheda la copre.</summary>
    protected bool Active { get; private set; }

    public void Activate(bool on)
    {
        if (Active == on) return;
        Active = on;
        Sync();
    }

    /// <summary>false = la pagina non sa che farne (▲ in cima, Indietro).</summary>
    public virtual bool Press(Key k) => false;
    public virtual void Ok() { }
    /// <summary>Menu: la scheda del canale scelto.</summary>
    public virtual void Hold() { }
    /// <summary>Riporta a video il punto in cui si è.</summary>
    protected virtual void Sync() { }
    /// <summary>Catalogo, guida, posizioni o preferiti cambiati.</summary>
    public virtual void Refresh() { }
}

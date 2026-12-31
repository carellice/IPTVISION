using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IPTVISION.Services;

namespace IPTVISION.Netflix;

/// <summary>I mattoni della grafica in stile Netflix coi colori Dueffe: gli stessi valori di PWA/web/src/netflix.css.</summary>
internal static class Nx
{
    public static readonly Brush Bg = B("#050505"), Panel = B("#12100C"), Surface = B("#1A1711"), SurfaceHover = B("#242016"), SurfacePressed = B("#2E281A"),
        Stroke = B("#29FFDC80"), Text = B("#FFFAF0"), Text2 = B("#B8AA8D"), Text3 = B("#7E7461"), Soft = B("#B3FFFAF0"), Glass = B("#33FFFAF0"),
        Accent = B("#FFD84D"), OnAccent = B("#161006"), Danger = B("#FF9B85"), Live = B("#FF7A5C"), White2 = B("#E6DCC8"), Edge = B("#66FFFAF0"),
        Plot = B("#D6CCB6"), Track = B("#4DFFFAF0"), Pop = B("#262218"), Clear = Brushes.Transparent;

    public static readonly FontFamily Inter = new(new Uri("pack://application:,,,/"), "/Assets/fonts/#Inter");
    /// <summary>Inter nero coi caratteri stretti, per i titoli grandi e il marchio.</summary>
    public static readonly FontFamily Display = new(new Uri("pack://application:,,,/"), "/Assets/fonts/#Inter DV");

    public static readonly KeySpline PageEase = new(.5, 0, .1, 1);
    public static readonly KeySpline PopEase = new(.2, .6, .2, 1);

    public static Brush B(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>linear-gradient dei CSS: angolo in gradi (0 = verso l'alto, 90 = verso destra), su un riquadro w × h.</summary>
    public static Brush Linear(double angle, double w, double h, params (string Color, double At)[] stops)
    {
        var (s, c) = Math.SinCos(angle * Math.PI / 180);
        var len = Math.Abs(w * s) + Math.Abs(h * c);
        var (dx, dy) = (s * len / 2, -c * len / 2);
        return Frozen(new LinearGradientBrush(Stops(stops), new Point(w / 2 - dx, h / 2 - dy), new Point(w / 2 + dx, h / 2 + dy)) { MappingMode = BrushMappingMode.Absolute });
    }

    public static Brush Radial(Point center, double rx, double ry, params (string Color, double At)[] stops) =>
        Frozen(new RadialGradientBrush(Stops(stops)) { MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = rx, RadiusY = ry });

    public static Brush ChannelBg(double w, double h) => Radial(new Point(w / 2, 0), w * 1.2, h * 1.3, ("#3A2F17", 0), ("#15120C", .7));

    private static GradientStopCollection Stops((string Color, double At)[] stops) => new(stops.Select(s => new GradientStop(C(s.Color), s.At)));
    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    public static TextBlock T(string? text, double size = 16, FontWeight? weight = null, Brush? color = null, double line = 0, int clamp = 1, Thickness margin = default)
    {
        var t = new TextBlock { Text = text ?? "", FontSize = size, Margin = margin, TextTrimming = TextTrimming.CharacterEllipsis };
        if (weight is { } w) t.FontWeight = w;
        if (color != null) t.Foreground = color;
        if (line > 0) { t.LineHeight = line; t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }
        // clamp: 1 riga, n righe al massimo, 0 = quante servono.
        // Senza arrotondamento: un'altezza arrotondata per difetto fa sparire l'ultima riga.
        if (clamp != 1) { t.TextWrapping = TextWrapping.Wrap; t.UseLayoutRounding = false; }
        if (clamp > 1) t.MaxHeight = clamp * (line > 0 ? line : size * 1.25) + 1;
        return t;
    }

    /// <summary>Un testo che si ferma a <paramref name="clamp"/> righe; se è più lungo, "Altro" lo apre tutto.</summary>
    public static StackPanel Long(string text, double size, Brush color, double line, int clamp, Thickness margin)
    {
        var t = T(text, size, null, color, line, clamp);
        var (max, open) = (t.MaxHeight, false);
        var word = T("Altro", size, FontWeights.Medium, Accent, line);
        Tap more = null!;
        more = new Tap(() =>
        {
            open = !open;
            t.MaxHeight = open ? double.PositiveInfinity : max;
            word.Text = open ? "Meno" : "Altro";
            AutomationProperties.SetName(more, word.Text);
        }, "Altro") { Child = word, Padding = new Thickness(0, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        t.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            var whole = T(text, size, null, null, line, 0);
            whole.FontFamily = t.FontFamily;
            whole.Measure(new Size(t.ActualWidth, double.PositiveInfinity));
            more.Visibility = whole.DesiredSize.Height > max ? Visibility.Visible : Visibility.Collapsed;
        };
        return new StackPanel { Margin = margin, Children = { t, more } };
    }

    public static TextBlock Big(string text, double size, int clamp = 3) => new()
    {
        Text = text, FontFamily = Display, FontWeight = FontWeights.Black, FontSize = size, LineHeight = size, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = size * clamp + size * .3, Padding = new Thickness(0, 0, 0, size * .12),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    public static TextBlock Logo() => new() { Text = "D VISION", FontFamily = Display, FontWeight = FontWeights.Black, FontSize = 21, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>"Film • Azione • 2024".</summary>
    public static TextBlock Dots(IEnumerable<string?> parts, FontWeight? weight = null, double size = 16)
    {
        var t = T(null, size, weight, line: 21);
        foreach (var p in parts.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            if (t.Inlines.Count > 0) t.Inlines.Add(new Run("  •  ") { Foreground = Edge });
            t.Inlines.Add(new Run(p));
        }
        return t;
    }

    public static Border Box(string text) => new() { BorderBrush = Edge, BorderThickness = new Thickness(1), Padding = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Child = T(text, 14, line: 19) };
    public static Border Hd(string text) => new() { BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Child = T(text, 11, color: B("#E6FFFAF0"), line: 15) };

    public static FrameworkElement LiveDot(string text, double size = 14)
    {
        var p = Row(8, new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Live, VerticalAlignment = VerticalAlignment.Center }, T(text, size, FontWeights.Bold));
        return p;
    }

    public static StackPanel Row(double gap, params UIElement?[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items.OfType<FrameworkElement>())
        {
            if (p.Children.Count > 0) i.Margin = new Thickness(i.Margin.Left + gap, i.Margin.Top, i.Margin.Right, i.Margin.Bottom);
            p.Children.Add(i);
        }
        return p;
    }

    public static StackPanel Column(params UIElement?[] items)
    {
        var p = new StackPanel();
        foreach (var i in items.OfType<UIElement>()) p.Children.Add(i);
        return p;
    }

    public static WrapPanel Meta(params UIElement?[] items)
    {
        var p = new WrapPanel();
        foreach (var i in items.OfType<FrameworkElement>())
        {
            if (i is TextBlock t) { t.Foreground = Text2; t.VerticalAlignment = VerticalAlignment.Center; }
            i.Margin = new Thickness(0, 2, 8, 2);
            p.Children.Add(i);
        }
        return p;
    }

    /// <summary>Riga di avanzamento, da 0 a 1.</summary>
    public static Grid Line(double p, double height = 4)
    {
        p = Math.Clamp(p, 0, 1);
        var g = new Grid { Height = height, Background = Track, VerticalAlignment = VerticalAlignment.Bottom, SnapsToDevicePixels = true };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(p, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - p, GridUnitType.Star) });
        g.Children.Add(new Border { Background = Accent });
        return g;
    }

    public static Tap Pill(string text, string? icon, bool white, Action click, double height = 48, double size = 18)
    {
        var b = new Tap(click, text)
        {
            Height = height, CornerRadius = new CornerRadius(height / 2), Padding = new Thickness(20, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center,
            Normal = white ? Text : B("#66807662"), Hover = white ? White2 : B("#99807662"),
            Child = Row(8, icon == null ? null : new Glyph(icon, 30), T(text, size, FontWeights.Medium)),
        };
        TextElement.SetForeground(b, white ? Brushes.Black : Text);
        foreach (FrameworkElement e in ((StackPanel)b.Child).Children) e.VerticalAlignment = VerticalAlignment.Center;
        ((StackPanel)b.Child).HorizontalAlignment = HorizontalAlignment.Center;
        return b;
    }

    /// <summary>ActionButton della PWA: pulsante a pillola di moduli e impostazioni.</summary>
    public static Tap Action(string text, string? icon, bool primary, Action click)
    {
        var row = Row(8, icon == null ? null : new Glyph(icon, 20), T(text, 16, FontWeights.Medium));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (FrameworkElement e in row.Children) e.VerticalAlignment = VerticalAlignment.Center;
        var b = new Tap(click, text) { Height = 44, CornerRadius = new CornerRadius(22), Padding = new Thickness(18, 0, 18, 0), Normal = primary ? Text : B("#66807662"), Hover = primary ? White2 : B("#99807662"), Child = row };
        TextElement.SetForeground(b, primary ? Brushes.Black : Text);
        return b;
    }

    /// <summary>L'ombra dei menu della PWA: 0 8px 24px nero al 60%.</summary>
    public static System.Windows.Media.Effects.DropShadowEffect Shadow() => new() { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = .6, Color = Colors.Black };

    /// <summary>Pulsante di solo testo dei dialoghi e degli elenchi.</summary>
    public static Tap TextButton(string text, Brush color, Action click)
    {
        var t = T(text, 14, FontWeights.Medium, color, line: 20);
        (t.VerticalAlignment, t.TextAlignment) = (VerticalAlignment.Center, TextAlignment.Center);
        return new Tap(click, text) { MinHeight = 40, CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 0, 12, 0), Hover = B("#0FFFFAF0"), VerticalAlignment = VerticalAlignment.Center, Child = t };
    }

    /// <summary>Chip delle pagine: selezionata in vetro, altrimenti col bordo.</summary>
    public static Tap Chip(string text, string? icon, bool on, Action click)
    {
        var row = Row(8, icon == null ? null : new Glyph(icon, 18), T(text, 14, FontWeights.Medium));
        foreach (FrameworkElement e in row.Children) e.VerticalAlignment = VerticalAlignment.Center;
        return new Tap(click, text)
        {
            Height = 34, CornerRadius = new CornerRadius(17), Padding = new Thickness(14, 0, 14, 0), BorderBrush = Edge, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 8),
            Normal = on ? Glass : Clear, Hover = Glass, Child = row,
        };
    }

    public static Tap Round(string icon, string title, Action click, bool play = false)
    {
        var b = new Tap(click, title)
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(2), BorderBrush = play ? Text : B("#80FFFAF0"),
            Normal = play ? Text : B("#992A251A"), Hover = play ? White2 : B("#1AFFFAF0"), Child = new Glyph(icon, play ? 26 : 22) { HorizontalAlignment = HorizontalAlignment.Center },
        };
        if (play) TextElement.SetForeground(b, Brushes.Black);
        else { b.MouseEnter += (_, _) => b.BorderBrush = Text; b.MouseLeave += (_, _) => b.BorderBrush = B("#80FFFAF0"); }
        return b;
    }

    // ---------- Immagini ----------

    /// <summary>Un'immagine che compare quando è arrivata; se non arriva resta quello che c'è sotto.</summary>
    public static Image Pic(string? url, double width, Stretch stretch = Stretch.UniformToFill, Action<ImageSource>? then = null, Action? failed = null)
    {
        var img = new Image { Stretch = stretch, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.LowQuality);
        if (string.IsNullOrWhiteSpace(url)) { failed?.Invoke(); return img; }
        // Decodificata alla misura giusta: niente riscalatura costosa mentre la pagina scorre.
        var px = (int)Math.Ceiling(width * Dpi / 40) * 40;
        if (LogoService.Instance.Cached(url, px) is { } ready) { img.Source = ready; then?.Invoke(ready); }
        else _ = Load();
        return img;

        async Task Load()
        {
            var s = await LogoService.Instance.LoadAsync(url!, px);
            if (s == null) { failed?.Invoke(); return; }
            img.Source = s;
            img.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(.3)));
            then?.Invoke(s);
        }
    }

    public static double Dpi = 1;

    /// <summary>La locandina sfocata che riempie il riquadro: decodificata minuscola e ingrandita, non costa nulla.</summary>
    public static Grid Blurred(string? url)
    {
        var g = new Grid();
        if (string.IsNullOrWhiteSpace(url)) return g;
        var img = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
        g.Children.Add(img);
        g.Children.Add(new Border { Background = B("#73000000") });
        _ = Load();
        return g;

        async Task Load()
        {
            // Dal file già su disco dopo il primo scaricamento.
            if (await LogoService.Instance.LoadAsync(url!, 12) is BitmapSource s) img.Source = s;
        }
    }

    public static Geometry Rounded(double w, double h, double r) { var g = new RectangleGeometry(new Rect(0, 0, w, h), r, r); g.Freeze(); return g; }

    // ---------- Animazioni ----------

    public static void Anim(IAnimatable el, DependencyProperty p, double? from, double to, double seconds, KeySpline? ease = null, Action? done = null)
    {
        var a = new DoubleAnimationUsingKeyFrames();
        if (from is { } f) a.KeyFrames.Add(new DiscreteDoubleKeyFrame(f, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), ease ?? new KeySpline(.25, .1, .25, 1)));
        if (done != null) a.Completed += (_, _) => done();
        el.BeginAnimation(p, a);
    }

    public static void FadeIn(UIElement el, double seconds = .25) => Anim(el, UIElement.OpacityProperty, 0, 1, seconds);
}

/// <summary>Un'icona a tratti pieni (Material) del colore del testo intorno.</summary>
internal sealed class Glyph : FrameworkElement
{
    private static readonly Dictionary<string, Geometry> Cache = [];
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Glyph),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private string _icon;

    public Glyph(string icon, double size, Brush? color = null)
    {
        _icon = icon;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        if (color != null) SetValue(ForegroundProperty, color);
    }

    public string Icon { get => _icon; set { if (_icon == value) return; _icon = value; InvalidateVisual(); } }
    public Brush Color { set => SetValue(ForegroundProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (!Cache.TryGetValue(_icon, out var g)) { g = Geometry.Parse(Icons.Paths[_icon]); g.Freeze(); Cache[_icon] = g; }
        dc.PushTransform(new ScaleTransform(Width / 24, Height / 24));
        dc.DrawGeometry((Brush)GetValue(ForegroundProperty), null, g);
        dc.Pop();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) => null;
}

/// <summary>Il + che diventa spunta, come su Netflix: i due tratti ruotano e si allungano al loro posto.</summary>
internal sealed class ListMark : FrameworkElement
{
    private static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(ListMark),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public ListMark(bool on)
    {
        Width = Height = 22;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        SetValue(AtProperty, on ? 1d : 0d);
    }

    public void Set(bool on) => BeginAnimation(AtProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromSeconds(.38)) { EasingFunction = new BackEase { Amplitude = .5, EasingMode = EasingMode.EaseOut } });

    protected override void OnRender(DrawingContext dc)
    {
        var p = (double)GetValue(AtProperty);
        var pen = new Pen(Nx.Text, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        Point At(double x, double y, double x1, double y1) => new(x + (x1 - x) * p, y + (y1 - y) * p);
        dc.PushTransform(new ScaleTransform(Width / 24, Height / 24));
        dc.DrawLine(pen, At(5, 12, 4.2, 12.8), At(19, 12, 9, 17.6));
        dc.DrawLine(pen, At(12, 19, 9, 17.6), At(12, 5, 20, 6.6));
        dc.Pop();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) => null;
}

/// <summary>Un riquadro che si può premere: mouse, Invio e Spazio, col nome per i lettori dello schermo. Con Hold anche tenendo premuto.</summary>
internal sealed class Tap : Border
{
    private static readonly Style Ring = FocusStyle(-4, 8);
    private Brush _normal = Brushes.Transparent;
    private bool _down;
    private DispatcherTimer? _held;

    public Tap(Action click, string? name = null)
    {
        Click = click;
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = Ring;
        Background = _normal;
        if (name != null) AutomationProperties.SetName(this, name);
    }

    public Action Click { get; set; }
    /// <summary>Tenendo premuto, col tasto destro o col tasto Menu: al posto del clic.</summary>
    public Action? Hold { get; set; }
    public Brush Normal { get => _normal; set { _normal = value; if (!IsMouseOver) Background = value; } }
    public Brush? Hover { get; set; }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); if (Hover != null) Background = Hover; }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _down = false; Background = _normal; }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _down = true;
        e.Handled = true;
        if (Hold == null) return;
        _held?.Stop();
        _held = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _held.Tick += (_, _) => { _held.Stop(); if (_down) { _down = false; Hold(); } };
        _held.Start();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (Hold == null) return;
        e.Handled = true;
        Hold();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _held?.Stop();
        if (!_down) return;
        _down = false;
        e.Handled = true;
        Click();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Apps && Hold != null) { e.Handled = true; Hold(); return; }
        if (e.Key is not (Key.Enter or Key.Space) || e.OriginalSource != this) return;
        e.Handled = true;
        Click();
    }

    private static Style FocusStyle(double margin, double radius)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(BorderBrushProperty, Nx.Text);
        border.SetValue(BorderThicknessProperty, new Thickness(2));
        border.SetValue(CornerRadiusProperty, new CornerRadius(radius));
        border.SetValue(MarginProperty, new Thickness(margin));
        var s = new Style();
        s.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = border }));
        return s;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TapPeer(this, () => Click());
    /// <summary>Per le schede: dentro il bordo, perché il loro ritaglio taglierebbe quello fuori.</summary>
    public static Style CardRing { get; } = FocusStyle(0, 12);
}

internal sealed class TapPeer(FrameworkElement owner, Action click) : FrameworkElementAutomationPeer(owner), IInvokeProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
    protected override string GetClassNameCore() => nameof(Tap);
    public override object GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
    public void Invoke() => Owner.Dispatcher.BeginInvoke(click);
}

/// <summary>Un pezzo di pagina di altezza nota (NaN = si misura): la chiave dice anche il contenuto, uguale = si riusa.</summary>
internal sealed record Block(string Key, double Height, Func<FrameworkElement> Build);

/// <summary>Costruisce solo i pezzi vicini allo schermo: una lista può avere cento categorie e cinquantamila titoli.</summary>
internal sealed class BlockPanel : Panel
{
    private readonly Dictionary<string, FrameworkElement> _built = [];
    private IReadOnlyList<Block> _blocks = [];
    private double[] _tops = [0];
    private double _from, _to = 2000;

    public void Set(IReadOnlyList<Block> blocks, double width)
    {
        _blocks = blocks;
        var keys = blocks.Select(b => b.Key).ToHashSet();
        foreach (var k in _built.Keys.Where(k => !keys.Contains(k)).ToList()) Discard(k);
        _tops = new double[blocks.Count + 1];
        for (var i = 0; i < blocks.Count; i++)
        {
            var h = blocks[i].Height;
            if (double.IsNaN(h))
            {
                var e = Need(blocks[i]);
                e.Measure(new Size(width, double.PositiveInfinity));
                h = e.DesiredSize.Height;
            }
            _tops[i + 1] = _tops[i] + h;
        }
        Realize();
        InvalidateMeasure();
    }

    public void Look(double offset, double height)
    {
        (_from, _to) = (offset - 700, offset + height + 700);
        if (Realize()) InvalidateMeasure();
    }

    public double TopOf(int i) => i >= 0 && i < _tops.Length ? _tops[i] : 0;

    private bool Realize()
    {
        var changed = false;
        for (var i = First(_from); i < _blocks.Count && _tops[i] < _to; i++)
            if (!_built.ContainsKey(_blocks[i].Key)) { Need(_blocks[i]); changed = true; }
        // Lontani tre schermate si buttano via: le immagini tornano dalla memoria o dal disco.
        if (_built.Count < 40) return changed;
        for (var i = 0; i < _blocks.Count; i++)
            if ((_tops[i + 1] < _from - 2500 || _tops[i] > _to + 2500) && !double.IsNaN(_blocks[i].Height) && _built.ContainsKey(_blocks[i].Key)) { Discard(_blocks[i].Key); changed = true; }
        return changed;
    }

    private int First(double y)
    {
        var i = Array.BinarySearch(_tops, y);
        return Math.Max(0, i >= 0 ? i : ~i - 1);
    }

    private FrameworkElement Need(Block b)
    {
        if (_built.TryGetValue(b.Key, out var e)) return e;
        e = b.Build();
        _built[b.Key] = e;
        Children.Add(e);
        return e;
    }

    private void Discard(string key)
    {
        Children.Remove(_built[key]);
        _built.Remove(key);
    }

    protected override Size MeasureOverride(Size s)
    {
        for (var i = 0; i < _blocks.Count; i++)
            if (_built.TryGetValue(_blocks[i].Key, out var e)) e.Measure(new Size(s.Width, _tops[i + 1] - _tops[i]));
        return new Size(double.IsInfinity(s.Width) ? 0 : s.Width, _tops[^1]);
    }

    protected override Size ArrangeOverride(Size s)
    {
        for (var i = 0; i < _blocks.Count; i++)
            if (_built.TryGetValue(_blocks[i].Key, out var e)) e.Arrange(new Rect(0, _tops[i], s.Width, _tops[i + 1] - _tops[i]));
        return s;
    }
}

/// <summary>Scorrimento morbido con la rotellina, come nel browser.</summary>
internal sealed class SmoothScroll : ScrollViewer
{
    private double _target;
    private bool _running;

    public SmoothScroll()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        PanningMode = PanningMode.VerticalOnly;
        Template = Over();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>La barra sta sopra la pagina: non le toglie larghezza.</summary>
    private static ControlTemplate Over()
    {
        var bar = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ScrollBar), "PART_VerticalScrollBar");
        bar.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Right);
        bar.SetValue(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new TemplateBindingExtension(ScrollableHeightProperty));
        bar.SetValue(System.Windows.Controls.Primitives.ScrollBar.ViewportSizeProperty, new TemplateBindingExtension(ViewportHeightProperty));
        bar.SetValue(VisibilityProperty, new TemplateBindingExtension(ComputedVerticalScrollBarVisibilityProperty));
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new System.Windows.Data.Binding(nameof(VerticalOffset)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent, Mode = System.Windows.Data.BindingMode.OneWay });
        var g = new FrameworkElementFactory(typeof(Grid));
        g.AppendChild(new FrameworkElementFactory(typeof(ScrollContentPresenter), "PART_ScrollContentPresenter"));
        g.AppendChild(bar);
        return new ControlTemplate(typeof(SmoothScroll)) { VisualTree = g };
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        Wheel(e.Delta);
    }

    public void Wheel(int delta) => By(-delta * .9);
    public void By(double d) => To((_running ? _target : VerticalOffset) + d);

    public void To(double y)
    {
        _target = Math.Clamp(y, 0, ScrollableHeight);
        if (_running) return;
        _running = true;
        CompositionTarget.Rendering += Step;
    }

    private void Step(object? sender, EventArgs e)
    {
        var d = _target - VerticalOffset;
        if (Math.Abs(d) < .6) { ScrollToVerticalOffset(_target); Stop(); return; }
        ScrollToVerticalOffset(VerticalOffset + d * .22);
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= Step;
    }
}

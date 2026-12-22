using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace UltraFastRawCuller.App.Controls;

/// <summary>
/// Schlanke Linien-Icons im Quittly-Stil (24er-Raster, Strichstärke 1,8, runde Enden).
/// Zeichnet direkt per OnRender – keine Bilder, keine Schriftart, minimaler Overhead.
/// Die Farbe kommt aus <see cref="Foreground"/> und wird wie Text vererbt (weiß in Primär-Buttons usw.).
/// </summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
        nameof(StrokeWidth), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(1.8, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(
        nameof(Filled), typeof(bool), typeof(Icon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(Icon),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double StrokeWidth
    {
        get => (double)GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    /// <summary>Fläche zusätzlich füllen (z. B. aktiver Favoriten-Stern).</summary>
    public bool Filled
    {
        get => (bool)GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    static Icon()
    {
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(false));
        VerticalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(VerticalAlignment.Center));
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override Size ArrangeOverride(Size finalSize) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        IconGlyph? glyph = Icons.Get(Kind);
        if (glyph is null)
            return;

        Brush brush = Foreground ?? Brushes.Gray;
        double scale = Size / 24.0;
        var pen = new Pen(brush, StrokeWidth)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Filled || glyph.FillAlways ? brush : null, glyph.FillAlways ? null : pen, glyph.Geometry);
        dc.Pop();
    }
}

public sealed record IconGlyph(Geometry Geometry, bool FillAlways);

/// <summary>Icon-Bibliothek (Pfade im 24×24-Raster, angelehnt an Quittly/Lucide).</summary>
public static class Icons
{
    private static readonly Dictionary<string, IconGlyph> Cache = new(StringComparer.OrdinalIgnoreCase);

    private const string FolderPath =
        "M 3 6.5 A 1.5 1.5 0 0 1 4.5 5 L 9 5 L 11 7.5 L 19.5 7.5 A 1.5 1.5 0 0 1 21 9 L 21 18 " +
        "A 1.5 1.5 0 0 1 19.5 19.5 L 4.5 19.5 A 1.5 1.5 0 0 1 3 18 Z";

    public static IconGlyph? Get(string? kind)
    {
        if (string.IsNullOrEmpty(kind))
            return null;
        if (Cache.TryGetValue(kind, out IconGlyph? glyph))
            return glyph;

        glyph = Build(kind);
        if (glyph is not null)
        {
            glyph.Geometry.Freeze();
            Cache[kind] = glyph;
        }
        return glyph;
    }

    private static IconGlyph? Build(string kind) => kind.ToLowerInvariant() switch
    {
        "folder" => Stroke(P(FolderPath)),
        "folder-move" => Stroke(P(FolderPath), P("M 9.5 13.5 L 15 13.5 M 13 11.5 L 15 13.5 L 13 15.5")),
        "folder-open" => Stroke(P("M 3 18 L 3 6.5 A 1.5 1.5 0 0 1 4.5 5 L 9 5 L 11 7.5 L 18 7.5 A 1.5 1.5 0 0 1 19.5 9 L 19.5 10.5"),
                                P("M 3 18 L 6 11.5 A 1.5 1.5 0 0 1 7.4 10.5 L 20.5 10.5 A 1 1 0 0 1 21.4 11.9 L 18.6 18.4 A 1.5 1.5 0 0 1 17.2 19.5 L 4.5 19.5 A 1.5 1.5 0 0 1 3 18 Z")),
        "star" => Stroke(P("M 12 3 L 14.8 8.7 L 21 9.6 L 16.5 14 L 17.5 20.2 L 12 17.3 L 6.5 20.2 L 7.5 14 L 3 9.6 L 9.2 8.7 Z")),
        "clock" => Stroke(C(12, 12, 9), P("M 12 7 L 12 12 L 15.5 14")),
        "check" => Stroke(P("M 20 6 L 9 17 L 4 12")),
        "x" => Stroke(P("M 18 6 L 6 18 M 6 6 L 18 18")),
        "maybe" => Stroke(P("M 8.8 8.8 A 3.3 3.3 0 1 1 13.6 11.8 C 12.6 12.4 12 13.1 12 14.6"), P("M 12 18.6 L 12 18.7")),
        "undo" => Stroke(P("M 9 14 L 4 9 L 9 4 M 4 9 L 14.5 9 A 5.5 5.5 0 0 1 14.5 20 L 11 20")),
        "bolt" => Stroke(P("M 13 2 L 4 14 L 12 14 L 11 22 L 20 10 L 12 10 Z")),
        "external" => Stroke(P("M 14 4 L 20 4 L 20 10 M 20 4 L 11 13 M 18 14 L 18 19 A 1 1 0 0 1 17 20 L 5 20 A 1 1 0 0 1 4 19 L 4 7 A 1 1 0 0 1 5 6 L 10 6")),
        "settings" => Stroke(C(12, 12, 3), P("M 12 2 L 12 5 M 12 19 L 12 22 M 2 12 L 5 12 M 19 12 L 22 12 M 4.9 4.9 L 7 7 M 17 17 L 19.1 19.1 M 4.9 19.1 L 7 17 M 17 7 L 19.1 4.9")),
        "sun" => Stroke(C(12, 12, 4), P("M 12 2 L 12 4 M 12 20 L 12 22 M 2 12 L 4 12 M 20 12 L 22 12 M 4.9 4.9 L 6.3 6.3 M 17.7 17.7 L 19.1 19.1 M 4.9 19.1 L 6.3 17.7 M 17.7 6.3 L 19.1 4.9")),
        "moon" => Stroke(P("M 20.5 13.5 A 8.5 8.5 0 1 1 10.5 3.5 A 6.5 6.5 0 0 0 20.5 13.5 Z")),
        "grid" => Stroke(R(3, 3, 7, 9, 1.5), R(14, 3, 7, 5, 1.5), R(14, 12, 7, 9, 1.5), R(3, 16, 7, 5, 1.5)),
        "trash" => Stroke(P("M 4 7 L 20 7 M 9 7 L 9 4 L 15 4 L 15 7 M 6 7 L 7 20 L 17 20 L 18 7 M 10 11 L 10 16 M 14 11 L 14 16")),
        "image" => Stroke(R(3, 4, 18, 16, 2), C(9, 10, 2), P("M 21 17 L 16 12 L 8 20")),
        "chevron-right" => Stroke(P("M 9 6 L 15 12 L 9 18")),
        "chevron-down" => Stroke(P("M 6 9 L 12 15 L 18 9")),
        "chevron-left" => Stroke(P("M 15 6 L 9 12 L 15 18")),
        "arrow-left" => Stroke(P("M 19 12 L 5 12 M 11 6 L 5 12 L 11 18")),
        "arrow-right" => Stroke(P("M 5 12 L 19 12 M 13 6 L 19 12 L 13 18")),
        "clear" => Stroke(C(12, 12, 9), P("M 5.6 5.6 L 18.4 18.4")),
        "tag" => Stroke(P("M 3 12 L 3 4 A 1 1 0 0 1 4 3 L 12 3 L 21 12 L 12 21 Z"), C(7.5, 7.5, 1.3)),
        "drive" => Stroke(R(3, 13, 18, 7, 2), P("M 3 13 L 6 5 L 18 5 L 21 13 M 16.5 16.5 L 17 16.5")),
        "monitor" => Stroke(R(3, 4, 18, 12, 1.5), P("M 8 20 L 16 20 M 12 16 L 12 20")),
        "download" => Stroke(P("M 12 3 L 12 15 M 7 10 L 12 15 L 17 10 M 5 21 L 19 21")),
        "home" => Stroke(P("M 3 11 L 12 3 L 21 11 M 5 9.5 L 5 21 L 19 21 L 19 9.5")),
        "plus" => Stroke(P("M 12 5 L 12 19 M 5 12 L 19 12")),
        "dots" => Fill(C(5, 12, 1.6), C(12, 12, 1.6), C(19, 12, 1.6)),
        "check-square" => Stroke(R(3, 3, 18, 18, 3), P("M 8 12 L 11 15 L 16 9")),
        "square" => Stroke(R(3, 3, 18, 18, 3)),
        "info" => Stroke(C(12, 12, 9), P("M 12 11 L 12 16 M 12 8 L 12 8.01")),
        "search" => Stroke(C(11, 11, 7), P("M 16.5 16.5 L 21 21")),
        "refresh" => Stroke(P("M 20 11 A 8 8 0 1 0 18 16.5 M 20 5 L 20 11 L 14 11")),
        "fullscreen" => Stroke(P("M 4 9 L 4 4 L 9 4 M 15 4 L 20 4 L 20 9 M 20 15 L 20 20 L 15 20 M 9 20 L 4 20 L 4 15")),
        "sort" => Stroke(P("M 7 20 L 7 5 M 3 9 L 7 5 L 11 9 M 17 4 L 17 19 M 13 15 L 17 19 L 21 15")),
        "camera" => Stroke(P("M 4 8 L 7 8 L 9 5 L 15 5 L 17 8 L 20 8 L 20 19 L 4 19 Z"), C(12, 13, 3.5)),
        "keyboard" => Stroke(R(2, 6, 20, 12, 2), P("M 6 10 L 6.01 10 M 10 10 L 10.01 10 M 14 10 L 14.01 10 M 18 10 L 18.01 10 M 7 14 L 17 14")),
        "eye" => Stroke(P("M 2 12 C 4.5 7 8 5 12 5 C 16 5 19.5 7 22 12 C 19.5 17 16 19 12 19 C 8 19 4.5 17 2 12 Z"), C(12, 12, 3)),
        "layers" => Stroke(P("M 12 3 L 21 8 L 12 13 L 3 8 Z M 3 12.5 L 12 17.5 L 21 12.5 M 3 17 L 12 22 L 21 17")),
        _ => null,
    };

    private static Geometry P(string data) => Geometry.Parse(data);

    private static Geometry C(double cx, double cy, double r) => new EllipseGeometry(new Point(cx, cy), r, r);

    private static Geometry R(double x, double y, double w, double h, double radius) =>
        new RectangleGeometry(new Rect(x, y, w, h), radius, radius);

    private static IconGlyph Stroke(params Geometry[] parts) => new(Group(parts), false);

    private static IconGlyph Fill(params Geometry[] parts) => new(Group(parts), true);

    private static Geometry Group(Geometry[] parts)
    {
        if (parts.Length == 1)
            return parts[0];
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (Geometry part in parts)
            group.Children.Add(part);
        return group;
    }

    internal static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);
}

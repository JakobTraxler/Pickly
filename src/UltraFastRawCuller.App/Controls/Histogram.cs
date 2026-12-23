using System.Windows;
using System.Windows.Media;

namespace UltraFastRawCuller.App.Controls;

/// <summary>Kleines RGB-Histogramm für die Infospalte.</summary>
public sealed class Histogram : FrameworkElement
{
    private static readonly Brush[] Fills = { Fill(0xE5, 0x48, 0x4D), Fill(0x30, 0xA4, 0x6C), Fill(0x3B, 0x82, 0xF6) };

    public static readonly DependencyProperty BinsProperty = DependencyProperty.Register(
        nameof(Bins), typeof(double[][]), typeof(Histogram), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[][]? Bins
    {
        get => (double[][]?)GetValue(BinsProperty);
        set => SetValue(BinsProperty, value);
    }

    private static Brush Fill(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x78, r, g, b));
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Bins is not { Length: 3 } bins || ActualWidth < 4 || ActualHeight < 4)
            return;
        double w = ActualWidth, h = ActualHeight;
        for (int c = 0; c < 3; c++)
        {
            double[] values = bins[c];
            var geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(new Point(0, h), true, true);
                for (int i = 0; i < values.Length; i++)
                    context.LineTo(new Point(w * i / (values.Length - 1), h - h * Math.Sqrt(values[i])), true, false);
                context.LineTo(new Point(w, h), true, false);
            }
            geometry.Freeze();
            dc.DrawGeometry(Fills[c], null, geometry);
        }
    }
}

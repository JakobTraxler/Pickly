using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.App.Views;

public partial class SpeedView : UserControl
{
    private MainViewModel? _vm;
    private Point? _panStart;
    private Vector _panOrigin;

    // Lupe (Z halten)
    private bool _loupeActive;
    private bool _loupeWasZoomed;
    private DateTime _loupeStart;

    public SpeedView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Attach(e.NewValue as MainViewModel);
        Timeline.SizeChanged += (_, _) => UpdateSlotCount();
        SizeChanged += (_, _) => UpdateSlotCount();
        TimelineGrip.DragDelta += OnGripDrag;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                UpdateKeyLabels();
                UpdateSlotCount();
            }
        };
    }

    public void FocusImage() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus());

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.RatingFlash -= OnRatingFlash;
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.SettingsApplied -= UpdateKeyLabels;
        }
        _vm = vm;
        if (_vm is not null)
        {
            _vm.RatingFlash += OnRatingFlash;
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.SettingsApplied += UpdateKeyLabels;
            UpdateSlotCount();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.TimelineHeight):
                UpdateSlotCount();
                break;
            case nameof(MainViewModel.ZoomFactor):
                OnZoomChanged();
                break;
            case nameof(MainViewModel.FullStatus):
                // Volle Auflösung (42 MP): einfache Skalierung zeichnet auch ohne Grafikkarte flüssig.
                RenderOptions.SetBitmapScalingMode(MainImage,
                    _vm?.CurrentPhoto?.IsFullLoaded == true ? BitmapScalingMode.LowQuality : BitmapScalingMode.HighQuality);
                break;
        }
    }

    // ================================================================== Timeline

    /// <summary>So viele Slots, wie in die Breite passen (2 vergangene + aktuelles + kommende).</summary>
    private void UpdateSlotCount()
    {
        if (_vm is null || ActualWidth <= 0)
            return;
        double slot = _vm.TimelineSlotWidth + 8;
        int count = (int)Math.Floor((ActualWidth - 24) / slot);
        _vm.SetTimelineSlotCount(count);
    }

    private void OnGripDrag(object sender, DragDeltaEventArgs e)
    {
        if (_vm is null)
            return;
        _vm.TimelineHeight = (int)Math.Round(_vm.TimelineHeight - e.VerticalChange);
    }

    private void UpdateKeyLabels()
    {
        AppSettings s = App.Settings;
        PickKey.Text = Label(KeyAction.RatePick, "↑");
        RejectKey.Text = Label(KeyAction.RateReject, "↓");
        MaybeKey.Text = Label(KeyAction.RateMaybe, "S");

        // bis zu zwei Tasten anzeigen, z. B. „↑ / D“
        string Label(KeyAction action, string fallback)
        {
            List<string> keys = s.KeyBindings
                .Where(b => b.Action == action.ToString())
                .OrderBy(b => b.Key is "Up" or "Down" ? 0 : 1)
                .Select(b => KeyGestureMap.Format(b.Key, b.Modifiers))
                .Take(2).ToList();
            return keys.Count == 0 ? fallback : string.Join(" / ", keys);
        }
    }

    // ================================================================== Aufblinken

    private void OnRatingFlash(PhotoRating rating)
    {
        string brushKey;
        switch (rating)
        {
            case PhotoRating.Pick:
                FlashIcon.Kind = "check";
                brushKey = "Pick";
                break;
            case PhotoRating.Reject:
                FlashIcon.Kind = "x";
                brushKey = "Reject";
                break;
            case PhotoRating.Maybe:
                FlashIcon.Kind = "maybe";
                brushKey = "Maybe";
                break;
            default:
                FlashIcon.Kind = "undo";
                brushKey = "TextSecondary";
                break;
        }
        Flash.SetResourceReference(Border.BackgroundProperty, brushKey);

        // Kurz und dezent: blockiert nichts, die nächste Taste geht sofort.
        var duration = new Duration(TimeSpan.FromMilliseconds(380));
        var fade = new DoubleAnimation(0.85, 0, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        var grow = new DoubleAnimation(0.8, 1.15, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        Flash.BeginAnimation(OpacityProperty, fade);
        FlashScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        FlashScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    // ================================================================== Zoom & Verschieben

    private void OnZoomChanged()
    {
        if (_vm is null)
            return;
        if (_vm.ZoomFactor <= 1.0)
        {
            PanTransform.X = 0;
            PanTransform.Y = 0;
            ZoomBadge.Visibility = Visibility.Collapsed;
            ImageHost.Cursor = null;
        }
        else
        {
            // Wie in Lightroom: 100 % = ein Bildpunkt der Kamera auf einem Bildschirmpunkt.
            double shown = Math.Max(MainImage.ActualWidth, MainImage.ActualHeight) * VisualTreeHelper.GetDpi(this).DpiScaleX;
            double percent = _vm.FullLongSide > 0 && shown > 0 ? _vm.ZoomFactor * shown / _vm.FullLongSide : _vm.ZoomFactor;
            ZoomText.Text = $"{percent * 100:0} %";
            ZoomBadge.Visibility = Visibility.Visible;
            ImageHost.Cursor = Cursors.SizeAll;
            ClampPan();
        }
    }

    private void OnImageWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm is null)
            return;
        if (e.Delta > 0) _vm.ZoomIn(); else _vm.ZoomOut();
        e.Handled = true;
    }

    private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null)
            return;

        if (e.ClickCount >= 2)
        {
            _vm.ToggleZoom();
            e.Handled = true;
            return;
        }

        if (_vm.ZoomFactor > 1.0)
        {
            _panStart = e.GetPosition(ImageHost);
            _panOrigin = new Vector(PanTransform.X, PanTransform.Y);
            ImageHost.CaptureMouse();
            e.Handled = true;
        }
    }

    // ================================================================== Lupe

    /// <summary>Z gedrückt: Stelle unter der Maus vergrößern (folgt der Maus, solange gehalten).</summary>
    public void LoupeDown()
    {
        if (_vm is null || _loupeActive)
            return;
        _loupeStart = DateTime.UtcNow;
        _loupeWasZoomed = _vm.ZoomFactor > 1.0;
        if (_loupeWasZoomed)
            return; // war schon gezoomt -> beim Loslassen wird zurückgesetzt
        _loupeActive = true;
        _vm.ZoomFactor = PixelZoom();
        FocusLoupe(Mouse.GetPosition(ImageHost));
    }

    /// <summary>Zoomfaktor für 100 % (ein Bildpunkt = ein Bildschirmpunkt); ohne bekannte Bildgröße 3-fach.</summary>
    private double PixelZoom()
    {
        double shown = Math.Max(MainImage.ActualWidth, MainImage.ActualHeight) * VisualTreeHelper.GetDpi(this).DpiScaleX;
        int full = _vm?.FullLongSide ?? 0;
        return full > 0 && shown > 0 ? Math.Clamp(full / shown, 2.0, 8.0) : 3.0;
    }

    /// <summary>Z losgelassen: kurz getippt = Zoom bleibt (bzw. wird ausgeschaltet), gehalten = zurück.</summary>
    public void LoupeUp()
    {
        if (_vm is null)
            return;
        bool tapped = (DateTime.UtcNow - _loupeStart).TotalMilliseconds < 250;
        bool wasActive = _loupeActive;
        _loupeActive = false;

        if (_loupeWasZoomed)
            _vm.ZoomFactor = 1.0;      // Tippen bei gezoomtem Bild = Zoom aus
        else if (wasActive && !tapped)
            _vm.ZoomFactor = 1.0;      // Lupe gehalten -> zurück
        // kurz getippt: Zoom bleibt an der Stelle stehen (wie früher „Z = Zoom“)
        _loupeWasZoomed = false;
    }

    /// <summary>Lupe abbrechen (z. B. Fenster verliert den Fokus, während Z gehalten wird).</summary>
    public void CancelLoupe()
    {
        if (!_loupeActive || _vm is null)
            return;
        _loupeActive = false;
        _vm.ZoomFactor = 1.0;
    }

    /// <summary>Verschiebt so, dass der Bildpunkt unter der Maus unter der Maus bleibt.</summary>
    private void FocusLoupe(Point mouse)
    {
        if (_vm is null)
            return;
        if (mouse.X < 0 || mouse.Y < 0 || mouse.X > ImageHost.ActualWidth || mouse.Y > ImageHost.ActualHeight)
            mouse = new Point(ImageHost.ActualWidth / 2, ImageHost.ActualHeight / 2);
        double zoom = _vm.ZoomFactor;
        // Bild ist im Host zentriert, Skalierung um die Bildmitte: q' = c + s·(q − c) + T  ->  T = (p − c)·(1 − s)
        PanTransform.X = (mouse.X - ImageHost.ActualWidth / 2) * (1 - zoom);
        PanTransform.Y = (mouse.Y - ImageHost.ActualHeight / 2) * (1 - zoom);
        ClampPan();
    }

    private void OnImageMouseMove(object sender, MouseEventArgs e)
    {
        if (_loupeActive)
        {
            FocusLoupe(e.GetPosition(ImageHost));
            return;
        }
        if (_panStart is not { } start)
            return;
        Vector delta = e.GetPosition(ImageHost) - start;
        PanTransform.X = _panOrigin.X + delta.X;
        PanTransform.Y = _panOrigin.Y + delta.Y;
        ClampPan();
    }

    private void OnImageMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_panStart is null)
            return;
        _panStart = null;
        ImageHost.ReleaseMouseCapture();
    }

    private void ClampPan()
    {
        if (_vm is null)
            return;
        double zoom = _vm.ZoomFactor;
        double maxX = MainImage.ActualWidth * (zoom - 1) / 2;
        double maxY = MainImage.ActualHeight * (zoom - 1) / 2;
        PanTransform.X = Math.Clamp(PanTransform.X, -maxX, maxX);
        PanTransform.Y = Math.Clamp(PanTransform.Y, -maxY, maxY);
    }
}

using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Themes;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Integration;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Updates;

namespace UltraFastRawCuller.App.ViewModels;

public sealed record AccentSwatch(string Name, string Hex, Brush Brush);

/// <summary>Einstellungen – bearbeitet eine Kopie, übernommen wird erst mit „Speichern“.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _original;
    private readonly AppSettings _draft;
    private KeyAction? _captureTarget;

    private readonly Action<UpdateInfo>? _offerUpdate;
    private string _updateStatus = "Installiert: Version " + UpdateService.Format(MainViewModel.AppVersion);

    public SettingsViewModel(AppSettings settings, Action<UpdateInfo>? offerUpdate = null)
    {
        _offerUpdate = offerUpdate;
        CheckUpdateCommand = new AsyncRelayCommand(CheckUpdateAsync);
        _original = settings;
        _draft = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        _draft.KeyBindings = settings.KeyBindings.Select(b => new Core.Configuration.KeyBinding
        {
            Action = b.Action, Key = b.Key, Modifiers = b.Modifiers,
        }).ToList();

        KeyBindingRows = new ObservableCollection<KeyBindingRow>(Enum.GetValues<KeyAction>().Select(a => new KeyBindingRow(this, a)));
        AccentSwatches = ThemeManager.AccentSchemes.Select(s =>
        {
            var brush = new SolidColorBrush(ThemeManager.ParseColor(s.Hex) ?? Colors.Gray);
            brush.Freeze();
            return new AccentSwatch(s.Name, s.Hex, brush);
        }).ToList();

        BrowseEditorCommand = new RelayCommand(BrowseEditor);
        ResetEditorCommand = new RelayCommand(() => { EditorPath = ""; });
        SelectAccentCommand = new RelayCommand<AccentSwatch>(s => { if (s is not null) Accent = s.Hex; });
        ResetKeysCommand = new RelayCommand(() =>
        {
            _draft.KeyBindings = Core.Configuration.KeyBinding.CreateDefaults();
            foreach (KeyBindingRow row in KeyBindingRows)
                row.Refresh();
        });
    }

    /// <summary>Kopie in die echten Einstellungen übernehmen.</summary>
    public void Commit()
    {
        foreach (PropertyInfo property in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.CanRead && property.CanWrite)
                property.SetValue(_original, property.GetValue(_draft));
        }
        _original.Normalize();
    }

    public ObservableCollection<KeyBindingRow> KeyBindingRows { get; }
    public IReadOnlyList<AccentSwatch> AccentSwatches { get; }

    public ICommand BrowseEditorCommand { get; }
    public ICommand ResetEditorCommand { get; }
    public ICommand SelectAccentCommand { get; }
    public ICommand ResetKeysCommand { get; }
    public ICommand CheckUpdateCommand { get; }

    public event EventHandler? CaptureRequested;

    // --- Performance
    public PreviewSize PreviewSize { get => _draft.PreviewSize; set { _draft.PreviewSize = value; OnPropertyChanged(); } }
    public int RamCacheMb { get => _draft.RamCacheMb; set { _draft.RamCacheMb = Math.Clamp(value, 256, 16384); OnPropertyChanged(); } }
    public int PreloadAhead { get => _draft.PreloadAhead; set { _draft.PreloadAhead = Math.Clamp(value, 1, 40); OnPropertyChanged(); } }
    public int PreloadBack { get => _draft.PreloadBack; set { _draft.PreloadBack = Math.Clamp(value, 0, 10); OnPropertyChanged(); } }
    public int WorkerCount { get => _draft.WorkerCount; set { _draft.WorkerCount = Math.Clamp(value, 0, 16); OnPropertyChanged(); OnPropertyChanged(nameof(WorkerCountText)); } }
    public string WorkerCountText => _draft.WorkerCount == 0 ? $"Auto ({_draft.ResolvedWorkerCount})" : _draft.WorkerCount.ToString();
    public bool SoftwareRendering { get => _draft.SoftwareRendering; set { _draft.SoftwareRendering = value; OnPropertyChanged(); } }

    // --- Updates
    public bool CheckForUpdates { get => _draft.CheckForUpdates; set { _draft.CheckForUpdates = value; OnPropertyChanged(); } }
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }

    private async Task CheckUpdateAsync()
    {
        UpdateStatus = "Suche …";
        try
        {
            UpdateInfo? latest = await UpdateService.GetLatestAsync(MainViewModel.AppVersion);
            if (latest is not null && UpdateService.IsNewer(latest.Version, MainViewModel.AppVersion))
            {
                _offerUpdate?.Invoke(latest);
                UpdateStatus = $"Version {latest.VersionText} ist da. Aktualisieren kannst du links in der Seitenleiste.";
            }
            else
            {
                UpdateStatus = $"Du hast die neueste Version ({UpdateService.Format(MainViewModel.AppVersion)}).";
            }
        }
        catch (Exception)
        {
            UpdateStatus = "GitHub ist gerade nicht erreichbar. Bitte später nochmal versuchen.";
        }
    }

    // --- Oberfläche
    public ThemeMode Theme { get => _draft.Theme; set { _draft.Theme = value; OnPropertyChanged(); } }
    public string Accent { get => _draft.Accent; set { _draft.Accent = value; OnPropertyChanged(); } }
    public int TimelineHeight { get => _draft.TimelineHeight; set { _draft.TimelineHeight = Math.Clamp(value, 60, 400); OnPropertyChanged(); } }
    public int ThumbnailSize { get => _draft.ThumbnailSize; set { _draft.ThumbnailSize = Math.Clamp(value, 120, 1000); OnPropertyChanged(); } }
    public bool ShowFileNames { get => _draft.ShowFileNames; set { _draft.ShowFileNames = value; OnPropertyChanged(); } }

    // --- Bedienung
    public bool AutoAdvance { get => _draft.AutoAdvance; set { _draft.AutoAdvance = value; OnPropertyChanged(); } }
    public bool ConfirmDelete { get => _draft.ConfirmDelete; set { _draft.ConfirmDelete = value; OnPropertyChanged(); } }
    public EndOfFolderBehavior EndOfFolderBehavior { get => _draft.EndOfFolderBehavior; set { _draft.EndOfFolderBehavior = value; OnPropertyChanged(); } }

    public int SeriesGapSeconds
    {
        get => _draft.SeriesGapSeconds;
        set { _draft.SeriesGapSeconds = Math.Clamp(value, 0, 10); OnPropertyChanged(); OnPropertyChanged(nameof(SeriesGapText)); }
    }
    public string SeriesGapText => _draft.SeriesGapSeconds == 0 ? "aus" : $"{_draft.SeriesGapSeconds} s";

    // --- Aussortieren
    public string PickFolderName { get => _draft.PickFolderName; set { _draft.PickFolderName = value; OnPropertyChanged(); } }
    public string RejectFolderName { get => _draft.RejectFolderName; set { _draft.RejectFolderName = value; OnPropertyChanged(); } }
    public bool MoveCompanions { get => _draft.MoveCompanions; set { _draft.MoveCompanions = value; OnPropertyChanged(); } }
    public int XmpPickRating { get => _draft.XmpPickRating; set { _draft.XmpPickRating = Math.Clamp(value, 1, 5); OnPropertyChanged(); } }

    // --- Lightroom
    public string EditorPath
    {
        get => _draft.EditorPath;
        set
        {
            _draft.EditorPath = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(DetectedEditorText));
        }
    }

    public string DetectedEditorText
    {
        get
        {
            EditorInfo info = EditorLauncher.Detect(_draft.EditorPath);
            return info.Kind == EditorKind.None
                ? "Kein Lightroom gefunden – bitte „Durchsuchen …“ wählen."
                : $"{info.DisplayName}  ·  {info.Path}";
        }
    }

    public IReadOnlyList<Option<PreviewSize>> PreviewSizeOptions { get; } = new[]
    {
        new Option<PreviewSize>("480p – am schnellsten", PreviewSize.P480),
        new Option<PreviewSize>("720p – empfohlen", PreviewSize.P720),
        new Option<PreviewSize>("1080p", PreviewSize.P1080),
        new Option<PreviewSize>("1440p", PreviewSize.P1440),
        new Option<PreviewSize>("Automatisch (Bildschirm)", PreviewSize.Auto),
    };

    public IReadOnlyList<Option<ThemeMode>> ThemeOptions { get; } = new[]
    {
        new Option<ThemeMode>("Hell", ThemeMode.Light),
        new Option<ThemeMode>("Dunkel", ThemeMode.Dark),
        new Option<ThemeMode>("Wie Windows", ThemeMode.System),
    };

    public IReadOnlyList<Option<EndOfFolderBehavior>> EndBehaviorOptions { get; } = new[]
    {
        new Option<EndOfFolderBehavior>("Am Ende „Fertig“ anzeigen", EndOfFolderBehavior.Stop),
        new Option<EndOfFolderBehavior>("Zum Anfang springen", EndOfFolderBehavior.Wrap),
    };

    public IReadOnlyList<Option<int>> StarOptions { get; } = Enumerable.Range(1, 5)
        .Select(i => new Option<int>(new string('★', i), i)).ToList();

    private void BrowseEditor()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Bearbeitungsprogramm wählen (z. B. lightroom.exe)",
            Filter = "Programme (*.exe)|*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        };
        if (dialog.ShowDialog() == true)
            EditorPath = dialog.FileName;
    }

    // --- Tastenkürzel

    public void BeginCapture(KeyAction action)
    {
        _captureTarget = action;
        foreach (KeyBindingRow row in KeyBindingRows)
            row.IsCapturing = row.Action == action;
        CaptureRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>true, wenn die Taste übernommen wurde.</summary>
    public bool CompleteCapture(Key key, ModifierKeys modifiers)
    {
        if (_captureTarget is null)
            return false;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.System or Key.LWin or Key.RWin)
            return false;

        _draft.SetBinding(_captureTarget.Value, key.ToString(), (int)modifiers);
        _captureTarget = null;
        foreach (KeyBindingRow row in KeyBindingRows)
        {
            row.IsCapturing = false;
            row.Refresh();
        }
        return true;
    }

    public string FormatGesture(KeyAction action)
    {
        Core.Configuration.KeyBinding? binding = _draft.FindBinding(action);
        return binding is null ? "–" : KeyGestureMap.Format(binding.Key, binding.Modifiers);
    }
}

public sealed class KeyBindingRow : ObservableObject
{
    private readonly SettingsViewModel _owner;
    private bool _isCapturing;

    public KeyBindingRow(SettingsViewModel owner, KeyAction action)
    {
        _owner = owner;
        Action = action;
        CaptureCommand = new RelayCommand(() => _owner.BeginCapture(Action));
    }

    public KeyAction Action { get; }
    public RelayCommand CaptureCommand { get; }

    public string ActionLabel => Action switch
    {
        KeyAction.RatePick => "Passt",
        KeyAction.RateReject => "Raus",
        KeyAction.RateMaybe => "Vielleicht",
        KeyAction.ClearRating => "Bewertung löschen",
        KeyAction.Next => "Nächstes Bild",
        KeyAction.Previous => "Vorheriges Bild",
        KeyAction.Undo => "Rückgängig",
        KeyAction.ToggleSpeed => "Sichten starten / beenden",
        KeyAction.ExitSpeed => "Sichten verlassen",
        KeyAction.ToggleFullscreen => "Vollbild",
        _ => Action.ToString(),
    };

    public string Gesture => IsCapturing ? "Taste drücken …" : _owner.FormatGesture(Action);

    public bool IsCapturing
    {
        get => _isCapturing;
        set
        {
            if (Set(ref _isCapturing, value))
                OnPropertyChanged(nameof(Gesture));
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(Gesture));
}

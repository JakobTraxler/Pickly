using System.Collections.ObjectModel;
using System.Windows.Input;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.ViewModels;

/// <summary>Ein Bild in der Vergleichsansicht.</summary>
public sealed class CompareItem : ObservableObject
{
    private bool _isFocused;
    public CompareItem(PhotoItem photo, string position)
    {
        Photo = photo;
        Position = position;
    }

    public PhotoItem Photo { get; }
    public string Position { get; }
    public bool IsFocused { get => _isFocused; set => Set(ref _isFocused, value); }
}

/// <summary>Serien nebeneinander vergleichen und das beste Bild wählen.</summary>
public sealed partial class MainViewModel
{
    private const int ComparePage = 6;
    private volatile bool _isCompare;
    private volatile int _compareSeries;
    private List<PhotoItem> _compareAll = new();
    private int _compareFocus;

    public ObservableCollection<CompareItem> CompareItems { get; } = new();
    public ICommand ToggleCompareCommand { get; private set; } = null!;
    public ICommand ComparePickBestCommand { get; private set; } = null!;
    public ICommand CompareBestOfCommand { get; private set; } = null!;

    public bool IsCompare => _isCompare;
    public bool HasCurrentSeries => _isSpeed && CurrentPhoto?.SeriesCount > 1;
    public int CompareColumns => CompareItems.Count switch { <= 3 => Math.Max(1, CompareItems.Count), 4 => 2, _ => 3 };
    public string CompareTitle => $"Serie mit {_compareAll.Count} Bildern";

    private void InitializeCompareCommands()
    {
        ToggleCompareCommand = new RelayCommand(ToggleCompare);
        ComparePickBestCommand = new RelayCommand(PickBest);
        CompareBestOfCommand = new RelayCommand<CompareItem>(item => { if (item is not null) { FocusCompare(item.Photo); PickBest(); } });
    }

    public void ToggleCompare()
    {
        if (_isCompare)
        {
            PhotoItem? focused = _compareAll.ElementAtOrDefault(_compareFocus);
            CloseCompare();
            NavigateToPhoto(focused);
            return;
        }
        if (!_isSpeed || IsDone || CurrentPhoto is not { } current)
            return;

        List<PhotoItem> series = current.SeriesId == 0
            ? new List<PhotoItem>()
            : _sequence.Where(p => p.SeriesId == current.SeriesId).ToList();
        if (series.Count < 2)
        {
            ShowToast("Dieses Bild gehört zu keiner Serie.");
            return;
        }
        ZoomFactor = 1.0;
        _compareAll = series;
        _compareSeries = current.SeriesId;
        _isCompare = true;
        FocusCompare(current);
        OnPropertyChanged(nameof(IsCompare));
        OnPropertyChanged(nameof(CompareTitle));
    }

    private void CloseCompare()
    {
        if (!_isCompare)
            return;
        _isCompare = false;
        _compareSeries = 0;
        _compareAll = new List<PhotoItem>();
        CompareItems.Clear();
        OnPropertyChanged(nameof(IsCompare));
    }

    public void FocusCompare(PhotoItem photo)
    {
        int index = _compareAll.IndexOf(photo);
        if (index < 0)
            return;
        _compareFocus = index;

        int from = index / ComparePage * ComparePage;
        List<PhotoItem> page = _compareAll.GetRange(from, Math.Min(ComparePage, _compareAll.Count - from));
        if (!page.SequenceEqual(CompareItems.Select(c => c.Photo)))
        {
            CompareItems.Clear();
            for (int i = 0; i < page.Count; i++)
            {
                CompareItems.Add(new CompareItem(page[i], $"{from + i + 1} / {_compareAll.Count}"));
                _heldPreviews.Add(page[i]); // wird beim Verlassen wieder freigegeben
                _loader.Request(page[i], ImageKind.Preview);
            }
            OnPropertyChanged(nameof(CompareColumns));
        }
        foreach (CompareItem item in CompareItems)
            item.IsFocused = ReferenceEquals(item.Photo, photo);
        UpdateInfoPhoto();
    }

    /// <summary>Das markierte Bild „Passt“, alle anderen der Serie „Raus“ – ein einziger Rückgängig-Schritt.</summary>
    private void PickBest()
    {
        if (!_isCompare || _compareAll.ElementAtOrDefault(_compareFocus) is not { } best)
            return;

        var changes = new List<RatingChange>();
        foreach (PhotoItem photo in _compareAll)
        {
            PhotoRating rating = ReferenceEquals(photo, best) ? PhotoRating.Pick : PhotoRating.Reject;
            if (photo.Rating == rating)
                continue;
            changes.Add(new RatingChange(photo.RatingKey, photo.Rating, rating));
            SetRatingDirect(photo, rating);
        }
        _ratings.Apply(changes);
        RaiseCounts();

        int others = _compareAll.Count - 1;
        int last = _compareAll.Max(p => p.SequenceIndex);
        CloseCompare();
        RatingFlash?.Invoke(PhotoRating.Pick);
        ShowToast($"{best.FileName} passt, {FotoCount(others)} raus.", "Rückgängig", Undo);
        if (last + 1 < _sequence.Count)
            NavigateTo(last + 1);
        else
        {
            NavigateTo(last);
            IsDone = true;
        }
    }

    private void RateCompared(PhotoRating rating)
    {
        if (_compareAll.ElementAtOrDefault(_compareFocus) is not { } photo || photo.Rating == rating)
            return;
        _ratings.Apply(new[] { new RatingChange(photo.RatingKey, photo.Rating, rating) });
        SetRatingDirect(photo, rating);
        RaiseCounts();
    }

    private bool HandleCompareKey(KeyAction? action, Key key)
    {
        switch (key)
        {
            case Key.Enter: PickBest(); return true;
            case Key.V: ToggleCompare(); return true;
            case Key.Home: FocusCompare(_compareAll[0]); return true;
            case Key.End: FocusCompare(_compareAll[^1]); return true;
            case Key.Delete: RateCompared(PhotoRating.Reject); return true;
        }
        switch (action)
        {
            case KeyAction.Next: if (_compareFocus + 1 < _compareAll.Count) FocusCompare(_compareAll[_compareFocus + 1]); return true;
            case KeyAction.Previous: if (_compareFocus > 0) FocusCompare(_compareAll[_compareFocus - 1]); return true;
            case KeyAction.RatePick: RateCompared(PhotoRating.Pick); return true;
            case KeyAction.RateReject: RateCompared(PhotoRating.Reject); return true;
            case KeyAction.RateMaybe: RateCompared(PhotoRating.Maybe); return true;
            case KeyAction.ClearRating: RateCompared(PhotoRating.Unrated); return true;
            case KeyAction.Undo: Undo(); return true;
            case KeyAction.ExitSpeed or KeyAction.ToggleSpeed: ToggleCompare(); return true;
        }
        return true; // andere Tasten sollen hier nichts auslösen
    }
}

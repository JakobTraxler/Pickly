using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.ViewModels;

public sealed partial class MainViewModel
{
    // ================================================================== Starten / Beenden

    /// <summary>Speed-Modus über die aktuelle (gefilterte) Übersicht. Start: Auswahl, sonst erstes unbewertetes Bild.</summary>
    public void StartSpeed()
    {
        if (_filtered.Count == 0)
            return;

        PhotoItem? start = SelectedInOrder().FirstOrDefault()
                           ?? _filtered.FirstOrDefault(p => p.Rating == PhotoRating.Unrated)
                           ?? (_lastViewed is not null && _filtered.Contains(_lastViewed) ? _lastViewed : null)
                           ?? _filtered[0];
        StartSpeedAt(start);
    }

    /// <summary>„Ab hier bewerten“ – z. B. per Doppelklick. Vorhandene Bewertungen werden beim Tippen überschrieben.</summary>
    public void StartSpeedAt(PhotoItem photo)
    {
        if (_filtered.Count == 0)
            return;

        foreach (PhotoItem p in _sequence)
            p.SequenceIndex = -1;

        _sequence = _filtered.ToList(); // feste Reihenfolge – Bilder verschwinden nicht beim Bewerten
        for (int i = 0; i < _sequence.Count; i++)
            _sequence[i].SequenceIndex = i;

        int index = photo.SequenceIndex >= 0 ? photo.SequenceIndex : 0;

        _isSpeed = true;
        IsDone = false;
        ZoomFactor = 1.0;
        OnPropertyChanged(nameof(IsSpeedMode));
        OnPropertyChanged(nameof(IsGalleryMode));
        NavigateTo(index);
    }

    public void LeaveSpeed(bool scrollToLast = true)
    {
        if (!_isSpeed)
            return;

        CloseCompare();
        ReleaseFull();
        _zoom = 1.0;
        OnPropertyChanged(nameof(ZoomFactor));
        _isSpeed = false;
        IsDone = false;

        foreach (PhotoItem photo in _heldPreviews)
            photo.Preview = null; // bleibt im Cache, belegt aber keinen Platz mehr an der Kachel
        _heldPreviews.Clear();

        foreach (TimelineSlot slot in TimelineSlots)
            slot.Photo = null;

        if (_lastViewed is not null)
            _lastViewed.IsCurrent = false;
        _lastViewed = CurrentPhoto;
        if (_lastViewed is not null)
            _lastViewed.IsCurrent = true;
        CurrentPhoto = null;

        OnPropertyChanged(nameof(IsSpeedMode));
        OnPropertyChanged(nameof(IsGalleryMode));

        if (_resortPending)
        {
            _resortPending = false;
            ApplySort();
        }
        RebuildGallery(); // Filter kann sich durch neue Bewertungen geändert haben
        if (scrollToLast && _lastViewed is { GalleryIndex: >= 0 } last)
        {
            ClearSelectionInternal();
            SelectInternal(last, true);
            _anchor = last;
            RaiseSelection();
            ScrollIntoViewRequested?.Invoke(last);
        }
    }

    // ================================================================== Navigation

    public void Next()
    {
        if (IsDone)
            return;
        if (_focus + 1 < _sequence.Count)
            NavigateTo(_focus + 1);
        else if (_settings.EndOfFolderBehavior == EndOfFolderBehavior.Wrap && _sequence.Count > 0)
            NavigateTo(0);
        else
            IsDone = true;
    }

    public void Previous()
    {
        if (IsDone)
        {
            IsDone = false;
            NavigateTo(_sequence.Count - 1);
            return;
        }
        if (_focus > 0)
            NavigateTo(_focus - 1);
    }

    public void NavigateTo(int index)
    {
        if (_sequence.Count == 0)
            return;

        index = Math.Clamp(index, 0, _sequence.Count - 1);
        CloseCompare();
        if (!ReferenceEquals(_sequence[index], _fullPhoto))
            ReleaseFull();
        _focus = index;
        IsDone = false;
        if (ZoomFactor != 1.0)
            ZoomFactor = 1.0;
        CurrentPhoto = _sequence[index];
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(HasCurrentSeries));
        UpdateSpeedWindow();
    }

    public void NavigateToPhoto(PhotoItem? photo)
    {
        if (photo is not null && photo.SequenceIndex >= 0)
            NavigateTo(photo.SequenceIndex);
    }

    /// <summary>Timeline füllen, Vorschauen im Fenster anfordern, alte freigeben.</summary>
    private void UpdateSpeedWindow()
    {
        int focus = _focus;

        // Timeline: feste Slots, nur das Foto wechselt.
        foreach (TimelineSlot slot in TimelineSlots)
        {
            int i = focus + slot.Offset;
            slot.Photo = i >= 0 && i < _sequence.Count ? _sequence[i] : null;
            slot.IsCurrent = slot.Offset == 0;
        }

        // Anforderungen: aktuelles Bild zuerst (Reihenfolge egal – der Scorer sortiert beim Abholen).
        int ahead = _settings.PreloadAhead, back = _settings.PreloadBack;
        var window = new HashSet<PhotoItem>();
        for (int d = -back; d <= ahead; d++)
        {
            int i = focus + d;
            if (i < 0 || i >= _sequence.Count)
                continue;
            PhotoItem photo = _sequence[i];
            window.Add(photo);
            _loader.Request(photo, ImageKind.Preview);
        }

        int slotsAhead = Math.Max(_slotCount, 4);
        for (int d = -_pastSlots; d <= slotsAhead; d++)
        {
            int i = focus + d;
            if (i >= 0 && i < _sequence.Count)
                _loader.Request(_sequence[i], ImageKind.Thumb);
        }

        // Vorschauen außerhalb des Fensters vom Foto lösen (Cache behält sie, Speicher bleibt begrenzt).
        foreach (PhotoItem held in _heldPreviews)
        {
            if (!window.Contains(held))
                held.Preview = null;
        }
        _heldPreviews.Clear();
        foreach (PhotoItem photo in window)
            _heldPreviews.Add(photo);
    }

    /// <summary>Von der Ansicht: wie viele Slots passen in die Timeline. Die Anzahl ist immer ungerade,
    /// damit das aktuelle Bild genau in der Mitte steht (gleich viele vergangene wie kommende).</summary>
    public void SetTimelineSlotCount(int count)
    {
        count = Math.Clamp(count, 3, 61);
        if (count % 2 == 0)
            count--;
        if (TimelineSlots.Count == count)
            return;

        int side = count / 2;
        _pastSlots = side;
        _slotCount = side;
        TimelineSlots.Clear();
        for (int i = 0; i < count; i++)
            TimelineSlots.Add(new TimelineSlot(i - side));

        if (_isSpeed)
            UpdateSpeedWindow();
    }

    // ================================================================== Bewerten

    public void RateCurrent(PhotoRating rating)
    {
        if (!_isSpeed)
        {
            RateSelection(rating);
            return;
        }

        PhotoItem? photo = CurrentPhoto;
        if (photo is null || IsDone)
            return;

        if (photo.Rating != rating)
        {
            _ratings.Apply(new[] { new RatingChange(photo.RatingKey, photo.Rating, rating) });
            SetRatingDirect(photo, rating);
            RaiseCounts();
        }

        RatingFlash?.Invoke(rating);

        if (rating != PhotoRating.Unrated && _settings.AutoAdvance)
            Next();
    }

    public void Undo()
    {
        if (_ratings.PendingMoveUndo is { } move)
        {
            _ = UndoMoveAsync(move);
            return;
        }

        IReadOnlyList<RatingChange>? undone = _ratings.Undo();
        if (undone is null)
        {
            ShowToast("Nichts mehr rückgängig zu machen.");
            return;
        }

        PhotoItem? firstPhoto = null;
        foreach (RatingChange change in undone)
        {
            if (_byPath.TryGetValue(change.FilePath, out PhotoItem? photo))
            {
                SetRatingDirect(photo, change.Previous);
                firstPhoto ??= photo;
            }
        }
        RaiseCounts();

        if (_isCompare)
        {
            if (firstPhoto is not null)
                FocusCompare(firstPhoto);
        }
        else if (_isSpeed)
        {
            // Das Bild kommt wieder zur Auswahl.
            if (firstPhoto is not null && firstPhoto.SequenceIndex >= 0)
                NavigateTo(firstPhoto.SequenceIndex);
            RatingFlash?.Invoke(PhotoRating.Unrated);
        }
        else
        {
            if (_filter != PhotoFilter.All)
                RebuildGallery();
            if (undone.Count > 1 || !IsToastVisible)
                ShowToast(undone.Count == 1 ? "Bewertung zurückgenommen." : $"{undone.Count} Bewertungen zurückgenommen.");
        }
    }

    /// <summary>Zweite Runde: nur die „Vielleicht“-Bilder sichten.</summary>
    public void StartMaybeRound()
    {
        if (_maybes == 0)
            return;
        if (_isSpeed)
            LeaveSpeed();
        ClearSelection();
        Filter = PhotoFilter.Maybe;
        if (_filtered.Count > 0)
            StartSpeedAt(_filtered[0]);
    }

    // ================================================================== Zoom

    public void ZoomIn() => ZoomFactor *= 1.5;

    public void ZoomOut() => ZoomFactor /= 1.5;

    public void ToggleZoom() => ZoomFactor = ZoomFactor > 1.0 ? 1.0 : 2.0;
}

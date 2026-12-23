using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>Eine einzelne Bewertungsänderung (für Undo).</summary>
public sealed record RatingChange(string FilePath, PhotoRating Previous, PhotoRating Current);

/// <summary>Ein Verschiebe-Vorgang, der mit Strg+Z zurückgenommen werden kann.</summary>
public sealed record MoveStep(string SourceFolder, string TargetFolder, bool TargetCreated, IReadOnlyList<(string Old, string New)> Files);

/// <summary>Bewertungslogik mit mehrstufigem Undo – Mehrfachauswahl zählt als ein Schritt.</summary>
public sealed class RatingService
{
    private readonly RatingStore _store;
    private readonly LinkedList<IReadOnlyList<RatingChange>> _undo = new();

    // Verschiebungen liegen zwischen den Bewertungen: AfterRatings = wie viele Bewertungsschritte davor lagen.
    private readonly Stack<(MoveStep Step, int AfterRatings)> _moves = new();

    public RatingService(RatingStore store) => _store = store;

    public int UndoCount => _undo.Count;

    public Dictionary<string, PhotoRating> LoadFolder(string folder) => _store.LoadFolder(folder);

    /// <summary>Speichert die Änderungen und legt sie als einen Undo-Schritt ab.</summary>
    public void Apply(IReadOnlyList<RatingChange> changes)
    {
        if (changes.Count == 0)
            return;

        foreach (RatingChange change in changes)
            _store.Set(change.FilePath, change.Current);

        _undo.AddLast(changes);
    }

    public void RecordMove(MoveStep step) => _moves.Push((step, _undo.Count));

    /// <summary>Der letzte Schritt, falls das ein Verschieben war (sonst null).</summary>
    public MoveStep? PendingMoveUndo => _moves.TryPeek(out var top) && _undo.Count <= top.AfterRatings ? top.Step : null;

    /// <summary>Den zurückgenommenen Verschiebe-Schritt entfernen.</summary>
    public void DropMoveUndo() => _moves.TryPop(out _);

    /// <summary>Bewertung ohne Rückgängig-Schritt speichern (z. B. für Kopien von der Speicherkarte).</summary>
    public void StoreOnly(string filePath, PhotoRating rating) => _store.Set(filePath, rating);

    /// <summary>Macht den letzten Schritt rückgängig und liefert ihn zurück.</summary>
    public IReadOnlyList<RatingChange>? Undo()
    {
        if (_undo.Last is not { } last)
            return null;

        _undo.RemoveLast();
        foreach (RatingChange change in last.Value)
            _store.Set(change.FilePath, change.Previous);
        return last.Value;
    }

    public void NotifyMoved(string oldPath, string newPath)
    {
        _store.Move(oldPath, newPath);
        RewriteUndo(oldPath, newPath);
    }

    public void NotifyDeleted(string path)
    {
        _store.Remove(path);
        RewriteUndo(path, null);
    }

    /// <summary>Beim Ordnerwechsel: Bewertungsschritte vergessen. Verschiebungen bleiben zurücknehmbar.</summary>
    public void ClearUndo()
    {
        _undo.Clear();
        (MoveStep Step, int)[] kept = _moves.Reverse().Select(m => (m.Step, 0)).ToArray();
        _moves.Clear();
        foreach ((MoveStep Step, int) move in kept)
            _moves.Push(move);
    }

    /// <summary>Undo-Einträge an verschobene/gelöschte Dateien anpassen.</summary>
    private void RewriteUndo(string oldPath, string? newPath)
    {
        for (LinkedListNode<IReadOnlyList<RatingChange>>? node = _undo.First; node is not null;)
        {
            LinkedListNode<IReadOnlyList<RatingChange>>? next = node.Next;
            if (node.Value.Any(c => string.Equals(c.FilePath, oldPath, StringComparison.OrdinalIgnoreCase)))
            {
                var rewritten = node.Value
                    .Where(c => newPath is not null || !string.Equals(c.FilePath, oldPath, StringComparison.OrdinalIgnoreCase))
                    .Select(c => string.Equals(c.FilePath, oldPath, StringComparison.OrdinalIgnoreCase) ? c with { FilePath = newPath! } : c)
                    .ToList();

                if (rewritten.Count == 0)
                    _undo.Remove(node);
                else
                    node.Value = rewritten;
            }
            node = next;
        }
    }
}

using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>Eine einzelne Bewertungsänderung (für Undo).</summary>
public sealed record RatingChange(string FilePath, PhotoRating Previous, PhotoRating Current);

/// <summary>Bewertungslogik mit mehrstufigem Undo – Mehrfachauswahl zählt als ein Schritt.</summary>
public sealed class RatingService
{
    private const int MaxUndo = 1000;

    private readonly RatingStore _store;
    private readonly LinkedList<IReadOnlyList<RatingChange>> _undo = new();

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
        if (_undo.Count > MaxUndo)
            _undo.RemoveFirst();
    }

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

    public void ClearUndo() => _undo.Clear();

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

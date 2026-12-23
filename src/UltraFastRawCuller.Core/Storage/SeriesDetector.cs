namespace UltraFastRawCuller.Core.Storage;

/// <summary>Findet Serien: Fotos derselben Kamera, die jeweils kurz nacheinander entstanden sind.</summary>
public static class SeriesDetector
{
    public readonly record struct Shot(int Index, DateTime Time, string Camera, string Name);

    /// <summary>Gruppen ab zwei Bildern; jede enthält die Indizes in Aufnahmereihenfolge.</summary>
    public static List<List<int>> Find(IEnumerable<Shot> shots, double maxGapSeconds)
    {
        var result = new List<List<int>>();
        if (maxGapSeconds <= 0)
            return result;

        foreach (IGrouping<string, Shot> camera in shots.GroupBy(s => s.Camera))
        {
            List<int>? current = null;
            DateTime last = default;
            foreach (Shot shot in camera.OrderBy(s => s.Time).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (current is null || (shot.Time - last).TotalSeconds > maxGapSeconds)
                {
                    current = new List<int>();
                    result.Add(current);
                }
                current.Add(shot.Index);
                last = shot.Time;
            }
        }
        result.RemoveAll(g => g.Count < 2);
        return result;
    }
}

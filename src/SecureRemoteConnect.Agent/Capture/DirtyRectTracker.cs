namespace SecureRemoteConnect.Agent.Capture;

public static class DirtyRectTracker
{
    public static List<CaptureRect> CoalesceRects(
        List<CaptureRect> rects,
        int screenWidth,
        int screenHeight,
        int mergeDistance = 64)
    {
        if (rects.Count == 0)
            return [];

        // If total dirty area exceeds 50% of screen, return single full-screen rect
        var totalDirtyArea = rects.Sum(r => (long)r.Width * r.Height);
        var screenArea = (long)screenWidth * screenHeight;

        if (totalDirtyArea > screenArea / 2)
            return [new CaptureRect(0, 0, screenWidth, screenHeight)];

        if (rects.Count == 1)
            return [rects[0]];

        // Iterative merge: keep merging until no more merges are possible
        var merged = rects.ToList();
        bool didMerge;

        do
        {
            didMerge = false;
            var result = new List<CaptureRect>();

            var consumed = new bool[merged.Count];

            for (var i = 0; i < merged.Count; i++)
            {
                if (consumed[i])
                    continue;

                var current = merged[i];

                for (var j = i + 1; j < merged.Count; j++)
                {
                    if (consumed[j])
                        continue;

                    if (ShouldMerge(current, merged[j], mergeDistance))
                    {
                        current = Merge(current, merged[j]);
                        consumed[j] = true;
                        didMerge = true;
                    }
                }

                result.Add(current);
            }

            merged = result;
        }
        while (didMerge);

        // Final check: if merged area now exceeds 50% of screen, collapse
        var mergedArea = merged.Sum(r => (long)r.Width * r.Height);
        if (mergedArea > screenArea / 2)
            return [new CaptureRect(0, 0, screenWidth, screenHeight)];

        return merged;
    }

    private static bool ShouldMerge(CaptureRect a, CaptureRect b, int mergeDistance)
    {
        // Check if rects overlap or are within mergeDistance of each other
        return a.X - mergeDistance < b.X + b.Width
            && a.X + a.Width + mergeDistance > b.X
            && a.Y - mergeDistance < b.Y + b.Height
            && a.Y + a.Height + mergeDistance > b.Y;
    }

    private static CaptureRect Merge(CaptureRect a, CaptureRect b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.X + a.Width, b.X + b.Width);
        var bottom = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new CaptureRect(x, y, right - x, bottom - y);
    }
}

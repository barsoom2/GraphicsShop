namespace GraphicsShop;

/// <summary>A stretch of a video file.</summary>
/// <param name="Rotation">Clockwise rotation, in degrees, that the file asks players to apply.</param>
public sealed record VideoSegment(string FilePath, int Rotation, TimeSpan FileDuration, TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End - Start;

    /// <summary>Upright picture size; zero if the file doesn't say.</summary>
    public Size PictureSize { get; init; }

    public IReadOnlyList<EffectRamp> Effects { get; init; } = Array.Empty<EffectRamp>();

    public double StrengthAt(EffectKind kind, TimeSpan fileTime) =>
        Effects.Where(e => e.Kind == kind).Select(e => e.StrengthAt(fileTime)).DefaultIfEmpty(0).Max();
}

/// <summary>
/// One or more stretches of video that play as one. Splitting and splicing only rearrange the
/// stretches, so they are instant and lose no quality; nothing is encoded until the clip is saved.
/// </summary>
public sealed class VideoClip
{
    // A cut this close to a join is moved onto it, rather than leaving a sliver too short to encode.
    private static readonly TimeSpan Sliver = TimeSpan.FromSeconds(0.05);

    private static readonly TimeSpan BlurLength = TimeSpan.FromSeconds(0.5); // on each side of a join
    private static readonly TimeSpan FadeLength = TimeSpan.FromSeconds(1);

    private string _baseName;
    private TimeSpan? _from; // set by splitting, and shown in the name
    private TimeSpan? _to;

    public IReadOnlyList<VideoSegment> Segments { get; private set; }
    public IReadOnlyList<TextTitle> Titles { get; private set; } = Array.Empty<TextTitle>();
    public TimeSpan Duration { get; }
    public bool IsSaved { get; set; }

    public VideoClip(string name, IReadOnlyList<VideoSegment> segments)
    {
        _baseName = name;
        Segments = segments;
        Duration = segments.Aggregate(TimeSpan.Zero, (total, s) => total + s.Duration);
    }

    /// <summary>
    /// Setting a name replaces all of it, including any split times. Later splits then count
    /// from the start of this clip instead of the start of the video it was cut from.
    /// </summary>
    public string Name
    {
        get => _baseName
            + (_from is { } from ? $" from {TimeText.Cut(from)}" : "")
            + (_to is { } to ? $" to {TimeText.Cut(to)}" : "");
        set => (_baseName, _from, _to) = (value, null, null);
    }

    public SavedClip ToSaved() => new(_baseName, _from, _to, IsSaved, Segments.ToList(), Titles.ToList());

    /// <summary>Recreates a clip from a project.</summary>
    /// <param name="paths">Where each video file is now.</param>
    public static VideoClip FromSaved(SavedClip saved, IReadOnlyDictionary<string, string> paths) =>
        new(saved.Name, saved.Segments.Select(s => s with { FilePath = paths[s.FilePath] }).ToList())
        {
            _from = saved.From,
            _to = saved.To,
            IsSaved = saved.IsSaved,
            Titles = saved.Titles,
        };

    public bool IsSpliced => Segments.Count > 1;

    public (VideoClip First, VideoClip Second) SplitAt(TimeSpan time)
    {
        var before = new List<VideoSegment>();
        var after = new List<VideoSegment>();
        var start = TimeSpan.Zero; // of the segment, within this clip
        foreach (var segment in Segments)
        {
            var cut = time - start; // within the segment
            if (cut >= segment.Duration - Sliver) before.Add(segment);
            else if (cut <= Sliver) after.Add(segment);
            else
            {
                before.Add(segment with { End = segment.Start + cut });
                after.Add(segment with { Start = segment.Start + cut });
            }
            start += segment.Duration;
        }

        var shown = (_from ?? TimeSpan.Zero) + time; // counted from the start of the named video
        return (new VideoClip(_baseName, before) { _from = _from, _to = shown, Titles = CutTitles(TimeSpan.Zero, time) },
                new VideoClip(_baseName, after) { _from = shown, _to = _to, Titles = CutTitles(time, Duration) });
    }

    public static VideoClip Splice(VideoClip first, VideoClip second, bool blur = false)
    {
        var before = first.Segments;
        var after = second.Segments;
        if (blur)
        {
            before = AddRamp(before, EffectKind.Blur, first.Duration - Min(BlurLength, first.Duration), first.Duration, rising: true);
            after = AddRamp(after, EffectKind.Blur, TimeSpan.Zero, Min(BlurLength, second.Duration), rising: false);
        }

        var segments = before.ToList();
        foreach (var segment in after)
        {
            // Rejoin neighbouring pieces of the same file, so there is no seam to play across.
            if (segments[^1].FilePath == segment.FilePath && segments[^1].End == segment.Start
                && segments[^1].Effects.SequenceEqual(segment.Effects))
                segments[^1] = segments[^1] with { End = segment.End };
            else
                segments.Add(segment);
        }
        var titles = first.CutTitles(TimeSpan.Zero, first.Duration);
        foreach (var title in second.CutTitles(TimeSpan.Zero, second.Duration).Select(t => t with { Start = t.Start + first.Duration }))
        {
            int other = titles.FindIndex(t => TextTitle.Join(t, title) != null);
            if (other < 0) titles.Add(title);
            else titles[other] = TextTitle.Join(titles[other], title)!;
        }
        return new VideoClip($"{first.Name} + {second.Name}", segments) { Titles = titles };
    }

    /// <summary>Swaps one title for another. Leave out the old one to add, or the new one to remove.</summary>
    public void ReplaceTitle(TextTitle? old, TextTitle? replacement)
    {
        var titles = Titles.ToList();
        int index = old == null ? titles.Count : titles.IndexOf(old);
        if (index < titles.Count) titles.RemoveAt(index);
        if (replacement != null) titles.Insert(index, replacement);
        Titles = titles;
        IsSaved = false;
    }

    /// <summary>The titles between two times, timed from the first of them.</summary>
    private List<TextTitle> CutTitles(TimeSpan from, TimeSpan to) =>
        Titles.Select(t => t.Within(from, to)).OfType<TextTitle>().Select(t => t with { Start = t.Start - from }).ToList();

    /// <summary>True when the clip ends by fading to black.</summary>
    public bool FadesOut => EndFade(Segments.Count - 1).Any();

    /// <summary>Adds a fade to black at the end, or takes it away.</summary>
    public void SetFadeOut(bool fade)
    {
        if (fade == FadesOut) return;
        Segments = fade
            ? AddRamp(Segments, EffectKind.FadeToBlack, Duration - Min(FadeLength, Duration), Duration, rising: true)
            : Segments.Select((s, i) => s with { Effects = s.Effects.Except(EndFade(i)).ToList() }).ToList();
        IsSaved = false;
    }

    /// <summary>The fades on a segment that finish exactly at the end of the clip.</summary>
    private IEnumerable<EffectRamp> EndFade(int index)
    {
        var toClipEnd = Segments.Skip(index).Aggregate(TimeSpan.Zero, (total, s) => total + s.Duration);
        var end = Segments[index].Start + toClipEnd; // as a time in the segment's file
        return Segments[index].Effects.Where(e => e.Kind == EffectKind.FadeToBlack && e.Rising && e.End == end).ToList();
    }

    /// <summary>Adds an effect between two times in the clip, to every segment that it touches.</summary>
    private static List<VideoSegment> AddRamp(IReadOnlyList<VideoSegment> segments, EffectKind kind,
        TimeSpan from, TimeSpan to, bool rising)
    {
        var result = new List<VideoSegment>();
        var start = TimeSpan.Zero;
        foreach (var segment in segments)
        {
            var toFileTime = segment.Start - start;
            bool touched = from < start + segment.Duration && to > start;
            result.Add(!touched ? segment : segment with
            {
                Effects = segment.Effects.Append(new EffectRamp(kind, from + toFileTime, to + toFileTime, rising)).ToList(),
            });
            start += segment.Duration;
        }
        return result;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}

public static class TimeText
{
    public static string Short(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    public static string Precise(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");

    /// <summary>Tenths only when there are some: 0:03 or 0:03.4.</summary>
    public static string Cut(TimeSpan t) => Precise(t) is var text && text.EndsWith(".0") ? text[..^2] : text;
}

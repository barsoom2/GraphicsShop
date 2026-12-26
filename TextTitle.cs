using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brushes = System.Windows.Media.Brushes;
using Pen = System.Windows.Media.Pen;
using Wpf = System.Windows;

namespace GraphicsShop;

/// <summary>
/// Text shown over a clip. It starts very large and shrinks to its proper size over Length,
/// then stays at that size for Stay. Times are within the clip.
/// </summary>
public sealed record TextTitle(string Text, string Font, double Size, TimeSpan Start, TimeSpan Length)
{
    /// <summary>Sizes are in pixels for a picture whose shorter side is this long.</summary>
    public const double ReferenceSide = 1080;

    private const double StartScale = 6;

    /// <summary>How long the text stays once it has shrunk to size.</summary>
    public TimeSpan Stay { get; init; }

    /// <summary>When the text has finished shrinking.</summary>
    public TimeSpan SettledFrom => Start + Length;

    /// <summary>
    /// How much of the beginning and end has been cut off by splitting the clip. The rest plays
    /// just as it would have, so a title that crosses a split still looks the same.
    /// </summary>
    public TimeSpan CutFromStart { get; init; }
    public TimeSpan CutFromEnd { get; init; }

    public TimeSpan ShownFrom => Start + CutFromStart;
    public TimeSpan ShownTo => SettledFrom + Stay - CutFromEnd;

    public bool IsShownAt(TimeSpan time) => time >= ShownFrom && time < ShownTo;

    /// <summary>The size at a time in the clip, as a multiple of the final size.</summary>
    public double ScaleAt(TimeSpan time)
    {
        if (time >= SettledFrom) return 1;
        double remaining = 1 - Math.Clamp((time - Start) / Length, 0, 1);
        return 1 + (StartScale - 1) * remaining * remaining * remaining; // quick at first, then settling
    }

    /// <summary>The part of the title between two times, or null if none of it is.</summary>
    public TextTitle? Within(TimeSpan from, TimeSpan to)
    {
        if (ShownTo <= from || ShownFrom >= to) return null;
        return this with
        {
            CutFromStart = ShownFrom < from ? from - Start : CutFromStart,
            CutFromEnd = ShownTo > to ? SettledFrom + Stay - to : CutFromEnd,
        };
    }

    /// <summary>Rejoins two neighbouring parts of the same title, or returns null if they aren't.</summary>
    public static TextTitle? Join(TextTitle first, TextTitle second) =>
        first.ShownTo == second.ShownFrom
        && first with { CutFromStart = default, CutFromEnd = default } == second with { CutFromStart = default, CutFromEnd = default }
            ? first with { CutFromEnd = second.CutFromEnd }
            : null;
}

/// <summary>Draws titles. The player and saved videos both use this, so they look the same.</summary>
public static class TitleArt
{
    /// <summary>The outline of a title's text at its place in a frame, or null if there is nothing to draw.</summary>
    private static Geometry? GetShape(TextTitle title, TimeSpan time, double width, double height)
    {
        double size = title.Size * Math.Min(width, height) / TextTitle.ReferenceSide;
        if (size <= 0 || string.IsNullOrWhiteSpace(title.Text)) return null;

        var text = new FormattedText(title.Text, CultureInfo.CurrentCulture, Wpf.FlowDirection.LeftToRight,
            new Typeface(title.Font), size, Brushes.White, 1)
        {
            TextAlignment = Wpf.TextAlignment.Center,
            MaxTextWidth = width * 0.9, // long text wraps
        };
        var shape = text.BuildGeometry(new Wpf.Point(width * 0.05, (height - text.Height) / 2));
        if (shape.IsEmpty()) return null;
        double scale = title.ScaleAt(time);
        shape.Transform = new ScaleTransform(scale, scale, width / 2, height / 2);
        return shape;
    }

    public static void Draw(DrawingContext context, IEnumerable<TextTitle> titles, TimeSpan time, double width, double height)
    {
        foreach (var title in titles.Where(t => t.IsShownAt(time)))
        {
            if (GetShape(title, time, width, height) is not { } shape) continue;
            // A dark edge keeps white text readable on a bright picture.
            context.DrawGeometry(null, new Pen(Brushes.Black, GetEdge(title, time, width, height)) { LineJoin = PenLineJoin.Round }, shape);
            context.DrawGeometry(Brushes.White, null, shape);
        }
    }

    private static double GetEdge(TextTitle title, TimeSpan time, double width, double height) =>
        title.Size * Math.Min(width, height) / TextTitle.ReferenceSide * title.ScaleAt(time) * 0.08;

    /// <summary>Saves the titles showing at one time as an image, and returns the area of the frame it covers.</summary>
    public static Wpf.Int32Rect? SaveFrame(IReadOnlyList<TextTitle> titles, TimeSpan time, int width, int height, string path)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) Draw(context, titles, time, width, height);
        var area = visual.ContentBounds;
        area.Intersect(new Wpf.Rect(0, 0, width, height));
        if (area.IsEmpty || area.Width < 1 || area.Height < 1) return null;

        // Even edges line up with the way video stores colour.
        int left = (int)area.Left / 2 * 2, top = (int)area.Top / 2 * 2;
        int right = Math.Min(width, ((int)Math.Ceiling(area.Right) + 1) / 2 * 2);
        int bottom = Math.Min(height, ((int)Math.Ceiling(area.Bottom) + 1) / 2 * 2);
        var box = new Wpf.Int32Rect(left, top, right - left, bottom - top);

        visual.Offset = new Wpf.Vector(-left, -top);
        var bitmap = new RenderTargetBitmap(box.Width, box.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        // The video encoder expects colours already multiplied by their transparency. PNG normally
        // stores them the other way, so pass the multiplied values off as ordinary ones.
        int stride = box.Width * 4;
        var pixels = new byte[stride * box.Height];
        bitmap.CopyPixels(pixels, stride, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(box.Width, box.Height, 96, 96, PixelFormats.Bgra32, null, pixels, stride)));
        using var file = File.Create(path);
        encoder.Save(file);
        return box;
    }
}

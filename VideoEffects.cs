using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace GraphicsShop;

public enum EffectKind { Blur, FadeToBlack }

/// <summary>
/// An effect that builds up (or dies away) between two times in a video file. Being tied to the
/// file, it looks the same wherever the video around it is cut.
/// </summary>
public readonly record struct EffectRamp(EffectKind Kind, TimeSpan Start, TimeSpan End, bool Rising)
{
    /// <summary>From 0 (no effect) to 1 (full effect).</summary>
    public double StrengthAt(TimeSpan fileTime)
    {
        double progress = Math.Clamp((fileTime - Start) / (End - Start), 0, 1);
        if (!Rising) progress = 1 - progress;
        // A fade is fully black slightly before the end, so that the last frames really are black.
        return Kind == EffectKind.FadeToBlack ? Math.Min(1, progress / 0.85) : progress;
    }
}

/// <summary>Adds effects to a composition as overlays, one for each frame affected.</summary>
public static class VideoEffects
{
    /// <summary>Spread (standard deviation) of the strongest blur, as a share of the picture's shorter side.</summary>
    public const double MaxBlur = 0.03;

    private const int FramesPerBatch = 16;

    public static async Task AddOverlaysAsync(MediaComposition composition, VideoClip source,
        VideoEncodingProperties output, string workFolder, CancellationToken cancel)
    {
        var segments = source.Segments;
        var blurLayer = new MediaOverlayLayer();
        var titleLayer = new MediaOverlayLayer();
        var fadeLayer = new MediaOverlayLayer(); // on top, so that a fade also darkens blurs and titles
        double fps = (double)output.FrameRate.Numerator / output.FrameRate.Denominator;
        var frameLength = TimeSpan.FromSeconds(1 / fps);

        for (int i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.Effects.Count == 0) continue;
            var clip = composition.Clips[i];
            var clipStart = clip.StartTimeInComposition;

            var blurred = new List<(TimeSpan Time, double Strength)>(); // times within the segment
            long first = (long)Math.Ceiling(clipStart.TotalSeconds * fps - 1e-6);
            for (long frame = first; ; frame++)
            {
                var time = TimeSpan.FromSeconds(frame / fps) - clipStart;
                if (time >= segment.Duration) break;
                if (time < TimeSpan.Zero) time = TimeSpan.Zero;

                double blur = segment.StrengthAt(EffectKind.Blur, segment.Start + time);
                if (blur > 0.01) blurred.Add((time, blur));

                double fade = segment.StrengthAt(EffectKind.FadeToBlack, segment.Start + time);
                if (fade > 0.001)
                {
                    var black = MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255, 0, 0, 0), frameLength);
                    fadeLayer.Overlays.Add(MakeOverlay(black, new Rect(0, 0, output.Width, output.Height), clipStart + time, frameLength, fade));
                }
            }
            if (blurred.Count == 0) continue;

            var place = FitInside(clip.GetVideoEncodingProperties(), output);
            var single = new MediaComposition(); // for reading this segment's frames
            single.Clips.Add(clip.Clone());
            foreach (var batch in blurred.Chunk(FramesPerBatch))
            {
                cancel.ThrowIfCancellationRequested();
                var images = await single.GetThumbnailsAsync(batch.Select(b => b.Time), (int)place.Width, (int)place.Height,
                    VideoFramePrecision.NearestFrame);
                var paths = await Task.Run(() => batch.Select((b, n) => (b, n)).AsParallel().AsOrdered().Select(item =>
                {
                    var (b, n) = item;
                    using var image = images[n];
                    using var stream = image.AsStreamForRead();
                    using var frame = new Bitmap(stream);
                    using var result = Blur(frame, b.Strength * MaxBlur * Math.Min(frame.Width, frame.Height));
                    string path = Path.Combine(workFolder, Guid.NewGuid().ToString("N") + ".png");
                    result.Save(path, ImageFormat.Png);
                    return path;
                }).ToList());
                for (int n = 0; n < batch.Length; n++)
                {
                    var file = await StorageFile.GetFileFromPathAsync(paths[n]);
                    var still = await MediaClip.CreateFromImageFileAsync(file, frameLength);
                    blurLayer.Overlays.Add(MakeOverlay(still, place, clipStart + batch[n].Time, frameLength, 1));
                }
            }
        }

        await AddTitlesAsync(titleLayer, source, output, fps, workFolder, cancel);

        if (blurLayer.Overlays.Count > 0) composition.OverlayLayers.Add(blurLayer);
        if (titleLayer.Overlays.Count > 0) composition.OverlayLayers.Add(titleLayer);
        if (fadeLayer.Overlays.Count > 0) composition.OverlayLayers.Add(fadeLayer);
    }

    private static async Task AddTitlesAsync(MediaOverlayLayer layer, VideoClip source,
        VideoEncodingProperties output, double fps, string workFolder, CancellationToken cancel)
    {
        var frameLength = TimeSpan.FromSeconds(1 / fps);
        int width = (int)output.Width, height = (int)output.Height;
        // Text that has finished shrinking doesn't change, so one image covers all of those frames.
        var stills = new List<(TimeSpan Time, int Frames)>();
        var previous = new List<TextTitle>();
        bool settled = false;
        for (int frame = 0; frame < Math.Ceiling(source.Duration.TotalSeconds * fps); frame++)
        {
            var time = TimeSpan.FromSeconds(frame / fps);
            var shown = source.Titles.Where(t => t.IsShownAt(time)).ToList();
            if (shown.Count > 0)
            {
                if (settled && shown.SequenceEqual(previous)) stills[^1] = (stills[^1].Time, stills[^1].Frames + 1);
                else stills.Add((time, 1));
            }
            settled = shown.Count > 0 && shown.All(t => time >= t.SettledFrom);
            previous = shown;
        }

        foreach (var batch in stills.Chunk(FramesPerBatch))
        {
            cancel.ThrowIfCancellationRequested();
            var images = await Task.Run(() => batch.Select(still =>
            {
                string path = Path.Combine(workFolder, Guid.NewGuid().ToString("N") + ".png");
                return (still.Time, still.Frames, Path: path, Area: TitleArt.SaveFrame(source.Titles, still.Time, width, height, path));
            }).ToList());
            foreach (var image in images)
            {
                if (image.Area is not { } area) continue;
                var clip = await MediaClip.CreateFromImageFileAsync(await StorageFile.GetFileFromPathAsync(image.Path), frameLength * image.Frames);
                layer.Overlays.Add(MakeOverlay(clip, new Rect(area.X, area.Y, area.Width, area.Height), image.Time, frameLength, 1));
            }
        }
    }

    private static MediaOverlay MakeOverlay(MediaClip clip, Rect place, TimeSpan frameTime, TimeSpan frameLength, double opacity)
    {
        // Starting half a frame early keeps rounding from putting an overlay on the wrong frame.
        var delay = frameTime - frameLength / 2;
        return new MediaOverlay(clip)
        {
            Position = place,
            Opacity = opacity,
            Delay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay,
        };
    }

    /// <summary>Where a picture goes when it is centred in the output frame at the largest size that fits.</summary>
    private static Rect FitInside(VideoEncodingProperties picture, VideoEncodingProperties frame)
    {
        if (picture.Width == 0 || picture.Height == 0) return new Rect(0, 0, frame.Width, frame.Height);
        double scale = Math.Min((double)frame.Width / picture.Width, (double)frame.Height / picture.Height);
        double w = Math.Round(picture.Width * scale), h = Math.Round(picture.Height * scale);
        return new Rect(Math.Round((frame.Width - w) / 2), Math.Round((frame.Height - h) / 2), w, h);
    }

    /// <summary>
    /// A close match to a Gaussian blur. Strong blurs are returned at a reduced size, which is much
    /// quicker and can't be seen once the picture is stretched back.
    /// </summary>
    internal static Bitmap Blur(Bitmap source, double sigma)
    {
        int shrink = sigma < 1.5 ? 1 : Math.Max(2, (int)(sigma / 2.5));
        int width = Math.Max(1, source.Width / shrink), height = Math.Max(1, source.Height / shrink);
        var result = shrink == 1
            ? source.Clone(new Rectangle(0, 0, width, height), PixelFormat.Format32bppRgb)
            : new Bitmap(width, height, PixelFormat.Format32bppRgb);
        if (shrink > 1)
        {
            using var g = Graphics.FromImage(result);
            using var edges = new ImageAttributes();
            edges.SetWrapMode(WrapMode.TileFlipXY); // no dark border
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, edges);
        }

        var data = result.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        var pixels = new byte[width * height * 4]; // 32-bit rows have no padding
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        var scratch = new byte[pixels.Length];

        // Three box blurs in a row come very close to a Gaussian.
        foreach (int radius in BoxRadii(sigma / shrink))
        {
            if (radius == 0) continue;
            for (int y = 0; y < height; y++) BoxBlurLine(pixels, scratch, y * width * 4, 4, width, radius);
            for (int x = 0; x < width; x++) BoxBlurLine(scratch, pixels, x * 4, width * 4, height, radius);
        }

        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        result.UnlockBits(data);
        return result;
    }

    private static int[] BoxRadii(double sigma)
    {
        // A box of radius r has variance ((2r+1)^2 - 1) / 12; choose three that add up to sigma squared.
        double remaining = sigma * sigma;
        var radii = new int[3];
        for (int i = 0; i < 3; i++)
        {
            double share = remaining / (3 - i);
            int radius = (int)Math.Round((Math.Sqrt(12 * share + 1) - 1) / 2);
            radii[i] = radius;
            remaining = Math.Max(0, remaining - ((2 * radius + 1) * (2 * radius + 1) - 1) / 12.0);
        }
        return radii;
    }

    private static void BoxBlurLine(byte[] from, byte[] to, int start, int step, int count, int radius)
    {
        int size = 2 * radius + 1;
        for (int channel = 0; channel < 3; channel++)
        {
            int origin = start + channel, last = origin + (count - 1) * step;
            int sum = 0;
            for (int i = -radius; i <= radius; i++) sum += from[Math.Clamp(origin + i * step, origin, last)]; // repeats the edge pixels
            int position = origin, leaving = origin - radius * step, entering = origin + (radius + 1) * step;
            for (int i = 0; i < count; i++)
            {
                to[position] = (byte)((sum + radius) / size);
                sum += from[entering > last ? last : entering] - from[leaving < origin ? origin : leaving];
                position += step;
                leaving += step;
                entering += step;
            }
        }
    }
}

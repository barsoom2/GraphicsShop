using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace GraphicsShop;

public static class VideoSplicer
{
    private const int MaxSide = 3840;

    public static async Task<VideoClip> OpenAsync(string path)
    {
        path = Path.GetFullPath(path);
        var file = await StorageFile.GetFileFromPathAsync(path);
        var props = await file.Properties.GetVideoPropertiesAsync();
        var media = await MediaClip.CreateFromFileAsync(file);
        var picture = media.GetVideoEncodingProperties(); // already upright for clips with a stored rotation
        var segment = new VideoSegment(path, (int)props.Orientation, media.OriginalDuration, TimeSpan.Zero, media.OriginalDuration)
        {
            PictureSize = new Size((int)picture.Width, (int)picture.Height),
        };
        return new VideoClip(Path.GetFileNameWithoutExtension(path), new[] { segment });
    }

    /// <summary>The clip's first frame.</summary>
    public static async Task<Bitmap> GetThumbnailAsync(VideoClip clip, int height)
    {
        var composition = new MediaComposition();
        composition.Clips.Add(await CreateMediaClipAsync(clip.Segments[0]));
        using var stream = (await composition.GetThumbnailAsync(TimeSpan.Zero, 0, height, VideoFramePrecision.NearestFrame))
            .AsStreamForRead();
        using var image = Image.FromStream(stream);
        return new Bitmap(image); // a copy that doesn't depend on the stream
    }

    /// <summary>
    /// Writes a clip as one MP4 (H.264/AAC). The result uses the first segment's
    /// frame size and rate; segments of a different shape are fitted inside that frame.
    /// </summary>
    public static async Task RenderAsync(VideoClip clip, string outputPath,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var composition = new MediaComposition();
        double sourceBitrate = 0;
        foreach (var segment in clip.Segments)
        {
            composition.Clips.Add(await CreateMediaClipAsync(segment));
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(segment.FilePath));
            sourceBitrate = Math.Max(sourceBitrate, (await file.Properties.GetVideoPropertiesAsync()).Bitrate);
        }
        var profile = CreateProfile(composition.Clips[0], sourceBitrate);
        string workFolder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!, Guid.NewGuid().ToString("N"));

        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var output = await folder.CreateFileAsync(Path.GetFileName(outputPath), CreationCollisionOption.ReplaceExisting);

        progress ??= new Progress<double>();
        try
        {
            if (clip.Titles.Count > 0 || clip.Segments.Any(s => s.Effects.Count > 0))
            {
                Directory.CreateDirectory(workFolder);
                await VideoEffects.AddOverlaysAsync(composition, clip, profile.Video, workFolder, cancel);
            }
            await EncodeAsync(composition, output, profile, progress, cancel);
        }
        finally
        {
            try { if (Directory.Exists(workFolder)) Directory.Delete(workFolder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // goes with the temporary folder
        }
    }

    private static async Task EncodeAsync(MediaComposition composition, StorageFile output,
        MediaEncodingProfile profile, IProgress<double> progress, CancellationToken cancel)
    {
        try
        {
            var reason = await composition.RenderToFileAsync(output, MediaTrimmingPreference.Precise, profile)
                .AsTask(cancel, progress);
            if (reason == TranscodeFailureReason.None) return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Usually the graphics card's video encoder refusing the job; software encoding below is slower but dependable.
        }
        cancel.ThrowIfCancellationRequested();
        await RenderInSoftwareAsync(composition, output, profile, progress, cancel);
    }

    private static async Task RenderInSoftwareAsync(MediaComposition composition, StorageFile output,
        MediaEncodingProfile profile, IProgress<double> progress, CancellationToken cancel)
    {
        using var stream = await output.OpenAsync(FileAccessMode.ReadWrite);
        stream.Size = 0; // drop anything the failed attempt wrote
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = false };
        var job = await transcoder.PrepareMediaStreamSourceTranscodeAsync(
            composition.GenerateMediaStreamSource(profile), stream, profile);
        if (!job.CanTranscode)
            throw new InvalidOperationException($"Windows could not encode the video ({job.FailureReason}).");
        await job.TranscodeAsync().AsTask(cancel, progress);
    }

    private static async Task<MediaClip> CreateMediaClipAsync(VideoSegment segment)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(segment.FilePath));
        var media = await MediaClip.CreateFromFileAsync(file);
        media.TrimTimeFromStart = segment.Start;
        media.TrimTimeFromEnd = segment.FileDuration - segment.End;
        return media;
    }

    private static MediaEncodingProfile CreateProfile(MediaClip firstClip, double sourceBitrate)
    {
        var source = firstClip.GetVideoEncodingProperties();

        // These are already the upright dimensions for clips with a stored rotation.
        double width = source.Width, height = source.Height;
        if (width == 0 || height == 0) (width, height) = (1920, 1080);

        double scale = Math.Min(1, MaxSide / Math.Max(width, height));
        uint w = ToEven(width * scale), h = ToEven(height * scale);

        uint fpsNum = source.FrameRate.Numerator, fpsDen = source.FrameRate.Denominator;
        double fps = fpsDen == 0 ? 0 : (double)fpsNum / fpsDen;
        if (fps is < 1 or > 120) (fpsNum, fpsDen, fps) = (30, 1, 30);

        // At least as many bits as any source, with a floor that keeps low-bitrate codecs looking good.
        double bitrate = Math.Max(sourceBitrate, w * h * fps * 0.1);

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video.Width = w;
        profile.Video.Height = h;
        profile.Video.FrameRate.Numerator = fpsNum;
        profile.Video.FrameRate.Denominator = fpsDen;
        profile.Video.Bitrate = (uint)Math.Clamp(bitrate, 500_000, 100_000_000);
        return profile;
    }

    // H.264 needs even frame dimensions.
    private static uint ToEven(double value) => Math.Max(2, (uint)Math.Round(value / 2) * 2);
}

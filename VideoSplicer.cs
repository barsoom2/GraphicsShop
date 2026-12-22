using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace GraphicsShop;

public static class VideoSplicer
{
    private const int MaxSide = 3840;

    /// <summary>
    /// Joins two videos end to end into one MP4 (H.264/AAC). The result uses the first video's
    /// frame size and rate; a second video of a different shape is fitted inside that frame.
    /// </summary>
    public static async Task SpliceAsync(string firstPath, string secondPath, string outputPath,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var firstFile = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(firstPath));
        var secondFile = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(secondPath));

        var composition = new MediaComposition();
        composition.Clips.Add(await MediaClip.CreateFromFileAsync(firstFile));
        composition.Clips.Add(await MediaClip.CreateFromFileAsync(secondFile));

        var profile = await CreateProfileAsync(firstFile, secondFile, composition.Clips[0]);

        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var output = await folder.CreateFileAsync(Path.GetFileName(outputPath), CreationCollisionOption.ReplaceExisting);

        var reason = await composition.RenderToFileAsync(output, MediaTrimmingPreference.Precise, profile)
            .AsTask(cancel, progress ?? new Progress<double>());
        if (reason != TranscodeFailureReason.None)
            throw new InvalidOperationException($"Windows could not encode the spliced video ({reason}).");
    }

    /// <summary>Clockwise rotation, in degrees, that the file asks players to apply (phones often set this).</summary>
    public static async Task<int> GetRotationAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        return (int)(await file.Properties.GetVideoPropertiesAsync()).Orientation;
    }

    private static async Task<MediaEncodingProfile> CreateProfileAsync(StorageFile first, StorageFile second, MediaClip firstClip)
    {
        var props = await first.Properties.GetVideoPropertiesAsync();
        var otherProps = await second.Properties.GetVideoPropertiesAsync();
        var source = firstClip.GetVideoEncodingProperties();

        // These are already the upright dimensions for clips with a stored rotation.
        double width = source.Width, height = source.Height;
        if (width == 0 || height == 0) (width, height) = (1920, 1080);

        double scale = Math.Min(1, MaxSide / Math.Max(width, height));
        uint w = ToEven(width * scale), h = ToEven(height * scale);

        uint fpsNum = source.FrameRate.Numerator, fpsDen = source.FrameRate.Denominator;
        double fps = fpsDen == 0 ? 0 : (double)fpsNum / fpsDen;
        if (fps is < 1 or > 120) (fpsNum, fpsDen, fps) = (30, 1, 30);

        // At least as many bits as either source, with a floor that keeps low-bitrate codecs looking good.
        double bitrate = Math.Max(Math.Max(props.Bitrate, otherProps.Bitrate), w * h * fps * 0.1);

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

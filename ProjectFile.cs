using System.Text.Json;
using System.Text.Json.Serialization;

namespace GraphicsShop;

/// <summary>Everything needed to carry on where you left off. Videos are referred to, not copied in.</summary>
/// <param name="Videos">Each video file used, with its path relative to the project if it has one.</param>
/// <param name="Ticked">Positions in Clips of those chosen for splicing, in playing order.</param>
/// <param name="Playing">Position in Clips of the one in the player.</param>
public sealed record Project(int Version, Dictionary<string, string?> Videos, List<SavedClip> Clips,
    List<int> Ticked, int? Playing, TimeSpan Position);

/// <summary>
/// A clip as stored in a project. The names of the properties here, and of those in VideoSegment,
/// EffectRamp and TextTitle, are part of the file format, so renaming one breaks existing projects.
/// </summary>
public sealed record SavedClip(string Name, TimeSpan? From, TimeSpan? To, bool IsSaved,
    List<VideoSegment> Segments, List<TextTitle> Titles);

public static class ProjectFile
{
    public const string Extension = ".gshop";
    private const int CurrentVersion = 1;

    // Files can differ by a hair in how long Windows says they are; more than this means another video.
    private static readonly TimeSpan LengthTolerance = TimeSpan.FromSeconds(0.05);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true, // these are worked out from the others
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(string path, IReadOnlyList<VideoClip> clips, List<int> ticked, int? playing, TimeSpan position)
    {
        path = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(path)!;
        var videos = new Dictionary<string, string?>();
        foreach (string video in clips.SelectMany(c => c.Segments).Select(s => s.FilePath))
        {
            string relative = Path.GetRelativePath(folder, video);
            videos[video] = Path.IsPathRooted(relative) ? null : relative; // rooted when on another drive
        }
        var project = new Project(CurrentVersion, videos, clips.Select(c => c.ToSaved()).ToList(), ticked, playing, position);

        // Write to a new file first, so a failure can't damage an existing project.
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(project, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Reads a project without looking for its videos.</summary>
    /// <exception cref="InvalidDataException">The file isn't a project that this version can open.</exception>
    public static Project Read(string path)
    {
        string json = File.ReadAllText(path);
        try
        {
            using (var document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty(nameof(Project.Version), out var version)
                    && version.TryGetInt32(out int number) && number > CurrentVersion)
                    throw new InvalidDataException("It was saved by a newer version of GraphicsShop.");
            }
            if (JsonSerializer.Deserialize<Project>(json, Options) is { } project && IsUsable(project)) return project;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { }
        throw new InvalidDataException("The file is damaged, or isn't a GraphicsShop project.");
    }

    private static bool IsUsable(Project project)
    {
        bool IsClip(int index) => index >= 0 && index < project.Clips.Count;
        return project.Clips.All(c => c != null && c.Segments.Count > 0
                && c.Segments.All(s => s != null && project.Videos.ContainsKey(s.FilePath)
                    && s.Start >= TimeSpan.Zero && s.Start < s.End && s.End <= s.FileDuration)
                && c.Titles.All(t => t != null && t.Length >= TimeSpan.Zero && t.Stay >= TimeSpan.Zero))
            && project.Ticked.Count <= 2 && project.Ticked.Distinct().Count() == project.Ticked.Count && project.Ticked.All(IsClip)
            && (project.Playing is not { } playing || IsClip(playing));
    }

    /// <summary>
    /// Finds where each video is now. The place beside the project is tried first, so that a folder
    /// holding both can be moved or copied, and then the original place.
    /// </summary>
    /// <param name="ask">
    /// Called with a video's old path and what is wrong when it isn't found. Returns where it is, or
    /// null to do without it. May throw OperationCanceledException to give up.
    /// </param>
    /// <returns>The new path for each old one, without those that are to be left out.</returns>
    public static async Task<Dictionary<string, string>> FindVideosAsync(Project project, string projectPath,
        Func<string, string, string?> ask)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var lengths = project.Clips.SelectMany(c => c.Segments).GroupBy(s => s.FilePath)
            .ToDictionary(g => g.Key, g => g.First().FileDuration);
        var found = new Dictionary<string, string>();
        string? chosenFolder = null; // other missing videos are probably there too
        foreach (var (video, length) in lengths)
        {
            var places = new List<string>();
            if (project.Videos[video] is { } relative) places.Add(Path.GetFullPath(relative, folder));
            places.Add(video);
            if (chosenFolder != null) places.Add(Path.Combine(chosenFolder, Path.GetFileName(video)));

            string problem = "";
            foreach (string place in places.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string? trouble = await CheckAsync(place, length);
                if (trouble == null)
                {
                    found[video] = place;
                    break;
                }
                if (problem == "" || File.Exists(place)) problem = trouble;
            }
            while (!found.ContainsKey(video) && ask(video, problem) is { } chosen)
            {
                problem = await CheckAsync(chosen, length) ?? "";
                if (problem != "") continue;
                found[video] = chosen;
                chosenFolder = Path.GetDirectoryName(chosen);
            }
        }
        return found;
    }

    /// <summary>What is wrong with using a file as a video of a certain length, or null if nothing is.</summary>
    private static async Task<string?> CheckAsync(string path, TimeSpan length)
    {
        if (!File.Exists(path)) return "It has been moved, renamed or deleted.";
        try
        {
            var video = await VideoSplicer.OpenAsync(path);
            return (video.Duration - length).Duration() <= LengthTolerance ? null
                : $"The file there is a different video: it lasts {TimeText.Precise(video.Duration)}, not {TimeText.Precise(length)}.";
        }
        catch (Exception)
        {
            return "The file there can't be opened as a video.";
        }
    }
}

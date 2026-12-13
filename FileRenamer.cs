namespace GraphicsShop;

public static class FileRenamer
{
    /// <summary>
    /// Files to rename, sorted by name. Hidden and system files (desktop.ini, Thumbs.db, ...) are skipped.
    /// </summary>
    public static List<string> GetFiles(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles()
            .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.FullName)
            .ToList();

    /// <summary>Returns an error message if the base name can't be used in a file name, otherwise null.</summary>
    public static string? ValidateBaseName(string baseName)
    {
        if (string.IsNullOrWhiteSpace(baseName)) return "Please enter a base name.";
        if (baseName.Contains(' ')) return "The base name can't contain spaces.";
        if (baseName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return "The base name contains characters that aren't allowed in file names.";
        return null;
    }

    /// <summary>
    /// Renames each file to baseName + number + original extension, numbering from startNumber.
    /// Works in two passes (first to temporary names) so a new name never collides with a file
    /// that hasn't been renamed yet. Returns a list of failures (empty on success).
    /// </summary>
    public static List<string> RenameAll(IReadOnlyList<string> files, string baseName, long startNumber,
        IProgress<(int done, string name)>? progress = null)
    {
        var failures = new List<string>();
        if (files.Count == 0) return failures;

        string folder = Path.GetDirectoryName(files[0])!;
        string tag = "~gsrename-" + Guid.NewGuid().ToString("N")[..8] + "-";

        // Pass 1: move every file to a unique temporary name.
        var temps = new List<(string original, string temp, string final)>();
        for (int i = 0; i < files.Count; i++)
        {
            string original = files[i];
            string temp = Path.Combine(folder, tag + i);
            string final = Path.Combine(folder, baseName + (startNumber + i) + Path.GetExtension(original));
            try
            {
                File.Move(original, temp);
                temps.Add((original, temp, final));
            }
            catch (Exception ex)
            {
                // Undo what was moved so far, leaving the folder as it was.
                foreach (var t in temps) TryMove(t.temp, t.original);
                failures.Add($"{Path.GetFileName(original)}: {ex.Message}");
                failures.Add("Nothing was renamed.");
                return failures;
            }
        }

        // Pass 2: move each temporary file to its final name.
        for (int i = 0; i < temps.Count; i++)
        {
            var (original, temp, final) = temps[i];
            try
            {
                File.Move(temp, final);
            }
            catch (Exception ex)
            {
                string kept = TryMove(temp, original) ? "kept its original name" : $"left as {Path.GetFileName(temp)}";
                failures.Add($"{Path.GetFileName(original)} ({kept}): {ex.Message}");
            }
            progress?.Report((i + 1, Path.GetFileName(final)));
        }

        return failures;
    }

    private static bool TryMove(string from, string to)
    {
        try { File.Move(from, to); return true; }
        catch { return false; }
    }
}

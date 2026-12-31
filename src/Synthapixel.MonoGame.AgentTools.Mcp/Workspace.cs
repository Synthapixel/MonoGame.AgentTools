using System.Globalization;

namespace Synthapixel.MonoGame.AgentTools.Mcp;

/// <summary>The folder the server was started in (the repository root) and where it writes output.</summary>
internal sealed class Workspace(string root)
{
    public const string FolderName = ".agenttools";

    public string Root { get; } = Path.GetFullPath(root);

    public string CapturesDirectory => Path.Combine(Root, FolderName, "captures");

    /// <summary>Where the game records live play, one folder per session (written by the library, not the server).</summary>
    public string SessionsDirectory => Path.Combine(Root, FolderName, "sessions");

    /// <summary>
    /// A capture or live session by name, with the input and timing files it keeps: a capture first, then
    /// a session. Null when neither exists or the name is a path.
    /// </summary>
    public RunFolder? FindRun(string name)
    {
        if (!IsPlainName(name))
            return null;
        if (Path.Combine(CapturesDirectory, name) is var capture && Directory.Exists(capture))
            return new RunFolder(capture, RunFolder.CaptureRecording);
        if (Path.Combine(SessionsDirectory, name) is var session && Directory.Exists(session))
            return new RunFolder(session, RunFolder.SessionRecording);
        return null;
    }

    /// <summary>
    /// Creates the output folder with a <c>.gitignore</c> of <c>*</c>, so captures are never committed
    /// and nothing needs adding to the repository's own ignore file (as pytest and Ruff do for their caches).
    /// </summary>
    public string EnsureCapturesDirectory()
    {
        var folder = Path.Combine(Root, FolderName);
        Directory.CreateDirectory(CapturesDirectory);
        var ignore = Path.Combine(folder, ".gitignore");
        if (!File.Exists(ignore))
            File.WriteAllText(ignore, "# Created by Synthapixel.MonoGame.AgentTools.Mcp.\n*\n");
        return CapturesDirectory;
    }

    /// <summary>Unnamed runs of each kind beyond this many are deleted, least recently used first (pytest keeps 3 runs of its temp folders).</summary>
    public const int KeptAutomaticCaptures = 10;

    /// <summary>
    /// Unnamed runs of a kind beyond this much are deleted too, least recently used first, as ccache bounds its cache,
    /// except the last <see cref="AlwaysKeptCaptures"/>: a 3 s capture takes from 10 MB to over 200 MB, depending on the game.
    /// </summary>
    public const long KeptAutomaticBytes = 4L << 30;

    /// <summary>The new run, the one before it and one more, whatever their size.</summary>
    public const int AlwaysKeptCaptures = 3;

    /// <summary>Kept captures are mentioned in results once they hold this much.</summary>
    public const long KeptNoteBytes = 1L << 30;
    private const string AutomaticMarker = ".automatic";
    private readonly Lock _lock = new();
    private readonly List<string> _inUse = [];

    /// <summary>
    /// Creates an empty folder for a run. A named run replacing one of the same name empties it; an unnamed one
    /// gets a free name, so two started in the same second don't share a folder. An unnamed run is marked with its
    /// <paramref name="pool"/> (<c>capture</c> or <c>profile</c>), and old ones in the same pool are pruned,
    /// so profiles never push out the captures an agent is still making sheets from. Folders holding a path
    /// in <paramref name="keep"/> (a baseline, a replayed input) survive and count as just used, and a user's
    /// folder that happens to look like an unnamed run is never pruned, since it has no marker.
    /// </summary>
    public string PrepareCapture(string name, string? pool = null, IEnumerable<string>? keep = null, long maxBytes = KeptAutomaticBytes)
    {
        lock (_lock)
        {
            var captures = EnsureCapturesDirectory();
            var folder = Path.Combine(captures, name);
            if (pool is null)
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
                Directory.CreateDirectory(folder);
            }
            else
            {
                for (var n = 2; Directory.Exists(folder); ++n)
                    folder = Path.Combine(captures, $"{name}-{n}");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, AutomaticMarker), $"{pool}\n{Path.GetFileName(folder)}\n");
            }

            var kept = (keep ?? []).Select(Path.GetFullPath).ToList();
            var old = new List<(DirectoryInfo Directory, DateTime Used)>();
            foreach (var directory in new DirectoryInfo(captures).EnumerateDirectories())
            {
                if (Automatic(directory) is not { } run)
                    continue;
                if (kept.Any(k => IsWithin(k, directory.FullName)))
                    MarkUsed(directory.FullName);
                else if (run.Pool == pool)
                    old.Add((directory, run.Used));
            }
            var count = 0;
            long bytes = 0;
            foreach (var (directory, _) in old.OrderByDescending(d => d.Used))
            {
                bytes += Size(directory);
                if (++count <= AlwaysKeptCaptures || (count <= KeptAutomaticCaptures && bytes <= maxBytes))
                    continue;
                try
                {
                    directory.Delete(recursive: true);
                }
                catch (IOException)
                {
                    // Open in a viewer; pruned next time.
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            return folder;
        }
    }

    /// <summary>
    /// An unnamed run's pool and when it was last used, or null for a kept one: named, or renamed since, as
    /// renaming a session keeps it. Markers from before they held the name mark the folder whatever it's called,
    /// and those from before there were pools are empty.
    /// </summary>
    private static (string Pool, DateTime Used)? Automatic(DirectoryInfo directory)
    {
        var marker = new FileInfo(Path.Combine(directory.FullName, AutomaticMarker));
        if (!marker.Exists)
            return null;
        var lines = File.ReadAllLines(marker.FullName);
        if (lines.Length > 1 && !lines[1].Equals(directory.Name, StringComparison.OrdinalIgnoreCase))
            return null;
        return (lines.Length > 0 && lines[0].Trim() is { Length: > 0 } pool ? pool : "capture", marker.LastWriteTimeUtc);
    }

    /// <summary>
    /// Counts an unnamed run as just used, so a baseline that's still being compared with outlives the runs
    /// compared with it. The marker's write time holds it, since access times are often off.
    /// </summary>
    private static void MarkUsed(string folder)
    {
        var marker = Path.Combine(folder, AutomaticMarker);
        try
        {
            if (File.Exists(marker))
                File.SetLastWriteTimeUtc(marker, DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Read-only: it's pruned by its older time.
        }
    }

    /// <summary>Holds the folders of a run in progress (its output, baseline and replayed files) against <see cref="DeleteCaptures"/>.</summary>
    public IDisposable Use(IEnumerable<string> paths)
    {
        var held = paths.Select(Path.GetFullPath).ToList();
        lock (_lock)
            _inUse.AddRange(held);
        return new Hold(this, held);
    }

    private sealed class Hold(Workspace workspace, List<string> paths) : IDisposable
    {
        public void Dispose()
        {
            lock (workspace._lock)
            {
                foreach (var path in paths)
                    workspace._inUse.Remove(path);
                paths.Clear();
            }
        }
    }

    /// <summary>
    /// Deletes captures by name and returns the bytes freed. Only folders directly under
    /// <see cref="CapturesDirectory"/> that hold what a run writes can be named, matched against the folders
    /// there rather than built into a path. Nothing is deleted unless every name can be.
    /// </summary>
    public long DeleteCaptures(IReadOnlyCollection<string> names)
    {
        lock (_lock)
        {
            var folders = Directory.Exists(CapturesDirectory)
                ? new DirectoryInfo(CapturesDirectory).GetDirectories().ToDictionary(d => d.Name, StringComparer.Ordinal)
                : [];
            var chosen = new Dictionary<string, DirectoryInfo>(StringComparer.Ordinal);
            var errors = new List<string>();
            foreach (var name in names)
            {
                if (!folders.TryGetValue(name, out var folder))
                    errors.Add($"there's no capture '{name}' in {Display(CapturesDirectory)}");
                else if (folder.LinkTarget is not null || !RunFiles.Any(f => File.Exists(Path.Combine(folder.FullName, f))))
                    errors.Add($"'{name}' doesn't look like a capture (none of {string.Join(", ", RunFiles)})");
                else if (_inUse.Any(p => IsWithin(p, folder.FullName)))
                    errors.Add($"'{name}' is in use by a run in progress");
                else
                    chosen[folder.Name] = folder;
            }
            if (errors.Count > 0)
                throw new ToolException($"Nothing was deleted: {string.Join("; ", errors)}.");
            long freed = 0;
            foreach (var folder in chosen.Values)
            {
                var size = Size(folder);
                try
                {
                    folder.Delete(recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new ToolException($"Couldn't delete all of '{folder.Name}' (is a file in it open?): {e.Message} {FormatSize(freed)} freed before it.");
                }
                freed += size;
            }
            return freed;
        }
    }

    /// <summary>What marks a folder as a run's: the server's marker, or what the game writes when it finishes or fails.</summary>
    private static readonly string[] RunFiles = ["summary.json", "error.txt", AutomaticMarker];

    /// <summary>
    /// A line for a run's result when the kept captures hold <paramref name="threshold"/> bytes or more, with
    /// the largest, so they're noticed before they fill the disk; null below that.
    /// </summary>
    public string? KeptNote(long threshold = KeptNoteBytes)
    {
        if (!Directory.Exists(CapturesDirectory))
            return null;
        var kept = new DirectoryInfo(CapturesDirectory).EnumerateDirectories()
            .Where(d => d.LinkTarget is null && Automatic(d) is null)
            .Select(d => (d.Name, Size: Size(d)))
            .OrderByDescending(d => d.Size)
            .ToList();
        var total = kept.Sum(d => d.Size);
        if (kept.Count == 0 || total < threshold)
            return null;
        return $"Kept captures: {kept.Count} named, {FormatSize(total)}, largest {string.Join(", ", kept.Take(3).Select(d => $"{d.Name} {FormatSize(d.Size)}"))}. "
            + "Delete the ones you made and no longer need with delete_captures.";
    }

    private static long Size(DirectoryInfo folder)
    {
        try
        {
            return folder.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;   // Being written or deleted by another session.
        }
    }

    internal static string FormatSize(long bytes) => bytes >= 1L << 30
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.0} MB");

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool IsWithin(string path, string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return full.Equals(parent, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A capture's folder: a name under <see cref="CapturesDirectory"/>, or a path.</summary>
    public string ResolveCapture(string capture)
    {
        var path = IsPlainName(capture) ? Path.Combine(CapturesDirectory, capture) : Path.GetFullPath(capture, Root);
        if (!File.Exists(Path.Combine(path, "summary.json")))
            throw new ToolException($"No capture at {Display(path)} (summary.json is missing).");
        MarkUsed(path);
        return path;
    }

    /// <summary>
    /// A path as tool results show it: relative to the workspace with forward slashes, which the agent
    /// resolves against the same root, at a fraction of the tokens; absolute when outside it.
    /// </summary>
    public string Display(string path)
    {
        var relative = Path.GetRelativePath(Root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative.Replace('\\', '/');
    }

    /// <summary>A capture as tool results name it: its name when it's under <see cref="CapturesDirectory"/>, else its path.</summary>
    public string DisplayCapture(string folder) =>
        string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))), Path.GetFullPath(CapturesDirectory), StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
            : Display(folder);

    /// <summary>A folder name and nothing else. Windows drops trailing dots and spaces, so "..." would name the parent folder.</summary>
    public static bool IsPlainName(string name) =>
        name.Length > 0 && name[^1] is not ('.' or ' ') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}

/// <summary>A capture's or session's folder and the base name of the input and timing files it keeps.</summary>
internal sealed record RunFolder(string Folder, string Recording)
{
    /// <summary>The library's names for them: <c>CaptureRunner.Recording</c> and <c>LiveMonitor.SessionInput</c>.</summary>
    public const string CaptureRecording = "capture";
    public const string SessionRecording = "session";
    public const string InputExtension = ".input";
    public const string TimingExtension = ".timing";

    public string Input => Recording + InputExtension;

    public string Timing => Recording + TimingExtension;
}

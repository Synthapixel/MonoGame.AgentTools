using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Synthapixel.MonoGame.AgentTools.Hud;
using Synthapixel.MonoGame.AgentTools.Mcp.Imaging;

namespace Synthapixel.MonoGame.AgentTools.Mcp.Tools;

[McpServerToolType]
internal sealed partial class SheetTools(Workspace workspace)
{
    private const int MaxTiles = 48;

    /// <summary>
    /// Rows of a comparison. Six rows of 16:9 frames fit the 1568 px limit at full detail; more are
    /// allowed, and the client shrinks the sheet.
    /// </summary>
    private const int MaxComparedFrames = 12;

    /// <summary>Frame ranges listed before "and N more": enough to see a pattern, and the line stays short.</summary>
    private const int MaxRanges = 8;
    private static readonly Lazy<PixelFont> Font = new(PixelFont.LoadDefault);

    [McpServerTool(Name = "contact_sheet", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("""
        Makes another contact sheet from a capture's saved frames without re-running the game: zoom into a
        moment (a shorter time range, more frames) or an effect (a crop) after looking at capture's sheet,
        compare every saved frame with a baseline capture's, or compare two of its own frames. Tiles are labeled with frame number and game time;
        small crops are enlarged.
        """)]
    public CallToolResult ContactSheet(
        [Description("The capture: its name under .agenttools/captures (as returned by capture), or a folder path.")]
        string capture,
        [Description("Start of the time range in game seconds. Default: the first saved frame.")]
        double? from = null,
        [Description("End of the time range in game seconds, inclusive. Default: the last saved frame.")]
        double? to = null,
        [Description(SheetOptions.CountDescription)]
        int? count = null,
        [Description(SheetOptions.FramesDescription)]
        string? frames = null,
        [Description(SheetOptions.ColumnsDescription)]
        int columns = 4,
        [Description("Region of each frame to show, 'x,y,width,height' in frame pixels.")]
        string? crop = null,
        [Description(SheetOptions.BaselineDescription)]
        string? baseline = null,
        [Description(SheetOptions.DiffDescription)]
        bool diff = true)
    {
        var options = new SheetOptions { From = from, To = to, Count = count, Frames = frames, Columns = columns, Crop = crop, Baseline = baseline, Diff = diff };
        var sheet = Make(workspace, workspace.ResolveCapture(capture), options);
        var text = new TextContentBlock { Text = sheet.Verdict is null ? sheet.Caption : $"{sheet.Verdict}\n{sheet.Caption}" };
        return new CallToolResult { Content = sheet.Image is null ? [text] : [text, sheet.Image] };
    }

    /// <summary>A sheet to return. Only a comparison has a verdict, and it has no image when nothing changed.</summary>
    internal sealed record Sheet(string? Verdict, string Caption, ImageContentBlock? Image);

    /// <summary>A row of frames asked for by number: A and B differ only in a pair, such as <c>15:75</c>.</summary>
    private readonly record struct FramePair(int A, int B)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"f{A}") + (A == B ? "" : string.Create(CultureInfo.InvariantCulture, $":f{B}"));
    }

    /// <summary>
    /// Builds and saves a sheet from <paramref name="folder"/>'s saved frames, or a comparison: with
    /// <see cref="SheetOptions.Baseline"/>, or between the capture's own frames when <see cref="SheetOptions.Frames"/> has pairs.
    /// </summary>
    internal static Sheet Make(Workspace workspace, string folder, SheetOptions options)
    {
        var frames = RequestedFrames(options);
        var comparing = options.Baseline is not null;
        var (defaultCount, maxCount) = comparing ? (6, MaxComparedFrames) : (12, MaxTiles);
        var count = options.Count ?? defaultCount;
        if (count < 1 || count > maxCount)
            throw new ToolException($"count must be between 1 and {maxCount}{(comparing ? " when comparing" : "")}.");
        if (options.Columns < 1)
            throw new ToolException("columns must be at least 1.");
        var region = options.Crop is null ? (Crop?)null : Crop.Parse(options.Crop);

        var fps = ReadFps(folder);
        var saved = InRange(workspace.DisplayCapture(folder), SavedFrames(Path.Combine(folder, "frames"), fps), options);
        if (frames is not null)
            RequireSaved(workspace.DisplayCapture(folder), saved, comparing ? frames.Select(p => p.B) : frames.SelectMany(p => new[] { p.A, p.B }));
        if (comparing)
            return Compare(workspace, folder, options, count, frames, region, fps, saved);

        var byFrame = saved.ToDictionary(t => t.Frame);
        if (frames is not null && frames[0].A != frames[0].B)
            return ComparePairs(workspace, folder, options, frames, region, byFrame);

        var tiles = frames is null ? Imaging.ContactSheet.PickEvenly(saved, count) : frames.Select(p => byFrame[p.A]).ToList();
        var image = Imaging.ContactSheet.Build(tiles, options.Columns, region, Font.Value);
        var name = string.Create(CultureInfo.InvariantCulture, $"f{tiles[0].Frame}-f{tiles[^1].Frame}_c{options.Columns}") + Suffix(tiles.Count, region, frames);
        var png = Save(folder, name, image, out var path);
        var caption = string.Create(CultureInfo.InvariantCulture,
            $"Sheet {workspace.Display(path)} ({image.Width}x{image.Height}), {Math.Min(options.Columns, tiles.Count)} per row: ")
            + string.Join(", ", tiles.Select(t => string.Create(CultureInfo.InvariantCulture, $"f{t.Frame} {t.Seconds:0.000}s")))
            + (frames is null && tiles.Count < count ? string.Create(CultureInfo.InvariantCulture, $"\nOnly {tiles.Count} saved frames in range, so {tiles.Count} tiles, not {count}.") : "");
        return new Sheet(null, caption, ImageContentBlock.FromBytes(png, "image/png"));
    }

    /// <summary>
    /// The frames <see cref="SheetOptions.Frames"/> lists, as listed without repeats, or null when it's left out.
    /// Without a baseline they're all single frames or all pairs.
    /// </summary>
    private static FramePair[]? RequestedFrames(SheetOptions options)
    {
        if (options.Frames is null)
            return null;
        if (options.From is not null || options.To is not null || options.Count is not null)
            throw new ToolException("frames picks the exact frames, so leave out from, to and count.");

        static int Frame(string text, string entry) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var frame) && frame > 0 ? frame
                : throw new ToolException($"frames expects frame numbers such as '5,45', or pairs such as '15:75'; got '{entry}'.");
        var entries = options.Frames.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var frames = entries.Select(entry =>
        {
            var colon = entry.IndexOf(':', StringComparison.Ordinal);
            return colon < 0 ? new FramePair(Frame(entry, entry), Frame(entry, entry)) : new FramePair(Frame(entry[..colon], entry), Frame(entry[(colon + 1)..], entry));
        }).Distinct().ToArray();

        var pairs = entries.Count(e => e.Contains(':', StringComparison.Ordinal));
        if (options.Baseline is null && pairs > 0)
        {
            if (pairs < entries.Length)
                throw new ToolException("Without a baseline, frames takes either numbers, for a sheet, or pairs such as '15:75', for a comparison; not both.");
            if (frames.FirstOrDefault(p => p.A == p.B) is { A: > 0 } same)
                throw new ToolException($"frames pairs {same} with itself; without a baseline a pair needs two different frames.");
        }
        var (most, when) = options.Baseline is null && pairs == 0 ? (MaxTiles, "frames") : (MaxComparedFrames, "rows when comparing");
        if (frames.Length == 0 || frames.Length > most)
            throw new ToolException($"frames must list 1 to {most} {when}, got {frames.Length}.");
        return frames;
    }

    /// <summary>
    /// Fails before a run for a sheet it couldn't make: frames that <paramref name="save"/> leaves out, or that
    /// the baseline didn't save.
    /// </summary>
    internal static void CheckFrames(Workspace workspace, SheetOptions options, string? save, string? baseline)
    {
        if (RequestedFrames(options) is not { } frames)
            return;
        FrameSelection saving;
        try
        {
            saving = save is null ? FrameSelection.All : FrameSelection.Parse(save, "save");
        }
        catch (ArgumentException e)
        {
            throw new ToolException(e.Message);
        }
        var left = (baseline is null ? frames.SelectMany(p => new[] { p.A, p.B }) : frames.Select(p => p.B)).Distinct().Where(f => !saving.Includes(f)).ToList();
        if (left.Count > 0)
            throw new ToolException($"save '{save}' leaves out frames that sheet.frames asks for: {string.Join(", ", left.Select(f => $"f{f}"))}. Save them too, or ask for others.");
        if (baseline is not null)
            RequireSaved(workspace.DisplayCapture(baseline), SavedFrames(Path.Combine(baseline, "frames"), fps: 60), frames.Select(p => p.A));
    }

    /// <summary>Throws for frames that weren't saved, naming the nearest ones that were.</summary>
    private static void RequireSaved(string capture, List<SheetTile> saved, IEnumerable<int> frames)
    {
        var numbers = saved.Select(t => t.Frame).ToHashSet();
        var missing = frames.Distinct().Where(f => !numbers.Contains(f)).ToList();
        if (missing.Count == 0)
            return;
        if (saved.Count == 0)
            throw new ToolException($"{capture} saved no frames; capture again with save 'all' or 'every:N'.");
        string Nearest(int frame)
        {
            var after = saved.FindIndex(t => t.Frame > frame);
            var nearest = after < 0 ? [saved[^1]] : after == 0 ? [saved[0]] : new[] { saved[after - 1], saved[after] };
            return $"f{frame} (nearest: {string.Join(" and ", nearest.Select(t => $"f{t.Frame}"))})";
        }
        throw new ToolException($"{capture} didn't save {string.Join(", ", missing.Select(Nearest))}.");
    }

    /// <summary>Compares pairs of the capture's own frames: has it stopped moving, is it back to how it started.</summary>
    private static Sheet ComparePairs(Workspace workspace, string folder, SheetOptions options, FramePair[] frames, Crop? region, Dictionary<int, SheetTile> saved)
    {
        var hud = ReadHud(folder);
        var rows = frames.Select(p => (A: saved[p.A], B: saved[p.B])).ToList();
        var (text, image, changed) = DrawRows(workspace, folder, "pairs", rows, options, region, hud, frames,
            $"Pairs of frames from {workspace.DisplayCapture(folder)}, A:B. ", "Any changed pixel counts.", lead: "");
        return new Sheet(PairVerdict(frames, changed), text, image);
    }

    private static string PairVerdict(FramePair[] frames, double[] changed)
    {
        var differing = Enumerable.Range(0, frames.Length).Where(i => changed[i] > 0).Select(i => $"{frames[i]} ({Imaging.ContactSheet.Percent(changed[i])})").ToList();
        return string.Create(CultureInfo.InvariantCulture, $"{frames.Length} {(frames.Length == 1 ? "pair" : "pairs")} compared, ")
            + (differing.Count == 0 ? "all identical"
                : string.Create(CultureInfo.InvariantCulture, $"{differing.Count} {(differing.Count == 1 ? "differs" : "differ")}: ") + string.Join(", ", differing));
    }

    /// <summary>
    /// Compares every frame saved in both captures, and shows the ones that differ most. When all are identical
    /// there's nothing to show, so no image; without <see cref="SheetOptions.Diff"/> the rows are for judging
    /// by eye, and evenly spaced ones are shown. Frames asked for by number are always shown.
    /// </summary>
    private static Sheet Compare(Workspace workspace, string folder, SheetOptions options, int count, FramePair[]? frames, Crop? region, double fps, List<SheetTile> saved)
    {
        var baseline = workspace.ResolveCapture(options.Baseline!);
        var baselineFps = ReadFps(baseline);
        if (baselineFps != fps)
            throw new ToolException(string.Create(CultureInfo.InvariantCulture,
                $"The captures ran at {baselineFps:0.###} and {fps:0.###} fps, so the same frame number isn't the same moment."));
        var baselineSaved = SavedFrames(Path.Combine(baseline, "frames"), fps);
        var baselineFrames = baselineSaved.ToDictionary(t => t.Frame);
        if (frames is not null)
            RequireSaved(workspace.DisplayCapture(baseline), baselineSaved, frames.Select(p => p.A));
        var pairs = saved.Where(t => baselineFrames.ContainsKey(t.Frame)).Select(t => (A: baselineFrames[t.Frame], B: t)).ToList();
        if (pairs.Count == 0 && frames is null)
            throw new ToolException("The captures have no saved frames in common in that range; capture both with the same save option.");

        var hud = Crop.Union(ReadHud(baseline), ReadHud(folder));
        var names = $"A = {workspace.DisplayCapture(baseline)}, B = {workspace.DisplayCapture(folder)}. ";
        const string counts = "Any changed pixel counts, since the same build and arguments draw the same frames.";
        // Everything B saved, not only what's in range: under real timing a frame's game time differs between runs.
        var savedInB = SavedFrames(Path.Combine(folder, "frames"), fps).ToDictionary(t => t.Frame);
        string Name(IReadOnlyList<(SheetTile A, SheetTile B)> shown) =>
            string.Create(CultureInfo.InvariantCulture, $"vs-{Path.GetFileName(baseline)}_f{shown[0].B.Frame}-f{shown[^1].B.Frame}");
        if (pairs.Count == 0)
        {
            // Listed pairs, such as 15:75, can be compared even when no frame number was saved in both.
            var listed = frames!.Select(p => (A: baselineFrames[p.A], B: savedInB[p.B])).ToList();
            var drawn = DrawRows(workspace, folder, Name(listed), listed, options, region, hud, frames, names, counts, lead: "");
            return new Sheet(PairVerdict(frames!, drawn.Changed), drawn.Text, drawn.Image);
        }

        var changed = Imaging.ContactSheet.Compare(pairs, region, hud);
        var baselineInRange = baselineSaved.Where(t => IsInRange(t, options)).ToList();
        var verdict = Verdict(pairs, changed,
            Ranges(baselineInRange, i => !savedInB.ContainsKey(baselineInRange[i].Frame)),
            Ranges(saved, i => !baselineFrames.ContainsKey(saved[i].Frame)));

        var differing = Enumerable.Range(0, pairs.Count).Where(i => changed[i] > 0).ToList();
        if (differing.Count == 0 && options.Diff && frames is null)
            return new Sheet(verdict, $"{names}Nothing changed, so there's no image; contact_sheet without baseline shows the frames.{Scope(region, hud, blue: false)}", null);

        var rows = frames is not null ? frames.Select(p => (A: baselineFrames[p.A], B: savedInB[p.B])).ToList()
            : differing.Count == 0 ? Imaging.ContactSheet.PickEvenly(pairs, count)
            : differing.OrderByDescending(i => changed[i]).Take(count).Order().Select(i => pairs[i]).ToList();
        var (text, image, _) = DrawRows(workspace, folder, Name(rows), rows, options, region, hud, frames, names, counts,
            lead: frames is null && differing.Count > rows.Count ? string.Create(CultureInfo.InvariantCulture, $"The {rows.Count} that differ most: ") : "");
        return new Sheet(verdict, text, image);
    }

    /// <summary>Draws and saves a comparison's rows, and describes them: what A and B are, then each row's result.</summary>
    private static (string Text, ImageContentBlock Image, double[] Changed) DrawRows(Workspace workspace, string folder, string name,
        IReadOnlyList<(SheetTile A, SheetTile B)> rows, SheetOptions options, Crop? region, Crop? hud, FramePair[]? frames, string names, string counts, string lead)
    {
        var changed = new double[rows.Count];
        var image = Imaging.ContactSheet.BuildComparison(rows, region, Font.Value, changed, options.Diff, hud);
        var png = Save(folder, name + (options.Diff ? "" : "_nodiff") + Suffix(rows.Count, region, frames), image, out var path);
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"Comparison {workspace.Display(path)} ({image.Width}x{image.Height}). ")
            .Append(names)
            .Append(options.Diff ? "Each row: A | B | changed pixels in red, brighter for larger changes. " : "Each row: A | B. ")
            .Append(counts)
            .Append(Scope(region, hud, blue: options.Diff))
            .Append('\n')
            .Append(lead)
            .AppendJoin(", ", rows.Select((row, i) => $"{new FramePair(row.A.Frame, row.B.Frame)} "
                + (row.A.Frame == row.B.Frame ? "" : string.Create(CultureInfo.InvariantCulture, $"{row.A.Seconds:0.000}s:"))
                + string.Create(CultureInfo.InvariantCulture, $"{row.B.Seconds:0.000}s {Imaging.ContactSheet.ChangedLabel(changed[i])}")));
        return (text.ToString(), ImageContentBlock.FromBytes(png, "image/png"), changed);
    }

    /// <summary>What a comparison leaves out: everything but the crop, and the HUD's area.</summary>
    private static string Scope(Crop? region, Crop? hud, bool blue) =>
        (region is { } r ? string.Create(CultureInfo.InvariantCulture, $" Only the crop ({r.X},{r.Y},{r.Width},{r.Height}) is compared.") : "")
        + (hud is { } h ? string.Create(CultureInfo.InvariantCulture, $" The HUD's area ({h.X},{h.Y},{h.Width},{h.Height}{(blue ? ", blue" : "")}) isn't compared.") : "");

    /// <summary>
    /// The comparison in one line. Frames saved in only one capture are part of it, so a run that ended early
    /// or saved fewer frames can't be read as identical.
    /// </summary>
    private static string Verdict(List<(SheetTile A, SheetTile B)> pairs, double[] changed, FrameRanges onlyInA, FrameRanges onlyInB)
    {
        var missing = onlyInA.Frames + onlyInB.Frames;
        var frames = pairs.Count + missing;
        var text = new StringBuilder();
        if (missing > 0)
            text.Append(CultureInfo.InvariantCulture, $"{pairs.Count} of ");
        text.Append(CultureInfo.InvariantCulture, $"{frames} {(frames == 1 ? "frame" : "frames")} compared, ");

        var differing = Ranges(pairs.ConvertAll(p => p.B), i => changed[i] > 0);
        if (differing.Frames == 0)
        {
            text.Append(missing > 0 ? string.Create(CultureInfo.InvariantCulture, $"those {pairs.Count} identical") : "all identical");
        }
        else
        {
            var worst = Array.IndexOf(changed, changed.Max());
            text.Append(CultureInfo.InvariantCulture, $"{differing.Frames} {(differing.Frames == 1 ? "differs" : "differ")}: {differing.Text} (")
                .Append(differing.Frames == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $"worst f{pairs[worst].B.Frame}, "))
                .Append(Imaging.ContactSheet.Percent(changed[worst])).Append(')');
        }
        if (missing > 0)
        {
            text.Append("; not compared: ").AppendJoin(", ", new[] { (Side: "A", Saved: onlyInA), (Side: "B", Saved: onlyInB) }
                .Where(s => s.Saved.Frames > 0)
                .Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Saved.Frames} saved only in {s.Side} ({s.Saved.Text})")));
        }
        return text.ToString();
    }

    private readonly record struct FrameRanges(int Frames, string Text);

    /// <summary>
    /// The chosen frames, with neighbors among the saved ones joined: <c>f12, f30-f45</c>. Only the first
    /// <see cref="MaxRanges"/> are listed, then how many more and where the last ends.
    /// </summary>
    private static FrameRanges Ranges(List<SheetTile> saved, Predicate<int> chosen)
    {
        var frames = 0;
        var ranges = new List<(int First, int Last)>();
        for (int i = 0; i < saved.Count; ++i)
        {
            if (!chosen(i))
                continue;
            ++frames;
            if (i > 0 && chosen(i - 1))
                ranges[^1] = (ranges[^1].First, saved[i].Frame);
            else
                ranges.Add((saved[i].Frame, saved[i].Frame));
        }
        var text = string.Join(", ", ranges.Take(MaxRanges).Select(r =>
            string.Create(CultureInfo.InvariantCulture, $"f{r.First}") + (r.Last > r.First ? string.Create(CultureInfo.InvariantCulture, $"-f{r.Last}") : "")));
        if (ranges.Count > MaxRanges)
            text += string.Create(CultureInfo.InvariantCulture, $" and {ranges.Count - MaxRanges} more up to f{ranges[^1].Last}");
        return new FrameRanges(frames, text);
    }

    // Named by the tiles drawn, which is fewer than asked for when fewer frames were saved in range. Listed frames
    // add a hash, since another choice can have the same ends and count.
    private static string Suffix(int tiles, Crop? region, FramePair[]? frames) => string.Create(CultureInfo.InvariantCulture, $"_n{tiles}")
        + (region is { } r ? string.Create(CultureInfo.InvariantCulture, $"_crop{r.X}-{r.Y}-{r.Width}-{r.Height}") : "")
        + (frames is null ? "" : $"_frames-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(',', frames))))[..8]}");

    private static bool IsInRange(SheetTile tile, SheetOptions options) =>
        tile.Seconds >= (options.From ?? double.NegativeInfinity) - 1e-9 && tile.Seconds <= (options.To ?? double.PositiveInfinity) + 1e-9;

    internal static List<SheetTile> InRange(string capture, List<SheetTile> saved, SheetOptions options)
    {
        if (saved.Count == 0)
            throw new ToolException($"{capture} saved no frames; capture again with save 'all' or 'every:N'.");
        var inRange = saved.Where(t => IsInRange(t, options)).ToList();
        if (inRange.Count == 0)
            throw new ToolException(string.Create(CultureInfo.InvariantCulture,
                $"No saved frames in that range; saved frames span {saved[0].Seconds:0.###} to {saved[^1].Seconds:0.###} s."));
        return inRange;
    }

    private static byte[] Save(string folder, string name, RgbImage image, out string path)
    {
        path = Path.Combine(folder, "sheets", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = Png.Encode(image);
        File.WriteAllBytes(path, png);
        return png;
    }

    /// <summary>The area a capture's HUD covered (summary.json's <c>hud.region</c>), or null if it had none.</summary>
    internal static Crop? ReadHud(string folder)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "summary.json")));
        if (!json.RootElement.TryGetProperty("hud", out var hud) || !hud.TryGetProperty("region", out var region)
            || region.GetArrayLength() != 4 || region[2].GetInt32() <= 0 || region[3].GetInt32() <= 0)
            return null;
        return new Crop(region[0].GetInt32(), region[1].GetInt32(), region[2].GetInt32(), region[3].GetInt32());
    }

    internal static double ReadFps(string folder)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "summary.json")));
        return json.RootElement.TryGetProperty("fps", out var fps) ? fps.GetDouble() : 60;
    }

    /// <summary>
    /// Saved frames in order, each with its game time: from the capture's frames.csv, which holds every
    /// frame's time (so replayed and real timing label correctly), else N / fps for frame N.
    /// </summary>
    internal static List<SheetTile> SavedFrames(string framesFolder, double fps)
    {
        if (!Directory.Exists(framesFolder))
            return [];
        var times = FrameTimes(Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(framesFolder))!, "frames.csv"));
        return Directory.EnumerateFiles(framesFolder, "f*.png")
            .Select(path => (path, match: FrameFile().Match(Path.GetFileName(path))))
            .Where(f => f.match.Success)
            .Select(f =>
            {
                var frame = int.Parse(f.match.Groups[1].Value, CultureInfo.InvariantCulture);
                return new SheetTile(frame, times.TryGetValue(frame, out var seconds) ? seconds : frame / fps, f.path);
            })
            .OrderBy(t => t.Frame)
            .ToList();
    }

    /// <summary>Game seconds by frame, from frames.csv's sim_s column; empty when there's no table.</summary>
    internal static Dictionary<int, double> FrameTimes(string csvPath)
    {
        var times = new Dictionary<int, double>();
        if (!File.Exists(csvPath))
            return times;
        using var reader = new StreamReader(csvPath);
        var header = reader.ReadLine()?.Split(',') ?? [];
        var frameColumn = Array.IndexOf(header, "frame");
        var timeColumn = Array.IndexOf(header, "sim_s");
        if (frameColumn < 0 || timeColumn < 0)
            return times;
        while (reader.ReadLine() is { } line)
        {
            var cells = line.Split(',');
            if (cells.Length > Math.Max(frameColumn, timeColumn)
                && int.TryParse(cells[frameColumn], NumberStyles.Integer, CultureInfo.InvariantCulture, out var frame)
                && double.TryParse(cells[timeColumn], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                times[frame] = seconds;
        }
        return times;
    }

    [GeneratedRegex(@"^f(\d+)\.png$")]
    private static partial Regex FrameFile();
}

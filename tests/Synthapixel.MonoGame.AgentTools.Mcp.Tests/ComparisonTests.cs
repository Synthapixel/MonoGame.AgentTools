using ModelContextProtocol.Protocol;
using Synthapixel.MonoGame.AgentTools.Mcp.Imaging;
using Synthapixel.MonoGame.AgentTools.Mcp.Tools;

namespace Synthapixel.MonoGame.AgentTools.Mcp.Tests;

/// <summary>Comparing a capture with a baseline: every saved frame counts, not only the ones shown.</summary>
public sealed class ComparisonTests : IDisposable
{
    private const int Width = 64, Height = 36;
    private readonly string _root = Directory.CreateTempSubdirectory("agenttools-comparison-").FullName;
    private readonly Workspace _workspace;

    public ComparisonTests() => _workspace = new Workspace(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Saves a capture whose frames are gray but for a white block (x, y, width, height) in the frames <paramref name="block"/> gives one.</summary>
    private string Capture(string name, IEnumerable<int> frames, Func<int, (int X, int Y, int Width, int Height)?>? block = null, string summary = """{ "fps": 60 }""")
    {
        var folder = _workspace.PrepareCapture(name);
        File.WriteAllText(Path.Combine(folder, "summary.json"), summary);
        Directory.CreateDirectory(Path.Combine(folder, "frames"));
        foreach (var f in frames)
        {
            var image = new RgbImage(Width, Height);
            Array.Fill(image.Pixels, (byte)40);
            if (block?.Invoke(f) is { } b)
            {
                for (int y = b.Y; y < b.Y + b.Height; ++y)
                    image.Pixels.AsSpan((y * Width + b.X) * 3, b.Width * 3).Fill(255);
            }
            File.WriteAllBytes(Path.Combine(folder, "frames", $"f{f:0000}.png"), Png.Encode(image));
        }
        return folder;
    }

    private SheetTools.Sheet Compare(string after, SheetOptions options) => SheetTools.Make(_workspace, after, options);

    [Fact]
    public void Identical_captures_return_only_text()
    {
        Capture("before", Enumerable.Range(1, 20));
        var after = Capture("after", Enumerable.Range(1, 20));

        var result = new SheetTools(_workspace).ContactSheet("after", baseline: "before");

        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.StartsWith("20 frames compared, all identical\nA = before, B = after. ", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(after, "sheets")));

        // diff: false is for judging by eye, so it shows evenly spaced frames even so.
        var byEye = Compare(after, new SheetOptions { Baseline = "before", Diff = false, Count = 3 });
        Assert.Equal("20 frames compared, all identical", byEye.Verdict);
        Assert.NotNull(byEye.Image);
        Assert.EndsWith("\nf1 0.017s same, f11 0.183s same, f20 0.333s same", byEye.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void Same_pixels_in_different_files_are_identical()
    {
        var before = Capture("before", [1, 2]);
        var after = Capture("after", [1, 2]);
        // A text chunk after the 8-byte signature and 25-byte header: another file, the same picture. Chunk checksums aren't read.
        var path = Path.Combine(after, "frames", "f0002.png");
        var png = File.ReadAllBytes(path);
        File.WriteAllBytes(path, [.. png[..33], 0, 0, 0, 1, .. "tEXt"u8, 65, 0, 0, 0, 0, .. png[33..]]);
        Assert.NotEqual(File.ReadAllBytes(Path.Combine(before, "frames", "f0002.png")), File.ReadAllBytes(path));

        Assert.Equal("2 frames compared, all identical", Compare(after, new SheetOptions { Baseline = "before" }).Verdict);
    }

    [Fact]
    public void A_change_in_one_frame_between_evenly_spaced_ones_is_found_and_shown()
    {
        Capture("before", Enumerable.Range(1, 60));
        var after = Capture("after", Enumerable.Range(1, 60), f => f == 31 ? (20, 10, 1, 1) : null);
        // Six evenly spaced frames, or the most a comparison shows, would miss it.
        Assert.DoesNotContain(31, ContactSheet.PickEvenly(Enumerable.Range(1, 60).ToList(), 6));
        Assert.DoesNotContain(31, ContactSheet.PickEvenly(Enumerable.Range(1, 60).ToList(), 12));

        var sheet = Compare(after, new SheetOptions { Baseline = "before" });

        Assert.Equal("60 frames compared, 1 differs: f31 (0.04%)", sheet.Verdict);
        Assert.EndsWith("\nf31 0.517s diff 0.04%", sheet.Caption, StringComparison.Ordinal);
        Assert.Equal(144, Png.Decode(sheet.Image!.DecodedData.ToArray()).Height);   // one row
    }

    [Fact]
    public void Differing_frames_are_grouped_and_the_worst_shown_in_time_order()
    {
        // Every fifth frame saved, so f10, f15 and f20 are neighbors; f40 stands alone. The block's width sets how much differs.
        var saved = Enumerable.Range(1, 12).Select(i => i * 5).ToList();
        var widths = new Dictionary<int, int> { [10] = 4, [15] = 1, [20] = 8, [40] = 6 };
        Capture("before", saved);
        var after = Capture("after", saved, f => widths.TryGetValue(f, out var width) ? (0, 0, width, 1) : null);

        var all = Compare(after, new SheetOptions { Baseline = "before" });
        var three = Compare(after, new SheetOptions { Baseline = "before", Count = 3 });

        Assert.Equal("12 frames compared, 4 differ: f10-f20, f40 (worst f20, 0.35%)", all.Verdict);
        Assert.EndsWith("\nf10 0.167s diff 0.17%, f15 0.250s diff 0.04%, f20 0.333s diff 0.35%, f40 0.667s diff 0.26%", all.Caption, StringComparison.Ordinal);
        Assert.Equal(all.Verdict, three.Verdict);
        Assert.EndsWith("\nThe 3 that differ most: f10 0.167s diff 0.17%, f20 0.333s diff 0.35%, f40 0.667s diff 0.26%", three.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_list_of_ranges_is_cut_short()
    {
        Capture("before", Enumerable.Range(1, 30));
        var after = Capture("after", Enumerable.Range(1, 30), f => f % 2 == 0 ? (0, 0, 1, 1) : null);

        Assert.Equal("30 frames compared, 15 differ: f2, f4, f6, f8, f10, f12, f14, f16 and 7 more up to f30 (worst f2, 0.04%)",
            Compare(after, new SheetOptions { Baseline = "before" }).Verdict);
    }

    [Fact]
    public void Range_and_crop_limit_what_is_compared()
    {
        Capture("before", Enumerable.Range(1, 60));
        var after = Capture("after", Enumerable.Range(1, 60), f => f is 20 or 50 ? (40, 20, 2, 1) : null);

        Assert.Equal("31 frames compared, 1 differs: f50 (0.09%)", Compare(after, new SheetOptions { Baseline = "before", From = 0.5, To = 1 }).Verdict);
        Assert.Equal("11 frames compared, all identical", Compare(after, new SheetOptions { Baseline = "before", From = 0.5, To = 40 / 60.0 }).Verdict);
        var elsewhere = Compare(after, new SheetOptions { Baseline = "before", Crop = "0,0,20,20" });
        Assert.Equal("60 frames compared, all identical", elsewhere.Verdict);
        Assert.Contains("Only the crop (0,0,20,20) is compared.", elsewhere.Caption, StringComparison.Ordinal);
        Assert.Equal("60 frames compared, 2 differ: f20, f50 (worst f20, 2.00%)", Compare(after, new SheetOptions { Baseline = "before", Crop = "40,20,10,10" }).Verdict);
        Assert.Throws<ToolException>(() => Compare(after, new SheetOptions { Baseline = "before", Crop = "60,0,10,10" }));
    }

    [Fact]
    public void Frames_saved_in_one_capture_are_reported()
    {
        Capture("before", Enumerable.Range(1, 20));
        var shorter = Capture("shorter", Enumerable.Range(1, 15));
        var shifted = Capture("shifted", Enumerable.Range(3, 20));

        var early = Compare(shorter, new SheetOptions { Baseline = "before" });
        Assert.Equal("15 of 20 frames compared, those 15 identical; not compared: 5 saved only in A (f16-f20)", early.Verdict);
        Assert.Null(early.Image);
        Assert.Equal("18 of 22 frames compared, those 18 identical; not compared: 2 saved only in A (f1-f2), 2 saved only in B (f21-f22)",
            Compare(shifted, new SheetOptions { Baseline = "before" }).Verdict);
        // Outside the range asked for, they don't matter.
        Assert.Equal("10 frames compared, all identical", Compare(shorter, new SheetOptions { Baseline = "before", To = 10 / 60.0 }).Verdict);
    }

    [Fact]
    public void The_hud_area_is_left_out()
    {
        const string hud = """{ "fps": 60, "hud": { "region": [0, 0, 20, 10] } }""";
        Capture("before", Enumerable.Range(1, 10), f => (f, 0, 2, 2), hud);
        var after = Capture("after", Enumerable.Range(1, 10), f => (f, 4, 3, 2), hud);

        var sheet = Compare(after, new SheetOptions { Baseline = "before" });

        Assert.Equal("10 frames compared, all identical", sheet.Verdict);
        Assert.Null(sheet.Image);
        Assert.Contains("The HUD's area (0,0,20,10) isn't compared.", sheet.Caption, StringComparison.Ordinal);
        // A crop with nothing outside the HUD compares no pixels, which isn't "identical".
        Assert.Throws<ToolException>(() => Compare(after, new SheetOptions { Baseline = "before", Crop = "0,0,10,10" }));
    }

    [Fact]
    public void Frames_of_another_size_are_an_error()
    {
        Capture("before", [1, 2]);
        var after = Capture("after", [1, 2]);
        File.WriteAllBytes(Path.Combine(after, "frames", "f0002.png"), Png.Encode(new RgbImage(32, 18)));

        var error = Assert.Throws<ToolException>(() => Compare(after, new SheetOptions { Baseline = "before" }));
        Assert.Contains("is 32x18; the other frames are 64x36.", error.Message, StringComparison.Ordinal);
    }
}

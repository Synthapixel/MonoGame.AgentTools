using System.Text;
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

    [Fact]
    public void Listed_frames_are_shown_exactly()
    {
        var folder = Capture("run", Enumerable.Range(1, 30).Select(i => i * 5));

        var sheet = Compare(folder, new SheetOptions { Frames = "5, 45,60,100,45" });
        Compare(folder, new SheetOptions { Frames = "5,40,60,100" });

        Assert.Null(sheet.Verdict);
        Assert.EndsWith("4 per row: f5 0.083s, f45 0.750s, f60 1.000s, f100 1.667s", sheet.Caption, StringComparison.Ordinal);
        // The same ends and count, but another choice, so another file.
        Assert.Equal(2, Directory.GetFiles(Path.Combine(folder, "sheets")).Length);
    }

    [Fact]
    public void Listed_frames_that_cannot_be_shown_are_errors()
    {
        Capture("before", Enumerable.Range(1, 30));
        var folder = Capture("run", Enumerable.Range(1, 30).Select(i => i * 5));
        string Error(SheetOptions options) => Assert.Throws<ToolException>(() => Compare(folder, options)).Message;

        Assert.Equal("run didn't save f2 (nearest: f5), f47 (nearest: f45 and f50), f200 (nearest: f150).", Error(new SheetOptions { Frames = "2,5,47,200" }));
        Assert.Equal("run didn't save f200 (nearest: f150).", Error(new SheetOptions { Frames = "5:200" }));
        Assert.Equal("before didn't save f45 (nearest: f30).", Error(new SheetOptions { Frames = "5,45", Baseline = "before" }));
        const string either = "frames picks the exact frames, so leave out from, to and count.";
        Assert.Equal(either, Error(new SheetOptions { Frames = "5", From = 0 }));
        Assert.Equal(either, Error(new SheetOptions { Frames = "5", To = 1 }));
        Assert.Equal(either, Error(new SheetOptions { Frames = "5:10", Count = 1 }));
        foreach (var bad in new[] { "all", "every:10", "5:", ":5", "5:10:15", "0" })
            Assert.Equal($"frames expects frame numbers such as '5,45', or pairs such as '15:75'; got '{bad}'.", Error(new SheetOptions { Frames = bad }));
        Assert.Equal("Without a baseline, frames takes either numbers, for a sheet, or pairs such as '15:75', for a comparison; not both.", Error(new SheetOptions { Frames = "5,10:15" }));
        Assert.Equal("frames pairs f10 with itself; without a baseline a pair needs two different frames.", Error(new SheetOptions { Frames = "5:10,10:10" }));
        Assert.Equal("frames must list 1 to 48 frames, got 0.", Error(new SheetOptions { Frames = "" }));
        Assert.Equal("frames must list 1 to 48 frames, got 49.", Error(new SheetOptions { Frames = string.Join(',', Enumerable.Range(1, 49)) }));
        Assert.Equal("frames must list 1 to 12 rows when comparing, got 13.", Error(new SheetOptions { Frames = string.Join(',', Enumerable.Range(1, 13)), Baseline = "before" }));
        Assert.Equal("frames must list 1 to 12 rows when comparing, got 13.", Error(new SheetOptions { Frames = string.Join(',', Enumerable.Range(1, 13).Select(i => $"{i}:50")) }));
    }

    [Fact]
    public void Listed_frames_are_the_rows_of_a_comparison_even_if_identical()
    {
        Capture("before", Enumerable.Range(1, 30));
        var same = Capture("same", Enumerable.Range(1, 30));
        var after = Capture("after", Enumerable.Range(1, 30), f => f == 17 ? (20, 10, 1, 1) : null);

        var identical = Compare(same, new SheetOptions { Baseline = "before", Frames = "5,20" });
        var elsewhere = Compare(after, new SheetOptions { Baseline = "before", Frames = "5,20" });

        Assert.Equal("30 frames compared, all identical", identical.Verdict);
        Assert.NotNull(identical.Image);
        // The frame that differs isn't shown, but the verdict still covers it.
        Assert.Equal("30 frames compared, 1 differs: f17 (0.04%)", elsewhere.Verdict);
        Assert.EndsWith("\nf5 0.083s same, f20 0.333s same", elsewhere.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void Pairs_compare_frames_of_one_capture()
    {
        // A block that moves until f50, and is back where it started at f75.
        var folder = Capture("run", Enumerable.Range(1, 80), f => (f >= 75 ? 15 : Math.Min(f, 50), 20, 2, 2));

        var sheet = Compare(folder, new SheetOptions { Frames = "15:75,20:50,50:55" });
        var still = Compare(folder, new SheetOptions { Frames = "50:55" });
        var cropped = Compare(folder, new SheetOptions { Frames = "20:50", Crop = "0,0,20,10" });

        Assert.Equal("3 pairs compared, 1 differs: f20:f50 (0.35%)", sheet.Verdict);
        Assert.EndsWith("\nf15:f75 0.250s:1.250s same, f20:f50 0.333s:0.833s diff 0.35%, f50:f55 0.833s:0.917s same", sheet.Caption, StringComparison.Ordinal);
        Assert.Equal((3 * 256 + 2 * 2, 3 * 144 + 2 * 2), Size(sheet));
        // Named frames are shown even if identical.
        Assert.Equal("1 pair compared, all identical", still.Verdict);
        Assert.Equal((3 * 256 + 2 * 2, 144), Size(still));
        Assert.Equal((2 * 256 + 2, 144), Size(Compare(folder, new SheetOptions { Frames = "50:55", Diff = false })));
        Assert.Equal("1 pair compared, all identical", cropped.Verdict);

        // The HUD's area is left out, and covering the whole crop leaves nothing to compare.
        File.WriteAllText(Path.Combine(folder, "summary.json"), """{ "fps": 60, "hud": { "region": [0, 16, 64, 10] } }""");
        var masked = Compare(folder, new SheetOptions { Frames = "20:50" });
        Assert.Equal("1 pair compared, all identical", masked.Verdict);
        Assert.Contains("The HUD's area (0,16,64,10, blue) isn't compared.", masked.Caption, StringComparison.Ordinal);
        Assert.Throws<ToolException>(() => Compare(folder, new SheetOptions { Frames = "20:50", Crop = "0,18,20,5" }));

        static (int, int) Size(SheetTools.Sheet sheet)
        {
            var image = Png.Decode(sheet.Image!.DecodedData.ToArray());
            return (image.Width, image.Height);
        }
    }

    [Fact]
    public void Pairs_with_a_baseline_take_A_from_it()
    {
        // The same one-frame event, three frames later; f50 is saved only in the longer baseline.
        Capture("before", Enumerable.Range(1, 50), f => f == 10 ? (20, 10, 2, 2) : null);
        var after = Capture("after", Enumerable.Range(1, 40), f => f == 13 ? (20, 10, 2, 2) : null);

        var sheet = Compare(after, new SheetOptions { Baseline = "before", Frames = "10:13,10,50:40" });

        Assert.Equal("40 of 50 frames compared, 2 differ: f10, f13 (worst f10, 0.17%); not compared: 10 saved only in A (f41-f50)", sheet.Verdict);
        Assert.EndsWith("\nf10:f13 0.167s:0.217s same, f10 0.167s diff 0.17%, f50:f40 0.833s:0.667s same", sheet.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void Pairs_with_a_baseline_need_no_frame_number_saved_in_both()
    {
        var before = Capture("before", [15, 20]);
        var after = Capture("after", [75, 80], f => f == 80 ? (20, 10, 2, 2) : null);
        var options = new SheetOptions { Baseline = "before", Frames = "15:75,20:80" };

        SheetTools.CheckFrames(_workspace, options, save: "75,80", before);
        var sheet = Compare(after, options);

        Assert.Equal("2 pairs compared, 1 differs: f20:f80 (0.17%)", sheet.Verdict);
        Assert.Contains(" A = before, B = after. ", sheet.Caption, StringComparison.Ordinal);
        Assert.EndsWith("\nf15:f75 0.250s:1.250s same, f20:f80 0.333s:1.333s diff 0.17%", sheet.Caption, StringComparison.Ordinal);
        Assert.NotNull(sheet.Image);
        Assert.Throws<ToolException>(() => Compare(after, new SheetOptions { Baseline = "before" }));
    }

    [Fact]
    public void A_sheet_that_cannot_be_made_leaves_the_finished_run_its_results()
    {
        Capture("slower", [1, 2], summary: """{ "fps": 30 }""");
        var run = Capture("run", Enumerable.Range(1, 60));
        (string Text, bool Image) Result(SheetOptions options)
        {
            var text = new StringBuilder("Captured Game to run\n");
            var image = GameTools.AddSheet(_workspace, run, options, text);
            return (text.ToString(), image is not null);
        }

        const string rest = "\nCaptured Game to run\nThe run itself finished; contact_sheet makes a sheet from it without re-running.\n";
        Assert.Equal(("No sheet: run didn't save f500 (nearest: f60)." + rest, false), Result(new SheetOptions { Frames = "5,500" }));
        Assert.Equal(("No sheet: The captures ran at 30 and 60 fps, so the same frame number isn't the same moment." + rest, false), Result(new SheetOptions { Baseline = "slower" }));
        Assert.True(Result(new SheetOptions { Frames = "5,60" }).Image);
    }

    [Theory]
    [InlineData("5,45", null, null)]
    [InlineData("5,45", "every:5", null)]
    [InlineData("5,45", "5,45,60", null)]
    [InlineData("5,45", "every:10", "save 'every:10' leaves out frames that sheet.frames asks for: f5, f45. Save them too, or ask for others.")]
    [InlineData("10:45,20:10", "every:10", "save 'every:10' leaves out frames that sheet.frames asks for: f45. Save them too, or ask for others.")]
    [InlineData("45:10", "every:10", "save 'every:10' leaves out frames that sheet.frames asks for: f45. Save them too, or ask for others.")]
    [InlineData("5,45", "none", "save 'none' leaves out frames that sheet.frames asks for: f5, f45. Save them too, or ask for others.")]
    [InlineData("5,45", "most", "save expects a positive integer, got 'most'.")]
    public async Task A_run_that_would_not_save_the_listed_frames_fails_before_it_starts(string frames, string? save, string? expected)
    {
        var options = new SheetOptions { Frames = frames };
        if (expected is null)
        {
            SheetTools.CheckFrames(_workspace, options, save, baseline: null);
            return;
        }
        var project = """<Project><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><PackageReference Include="Synthapixel.MonoGame.AgentTools" /></ItemGroup></Project>""";
        File.WriteAllText(Path.Combine(_root, "Game.csproj"), project);

        // The project can't be built, so this error can only come from before the build.
        var error = await Assert.ThrowsAsync<ToolException>(() => new GameTools(_workspace).Capture(save: save, sheet: options, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(expected, error.Message);
    }

    [Fact]
    public void A_baseline_without_the_listed_frames_fails_before_the_run()
    {
        var baseline = Capture("before", [10, 20]);
        void Check(string frames) => SheetTools.CheckFrames(_workspace, new SheetOptions { Frames = frames, Baseline = "before" }, save: "every:5", baseline);

        Check("10:15,20");   // only the run needs f15
        Assert.Equal("before didn't save f15 (nearest: f10 and f20).", Assert.Throws<ToolException>(() => Check("10,15")).Message);
    }
}

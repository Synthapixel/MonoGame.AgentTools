extern alias Library;

using System.Text.Json;
using Library::Synthapixel.MonoGame.AgentTools.Diagnostics;
using Synthapixel.MonoGame.AgentTools.Hud;
using Synthapixel.MonoGame.AgentTools.Mcp.Games;
using Synthapixel.MonoGame.AgentTools.Mcp.Imaging;
using Synthapixel.MonoGame.AgentTools.Mcp.Tools;

namespace Synthapixel.MonoGame.AgentTools.Mcp.Tests;

public class ServerTests
{
    [Theory]
    [InlineData("""<OutputType>WinExe</OutputType><PackageReference Include="Synthapixel.MonoGame.AgentTools" Version="0.1.0" />""", true)]
    [InlineData("""<OutputType>Exe</OutputType><ProjectReference Include="..\src\Synthapixel.MonoGame.AgentTools\Synthapixel.MonoGame.AgentTools.csproj" />""", true)]
    [InlineData("""<OutputType>Exe</OutputType><ProjectReference Include="..\Synthapixel.MonoGame.AgentTools.Mcp\Synthapixel.MonoGame.AgentTools.Mcp.csproj" />""", false)]
    [InlineData("""<PackageReference Include="Synthapixel.MonoGame.AgentTools" />""", false)]
    [InlineData("""<OutputType>Exe</OutputType><IsTestProject>true</IsTestProject><PackageReference Include="Synthapixel.MonoGame.AgentTools" />""", false)]
    public void Games_are_executables_that_reference_the_library(string project, bool expected) =>
        Assert.Equal(expected, GameProject.IsGame(project));

    [Fact]
    public void Run_command_is_read_after_build_warnings()
    {
        // MSBuild reports native paths, so the test uses this platform's.
        var bin = Path.Combine(Path.GetTempPath(), "game", "bin", "Debug", "net10.0");
        var output = $$"""
            Game.cs(1,1): warning CS0169: The field 'x' is never used
            {
              "Properties": {
                "TargetPath": {{JsonSerializer.Serialize(Path.Combine(bin, "Game.dll"))}},
                "RunCommand": {{JsonSerializer.Serialize(Path.Combine(bin, "Game.exe"))}},
                "RunArguments": "",
                "RunWorkingDirectory": "",
                "AgentToolsEnabled": "true"
              }
            }
            """;

        var run = GameProject.ParseRunCommand(output);
        var disabled = GameProject.ParseRunCommand(output.Replace("\"AgentToolsEnabled\": \"true\"", "\"AgentToolsEnabled\": \"\"", StringComparison.Ordinal));

        Assert.Equal(Path.Combine(bin, "Game.exe"), run.FileName);
        Assert.Equal(bin, run.WorkingDirectory);
        Assert.Equal(bin, run.OutputDirectory);
        Assert.True(run.ToolsEnabled);
        Assert.False(disabled.ToolsEnabled);
    }

    [Theory]
    [InlineData("0.1.0", "0.1.3")]
    [InlineData("0.2.5", "0.2.0")]
    [InlineData("1.2.0", "1.7.1")]
    public void A_library_on_the_servers_minor_runs(string library, string server) =>
        LibraryVersion.Check("Game", Version.Parse(library), Version.Parse(server));

    [Theory]
    [InlineData("0.1.0", "0.2.0", "Game builds Synthapixel.MonoGame.AgentTools 0.1.0, older than this server's 0.2.0", "Update the game's Synthapixel.MonoGame.AgentTools package to 0.2.0")]
    [InlineData("0.3.0", "0.2.0", "Game builds Synthapixel.MonoGame.AgentTools 0.3.0, newer than this server's 0.2.0", "Update the server to 0.3.0.")]
    [InlineData("1.4.0", "2.0.0", "Game builds Synthapixel.MonoGame.AgentTools 1.4.0, older than this server's 2.0.0", "package to 2.0.0")]
    public void A_library_on_another_minor_is_refused_with_what_to_update(string library, string server, string start, string advice)
    {
        var error = Assert.Throws<ToolException>(() => LibraryVersion.Check("Game", Version.Parse(library), Version.Parse(server)));

        Assert.StartsWith(start, error.Message, StringComparison.Ordinal);
        Assert.Contains(advice, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_build_without_the_library_says_so()
    {
        var empty = Directory.CreateTempSubdirectory().FullName;

        var error = Assert.Throws<ToolException>(() => LibraryVersion.Check("Game", empty));

        Assert.Contains("has no Synthapixel.MonoGame.AgentTools.dll", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "net8.0;net11.0", null, "net8.0")]
    [InlineData("", "net8.0;net11.0", "NET11.0", "NET11.0")]
    [InlineData("", " net10.0 ", null, "net10.0")]
    [InlineData("net10.0", "", null, null)]
    [InlineData("net10.0", "", "net10.0", null)]
    public void A_multi_targeted_game_runs_its_first_framework_unless_told(string one, string several, string? asked, string? expected)
    {
        var output = $$"""{ "Properties": { "TargetFramework": "{{one}}", "TargetFrameworks": "{{several}}" } }""";
        Assert.Equal(expected, GameProject.ChooseFramework(output, asked));
    }

    [Fact]
    public void A_framework_the_game_doesnt_target_lists_the_ones_it_does()
    {
        var output = """{ "Properties": { "TargetFramework": "", "TargetFrameworks": "net8.0;net11.0" } }""";
        var error = Assert.Throws<ToolException>(() => GameProject.ChooseFramework(output, "net9.0"));
        Assert.Equal("framework 'net9.0' isn't one the project targets: net8.0, net11.0.", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Game.cs(1,1): warning CS0169: The field 'x' is never used")]
    [InlineData("Game.cs(1,1): warning CS8618: Non-nullable field '{x}' must contain a value")]
    public void Build_output_without_properties_is_a_clear_error(string output)
    {
        var run = Assert.Throws<ToolException>(() => GameProject.ParseRunCommand(output));
        var frameworks = Assert.Throws<ToolException>(() => GameProject.ChooseFramework(output, null));
        Assert.StartsWith("MSBuild didn't report the game's output path:", run.Message, StringComparison.Ordinal);
        Assert.StartsWith("MSBuild didn't report target frameworks:", frameworks.Message, StringComparison.Ordinal);
        Assert.EndsWith(output, run.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Project><PropertyGroup><TargetFramework> net8.0 </TargetFramework></PropertyGroup></Project>", "net8.0")]
    [InlineData("<Project><!-- <TargetFramework>net8.0</TargetFramework> --></Project>", null)]
    [InlineData("<Project><PropertyGroup Condition=\"'$(Configuration)' == 'Release'\"><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>", null)]
    [InlineData("<Project><PropertyGroup><TargetFramework Condition=\"'$(X)' == ''\">net8.0</TargetFramework></PropertyGroup></Project>", null)]
    [InlineData("<Project><PropertyGroup><TargetFramework>$(GameFramework)</TargetFramework></PropertyGroup></Project>", null)]
    [InlineData("<Project><PropertyGroup><TargetFramework>net8.0</TargetFramework><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>", null)]
    [InlineData("<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>", null)]
    [InlineData("<Project><PropertyGroup><TargetFramework>net8.0", null)]
    public void Framework_is_read_from_the_project_only_when_nothing_else_can_set_it(string xml, string? expected) =>
        Assert.Equal(expected, GameProject.StatedFramework(xml));

    [Fact]
    public void Properties_are_found_after_warnings_that_contain_braces()
    {
        var output = """
            Directory.Build.props(3,5): warning MSB4011: "{x}" cannot be imported again.
            { "Properties": { "TargetFramework": "", "TargetFrameworks": "net8.0;net11.0" } }
            """;
        Assert.Equal("net8.0", GameProject.ChooseFramework(output, null));
    }

    [Theory]
    [InlineData(new[] { "a", "b c" }, "a \"b c\"")]
    [InlineData(new[] { "" }, "\"\"")]
    [InlineData(new[] { "say \"hi\"" }, "\"say \\\"hi\\\"\"")]
    [InlineData(new[] { @"C:\out dir\" }, "\"C:\\out dir\\\\\"")]
    [InlineData(new[] { @"C:\no\spaces" }, @"C:\no\spaces")]
    public void Command_lines_quote_like_ArgumentList(string[] arguments, string expected) =>
        Assert.Equal(expected, CommandLine.Join(arguments));

    [Fact]
    public void Picks_evenly_with_both_ends()
    {
        Assert.Equal([0, 3, 6, 9], ContactSheet.PickEvenly(Enumerable.Range(0, 10).ToList(), 4));
        Assert.Equal([0, 1], ContactSheet.PickEvenly([0, 1], 12));
    }

    [Fact]
    public void Contact_sheet_tiles_are_cropped_enlarged_and_labeled()
    {
        var folder = Directory.CreateTempSubdirectory("agenttools-sheet-").FullName;
        try
        {
            var frames = Path.Combine(folder, "frames");
            Directory.CreateDirectory(frames);
            for (var f = 1; f <= 3; f++)
            {
                var image = new RgbImage(64, 36);
                Array.Fill(image.Pixels, (byte)(f * 60));
                File.WriteAllBytes(Path.Combine(frames, $"f{f:0000}.png"), Png.Encode(image));
            }
            File.WriteAllText(Path.Combine(frames, "notes.txt"), "ignored");

            var tiles = SheetTools.SavedFrames(frames, fps: 60);
            var sheet = ContactSheet.Build(tiles, columns: 2, new Crop(8, 8, 32, 16), PixelFont.LoadDefault());

            Assert.Equal([1, 2, 3], tiles.Select(t => t.Frame));
            Assert.Equal(2 / 60.0, tiles[1].Seconds, 9);
            // 32 px crops in 783 px columns are enlarged 4x (the limit): 2 columns, 2 rows, 2 px gaps.
            Assert.Equal((2 * 128 + 2, 2 * 64 + 2), (sheet.Width, sheet.Height));
            var bottomRight = ((sheet.Height - 1) * sheet.Width + sheet.Width - 1) * 3;
            Assert.Equal(0, sheet.Pixels[bottomRight]);                          // empty fourth tile
            var tileCenter = (32 * sheet.Width + 64) * 3;
            Assert.Equal(60, sheet.Pixels[tileCenter]);                          // frame 1 content
            Assert.Contains(sheet.Pixels[..(sheet.Width * 3 * 15)], b => b == 255); // label text
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Comparison_rows_pair_the_same_frame_and_mark_changed_pixels()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-compare-").FullName;
        try
        {
            var workspace = new Workspace(root);
            string Capture(string name, Action<int, RgbImage> draw, params int[] frames)
            {
                var folder = workspace.PrepareCapture(name);
                File.WriteAllText(Path.Combine(folder, "summary.json"), """{ "fps": 60 }""");
                Directory.CreateDirectory(Path.Combine(folder, "frames"));
                foreach (var f in frames)
                {
                    var image = new RgbImage(64, 36);
                    Array.Fill(image.Pixels, (byte)40);
                    draw(f, image);
                    File.WriteAllBytes(Path.Combine(folder, "frames", $"f{f:0000}.png"), Png.Encode(image));
                }
                return folder;
            }
            Capture("before", (_, _) => { }, 1, 2, 3);
            // Frame 2 gains one white pixel, frame 3 one slightly brighter pixel; frame 4 exists only in "after".
            var after = Capture("after", (f, image) =>
            {
                if (f > 1)
                    image.Pixels.AsSpan((10 * 64 + 20) * 3, 3).Fill(f == 2 ? (byte)255 : (byte)46);
            }, 1, 2, 3, 4);

            var sheet = SheetTools.Make(workspace, after, new SheetOptions { Baseline = "before" });

            Assert.Equal("3 of 4 frames compared, 2 differ: f2-f3 (worst f2, 0.04%); not compared: 1 saved only in B (f4)", sheet.Verdict);
            Assert.EndsWith("\nf2 0.033s diff 0.04%, f3 0.050s diff 0.04%", sheet.Caption, StringComparison.Ordinal);
            Assert.Contains("Comparison .agenttools/captures/after/sheets/vs-before_", sheet.Caption, StringComparison.Ordinal);
            Assert.Contains("A = before, B = after.", sheet.Caption, StringComparison.Ordinal);
            var image = Png.Decode(sheet.Image!.DecodedData.ToArray());
            // 64 px frames enlarge 4x (the limit) into 3 columns; one row per frame that differs.
            Assert.Equal((3 * 256 + 2 * 2, 2 * 144 + 2), (image.Width, image.Height));
            var changed = (10 * 4 * image.Width + 2 * (256 + 2) + 20 * 4) * 3;
            Assert.Equal([255, 0, 0], image.Pixels[changed..(changed + 3)]);                  // full red in row 1's diff tile
            var faint = changed + (144 + 2) * image.Width * 3;
            Assert.InRange(image.Pixels[faint], 111, 200);                                    // a dimmer red in row 2
            Assert.Equal(0, image.Pixels[faint + 1]);
            var unchanged = (30 * 4 * image.Width + 2 * (256 + 2) + 40 * 4) * 3;
            Assert.Equal(40 / 3, image.Pixels[unchanged]);                                   // dimmed B elsewhere

            // The file is named by the tiles drawn. A plain sheet says when fewer frames were saved than asked for.
            Assert.Contains("/vs-before_f2-f3_n2.png", sheet.Caption, StringComparison.Ordinal);
            var single = SheetTools.Make(workspace, after, new SheetOptions());
            Assert.Contains("/sheets/f1-f4_c4_n4.png", single.Caption, StringComparison.Ordinal);
            Assert.Contains("Only 4 saved frames in range, so 4 tiles, not 12.", single.Caption, StringComparison.Ordinal);
            Assert.DoesNotContain("Only", SheetTools.Make(workspace, after, new SheetOptions { Count = 4 }).Caption, StringComparison.Ordinal);

            Assert.Throws<ToolException>(() => SheetTools.Make(workspace, after, new SheetOptions { Baseline = "missing" }));
            Assert.Throws<ToolException>(() => SheetTools.Make(workspace, after, new SheetOptions { Baseline = "before", Count = 13 }));

            // Without diff, rows are A and B only.
            var plain = Png.Decode(SheetTools.Make(workspace, after, new SheetOptions { Baseline = "before", Diff = false }).Image!.DecodedData.ToArray());
            Assert.Equal(2 * 256 + 2, plain.Width);

            // A HUD over the changed pixel in either capture leaves its area out, shown in blue: f2 counts as the
            // same, and f3 still differs by a pixel outside it.
            File.WriteAllText(Path.Combine(after, "summary.json"), """{ "fps": 60, "hud": { "region": [16, 8, 8, 4] } }""");
            var third = Path.Combine(after, "frames", "f0003.png");
            var outside = Png.Load(third);
            outside.Pixels.AsSpan((20 * 64 + 50) * 3, 3).Fill(255);
            File.WriteAllBytes(third, Png.Encode(outside));
            var masked = SheetTools.Make(workspace, after, new SheetOptions { Baseline = "before" });
            Assert.StartsWith("3 of 4 frames compared, 1 differs: f3 (0.04%);", masked.Verdict, StringComparison.Ordinal);
            Assert.Contains("The HUD's area (16,8,8,4, blue) isn't compared.", masked.Caption, StringComparison.Ordinal);
            var maskedImage = Png.Decode(masked.Image!.DecodedData.ToArray());
            Assert.Equal([20, 40, 110], maskedImage.Pixels[changed..(changed + 3)]);
            Assert.Equal(40 / 3, maskedImage.Pixels[unchanged]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Brief_says_why_a_short_run_reaches_no_gate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"agenttools-{Guid.NewGuid():N}.json");
        try
        {
            // 0.6 s with nothing allocated, collected or compiled: shorter than the 1 s the gates need.
            string Brief(int jitFrame)
            {
                var frames = Enumerable.Range(1, 36).Select(i => new FrameSample { Frame = i, FrameMs = 1, WallSeconds = i / 60.0, SimSeconds = i / 60.0, JitMethods = i == jitFrame ? 3 : 0 }).ToArray();
                var warmup = new WarmupDetector();
                foreach (var frame in frames)
                    warmup.Observe(frame);
                warmup.Finish(0.6);
                var info = new ReportInfo { Mode = "capture", Game = "Test", Width = 1280, Height = 720, WallSeconds = 0.6, Fps = 60, FrameTimeBasis = "test" };
                Report.WriteSummary(path, info, FrameAnalysis.Run(frames, warmup));
                return CaptureBrief.Format(File.ReadAllText(path));
            }

            var quiet = Brief(jitFrame: 0);
            Assert.Contains("Warm-up: memory not yet stable: needs 1 s of wall time with no allocations or GC, and the run took 0.6 s; " +
                "performance not yet stable: needs 1 s of wall time with no allocations, GC or JIT, and the run took 0.6 s; run longer for numbers after warm-up\n", quiet, StringComparison.Ordinal);
            Assert.Contains("Allocations over the whole run (no memory gate): game thread 0 B, other threads 0 B\n", quiet, StringComparison.Ordinal);
            Assert.Contains("performance not yet stable: JIT within the last 1 s;", Brief(jitFrame: 30), StringComparison.Ordinal);
            Assert.DoesNotContain("None", quiet, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Brief_reads_every_check_from_a_real_summary()
    {
        var path = Path.Combine(Path.GetTempPath(), $"agenttools-{Guid.NewGuid():N}.json");
        try
        {
            var frames = Enumerable.Range(1, 120).Select(i => new FrameSample { Frame = i, FrameMs = 1, WallSeconds = i / 60.0, SimSeconds = i / 60.0 }).ToArray();
            for (int i = 0; i < 5; ++i)
                frames[i * 10].FrameMs = 10 + i;
            var info = new ReportInfo
            {
                Mode = "capture", Game = "Test", Width = 1280, Height = 720, WallSeconds = 2, Fps = 60, FrameTimeBasis = "test",
                Notes = ["Esc - exit\nshow frostnova"],
                CustomMetricNames = ["smoke", "core"], CustomMetricValues = [.. frames.SelectMany(f => new[] { f.Frame, double.NaN })],
                Sections = new Dictionary<string, object> { ["exit"] = new Dictionary<string, object> { ["frame"] = 120, ["during"] = "update", ["plannedFrames"] = 300 } },
            };
            Report.WriteSummary(path, info, FrameAnalysis.Run(frames, new WarmupDetector()));

            var brief = CaptureBrief.Format(File.ReadAllText(path));

            Assert.Contains("120 frames, 60 fps: 2 s game time, 2 s wall, 1280x720\n", brief, StringComparison.Ordinal);
            Assert.Contains("Exit: the game called Exit() in f120's Update, so the run ended there, as the game does (f120 isn't drawn); 300 frames were planned\n", brief, StringComparison.Ordinal);
            Assert.Contains("Notes: Esc - exit; show frostnova\n", brief, StringComparison.Ordinal);
            Assert.Contains("Hitches (> 3 ms): 5, largest f41 14 ms: ", brief, StringComparison.Ordinal);
            Assert.Contains("; and 2 more\n", brief, StringComparison.Ordinal);
            Assert.Contains("  smoke: 1 → 120, 1 to 120\n", brief, StringComparison.Ordinal);
            Assert.Contains("  core: no value\n", brief, StringComparison.Ordinal);
            Assert.DoesNotContain("?", brief, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Guide_lists_topics_with_summaries_and_returns_one()
    {
        var list = GuideTools.Guide();
        Assert.Contains("- setup: ", list, StringComparison.Ordinal);
        Assert.Contains("- contact-sheets: ", list, StringComparison.Ordinal);
        Assert.StartsWith("# performance", GuideTools.Guide("Performance"), StringComparison.Ordinal);
        Assert.StartsWith("No topic 'nope'.", GuideTools.Guide("nope"), StringComparison.Ordinal);
    }

    [Fact]
    public void Setup_guide_references_the_library_at_the_servers_version()
    {
        var setup = GuideTools.Guide("setup");
        Assert.Contains($"Include=\"Synthapixel.MonoGame.AgentTools\" Version=\"{GuideTools.PackageVersion}\"", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", setup, StringComparison.Ordinal);
        Assert.DoesNotContain('+', GuideTools.PackageVersion);
    }
}

public class WorkspaceTests
{
    /// <summary>Unnamed runs are pruned by when they were last used, which is their marker's write time.</summary>
    internal static void SetUsed(string folder, DateTime when) => File.SetLastWriteTimeUtc(Path.Combine(folder, ".automatic"), when);

    [Fact]
    public void Prunes_old_unnamed_captures_and_keeps_named_ones()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            workspace.PrepareCapture("baseline");
            var start = DateTime.UtcNow.AddHours(-1);
            for (var i = 0; i < Workspace.KeptAutomaticCaptures + 2; i++)
            {
                var folder = workspace.PrepareCapture($"game-{i:00}", "capture");
                SetUsed(folder, start.AddMinutes(i));
            }

            var oldest = Path.Combine(workspace.CapturesDirectory, "game-02"); // the oldest left
            workspace.PrepareCapture("game-keep-check", "capture", [oldest]);
            Assert.True(Directory.Exists(oldest)); // a comparison baseline survives pruning

            workspace.PrepareCapture("game-latest", "capture");

            var left = Directory.GetDirectories(workspace.CapturesDirectory).Select(Path.GetFileName).Order().ToList();
            Assert.Contains("baseline", left);
            Assert.Contains("game-latest", left);
            Assert.DoesNotContain("game-00", left);
            Assert.Contains("game-02", left);   // and counts as just used, so older ones go first
            Assert.DoesNotContain("game-03", left);
            Assert.DoesNotContain("game-04", left);
            Assert.Equal(Workspace.KeptAutomaticCaptures + 1, left.Count); // ten unnamed and "baseline"
            Assert.Equal("*", File.ReadAllLines(Path.Combine(root, ".agenttools", ".gitignore"))[^1]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Unnamed_profiles_and_captures_are_pruned_separately()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            var start = DateTime.UtcNow.AddHours(-1);
            var legacy = workspace.PrepareCapture("game-legacy", "capture");
            File.WriteAllText(Path.Combine(legacy, ".automatic"), ""); // marked before there were pools
            SetUsed(legacy, start);
            for (var i = 0; i < Workspace.KeptAutomaticCaptures - 1; i++)
                SetUsed(workspace.PrepareCapture($"game-{i:00}", "capture"), start.AddMinutes(1 + i));
            for (var i = 0; i < Workspace.KeptAutomaticCaptures + 3; i++)
                SetUsed(workspace.PrepareCapture($"game-profile-{i:00}", "profile"), start.AddMinutes(20 + i));

            var left = Directory.GetDirectories(workspace.CapturesDirectory).Select(Path.GetFileName).ToList();
            Assert.Contains("game-legacy", left);
            Assert.Equal(Workspace.KeptAutomaticCaptures, left.Count(n => n!.StartsWith("game-profile-", StringComparison.Ordinal)));

            workspace.PrepareCapture("game-new", "capture");
            Assert.False(Directory.Exists(legacy)); // an empty marker is in the capture pool
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_baseline_still_being_compared_with_outlives_newer_captures()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            var start = DateTime.UtcNow.AddHours(-1);
            for (var i = 0; i < Workspace.KeptAutomaticCaptures; i++)
            {
                var folder = workspace.PrepareCapture($"game-{i:00}", "capture");
                File.WriteAllText(Path.Combine(folder, "summary.json"), "{}");
                SetUsed(folder, start.AddMinutes(i));
            }

            workspace.ResolveCapture("game-00");   // a contact sheet, GIF or comparison reads it
            workspace.PrepareCapture("game-next", "capture", [Path.Combine(workspace.CapturesDirectory, "game-01")]);   // a run's baseline
            workspace.PrepareCapture("game-later", "capture");   // and then runs that don't mention either

            var left = Directory.GetDirectories(workspace.CapturesDirectory).Select(Path.GetFileName).ToList();
            Assert.Contains("game-00", left);
            Assert.Contains("game-01", left);
            Assert.DoesNotContain("game-02", left);
            Assert.DoesNotContain("game-03", left);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Unnamed_captures_started_together_get_a_folder_each_and_a_renamed_one_is_kept()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            var first = workspace.PrepareCapture("game", "capture");
            Assert.EndsWith("game-2", workspace.PrepareCapture("game", "capture"), StringComparison.Ordinal);
            SetUsed(first, DateTime.UtcNow.AddHours(-1));
            var renamed = Path.Combine(workspace.CapturesDirectory, "the-good-one");
            Directory.Move(first, renamed);

            for (var i = 0; i < Workspace.KeptAutomaticCaptures + 1; i++)
                workspace.PrepareCapture($"game-new-{i:00}", "capture");

            Assert.True(Directory.Exists(renamed));
            Assert.False(Directory.Exists(Path.Combine(workspace.CapturesDirectory, "game-2")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Large_unnamed_captures_are_pruned_by_size_down_to_the_last_three()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            var start = DateTime.UtcNow.AddHours(-1);
            for (var i = 0; i < 5; i++)
            {
                var folder = workspace.PrepareCapture($"game-{i:00}", "capture");
                File.WriteAllBytes(Path.Combine(folder, "summary.json"), new byte[1000]);
                SetUsed(folder, start.AddMinutes(i));
            }
            IEnumerable<string?> Left() => Directory.GetDirectories(workspace.CapturesDirectory).Select(Path.GetFileName).Order();

            workspace.PrepareCapture("game-next", "capture", maxBytes: 3500);
            Assert.Equal(["game-02", "game-03", "game-04", "game-next"], Left());

            workspace.PrepareCapture("game-now", "capture", maxBytes: 10);
            Assert.Equal(["game-04", "game-next", "game-now"], Left());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Deletes_only_captures_named_and_all_or_none()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            string Capture(string name)
            {
                var folder = workspace.PrepareCapture(name);
                File.WriteAllText(Path.Combine(folder, "summary.json"), new string(' ', 1000));
                return folder;
            }
            var (before, after, held) = (Capture("before"), Capture("after"), Capture("held"));
            var notes = Directory.CreateDirectory(Path.Combine(workspace.CapturesDirectory, "notes")).FullName;
            var session = Directory.CreateDirectory(Path.Combine(workspace.SessionsDirectory, "Game-20261121-093000")).FullName;
            File.WriteAllText(Path.Combine(session, "summary.json"), "{}");

            string Refused(params string[] names) => Assert.Throws<ToolException>(() => workspace.DeleteCaptures(names)).Message;
            foreach (var name in new[] { "missing", "", ".", "..", "...", "*", "../sessions/Game-20261121-093000", session, before })
                Assert.StartsWith($"Nothing was deleted: there's no capture '{name}'", Refused("before", name), StringComparison.Ordinal);
            Assert.Contains("'notes' doesn't look like a capture", Refused("before", "notes"), StringComparison.Ordinal);
            using (workspace.Use([Path.Combine(held, "capture.input")]))
                Assert.Contains("'held' is in use by a run in progress", Refused("before", "held"), StringComparison.Ordinal);
            Assert.All([before, after, held, notes, session], f => Assert.True(Directory.Exists(f), f));

            Assert.Equal(2000, workspace.DeleteCaptures(["before", "held", "before"]));

            Assert.False(Directory.Exists(before));
            Assert.False(Directory.Exists(held));
            Assert.All([after, notes, session], f => Assert.True(Directory.Exists(f), f));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Kept_captures_are_mentioned_once_they_are_large()
    {
        var root = Directory.CreateTempSubdirectory("agenttools-workspace-").FullName;
        try
        {
            var workspace = new Workspace(root);
            Assert.Null(workspace.KeptNote());
            File.WriteAllBytes(Path.Combine(workspace.PrepareCapture("small"), "summary.json"), new byte[1 << 20]);
            File.WriteAllBytes(Path.Combine(workspace.PrepareCapture("large"), "summary.json"), new byte[3 << 20]);
            File.WriteAllBytes(Path.Combine(workspace.PrepareCapture("game", "capture"), "summary.json"), new byte[1 << 20]);

            Assert.Null(workspace.KeptNote());
            Assert.StartsWith("Kept captures: 2 named, 4.0 MB, largest large 3.0 MB, small 1.0 MB. ", workspace.KeptNote(4 << 20), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("before", true)]
    [InlineData("v1.2", true)]
    [InlineData("", false)]
    [InlineData("..", false)]
    [InlineData("...", false)]
    [InlineData(".. ", false)]
    [InlineData("a/b", false)]
    public void Names_are_plain_folder_names(string name, bool plain) => Assert.Equal(plain, Workspace.IsPlainName(name));
}

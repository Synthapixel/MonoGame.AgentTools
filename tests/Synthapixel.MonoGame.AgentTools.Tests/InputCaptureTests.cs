using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Synthapixel.MonoGame.AgentTools.Tests;

/// <summary>
/// End to end: captures of the InputProbe game, which reports what it reads from Keyboard, Mouse and
/// GamePad as custom metrics. Needs a GPU and a desktop session, so it's skipped in CI.
/// </summary>
public sealed class InputCaptureTests : IDisposable
{
    private const string Script = """
        f5  Space down
        f8  Space up
        f10 F1 down
        f12 F1 up
        f15 CapsLock down
        f16 CapsLock up
        f20 Mouse 40,30
        f22 MouseLeft down 60,70
        f25 MouseLeft up
        f27 MouseWheel +2
        f30 PadA down
        f30 PadLeftStick 0.5,-1
        f31 PadRightTrigger 0.75
        f35 PadA up
        f35 PadLeftStick 0,0
        f36 Pad2B down
        f40 M down
        f41 M up
        f42 Enter down
        f43 Enter up
        f45 Text "hé \"x\""
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"agenttools-input-{Guid.NewGuid():N}");

    public InputCaptureTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_game_reads_scripted_input_and_a_recording_of_it_replays_identically()
    {
        SkipWithoutDesktop();
        var script = Path.Combine(_folder, "script.input");
        File.WriteAllText(script, Script);

        Capture("a", "--agenttools-input", script, "--probe-record", Path.Combine(_folder, "rec"));
        var a = Metrics("a");

        Assert.Equal(105, a.Count - 1);   // the last event (f45) plus 1 s
        Assert.Equal(1, a[5]["key.space"]);
        Assert.Equal(0, a[8]["key.space"]);
        Assert.Equal(1, a[10]["key.f1"]);
        Assert.Equal(0, a[15]["key.capslock"]);   // the real lock state never reaches a capture
        Assert.Equal(1, a[43]["events.text"]);   // Enter raises TextInput, as MonoGame does for control characters
        Assert.Equal(7, a[45]["events.text"]);   // one per typed character: h, é, space, quote, x, quote
        Assert.Equal((40.0, 30.0), (a[20]["mouse.x"], a[20]["mouse.y"]));
        Assert.Equal((60.0, 70.0, 1.0), (a[22]["mouse.x"], a[22]["mouse.y"], a[22]["mouse.left"]));
        Assert.Equal(240, a[27]["mouse.wheel"]);
        Assert.Equal((100.0, 50.0), (a[40]["mouse.x"], a[40]["mouse.y"]));   // Mouse.SetPosition moved the scripted cursor
        Assert.Equal((1.0, 0.0), (a[1]["pad.connected"], a[1]["pad.a"]));
        Assert.Equal(1, a[30]["pad.a"]);
        Assert.Equal(0.5, a[30]["pad.lx"], Tolerance);
        Assert.Equal(-1, a[30]["pad.ly"], Tolerance);
        Assert.Equal(0.75, a[31]["pad.rt"], 1e-4);
        Assert.Equal((1.0, 1.0), (a[36]["pad2.connected"], a[36]["pad2.b"]));
        Assert.Equal(16.6667, a[1]["dt.ms"], 1e-4);   // the game's own TargetElapsedTime
        Assert.Equal(0, Summary("a").GetProperty("allocations").GetProperty("gameThreadBytes").GetInt64());

        Capture("b", "--agenttools-input", Path.Combine(_folder, "rec.input"));
        Assert.Equal(a, Metrics("b"), new FrameComparer());
    }

    [Fact]
    public void Real_timing_is_kept_and_replays_exactly_for_a_variable_step_game()
    {
        SkipWithoutDesktop();
        var script = Path.Combine(_folder, "script.input");
        File.WriteAllText(script, Script);

        Capture("real", "--variable", "--agenttools-input", script, "--agenttools-timing", "real",
            "--probe-record", Path.Combine(_folder, "vrec"));
        // Paced to the step like vsync: unpaced, the probe's frames measure under 1 ms.
        Assert.InRange(Metrics("real").Skip(2).Average(f => f["dt.ms"]), 12, 30);
        Assert.StartsWith("# Input recorded", File.ReadAllText(Path.Combine(_folder, "vrec.input")), StringComparison.Ordinal);
        Assert.Contains("\nstep variable\n", File.ReadAllText(Path.Combine(_folder, "vrec.input")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_folder, "vrec.timing")));
        Assert.True(File.Exists(Path.Combine(_folder, "real", "capture.timing")));

        // The recording's .timing beside its .input is picked up without asking.
        Capture("replay", "--variable", "--agenttools-input", Path.Combine(_folder, "vrec.input"));
        var real = Metrics("real");
        var replay = Metrics("replay");

        Assert.Equal("file", Summary("replay").GetProperty("timing").GetProperty("mode").GetString());
        Assert.Equal(real.Count, replay.Count);
        Assert.Equal(real.Skip(1).Select(f => f["dt.ms"]), replay.Skip(1).Select(f => f["dt.ms"]));
        Assert.Equal(real, replay, new FrameComparer());
    }

    [Fact]
    public void Real_timing_covers_its_game_time_while_saving_every_frame()
    {
        SkipWithoutDesktop();
        Run(Probe, "--variable", "--agenttools-capture", Path.Combine(_folder, "saving"), "--agenttools-timing", "real", "--agenttools-duration", "2s", "--agenttools-save", "all");

        // Saving is the capture's work, not the game's: it once came out of each frame's game time.
        var summary = Summary("saving");
        Assert.Equal(120, summary.GetProperty("frames").GetInt32());
        Assert.InRange(summary.GetProperty("simSeconds").GetDouble(), 1.98, 2.02);
        Assert.InRange(Metrics("saving").Skip(2).Average(f => f["dt.ms"]), 16, 17.5);
    }

    [Fact]
    public void Real_timing_ends_a_slow_game_at_its_game_time()
    {
        SkipWithoutDesktop();
        Capture("slow", "--variable", "--work-ms", "30", "--agenttools-timing", "real", "--agenttools-duration", "2s");

        var summary = Summary("slow");
        var frames = summary.GetProperty("frames").GetInt32();
        Assert.InRange(frames, 55, 75);   // about 2 s at 30 ms a frame, not the 120 frames 2 s takes at the step
        Assert.InRange(summary.GetProperty("simSeconds").GetDouble(), 1.98, 2.05);
        Assert.Equal(frames, Metrics("slow").Count - 1);
        Assert.Contains(summary.GetProperty("notes").EnumerateArray(), n => n.GetString()!.StartsWith("Under real timing the game ran slower than its 16.67 ms step", StringComparison.Ordinal));
    }

    private static readonly double Tolerance = 1e-4;

    /// <summary>
    /// Equal except KeyDown/KeyUp counts: a press and release within one frame (CapsLock in the script) fires
    /// the events, but sampling once per frame never sees it, so a recording can't contain it.
    /// </summary>
    private sealed class FrameComparer : IEqualityComparer<Dictionary<string, double>>
    {
        public bool Equals(Dictionary<string, double>? x, Dictionary<string, double>? y) =>
            x!.Where(p => !p.Key.StartsWith("events.key", StringComparison.Ordinal)).All(p => Math.Abs(p.Value - y![p.Key]) < Tolerance);

        public int GetHashCode(Dictionary<string, double> obj) => 0;
    }

    private static void SkipWithoutDesktop() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") == "true" || !OperatingSystem.IsWindows(),
            "Runs a game: needs a GPU and a desktop session (checked on Windows).");

    [Fact]
    public void A_capture_with_the_hud_draws_it_and_says_where()
    {
        SkipWithoutDesktop();
        Run(Probe, "--agenttools-capture", Path.Combine(_folder, "hud"), "--agenttools-duration", "10f", "--agenttools-save", "10", "--agenttools-hud");
        Run(Probe, "--agenttools-capture", Path.Combine(_folder, "plain"), "--agenttools-duration", "10f", "--agenttools-save", "10");

        var region = Summary("hud").GetProperty("hud").GetProperty("region").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        Assert.Equal(4, region.Length);
        Assert.True(region[0] > 640 && region[2] > 100 && region[3] > 100, $"region {string.Join(',', region)}");
        Assert.Contains(Summary("hud").GetProperty("notes").EnumerateArray(), n => n.GetString()!.StartsWith("The HUD is drawn", StringComparison.Ordinal));
        Assert.False(Summary("plain").TryGetProperty("hud", out _));
        // The probe draws nothing, so the HUD is the only difference between the frames.
        Assert.NotEqual(File.ReadAllBytes(Path.Combine(_folder, "plain", "frames", "f0010.png")), File.ReadAllBytes(Path.Combine(_folder, "hud", "frames", "f0010.png")));
    }

    [Fact]
    public void A_capture_ends_when_the_game_exits()
    {
        SkipWithoutDesktop();
        // The probe calls Exit() in the first Update past 0.5 s: frame 30 of 120 planned, since MonoGame's
        // 60 Hz step is 166,667 ticks.
        Run(Probe, "--agenttools-capture", Path.Combine(_folder, "exit"), "--agenttools-duration", "2s", "--agenttools-save", "every:10", "--exit-after", "0.5");

        var summary = Summary("exit");
        Assert.Equal(30, summary.GetProperty("frames").GetInt32());
        var exit = summary.GetProperty("exit");
        Assert.Equal((30, "update", 120), (exit.GetProperty("frame").GetInt32(), exit.GetProperty("during").GetString(), exit.GetProperty("plannedFrames").GetInt32()));
        Assert.Equal(31, File.ReadAllLines(Path.Combine(_folder, "exit", "frames.csv")).Length);
        // Frame 30's Update called Exit(), so, as in Game.Tick, it isn't drawn, and so isn't saved.
        Assert.Equal(["f0010.png", "f0020.png"], Directory.GetFiles(Path.Combine(_folder, "exit", "frames")).Select(Path.GetFileName).Order());
        var sheetFrames = summary.GetProperty("files").GetProperty("sheetFrames").EnumerateArray().Select(f => f.GetInt32()).ToArray();
        Assert.NotEmpty(sheetFrames);
        Assert.All(sheetFrames, f => Assert.True(f < 30, $"sheet frame {f}"));
    }

    [Fact]
    public void Live_play_records_each_session_under_the_repository_root()
    {
        SkipWithoutDesktop();
        // A copy of the probe whose project is in a repository of its own, so its sessions don't land in
        // this one, built to a folder outside it (a shared output path, say): the root is found from the
        // project, as for .mcp.json, not from the binaries.
        var repository = Path.Combine(_folder, "repository");
        var project = Path.Combine(repository, "game");
        var bin = Path.Combine(_folder, "bin");
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(Probe)!, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(bin, Path.GetRelativePath(Path.GetDirectoryName(Probe)!, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        Directory.CreateDirectory(Path.Combine(repository, ".git"));
        Directory.CreateDirectory(project);
        var config = Path.Combine(bin, "InputProbe.runtimeconfig.json");
        var options = JsonNode.Parse(File.ReadAllText(config))!["runtimeOptions"]!["configProperties"]!;
        Assert.NotNull(options["Synthapixel.MonoGame.AgentTools.ProjectDirectory"]);
        options["Synthapixel.MonoGame.AgentTools.ProjectDirectory"] = project;
        File.WriteAllText(config, options.Root.ToJsonString());

        Run(Path.Combine(bin, Path.GetFileName(Probe)), "--exit-after", "1");

        var session = Assert.Single(Directory.GetDirectories(Path.Combine(repository, ".agenttools", "sessions")));
        Assert.Matches(@"InputProbe-\d{8}-\d{6}$", session);
        Assert.StartsWith("# Input recorded", File.ReadAllText(Path.Combine(session, "session.input")), StringComparison.Ordinal);
        var summary = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(session, "summary.json")));
        Assert.Equal("live", summary.GetProperty("mode").GetString());
        Assert.InRange(summary.GetProperty("recording").GetProperty("frames").GetInt32(), 30, 200);
        Assert.True(File.Exists(Path.Combine(session, "frames.csv")));
        Assert.True(File.Exists(Path.Combine(session, "memory.csv")));
        Assert.EndsWith("\n*\n", File.ReadAllText(Path.Combine(repository, ".agenttools", ".gitignore")), StringComparison.Ordinal);
    }

    private static string Probe => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "InputProbe",
        new DirectoryInfo(AppContext.BaseDirectory).Name, OperatingSystem.IsWindows() ? "InputProbe.exe" : "InputProbe"));

    private void Capture(string name, params string[] args) =>
        Run(Probe, new[] { "--agenttools-capture", Path.Combine(_folder, name), "--agenttools-save", "none" }.Concat(args).ToArray());

    private static void Run(string game, params string[] args)
    {
        var start = new ProcessStartInfo(game) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(60_000), "The probe didn't finish.");
        Assert.True(process.ExitCode == 0, $"The probe failed: {error.Result}");
    }

    private JsonElement Summary(string name) =>
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(_folder, name, "summary.json")));

    /// <summary>Custom metrics by frame number (index 0 unused).</summary>
    private List<Dictionary<string, double>> Metrics(string name)
    {
        var lines = File.ReadAllLines(Path.Combine(_folder, name, "frames.csv"));
        var header = lines[0].Split(',');
        var frames = new List<Dictionary<string, double>> { new() };
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',');
            frames.Add(header.Select((column, i) => (column, cell: cells[i]))
                .Where(c => c.column.StartsWith("custom.", StringComparison.Ordinal))
                .ToDictionary(c => c.column["custom.".Length..], c => double.Parse(c.cell, CultureInfo.InvariantCulture)));
        }
        return frames;
    }
}

using System.Globalization;
using Synthapixel.MonoGame.AgentTools.Mcp.Games;

namespace Synthapixel.MonoGame.AgentTools.Mcp.Tests;

/// <summary>
/// End to end: the InputProbe game playing a tone, muted as the server runs games. It never sounds: an audible
/// run to compare with is a manual test (docs/manual-tests.md).
/// </summary>
public class GameAudioTests
{
    [Fact]
    public async Task A_muted_game_plays_its_sound_in_real_time_to_no_device()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") == "true" || !OperatingSystem.IsWindows(),
            "Runs a game: needs a GPU and a desktop session (checked on Windows).");
        var folder = Directory.CreateTempSubdirectory("agenttools-audio-").FullName;
        try
        {
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Name.Split('_')[0];
            var probe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "InputProbe", configuration + "_net11.0", "InputProbe.exe"));
            var arguments = CommandLine.Join(["--agenttools-profile", folder, "--agenttools-duration", "2s", "--tone", "1"]);

            var result = await ProcessRunner.RunAsync(probe, arguments, null, TimeSpan.FromSeconds(60), GameAudio.Muted, TestContext.Current.CancellationToken);

            Assert.True(result.ExitCode == 0, result.Output);
            var lines = await File.ReadAllLinesAsync(Path.Combine(folder, "frames.csv"), TestContext.Current.CancellationToken);
            var header = lines[0].Split(',');
            double[] Column(string name) => lines.Skip(1).Select(l => double.Parse(l.Split(',')[Array.IndexOf(header, name)], CultureInfo.InvariantCulture)).ToArray();
            Assert.All(Column("custom.tone.muted"), v => Assert.Equal(1, v));
            // The 1 s tone reports Playing for about a second, then Stopped, as it does on a sound card.
            Assert.InRange(Column("custom.tone.playing").Sum(), 45, 75);
            Assert.Equal(0, Column("custom.tone.playing")[^1]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

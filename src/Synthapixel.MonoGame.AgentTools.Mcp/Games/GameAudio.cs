namespace Synthapixel.MonoGame.AgentTools.Mcp.Games;

/// <summary>
/// Silences a hidden-window run without the game knowing: MonoGame's DesktopGL audio (<c>SoundEffect</c> and
/// <c>MediaPlayer</c>) all goes through the OpenAL Soft it bundles, whose null driver mixes and plays in real
/// time as a sound card does, to no device. OpenAL Soft reads the variable from the environment the process
/// starts with, so it's set on the child process: by the time the game calls <c>Attach</c>, its constructor
/// may have opened the device. Other audio libraries don't read it and stay audible.
/// </summary>
internal static class GameAudio
{
    /// <summary>
    /// The trailing comma keeps the platform's own drivers after the null one, which can't record, so a game
    /// that uses <c>Microphone</c> still finds the machine's.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Muted = new Dictionary<string, string> { ["ALSOFT_DRIVERS"] = "null," };
}

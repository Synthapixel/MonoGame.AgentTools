using System.Globalization;

namespace Synthapixel.MonoGame.AgentTools;

/// <summary>
/// Which captured frames are written as PNG files. Compiled into the MCP server too, which
/// checks before a run that it saves the frames a sheet asks for.
/// </summary>
internal readonly record struct FrameSelection(FrameSelectionKind Kind, int Every = 1, int[]? Frames = null)
{
    public static readonly FrameSelection All = new(FrameSelectionKind.All);
    public static readonly FrameSelection None = new(FrameSelectionKind.None);

    public bool Includes(int frame) => Kind switch
    {
        FrameSelectionKind.All => true,
        FrameSelectionKind.Every => frame % Every == 0,
        FrameSelectionKind.List => Array.BinarySearch(Frames!, frame) >= 0,
        _ => false,
    };

    /// <summary>Parses a <c>save</c> value; errors call it <paramref name="option"/>.</summary>
    public static FrameSelection Parse(string value, string option = "--agenttools-save")
    {
        if (value.Equals("all", StringComparison.OrdinalIgnoreCase))
            return All;
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
            return None;
        if (value.StartsWith("every:", StringComparison.OrdinalIgnoreCase))
        {
            var every = ParsePositiveInt(value["every:".Length..], $"{option} every:N");
            return new FrameSelection(FrameSelectionKind.Every, every);
        }
        var frames = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => ParsePositiveInt(f, option))
            .Distinct()
            .Order()
            .ToArray();
        if (frames.Length == 0)
            throw new ArgumentException($"{option} expects all, none, every:N or a comma-separated frame list.");
        return new FrameSelection(FrameSelectionKind.List, Frames: frames);
    }

    internal static int ParsePositiveInt(string text, string option)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ArgumentException($"{option} expects a positive integer, got '{text}'.");
        return value;
    }
}

internal enum FrameSelectionKind { All, None, Every, List }

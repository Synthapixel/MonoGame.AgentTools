using System.ComponentModel;

namespace Synthapixel.MonoGame.AgentTools.Mcp.Tools;

/// <summary>Which saved frames a contact sheet shows, and how.</summary>
internal sealed class SheetOptions
{
    public const string CountDescription =
        "Number of frames, picked evenly with the first and last included. Default 12, at most 48. "
        + "When comparing, the most rows to show, of the frames that differ most: default 6, at most 12.";
    public const string FramesDescription =
        "Exact frames to show, such as '5,45,60,100', instead of from, to and count. Or pairs to compare, such as '15:75,50:55': "
        + "f15 with f75 of this capture, or with baseline, its f15 with this capture's f75. Each must be saved. "
        + "At most 48, or 12 rows when comparing; always shown, even if identical.";
    public const string ColumnsDescription = "Frames per row. Default 4. Ignored when comparing: one row per frame.";
    public const string BaselineDescription =
        "A capture to compare with (its name or folder), shown as A; this capture is B. Every frame saved in both is compared, "
        + "and the result starts with how many differ and which. Each row is one of the frames that differ most: A, B and the changed pixels (red); "
        + "no image when all are identical. Both captures need the same fps and size. "
        + "A HUD drawn with hud is left out (blue).";
    public const string DiffDescription = "When comparing: show the changed pixels beside A and B. Default true; false shows just A and B, larger, to judge by eye: even when all are identical.";

    [Description("Start of the time range in game seconds. Default: the first saved frame.")]
    public double? From { get; init; }

    [Description("End of the time range in game seconds, inclusive. Default: the last saved frame.")]
    public double? To { get; init; }

    [Description(CountDescription)]
    public int? Count { get; init; }

    [Description(FramesDescription)]
    public string? Frames { get; init; }

    [Description(ColumnsDescription)]
    public int Columns { get; init; } = 4;

    [Description("Region of each frame to show, 'x,y,width,height' in frame pixels.")]
    public string? Crop { get; init; }

    [Description(BaselineDescription)]
    public string? Baseline { get; init; }

    [Description(DiffDescription)]
    public bool Diff { get; init; } = true;
}

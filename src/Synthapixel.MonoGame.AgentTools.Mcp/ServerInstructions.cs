namespace Synthapixel.MonoGame.AgentTools.Mcp;

/// <summary>Always loaded by the client, so it stays a few lines; the guide tool holds the rest.</summary>
internal static class ServerInstructions
{
    public const string Text = """
        Runs the user's MonoGame game so you can see what it draws and how it performs.
        - capture: builds and runs the game at a fixed step with a hidden window; returns a brief reading of summary.json (detail 'full' for the JSON) and a labeled contact sheet (pass sheet to choose the time range or exact frames, and crop). Same build and arguments, same frames.
        - contact_sheet: another sheet from an existing capture (a closer time range or crop), without re-running.
        - Before and after a change: capture before it, then pass that capture's folder name as sheet.baseline (or contact_sheet baseline). Every saved frame is compared; the first line says which differ, and there's no image when none do.
        - Leave name out, even for a baseline: unnamed captures are pruned on their own and one still in use stays. Name only what must be kept for good, and delete_captures it when it's no longer needed.
        - gif: an animated GIF of a capture (or A beside B) for the user to watch; you get only its path. Offer one when the user should judge motion.
        - profile: runs the game paced in real time with no frames saved, 8 s by default; use it, not capture, for performance numbers.
        - input: capture and profile can press keys, click and move gamepad sticks ("f30 Space down"), or replay a session the user played (each is recorded to .agenttools/sessions); see guide topic input.
        - Check visual changes in motion, not from one frame.
        - guide: setup, options and how to read the measurements.
        """;
}

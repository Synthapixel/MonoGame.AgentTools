using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Synthapixel.MonoGame.AgentTools;
using Synthapixel.MonoGame.AgentTools.Input;

var exitAfter = Array.IndexOf(args, "--exit-after") is var i and >= 0 ? double.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture) : double.PositiveInfinity;
var workMs = Array.IndexOf(args, "--work-ms") is var w and >= 0 ? double.Parse(args[w + 1], System.Globalization.CultureInfo.InvariantCulture) : 0;
using var game = new ProbeGame { IsFixedTimeStep = !args.Contains("--variable"), ExitAfterSeconds = exitAfter, WorkMs = workMs };
// The recorder live sessions use, run inside a capture so a test can check that a recording of scripted
// input replays identically, and that it allocates nothing per frame. Precompiled as live play does it. A
// capture exits the process when it's done, so it's flushed then.
if (Array.IndexOf(args, "--probe-record") is var r and >= 0)
{
    Synthapixel.MonoGame.AgentTools.Runtime.Precompile.Types(typeof(InputRecorder), typeof(StreamedFile), typeof(InputText));
    var recorder = game.Recorder = InputRecorder.Start(game, args[r + 1]);
    AppDomain.CurrentDomain.ProcessExit += (_, _) => recorder.FlushFinal();
}
AgentTools.Attach(game, args, new()
{
    CustomMetrics =
    [
        ("key.space", () => game.Keyboard.IsKeyDown(Keys.Space) ? 1 : 0),
        ("key.f1", () => game.Keyboard.IsKeyDown(Keys.F1) ? 1 : 0),
        ("key.capslock", () => game.Keyboard.CapsLock ? 1 : 0),
        ("events.keydown", () => game.KeyDowns),
        ("events.keyup", () => game.KeyUps),
        ("events.text", () => game.TextInputs),
        ("mouse.x", () => game.Mouse.X),
        ("mouse.y", () => game.Mouse.Y),
        ("mouse.left", () => game.Mouse.LeftButton == ButtonState.Pressed ? 1 : 0),
        ("mouse.right", () => game.Mouse.RightButton == ButtonState.Pressed ? 1 : 0),
        ("mouse.wheel", () => game.Mouse.ScrollWheelValue),
        ("pad.connected", () => game.Pad.IsConnected ? 1 : 0),
        ("pad.a", () => game.Pad.IsButtonDown(Buttons.A) ? 1 : 0),
        ("pad.dpadup", () => game.Pad.IsButtonDown(Buttons.DPadUp) ? 1 : 0),
        ("pad.lx", () => game.Pad.ThumbSticks.Left.X),
        ("pad.ly", () => game.Pad.ThumbSticks.Left.Y),
        ("pad.rt", () => game.Pad.Triggers.Right),
        ("pad2.connected", () => game.Pad2.IsConnected ? 1 : 0),
        ("pad2.b", () => game.Pad2.IsButtonDown(Buttons.B) ? 1 : 0),
        ("dt.ms", () => game.ElapsedMs),
    ],
});
game.Run();

/// <summary>Reads every input device once per Update, as a game does; M moves the mouse with SetPosition.</summary>
internal sealed class ProbeGame : Game
{
    public ProbeGame()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180 };
        Window.KeyDown += (_, _) => ++KeyDowns;
        Window.KeyUp += (_, _) => ++KeyUps;
        Window.TextInput += (_, _) => ++TextInputs;
    }

    public KeyboardState Keyboard { get; private set; }
    public MouseState Mouse { get; private set; }
    public GamePadState Pad { get; private set; }
    public GamePadState Pad2 { get; private set; }
    public int KeyDowns { get; private set; }
    public int KeyUps { get; private set; }
    public int TextInputs { get; private set; }
    public double ElapsedMs { get; private set; }
    public InputRecorder? Recorder { get; set; }

    /// <summary>Live runs in tests exit on their own after this many seconds.</summary>
    public double ExitAfterSeconds { get; init; } = double.PositiveInfinity;

    /// <summary>CPU time each Update spends, so a test can run a game slower than its step.</summary>
    public double WorkMs { get; init; }

    protected override void Update(GameTime gameTime)
    {
        if (gameTime.TotalGameTime.TotalSeconds > ExitAfterSeconds)
            Exit();
        var spinUntil = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(WorkMs * System.Diagnostics.Stopwatch.Frequency / 1000);
        while (System.Diagnostics.Stopwatch.GetTimestamp() < spinUntil)
            Thread.SpinWait(16);
        Keyboard = Microsoft.Xna.Framework.Input.Keyboard.GetState();
        if (Keyboard.IsKeyDown(Keys.M))
            Microsoft.Xna.Framework.Input.Mouse.SetPosition(100, 50);
        Mouse = Microsoft.Xna.Framework.Input.Mouse.GetState();
        Pad = GamePad.GetState(PlayerIndex.One, GamePadDeadZone.None);
        Pad2 = GamePad.GetState(PlayerIndex.Two, GamePadDeadZone.None);
        ElapsedMs = gameTime.ElapsedGameTime.TotalMilliseconds;
        // MonoGame's first Update has a zero GameTime and isn't a frame, as the live monitor skips it.
        if (gameTime.TotalGameTime != TimeSpan.Zero)
            Recorder?.Sample(gameTime);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Keyboard.IsKeyDown(Keys.Space) ? Color.White : Color.Black);
        base.Draw(gameTime);
    }
}

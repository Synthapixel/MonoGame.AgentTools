using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace Synthapixel.MonoGame.AgentTools.Runtime;

/// <summary>
/// Delegates to the protected and internal parts of <see cref="Game"/> that the harness drives. Bound once
/// via reflection; virtual members dispatch to the game's overrides. Tested against MonoGame 3.8.5 and
/// develop 76ed1c2; binding fails with a clear message if MonoGame changes them.
/// </summary>
internal sealed class GameHooks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private GameHooks(Game game)
    {
        var type = typeof(Game);
        Update = Bind<Action<GameTime>>(type, "Update", game, typeof(GameTime));
        Draw = Bind<Action<GameTime>>(type, "Draw", game, typeof(GameTime));
        BeginDraw = Bind<Func<bool>>(type, "BeginDraw", game);
        EndDraw = Bind<Action>(type, "EndDraw", game);
        BeginRun = Bind<Action>(type, "BeginRun", game);
        Initialize = Bind<Action>(type, "DoInitialize", game);
        IsInitialized = Bind<Func<bool>>(type, "get_Initialized", game);
        _onExiting = Bind<Action<object, ExitingEventArgs>>(type, "OnExiting", game, typeof(object), typeof(ExitingEventArgs));
        foreach (var field in new[] { ShouldExitField, SuppressDrawField })
            if (type.GetField(field, Instance)?.FieldType != typeof(bool))
                throw Incompatible($"Game.{field}");
        _game = game;

        var platform = type.GetField("Platform", Instance)?.GetValue(game)
            ?? throw Incompatible("Game.Platform");
        BeforeRun = Bind<Func<bool>>(platform.GetType(), "BeforeRun", platform);
    }

    private const string ShouldExitField = "_shouldExit";
    private const string SuppressDrawField = "_suppressDraw";

    private readonly Game _game;
    private readonly Action<object, ExitingEventArgs> _onExiting;

    public Action<GameTime> Update { get; }
    public Action<GameTime> Draw { get; }
    public Func<bool> BeginDraw { get; }
    /// <summary>Presents the frame (the game may override it).</summary>
    public Action EndDraw { get; }
    public Action BeginRun { get; }
    /// <summary><c>Game.DoInitialize</c>: creates the device, calls <c>Initialize</c> and so <c>LoadContent</c>.</summary>
    public Action Initialize { get; }
    public Func<bool> IsInitialized { get; }
    /// <summary><c>GamePlatform.BeforeRun</c>; false on platforms that can't be driven synchronously.</summary>
    public Func<bool> BeforeRun { get; }

    public static GameHooks Bind(Game game) => new(game);

    /// <summary>Whether the game has called <c>Exit()</c> since this was last cleared: MonoGame's run loop skips that frame's <c>Draw</c> and ends.</summary>
    public bool ExitRequested => ShouldExit(_game);

    /// <summary>
    /// Raises <c>Exiting</c> through the game's <c>OnExiting</c>, as <c>Game.Tick</c> does when the game has
    /// called <c>Exit()</c>, and clears the request. Returns false if a handler cancelled the exit.
    /// </summary>
    public bool Exit()
    {
        var args = new ExitingEventArgs();
        _onExiting(_game, args);
        ShouldExit(_game) = false;
        SuppressDraw(_game) = false;
        return !args.Cancel;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = ShouldExitField)]
    private static extern ref bool ShouldExit(Game game);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = SuppressDrawField)]
    private static extern ref bool SuppressDraw(Game game);

    private static T Bind<T>(Type type, string name, object target, params Type[] parameters) where T : Delegate
    {
        var method = type.GetMethod(name, Instance, binder: null, parameters, modifiers: null)
            ?? throw Incompatible($"{type.Name}.{name}");
        return method.CreateDelegate<T>(target);
    }

    internal static InvalidOperationException Incompatible(string member) =>
        new($"Synthapixel.MonoGame.AgentTools can't find {member} in MonoGame {typeof(Game).Assembly.GetName().Version}. " +
            "This MonoGame version isn't supported yet.");
}

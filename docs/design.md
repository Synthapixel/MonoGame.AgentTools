# Design

How Synthapixel.MonoGame.AgentTools works and why: each decision with the engine or tool precedent it
follows, the alternatives rejected, and the measurements behind it. Where a technique has no precedent it's
marked experimental, with the standard alternative named. For using the tools, start with the
[README](../README.md).

Measurements were taken on MonoGame 3.8.5 DesktopGL, on a 3D particle-effects game (called "the effects
game" here) and the input probe in `tests/`, unless an entry says otherwise.

## Goals

Close the visual feedback loop for game development: a coding agent runs the game deterministically, sees
the result as frames and numbers, drives its input, and iterates.

**Agent-first data, human views.** Every feature exposes structured data and an MCP tool first. Anything
for people is a view of that same data: the HUD shows a person exactly what the agent can read, and no
feature exists only as pixels on a HUD.

## Packages

| Package | Kind | Contents |
|---|---|---|
| `Synthapixel.MonoGame.AgentTools` | Library (`PackageReference`) | The in-game runtime: deterministic stepping, capture, input injection and recording, frame timing, render and memory metrics, custom metrics, the HUD. Build targets. |
| `Synthapixel.MonoGame.AgentTools.Mcp` | .NET tool, `McpServer` package type | The MCP server (official C# SDK, `ModelContextProtocol`): builds and launches the game, and post-processes its output into contact sheets, comparisons, GIFs and brief readings. Server instructions and a `guide` tool. |

A tool package can't also be a library reference, hence two packages; a game references only the library.
They're versioned together (see Versions).

**Names carry the publisher's prefix**, as .NET's library guidance asks (`Company.Technology.Product`, like
`SixLabors.ImageSharp` and `CommunityToolkit.Mvvm`); nuget.org reserves the bare `MonoGame.` prefix for the
MonoGame team. Projects, assemblies and root namespaces match the package IDs. The product name is
AgentTools, so the `--agenttools-` options, the `AGENTTOOLS` symbol, the `.agenttools` folder and the
`monogame-agenttools` command and server name use it alone.

## Setup

1. Reference the package.
2. One call in `Main`, before `Run`. Capture drives the game's real `Update` and `Draw` (see Capture), so
   nothing else is required; options add to what's recorded:
   ```csharp
   AgentTools.Attach(game, args, new()
   {
       Notes = "Controls:\nEsc - Exit",
       CustomMetrics = [("particles", () => _particles.Count)],
   });
   ```
3. Build. The package's targets merge one entry into `.mcp.json` at the repository root (the folder with
   `.git`), and into `.vscode/mcp.json` (`servers`) and `.cursor/mcp.json` where those folders exist, as
   Aspire's `aspire agent init` configures the agents it detects:
   ```json
   "monogame-agenttools": { "type": "stdio", "command": "dotnet", "args": ["dnx", "Synthapixel.MonoGame.AgentTools.Mcp@<version>", "--yes", "mcp"] }
   ```

The entry is the same for everyone (no machine paths), so it's safe to commit, and it's rewritten only when
the version changes.

- **`dotnet dnx`, not `dnx`**: on Windows `dnx` is a `.cmd` script, which clients that start servers
  without a shell can't run (Aspire's docs note the same for `npx`). `--yes` skips dnx's first-run download
  prompt, which would hang a stdio server.
- **Merge, never overwrite.** Playwright's `init-agents`, `claude mcp add` and Laravel Boost have all had
  bugs replacing other servers. Edits are minimal text insertions, VS Code's jsonc-parser approach to
  `settings.json`, so comments, trailing commas and formatting survive. Only an entry this package wrote
  (its command at another version) is updated; a hand-edited one is left alone, as Aspire updates only its
  own forms. A file that can't be parsed gets warning AGT001 with the entry to add by hand.
- **A build target is the only automatic hook.** Most tools write this config from an explicit command
  (`aspire agent init`, `claude mcp add`), but NuGet's `PackageReference` has no install hook. The target
  runs only when the tools are enabled (see Release stripping), not in CI (`CI`, `TF_BUILD`,
  `ContinuousIntegrationBuild`) or design-time builds, and holds the file exclusively while editing, for
  parallel project builds. `<AgentToolsInstallMcp>false</AgentToolsInstallMcp>` opts out;
  `<AgentToolsRoot>` sets the root.
- **The task is source compiled by RoslynCodeTaskFactory** (`build/McpConfig.cs`), so it runs under both
  the .NET SDK's MSBuild and Visual Studio's .NET Framework MSBuild; that's also why it uses no JSON
  library. The version comes from a props file written at pack time.

No skill or instruction files are copied into the game's repository. Agent guidance ships in the server:
short server `instructions` (always loaded, so a few lines), detailed tool descriptions, and a `guide` tool
for long material, loaded on demand as a skill is. A project's own conventions stay in its own agent
instructions.

Precedent: `npx @playwright/mcp` (an MCP server resolved by package name), NuGet MCP server packages run
through `dnx`, Chrome DevTools MCP (an agent's eyes and hands on a running app), and Playwright for .NET
shipping its out-of-process driver inside the NuGet package.

## Release stripping

Every public entry point is `void` and `[Conditional("AGENTTOOLS")]`, as Unity's `Profiler.BeginSample`
is under `ENABLE_PROFILER` and `Debug.Assert` is under `DEBUG`. The targets define `AGENTTOOLS` in Debug,
or wherever `<AgentToolsEnabled>true</AgentToolsEnabled>`. Otherwise the compiler removes the calls,
arguments and lambdas included, and the targets drop the assembly from the build and publish output.
Verified on a packed package: Release has no DLL in either output, no `deps.json` entry and no assembly
reference in the compiled game.

A game that sets `PublishTrimmed` or `PublishAot` has reflection-based JSON turned off in its Debug builds
too, not only when published, so the library reads and writes JSON through System.Text.Json's source
generator (`JsonTypes`), Microsoft's recommendation for libraries. The end-to-end test game runs with
reflection-based JSON off. A trimmed build itself can't be captured: the tools reach MonoGame's private
members by name, which trimming removes unless the game keeps all of `MonoGame.Framework`.

This shapes the API:
- No entry point returns a value.
- A game never implements an AgentTools interface, which would keep the reference alive in Release.
  Everything is passed to `Attach` in an options object.
- **Options are an object initializer**, `Attach(game, args, new() { ... })`, stripped with the call.
  Options classes with `init` properties are .NET's standard shape for this (`JsonSerializerOptions`,
  `ProcessStartInfo`). A configure lambda (ASP.NET Core's style) reads worse for a one-call setup, and
  optional parameters bake their defaults into the caller, so adding one would break compiled callers. A
  class rather than a struct, since a struct's `default` skips property initializers.

## Capture

Use what MonoGame provides before adding anything. Findings in MonoGame's source are against `develop` at
76ed1c2 and the 3.8.5 assembly.

- **The real game loop, driven at a fixed step.** `Game.Tick()` is public, but its clock is a private
  `Stopwatch`, and even with `IsFixedTimeStep` the number of updates per draw depends on wall time, so it
  can't produce deterministic captures. Instead `Attach` runs MonoGame's own startup
  (`GamePlatform.BeforeRun`, internal `Game.DoInitialize`, `BeginRun`) and then calls the game's protected
  `Update` and `Draw` itself, through delegates bound once by reflection, with one reused `GameTime`
  advanced by a fixed step. The platform's `RunLoop`, which shows the window, never starts: the window
  stays hidden, and the game needs no capture-specific code. Like `Run`, one zero-time `Update` precedes frame 1. Each frame:
  `FrameworkDispatcher.Update`, `Update`, `BeginDraw` and `Draw`, read `GraphicsDevice.Metrics`, read the
  backbuffer, then the game's own `EndDraw`. Precedent for capturing the real loop at a fixed rate: Unity's
  `Time.captureFramerate`, Godot's `--fixed-fps` and `--write-movie`, Unreal's `-deterministic -fps=N`.
- **Frames are read from the backbuffer** before `Present`, so a capture shows what the game drew. On
  OpenGL, a hidden window's default framebuffer is undefined by the pixel-ownership rule, so this was
  checked: hidden-window readback matched a visible window's readback of the same frame exactly (0 of
  3.69 million pixels at 2560x1440), and two runs drew identical frames and identical `Metrics`.
- **Captures default to 1280x720.** `Attach` sets the `GraphicsDeviceManager`'s preferred backbuffer size
  after the game's constructor; `size` overrides it. Framing is then the same on every machine, though
  pixels aren't bit-identical across GPUs and drivers, so comparing across machines needs a tolerance.
  Unity's Graphics Test Framework and Unreal's screenshot comparison likewise fix the resolution per test
  and keep reference images per platform.
- **The game's `Exit()` ends the run**, on that frame, as Godot's `--write-movie` ends the movie when the
  game quits. `Exit()` only sets MonoGame's private `_shouldExit` and `_suppressDraw`, which `Game.Tick`
  acts on, so the capture reads them the same way (through `UnsafeAccessor`, without allocating): an exit
  from `Update` skips that frame's `Draw`, and `Exiting` is raised through the game's `OnExiting`, so a
  handler can cancel it. Running to the planned length instead would show frames the game never draws
  and tell an agent checking that quitting works that it doesn't; the summary's `exit` records the frame
  and the length planned.
- **Options are prefixed `--agenttools-`** so they can't collide with a game's own. Invalid options print
  the usage and exit 2; a failed capture writes `error.txt` and exits 1.
- **Real headless rendering** (WARP, llvmpipe) is out of scope; the hidden window is the headless mode.

## Input

A deterministic game's frames depend only on what reaches it from outside: input and the time it's given
each frame (its random seed it owns). Lockstep RTS replays and Quake demos record exactly those two
streams, and so does this: an `.input` script and, for uneven frame times, a `.timing` file. They're
independent; a capture can replay either, both or neither. Captures drive an unmodified game's input, and
live play records into the same format, so a person plays a moment once and an agent replays it exactly.

Every capture is isolated from the machine's input, script or not: otherwise the real mouse, gamepads and
lock keys leak in.

### Scripts (`.input`)

One event per line, `<when> <control> <down|up|value>`; `#` starts a comment; lines on the same frame
apply in file order.

```text
f60  Space down
t1.5 MouseLeft down 640,360
f140 PadLeftStick 0.5,-1
```

- **When.** `f<n>` is the nth frame (frame 1 is the first timed `Update`, matching sheets, `frames.csv`
  and file names). `t<seconds>` is a game time: the first frame whose `TotalGameTime` reaches it. A line
  may carry both; `t` wins, and `f` is for reading. Under fixed or replayed timing every frame's time is
  known in advance, so `t` resolves to a frame at load; under real timing it applies when the measured
  total reaches it. When-tokens are lowercase and only a line's first token, so `f10 F1 down` is the F1
  key.
- **Controls** are MonoGame's names, flat, with the device built in, as Unreal's `EKeys` and Source's bind
  names are: `Keys` names bare (`Space`, `F1`); `MouseLeft` to `MouseX2`; `Mouse x,y` in window pixels;
  `MouseWheel` and `MouseWheelH` in notches (120 in `ScrollWheelValue`); `Pad` with `Buttons` names
  (`PadA`, `PadDPadUp`); `PadLeftStick x,y` and `PadRightStick` (-1 to 1, y up, raw, before the game's
  dead zone); `PadLeftTrigger` and `PadRightTrigger` (0 to 1); `Pad2A` and so on for players 2 to 4. The
  stick click is `PadLeftStickButton`, not MonoGame's `LeftStick`: engines disagree on which of "stick" and
  "thumbstick" is the click, so the names follow Unity's Input System (`leftStick`, `leftStickButton`).
  Case doesn't matter.
- **Typed text** is its own control, `Text "..."` (a JSON string), raising `Window.TextInput` per
  character without pressing keys. SDL keeps text and key events apart (text arrives after layout, dead
  keys and IME), so a key can't stand in for a character; Playwright splits `keyboard.insertText()` from
  `keyboard.type()` the same way.
- **State holds until changed.** Gamepads up to the highest one a script names are connected for the
  whole capture, as a player plugs in before starting. The mouse starts at 0,0.
- **Errors** name the line and the nearest valid control (`line 4: unknown control 'Spcae'; did you mean
  'Space'?`) and exit as invalid arguments. A press and release on the same frame is a warning: `GetState`
  never shows it pressed.
- TAS input logs (BizHawk, libTAS) likewise key input to frames for exact replay. They store every frame's
  full state, which suits tools; scripts store only changes, which suits writing by hand.

### Injection

The game keeps calling `Keyboard.GetState()`, `Mouse.GetState()` and `GamePad.GetState()` and handling
`Window.KeyDown` and `KeyUp`; nothing in it changes, and every reader of MonoGame's input sees the same
state, including libraries such as MonoGame.Extended.

| Device | How | Why |
|---|---|---|
| Keyboard | Write `Keyboard._keys` (the list `GetState` returns, filled from SDL key events) and raise `Window.OnKeyDown`/`OnKeyUp` on edges, plus `OnTextInput` for the keys whose SDL keycode is a control character, as the platform does | The same list and events a real key produces |
| Lock keys | Swap `Sdl.Keyboard.GetModState` to report none | Real Caps Lock and Num Lock otherwise leak in |
| Mouse | Swap `Sdl.Mouse.GetGlobalState` to return the scripted position and buttons, and `Sdl.Mouse.WarpInWindow` so `Mouse.SetPosition` moves the scripted cursor; set `Mouse.ScrollX`/`ScrollY` | `Mouse.GetState` reads the OS cursor (`SDL_GetGlobalMouseState`), not events, and moving the user's real cursor isn't acceptable |
| Gamepads | An SDL virtual controller per pad (`SDL_JoystickAttachVirtualEx`), registered with `GamePad.AddDevice` and set each frame with `SDL_JoystickSetVirtualButton`/`Axis`; real pads are hidden for the run | Through SDL's real controller layer and MonoGame's unchanged `GetState`; a managed fake would pass fake handles to SDL. Axes invert MonoGame's `GetFromSdlAxis` |

- DesktopGL reaches SDL through delegates in mutable static fields, so swapping a field is enough.
  Replacements are bridged to the fields' internal delegate types by a `DynamicMethod` built once. Nothing
  allocates per frame: keyboard, mouse and two gamepads together allocate 0 B on the game thread.
- Mouse and lock-key swaps happen before `Initialize`; after it (MonoGame reads SDL's queued events
  then), held keys are cleared, real pads hidden and virtual ones connected. Everything is restored when
  the capture ends. MonoGame's raw `Joystick` API isn't isolated.
- Every member is bound up front, so a MonoGame version that renames one fails before the first frame,
  naming it, never half-working. Where the members aren't there (WindowsDX), a capture without a script
  runs with a note that the machine's input isn't shut out, and one with a script fails up front.
- **Experimental.** Feeding synthetic input into the engine's normal input path is how Unity's
  `InputTestFixture` and Godot's `Input.parse_input_event` work; doing it by swapping MonoGame's internal
  SDL bindings depends on non-public members. The standard alternative is a public input-source hook in
  MonoGame, which this would use if MonoGame added one. Rejected: a runtime detour (Harmony, MonoMod),
  which rewrites compiled code, adds a dependency and is exposed to JIT inlining; and C# interceptors
  rewriting the game's `GetState` calls, which miss calls inside other assemblies and `TextInput` events.

### Recording

Live play writes `session.input`, and `session.timing` for a variable-step game, to its session folder
(see Sessions).

- Sampled once per `Update` through MonoGame's own `GetState`, gamepads with `GamePadDeadZone.None` so the
  replaying game applies its own dead zone. Only changes are written.
- Fixed step writes a `step` header and events as `f<n> t<s>`; variable step writes `step variable` and
  events as `t<s>` with the `.timing` file. Times are written to the tick, sticks to 5 decimals, enough to
  map back to the same 16-bit SDL value.
- A press and release within one frame is lost, since `GetState` never shows it. Otherwise, recording a
  scripted capture and replaying the recording reproduces every value the probe read on every frame.
- **Written as it goes**, through two 64 KB buffers per file flushed by a worker thread, the way Unreal
  Insights' trace buffers and ETW sessions bound memory and keep data on a crash. Lines are formatted on
  the game thread straight into the buffer without allocating; a buffer is handed over when full or a
  second old. If the worker falls behind, another buffer is allocated and counted; input is never dropped.
  The partial buffer is flushed at exit and on an unhandled exception; a process killed outright loses at
  most the last second.
- 64 KB holds about 8 s of a heavy stream (an RTS player's 20 presses and releases a second plus mouse and
  stick motion every frame, about 8 KB/s), so the one-second flush rarely meets a full buffer. A 3 s
  uncapped probe session (15,664 frames) recorded with 0 B allocated on any thread.

### Determinism

A replay matches the original only if the game is deterministic given input and time: seeded randomness,
and no gameplay reads of the wall clock, `Stopwatch` or `DateTime`. A capture can't detect divergence on
its own; comparing a replay's sheet with the original's shows it.

## Timing

| `timing` | Frame times | Writes `capture.timing` |
|---|---|---|
| `fixed` (default) | an even step: the game's `TargetElapsedTime`, or `1/fps` | no; the step is in `summary.json` |
| `real` | measured: wall time since the previous frame, minus the capture's own readback and saving | yes |
| a `.timing` file | replayed: frame n gets the nth recorded `ElapsedGameTime` | yes (a copy) |

- **The default step is the game's own** `TargetElapsedTime`, exact to the tick; `1/fps` would be a tick
  short of MonoGame's 60 Hz default (166,666 against 166,667 ticks) and drift from live play. `fps`
  overrides it, as Unity's `Time.captureFramerate` and Unreal's `-fps=N` do; a script's `step` header sets
  it too.
- **A capture never reads the clock** under `fixed` or a replayed file, even for a game with
  `IsFixedTimeStep = false`, so a variable-step game gets an even step, and bugs that need uneven frame
  times (frame-rate-dependent physics) show only under `real` or a replayed recording. `real` is
  non-deterministic once and reproducible after, through its `capture.timing`. A hidden window isn't synced
  to a display, so `real` paces frames to the step itself, as vsync would. The capture's own work is left
  out of the pacing as it is out of the measured times, so saving every frame doesn't eat into the game's
  step. MonoGame's catch-up updates for a fixed-step game that falls behind aren't emulated.
- **`real` reproduces CPU timing, not GPU timing.** Reading a frame back waits for the GPU to finish
  drawing it, and that wait is timed as the capture's work, so on frames that are read back (saved, or
  sheet tiles) the GPU's render time is left out of the game's clock. For a CPU-bound game the times
  match play; a GPU-bound game's frames advance by about their CPU time. Its frame times come from a
  profile, which reads nothing back. Timing the readback's GPU wait apart from its copy would let a note
  flag this; that's not done yet.
- **`.timing` is binary:** a 16-byte header (`MGAT`, format version, first frame) and each frame's
  `ElapsedGameTime` as a little-endian 32-bit tick count, exact to `GameTime`'s 100 ns tick, so replayed
  totals have no rounding drift. Nobody reads it by hand, and as text it would bury an `.input` file's
  events in numbers. About 0.9 MB an hour at 60 fps, 14 MB uncapped at 1,000 fps.
- **Length:** `duration` in frames or seconds, else a replayed `.timing` file's length, else 1 s or the
  last event plus 1 s, to show the reaction to it. Events after the end are counted in the notes. Seconds
  are game time: under `real` the run ends at the frame nearest it, so a game slower than its step runs
  fewer frames than the step would give, and a note says so.

## Measurements

- **Render metrics** are `GraphicsDevice.Metrics` as is: draws, primitives, sprites, clears, render
  targets, and texture and shader switches. No GPU timing: MonoGame exposes no timestamp queries, so that's
  RenderDoc's or PIX's job.
- **Frame timing** is a ring buffer of per-frame CPU update and draw times, giving percentiles and hitches;
  fps is derived from it. MonoGame.Extended's `FramesPerSecondCounter` gives the component shape but only
  counts draws per second.
- **Live play needs `base.Update` and `base.Draw`**, which run `game.Components`, where the live monitor
  sits; the MonoGame templates call them. A monitor that hasn't run within the first second warns once with
  the fix. Captures don't depend on it, since they drive their own pieces around the game's calls.
  Rejected: patching `Game.DoUpdate` (a runtime-patching dependency for a convenience) and a loop owned by
  the tools (it would have to replicate each platform's event pump). Live stats are read in a
  `DrawableGameComponent` with `DrawOrder = int.MaxValue`, since `EndDraw` can't be hooked from outside, so
  anything drawn after `base.Draw` counts in the next frame.
- **JIT is split by thread.** `JitInfo.GetCompiledMethodCount(currentThread: true)` counts the compiles
  that block a frame; all-thread counts include background tiering, which changes code speed. With
  `jitNames`, an `EventListener` on the runtime's JIT events names the methods.
- **Allocations are exact per frame:** `GC.GetAllocatedBytesForCurrentThread()` for the game thread, which
  tests the zero-allocations-per-frame rule directly, and `GC.GetTotalAllocatedBytes(precise: true)` minus
  the game thread for other threads. `GC.GetTotalMemory` moves in about 8 KB allocation-context steps, so a
  game allocating a few bytes a frame looks flat for a while; it's reported, not used for verdicts. The
  capture's own allocations (readback and saving) are counted separately.
- **Memory over time:** live graphics resources (MonoGame's private `GraphicsDevice._resources`, read under
  its lock; there's no public count) every frame, and process private bytes once a second (Windows
  `PrivateUsage`, Performance Monitor's leak counter; Linux `RssAnon`). A session-long history at 1 s
  points, halved in place when full as a round-robin database is, feeds `summary.json`'s `growth` and
  `memory.csv`, since live frames keep only the last 4,096.
- **Growth verdicts judge only what means retention**, over windows of 5 s or more after the memory gate:
  graphics resources rising, and private bytes rising more than 8 MB over the end of a window of 30 s or
  more. Private bytes move in 4 MB steps, up and down, for a game with a flat heap and no allocations,
  matching the GC's 4 MB regions since .NET 7, so shorter windows can't tell a step from a leak.
- **Private bytes are judged by their trend at the end, not by the change since the gate.** The memory
  gate opens on the game thread's allocations, so it can open while the scene is still loading up and
  native memory (a GL driver pooling buffers for more draws) is still rising with it. That rises and
  levels off; a leak keeps rising. The verdict fits a least-squares line to the last half of the window
  (at least 30 s), which the 4 MB steps barely move, where a difference of two readings would swing by a
  step or more. A 5-minute run whose private bytes ramped by 221 MB over 30 s, then held within ±12 MB,
  fits -2.1 MB and reads "leveled off". This is a judgment: the standard way to pin down native growth
  is comparing memory snapshots (Unreal's `memreport`, Unity's Memory Profiler compare mode), which a
  capture can't take without disturbing the frames it measures. Heap size without a collection includes
  garbage, so it isn't judged; forcing a collection mid-run would disturb the frames being measured.
- **Custom metrics are named numbers read every frame**, the shape of .NET's
  `Meter.CreateObservableGauge` and Godot's `Performance.add_custom_monitor`. Numbers, not text, so a value
  is sampled without allocating, written per frame and summarized; fixed text goes in `Notes`. They're
  `customMetrics` in the summary, `custom.<name>` columns in `frames.csv` (so a metric named `sprites`
  can't clash with the render metric) and the HUD's `custom` section. A metric with no value in a frame is
  NaN: an empty cell, skipped by the summary, `-` in the HUD.

### Warm-up gates

Performance numbers are meaningless until first-use costs are over. Measured on the effects game (1,800
frames at about 1 ms, two runs):

- **JIT is the long pole, and it runs on wall time.** 1,725 methods compiled by frame 60, about 2,900 at
  1 s, settled by about 1.5 s: tiered compilation recompiles hot methods in background batches on a
  wall-clock delay. A fixed frame count is wrong at any frame rate (60 frames is 60 ms at 1,000 fps), so
  windows are in wall seconds.
- **New code paths compile on first use.** The frame of the first effect compiled 110 methods and took
  about 14.5 ms: about 10 ms of JIT and 4.5 ms of first GPU use. So a per-frame JIT count explains hitches,
  and new content can break stability after warm-up; that's reported, not hidden.
- **The game's job is prewarming.** `RuntimeHelpers.PrepareMethod` over every method of the game and
  MonoGame took 340 to 400 ms and only cut that frame to 9 ms: it misses generic instantiations over game
  types and all GPU setup. Firing each effect once at load took 52 ms and cut it to 0.6 ms. That belongs in
  the game, as Unity's `ShaderVariantCollection.WarmUp`, Unreal's PSO precaching and Godot's pipeline
  precompilation do; the tools' part is to find and attribute the hitches (below).
- **Frame time is noisy from the OS** (isolated spikes with no JIT), so verdicts use percentiles, not the
  coefficient of variation.

Two gates, because they protect different numbers:
- **Memory:** no game-thread allocations and no GC for 1 s of wall time. That implies a flat heap, without
  `GetTotalMemory`'s 8 KB granularity or the tools' own allocations. JIT doesn't affect it, since it uses
  native memory.
- **Performance:** additionally no JIT on any thread for 1 s, and at least 1 s since start. Frame-time
  spread isn't a condition: an uncapped game at 1,000 fps has 0.9 ms frames with 0.7 ms of jitter and never
  settles below a p95/p50 of 1.5. The spread is reported.

Each gate gives up at 10 s and reports the signal that never settled, so numbers are never read against a
premature baseline. The summary gives the phase, the frame each gate opened and why. BenchmarkDotNet's
warm-up stage and Unreal's `-benchmark` warm-up frames are the precedent. Gates apply only to performance
numbers; deterministic visual captures don't need them.

**Gates need wall-time pacing.** An unpaced capture runs far faster than real time (20 s of game time in
1.4 s), so wall-second gates never settle; a profile paces frames to the step (see Command line). On the
effects game, memory settles at frame 62 and performance at 242, identically across runs.

### Hitch report

`summary.json`'s `hitches`: frames over `max(2 × median, median + 2 ms)`, the 10 largest listed and all
counted, each with its update and draw split, game-thread JIT count and time, allocations, collections and
a likely cause: GC; JIT if it explains at least half the excess; first use if JIT or allocations are
present; otherwise GPU, driver or OS. With `jitNames`, the compiled methods.

### The tools don't perturb what they measure

The tools' own per-frame types are precompiled at install, and generic code `PrepareMethod` can't reach
(the runtime's sort helper, UTF-8 formatting) is warmed with realistic inputs; static constructors run up
front too. Result: 0 game-thread allocations and 0 game-thread JIT from the tools after warm-up, in
captures and in live play with the HUD and recording on (23 s of the effects game, about 18,000 frames:
0 B on every thread, no GCs, the heap at the same byte count every second).

MonoGame costs the tools turned up are written up in [MonoGame findings](monogame-findings.md), each with
the fix a game applies. The tools never apply them: they're compiled out of Release, so a fix only they made
would measure a different game from the one that ships.

## Saving frames

The capture allocates nothing per frame, so its own work can't show up in the game's numbers.

- **Readback** calls `glReadPixels` (exported by every desktop GL library) and flips rows through a reused
  buffer; MonoGame's `GetBackBufferData` allocates a row per call (see MonoGame findings). The first frame
  is compared with `GetBackBufferData`; a mismatch or a missing library falls back to it, with a note.
- **PNG encoding is in-house**: the Sub filter four pixels at a time with SIMD, and a zlib encoder with one
  fixed-Huffman deflate block and a single-probe hash match finder, like stb_image_write's, indexing only
  inside short matches, like zlib's fastest level. Adler-32 uses `Vector<T>` (AVX2 on x64, NEON on ARM), as
  zlib-ng does; CRC-32 is slice-by-8. `ZLibStream` can't be reset, so it allocates per frame; .NET 11's
  `ZLibEncoder` can, and replaces this encoder once the package's minimum framework has it. Requiring
  .NET 11 now would force every game onto a short-term-support release. System.IO.Hashing's faster CRC
  would ship in every game's output, and the build targets can't safely remove it.
- **Files are written with the OS's own calls** (`CreateFileW`, `creat`), since every .NET file API wraps
  the handle in a managed object; `creat`, not `open`, because P/Invoke can't call variadic functions
  portably (Apple arm64). `FileStream` is the fallback where libc can't be loaded.
- **Nothing is allocated on the first saved frame either:** before the frame loop the capture reads back
  and saves one frame at the real size, which sizes the buffers, runs static constructors and binds the
  native calls. The per-frame save and readback methods are `AggressiveOptimization`, since a method tiered
  up mid-capture allocated 48 to 144 B once per run. The library builds optimized in every configuration,
  so a Debug game captures as fast as with the Release package.
- Rejected: a separate writer process with a shared-memory ring, as OBS's game capture uses. Back-pressure
  holds the game to the encoder's pace either way, and encoding competes with the game for cores. Pictures
  and performance stay separate runs: a profile saves no frames.

Encoder benchmark, one 1280x720 frame (2.7 MB filtered), compression only, Release on x64 with AVX2, mean
of 50 runs. Noise is uniform ±N per channel, standing in for grain or dense particles. Absolute times vary
with machine load; compare ratios.

| Frame | Encoder | Time | Size | Allocated per frame |
|---|---|---|---|---|
| Clean | `ZLibStream` (Fastest) | 2.1 ms | 118 KB | 232 B |
| | AgentTools | 2.8 ms | 121 KB | 0 |
| | ZLibDotNet 0.1.1 (level 1) | 11.1 ms | 100 KB | 0 |
| | SharpZipLib 1.4.2 `Deflater` (level 1) | 18.0 ms | 100 KB | 48 KB |
| Noise ±4 | `ZLibStream` (Fastest) | 28.0 ms | 2,282 KB | 234 B |
| | AgentTools | 28.2 ms | 2,327 KB | 0 |
| | ZLibDotNet 0.1.1 (level 1) | 56.0 ms | 1,594 KB | 0 |
| | SharpZipLib 1.4.2 `Deflater` (level 1) | 88.1 ms | 1,594 KB | 489 KB |
| Noise ±16 | `ZLibStream` (Fastest) | 34.8 ms | 2,828 KB | 234 B |
| | AgentTools | 39.0 ms | 2,772 KB | 0 |
| | ZLibDotNet 0.1.1 (level 1) | 101.4 ms | 2,092 KB | 0 |
| | SharpZipLib 1.4.2 `Deflater` (level 1) | 128.3 ms | 2,092 KB | 1.1 MB |

The encoder does less work than zlib (fixed codes, one match candidate), which costs little on filtered
game frames, since they're mostly runs. BMP would avoid compression entirely but is 24 times larger on
disk.

## HUD

`ShowHud`, toggled with backtick (<kbd>&#96;</kbd>), the developer-console key in Unreal, Source and
Quake-lineage games. It's part of the live monitor, so it shows exactly what the stats record.

- **It never counts against the game.** It draws after the frame's sample is taken, and the counters are
  re-read after it. It restores the device state `SpriteBatch` changes (blend, depth, rasterizer, sampler
  and texture 0, viewport, scissor), as Dear ImGui's renderer backends do. With it on, the game thread
  allocates 0 B and the performance gate still settles.
- **Text is formatted every frame and shown every 0.25 s.** Formatting only on refresh left the code in
  its first tier for seconds (methods are promoted after about 30 calls), allocating through boxing in
  unoptimized generic code and keeping the gate open. Formatting uses non-generic `TryFormat` into a stack
  buffer, and a full panel is drawn once into a 1x1 target at load.
- **Font: ProggyClean** (MIT), Dear ImGui's built-in font, so the HUD needs nothing from the game's content
  pipeline. Nez embeds a prebuilt `.xnb`, and MonoGame embeds its stock effects as raw bytes; here
  `Hud/Fonts/ProggyClean.txt` holds each glyph as rows of `.` and `#`, so a diff shows the pixels.
  `tools/ImportFont.cs` re-imports it from the upstream PCF and records its SHA-256. It's parsed once at
  startup (well under a millisecond, and a unit test catches malformed data) into an atlas through the
  public `SpriteFont` constructor, with no `.xnb` format coupling.
- **Layout.** Integer scale `max(1, height / 2160)`, so 1x up to 4K: a larger window should show more of
  the game, not bigger debug text, and a pixel font scales only by whole steps. Anchored top-right like
  Unreal's `stat fps` and `stat unit`, clear of a game's own top-left debug text. Changing numbers have
  fixed-width fields, as Unreal's stat tables and RivaTuner's overlay do, and the panel width follows the
  text with a 5 s peak hold, so its edge stays still. Color marks only what needs attention.
- **In captures** (`hud`), so an agent sees what the user sees in play, and the docs' HUD screenshot comes
  from the tools, as Unity Recorder's "Capture UI" and Unreal Movie Render Queue's UI pass add the overlay
  to a recording on request. Its numbers are wall-clock, so the summary records the region it covered and
  notes that the run differs there. Experimental beyond screenshots; the standard alternative is a person's
  own screenshot of live play.

## Command line

- **One entry flag per run, then options.** `--agenttools-capture <dir>` or `--agenttools-profile <dir>`;
  both, or an option with neither, is an error naming the choices; neither runs live. Subcommands in `git`
  and `dotnet`, and Unity's `-batchmode -executeMethod`, work the same way.
- **A profile** is a capture paced to the step in real time with no frames saved, 8 s by default, with a
  note under 5 s, since the gates open a few seconds in. Measuring frames as played follows Unreal's FPS
  charts and Unity Performance Testing's `Measure.Frames`, here over a run that repeats frame for frame.
- **`--agenttools-duration 3s|150f`** requires a unit, since a bare number could be either; Unity
  Performance Testing counts frames, Godot's `--quit-after` counts frames, and `ffmpeg -t` takes a time.
- **`jitNames` is opt-in.** In 3 s profiles of the probe it raised other-thread allocations from 12 KB to
  1.45 MB and the cost of compiling frames from 0.45 to 0.58 ms: it costs most on exactly the frames it
  explains.

### Sessions

Every live session is recorded to `.agenttools/sessions/<Game>-<yyyyMMdd-HHmmss>/` under the repository
root, so a bug the user just hit can be replayed without having planned to record it, as Unreal keeps recent
logs in `Saved/Logs` and console background recording keeps the last minutes. The 10 most recent are kept;
a renamed folder is kept for good. `RecordSessions = false` turns it off.

- **Sessions find the root the way `.mcp.json` does:** the build passes the game its project folder (or
  `AgentToolsRoot`) as a runtime setting, and the game walks up from there to `.git`. Walking up from the
  binaries would lose sessions whenever the output is outside the repository.
- A session is named after the executable, since templates all call the class `Game1`, and claims its
  folder with a marker that must not exist, so two games started in the same second can't share one.

## MCP server

`src/Synthapixel.MonoGame.AgentTools.Mcp`: a net10.0 .NET tool, package type `McpServer`, on the official
C# SDK and `Microsoft.Extensions.Hosting`, the shape of `dotnet new mcpserver`. Started as
`monogame-agenttools mcp` over stdio, with the workspace as its current directory. Framework-dependent
rather than the template's self-contained default: users already have the .NET SDK, which dnx needs, and
one small package beats one per runtime.

- **The tools are the entry flags, and parameters are the flags in camelCase** (`jitNames` is
  `--agenttools-jit-names`); only the server's own parameters (`project`, `sheet`, `name`, `detail`, `sound`,
  `configuration`, `framework`, `timeoutSeconds`, `gameArgs`) have none. `ToolMappingTests` compares the
  tools' parameters with the library's options, so neither changes alone, and a rejected option comes back
  named as the parameter.
- **Unknown arguments are an error.** The SDK binds arguments by name and drops the rest, so a misspelled
  parameter would run the tool with its default and look like success. A call-tool filter checks arguments,
  and the fields of object arguments such as `sheet`, against the tool's input schema, and names the
  unknown ones and the valid ones. JSON Schema's `additionalProperties: false` and OpenAI's strict function
  calling make the same choice; it's a tool error rather than a protocol error, as MCP asks for input
  validation, so the model sees it.

### Building and running the game

- **Finding the game:** executable, non-test projects under the workspace whose XML references the
  library by package or project; with several, the agent passes `project`. Text matching rather than
  MSBuild evaluation, which costs seconds per project.
- **One build reports how to start it:** `dotnet build -t:Build -getProperty:RunCommand
  -getProperty:RunArguments -getProperty:RunWorkingDirectory ...`, the properties `dotnet run` uses, so
  custom launchers work. `-t:Build` is required: with `-getProperty` and no target, MSBuild only evaluates.
  It builds Debug unless given `configuration`, and reads the evaluated `AgentToolsEnabled`, so a build
  without the tools fails at once with the property to set, instead of running a game that ignores the
  options.
- **Several target frameworks:** the first listed runs, as Visual Studio's debug target defaults to;
  `framework` picks another. `dotnet run` refuses to guess, but an agent is better served by a default it
  can change, and the result names the framework that ran.
- **The version check.** After building, the server reads the version of the library DLL in the build
  output, the one the game will run, and refuses another minor version, saying which side to update (see
  Versions). Reading the built DLL, not a package or project property, also catches a project reference to
  an old copy of the source.
- **Process handling:** the game's stdio is redirected, since the server's own is the MCP channel; on
  timeout or cancellation the whole process tree is killed. Failures return `isError` with `error.txt`, the
  exit code's meaning and the tail of the game's output.
- **Runs are silent unless asked** (`sound`). A run nobody can see shouldn't make noise: Godot's `--headless`
  switches to its Dummy audio driver, and Puppeteer and Playwright start headless Chromium with `--mute-audio`.
  Live play is never muted.
  - **How:** the server sets `ALSOFT_DRIVERS=null,` on the game's process. `SoundEffect` and `MediaPlayer` on
    DesktopGL both play through the OpenAL Soft that MonoGame bundles on Windows, macOS and Linux, and its null driver mixes
    against the clock as a device does, so `State` and durations hold. The trailing comma leaves the platform's
    drivers available for recording, which the null one can't do; with `null` alone, `Microphone` finds nothing.
  - **Measured** on Windows 11 with the input probe's tone (amplitude 0.02): the process's audio session peaks at 0.01999 with
    sound, and with it muted there's no session at all. A tone of 1 s stopped on frame 58 or 59 either way. A
    sample game with a sound effect and a song added drew 180 identical frames muted and not. macOS and Linux follow from
    OpenAL Soft's source and haven't been run.
  - **On the process, not in the library,** since a game's constructor can open the device before it calls `Attach`, and
    native code doesn't see variables .NET sets later on macOS and Linux. So it's the server's parameter and not a game option.
  - Rejected: `SoundEffect.MasterVolume` and `MediaPlayer.Volume`, which the game reads, sets and may save to its
    settings; muting the Windows audio session, whose settings Windows keeps for the user's next run of the game, and
    which has no counterpart elsewhere. FMOD, Wwise and other libraries aren't covered, and the tool's
    description says so.
- **Output** goes to `.agenttools/captures/<name>` under the workspace, with `.agenttools/.gitignore`
  containing `*`, as pytest and Ruff do for their caches, so nothing needs adding to the repository's
  ignore file. There's no cross-tool standard folder for agent output; Playwright MCP likewise uses its own
  `.playwright-mcp/`.
- **Unnamed by default, pruned by last use.** Named captures are kept for good, and agents once named every baseline, which
  filled disks: one project held 18.8 GB. So agents are told to name only what must be kept, and unnamed captures work as
  baselines: the result gives the name to pass, and being compared with, replayed or made into a sheet counts as use. The
  marker file's write time records it, as ccache's cache hits refresh theirs. Renaming the folder keeps a capture, as it
  does a session.
  - **10 of each kind, or 4 GB, but at least 3.** An iteration adds one capture beside its baseline, so 10 is about
    nine tries back (pytest keeps 3 runs). A count alone doesn't bound the size: 11 captures of an effects game took 0.03 to 0.23 MB a
    frame, 4 to 30 MB each, but 3 s of this repository's sample, whose background is noisy, takes 230 MB. ccache likewise limits
    both files and bytes. The three always kept are the new run, the one before it and one more. The numbers are a judgment.
  - **`delete_captures`** exists because kept captures otherwise need a shell's recursive delete. It matches names against the
    folders there instead of building paths, takes only folders holding a run's files, refuses one that a run in this server is
    using, and deletes nothing if any name is refused. It can't see another server's runs.
  - **A result mentions the kept captures from 1 GB**, with the largest three, so they're noticed. Below that the line would
    cost tokens on every run for nothing. Deleting old named captures automatically was rejected: a name is a promise to keep.

### Results

- **Brief by default.** `capture` returns one plain-text line per check (`detail: "brief"`), and
  `summary.json` on request (`"full"`), the concise and detailed switch Anthropic's guidance on writing
  tools for agents recommends. Plain lines rather than JSON: JSON spends tokens on quotes, braces and
  indentation, hides units in key names and leaves verdicts to inference, while each line states its units
  and verdict ("memory stable at f53"). Brief isn't blind: every check keeps a line, so a regression is
  still in front of the agent; a clean run is about 10 lines. The brief is built from `summary.json`, and a
  test runs a real summary through it, so the two can't drift apart.
- **Paths are relative to the workspace**: two absolute paths cost about 100 tokens a call.
- **Contact sheets** come back with each capture (12 frames across the run by default), so the common case
  is one call; `contact_sheet` re-lays a saved capture over a time range and crop in under a second,
  against about 9 s to rebuild and re-run. They're built in the server from the saved PNGs. Tiles shrink by
  whole factors (box filter) or enlarge small crops up to 4x (nearest), so pixels stay crisp, and sheets
  stay within 1,568 px wide, the long edge Claude keeps without downscaling. Labels use the HUD's font, whose
  MonoGame-free half (`PixelFont.cs`) is compiled into both packages.
- **`frames` lists exact frames**, for a scripted run whose moments are known from its input. It replaces
  `from`, `to` and `count`: given together they're an error, since either reading would be a guess. A frame
  that wasn't saved is an error too, naming the nearest ones, because a substitute could pass for the moment
  asked for.
- **Framing is the game's job.** `crop` is a manual zoom for detail, not automatic: a crop loses what the
  player sees around the subject, and a subject that's too small in frame is fixed by the game's camera,
  as an editor's Frame Selected does. Cropping to the pixels that change was rejected: it has no engine
  precedent and fails with moving cameras or ambient particles.
- **PNG decoding is in-house** (8-bit RGB and RGBA, all five filters, no interlacing): the server only
  reads frames the library writes. ImageSharp's license isn't plain MIT, and SkiaSharp adds native binaries
  for every platform.

### Comparisons

- **`baseline`** names a capture to compare with (the word Playwright, Applitools and Unreal's Screenshot
  Comparison use). Each row is the same frame from both and a diff tile: Playwright's expected, actual and
  diff layout, and the baseline comparison of Unreal's Screenshot Comparison tool and Unity's Graphics Test
  Framework. One image, because a model compares tiles side by side far more reliably than two images held
  in context. Frames pair by number, so both captures must share fps (checked) and size.
- **Every saved frame is compared**, as FFmpeg's FATE tests check every frame's checksum: rows picked evenly
  miss a change that lasts a frame or two. The first line of the result says how many frames differ and which. Frames
  saved in only one capture are counted there too, so a run that ended early can't pass as identical.
  Byte-identical files aren't decoded, and the rest are decoded in parallel on half the processors: 240
  frames at 1280x720 take about 0.2 s when identical and under 4 s when all differ, on 8 logical processors.
- **The rows are the frames with the most pixels changed**, in time order, and `count` is the most to show.
  This is a judgment: a change that builds up gives neighboring rows near its peak, and the ranges in the text
  show its extent. `frames` picks the rows by hand, and the verdict still covers every frame. Evenly spaced
  rows, or one per range, would show more of a long change but can leave out the largest.
- **No image when nothing changed**, as Playwright attaches its images only when a comparison fails: an image of
  identical frames costs tokens and says nothing more. `diff: false` asks to judge A and B by eye, so it
  always returns one (also a judgment).
- **Any changed pixel counts**, as ImageMagick's `compare` with no fuzz. pixelmatch's 0.1 threshold, which
  Playwright uses, missed a shock ring going from 150 to 255 alpha over a pale ground: it absorbs
  cross-machine anti-aliasing noise, and captures have none, since the same build and arguments draw
  identical frames. Brightness follows pixelmatch's YIQ difference, and a downscaled block shows its
  largest change, so one changed pixel survives.
- **What a game draws from wall-clock time** (a memory readout in its own HUD) differs every frame; `crop`
  excludes it. The tools' HUD is left out automatically: the union of both captures' HUD regions isn't
  compared or counted and shows dark blue in the diff tile, as Playwright's `mask` and Percy's and
  Chromatic's ignore regions do.
- **A pair, `15:75`, compares two different frames**: of one run (is the picture after a reset the one at the
  start, has it stopped moving), or with a baseline, its frame 15 and this capture's 75, for an event that
  moved. It's an entry in `frames` rather than an option of its own, so several pairs fit in one call and the rows,
  crop and HUD work as in any comparison. Numbers and pairs don't mix without a baseline, since numbers ask for a
  sheet and pairs for a comparison. With one, the first line still covers every frame by number and each
  pair's result is on its row: a second verdict beside it could be mistaken for the first.
- **Frames asked for by number are always shown**, even if identical: the picture confirms they hold the moment
  meant, since two frames of the wrong moment can match too (a judgment).
- **Numbers aren't diffed:** the agent reads both summaries and decides which fields matter for the change.
  A run's own baseline is never pruned, and a capture can't replace the baseline it's compared with.
- **`diff`** is on by default in sheets, where the agent reads it, and off in GIFs, for people, who judge
  motion best from A and B side by side. That default is a judgment, not precedent, made by comparing GIFs:
  for a large change the red covers what A and B already show, and for a small one it shows where the
  change is. So the tools tell agents to turn it on when a sheet reports a small fraction changed.

### GIFs

Agents judge motion from contact sheets; people want to watch it, so `gif` writes an animated GIF from saved
frames and returns its path.

- GIF, not APNG, WebP or MP4: it's the one format that plays on a double-click in Windows and in chat apps,
  with no ffmpeg to install. 256 colors are the cost.
- One global palette by median cut over every frame (ffmpeg's palettegen), split where squared error is
  largest so small bright areas keep their colors. 8x8 Bayer dithering at paletteuse's default strength:
  fixed from frame to frame, where error diffusion shimmers in animation.
- Each frame stores the changed rectangle with unchanged pixels transparent (ffmpeg's
  `diff_mode=rectangle`, gifsicle's optimization); unchanged frames extend the previous delay. 3 s at
  640x360 and 30 fps is about 340 KB.
- Delays are rounded against the running total so playback keeps game time (30 fps plays 3, 4, 3 cs), at
  most 50 fps, since browsers play delays under 2 cs at 10.
- LZW follows giflib's encoder. Tests decode with a decoder written from the spec, and Windows' own decoder
  reads the output with the expected frames and delays.

## Versions

- **The minor version marks the command line.** The server passes the game `--agenttools-` options, so a
  server and a library must agree on them. The two packages ship together at one version, and the minor
  (the major from 1.0 on) is what they must share, by SemVer's rule that a 0.x minor bump is breaking. A
  change to the options bumps the minor in the PR that makes it, not at release, so builds from source on
  either side differ too; unreleased minors are skipped, which SemVer allows. Changesets and
  Nerdbank.GitVersioning likewise record a bump with the change.
- **CI enforces it.** On each PR, `tools/CommandLineContract.cs` loads the library built at the base and
  at the PR, compares their entry flags and options, and fails if they differ without a minor bump, naming
  the version to set, as cargo-semver-checks compares a crate with its previous release. It compares names,
  not meanings, so an option that keeps its name but changes what it accepts needs a bump by hand.
- **A tag publishes.** Pushing `vX.Y.Z` on `main` packs both packages at that version, failing if it isn't
  `VersionPrefix`, and pushes them to nuget.org through trusted publishing: the job trades GitHub's OIDC
  token for an API key that lasts an hour, so the repository stores no key. NuGet recommends it over
  long-lived keys, as PyPI and npm do.
- **Versions come from the build.** A tag packs with an empty `VersionSuffix`, so the assemblies'
  informational version (in `summary.json`, and the version the `setup` guide gives for the package
  reference) is the release. Packing stamps the same version into the MCP package's `.mcp/server.json`,
  the path nuget.org reads it from. CI fails the pack if an assembly or `server.json` doesn't carry the
  package's version.
- `server.json`'s registry name, `io.github.Synthapixel/monogame-agenttools`, follows the MCP Registry's
  GitHub namespace. Only a registry listing uses it; `.mcp.json` runs the NuGet package through `dotnet dnx`.

## Not implemented

- Per-pass render scopes (`BeginScope`/`EndScope` recording `Metrics` and CPU-time deltas, as Unity's
  profiler markers and Unreal's `SCOPE_CYCLE_COUNTER` do). `GraphicsDevice.Metrics` has `+` and `-`
  operators and a public setter, so a scope is a snapshot delta.
- A session mode: a game started paused and driven step by step over a pipe, rather than a whole capture
  per call.
- Platforms other than DesktopGL. WindowsDX reads input from Windows messages, and readback there is
  unverified.
- Input in live play (bots, assisted play); replay is capture-only. Touch, relative mouse mode and key
  repeat.
- Input on contact-sheet labels: held input plus presses since the previous tile, as fighting-game input
  histories show, and the mouse position, since the OS cursor isn't in the frame.
- A configurable HUD key, if a game already binds backtick.
- Pass/fail in CI: `dotnet test` helpers comparing captures with references within a tolerance, as
  Playwright's `toHaveScreenshot` and Unity's Graphics Test Framework do.
- Whether the VS Code extension reads `.mcp.json` from the repository root when the workspace is a
  subfolder is unconfirmed.

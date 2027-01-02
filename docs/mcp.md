# MCP server

`Synthapixel.MonoGame.AgentTools.Mcp` lets an agent build and capture your game and look at the results, as
tool calls. It runs over stdio from the NuGet package through `dotnet dnx`, so there's nothing to install
beyond the .NET 10 SDK.

## Setup

### Automatic

Building a game that references `Synthapixel.MonoGame.AgentTools` (with the tools enabled, so Debug by
default) adds the server to `.mcp.json` at the root of your repository, the folder with `.git`:

```json
{
  "mcpServers": {
    "monogame-agenttools": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["dnx", "Synthapixel.MonoGame.AgentTools.Mcp@0.2.4", "--yes", "mcp"]
    }
  }
}
```

- It also writes `.vscode/mcp.json` and `.cursor/mcp.json` when those folders exist.
- It merges into what's there: other servers, comments and formatting are kept.
- It updates the version when the package version changes. An entry you've edited is left alone.
- The entry is the same for everyone (no machine paths), so commit it.
- It's skipped in CI builds and when the tools are disabled.

| Property | |
|---|---|
| `<AgentToolsInstallMcp>false</AgentToolsInstallMcp>` | Don't touch any MCP configuration |
| `<AgentToolsRoot>path</AgentToolsRoot>` | Use this folder instead of the repository root |

### Other clients

Any MCP client can run the same command. For a client that takes a JSON configuration:

```json
{ "command": "dotnet", "args": ["dnx", "Synthapixel.MonoGame.AgentTools.Mcp@0.2.4", "--yes", "mcp"] }
```

The server works on the game projects under its current directory, so start it from your repository
root. `--yes` skips `dnx`'s first-run download prompt, which would otherwise hang a server that talks
over stdio. The command is `dotnet dnx` rather than `dnx` because on Windows `dnx` is a `.cmd` script,
which clients that start servers without a shell can't run.

## Tools

| Tool | What it does |
|---|---|
| [`list_games`](#list_games) | Game projects in the workspace that reference the package |
| [`capture`](#capture) | Builds the game, captures it, returns a reading of the run and a contact sheet |
| [`profile`](#profile) | Builds the game and runs it paced in real time for performance numbers |
| [`contact_sheet`](#contact_sheet) | Another sheet from an existing capture: a closer time range, a crop, or a comparison |
| [`gif`](#gif) | An animated GIF of a capture for a person to watch |
| [`delete_captures`](#delete_captures) | Deletes named captures that are no longer needed |
| [`guide`](#guide) | Setup, options and how to read the measurements, in depth |

Captures and profiles are written to `.agenttools/captures/<name>` in the workspace, a folder that
ignores itself in git. The agent leaves most unnamed: they're called `<game>-<time>`, and the 10 most recently used
of each kind are kept, or fewer when they take over 4 GB (always the last 3). Comparing with a capture or making a sheet
from it counts as using it, so a baseline stays for as long as it's compared with. A named one is kept until it's
deleted, as is an unnamed one whose folder you rename. Once the kept ones hold 1 GB, each run's result says so.
Live play records sessions beside them, in `.agenttools/sessions`
([Live play](live.md#sessions)).

### list_games

Lists the executable projects under the workspace that reference `Synthapixel.MonoGame.AgentTools`. `capture`
and `profile` need a `project` only when there's more than one.

```text
MyGame\MyGame.csproj
Tools\LevelViewer\LevelViewer.csproj
```

### capture

Builds the game and runs its real `Update` and `Draw` at a fixed step with a hidden window, then exits.
Each option that reaches the game is its [command-line flag](capture.md#options) in camelCase, and a
rejected option comes back naming the parameter.

| Option | Default | |
|---|---|---|
| `project` | the only game | A `.csproj` or its folder, when the workspace has several games |
| `duration` | `1s` | `"3s"` (game seconds) or `"150f"` (frames); with input, to 1 s after its last event |
| `fps` | the game's step | Fixed steps per second, overriding the game's `TargetElapsedTime` |
| `input` | | Input to play: the script itself, an `.input` file, or a capture's or session's name ([Input and replay](input.md)) |
| `timing` | `fixed` | `fixed`, `real`, a `.timing` file, or a capture's or session's name to replay its frame times |
| `size` | `1280x720` | Backbuffer size, the same on every machine; `native` for the game's own |
| `save` | `all` | Frames to write as PNG: `all`, `none`, `every:N` or a list such as `1,30,60` |
| `jitNames` | off | Name the methods JIT-compiled during each hitch; allocates on another thread and slows those frames |
| `hud` | off | Draw the HUD into the frames, as you see it in play. Its numbers are wall-clock measurements, so its area differs between runs; comparisons leave it out |
| `sound` | off | Play the game's sound on your speakers; otherwise the run is [silent](capture.md#sound) |
| `gameArgs` | | Your game's own command-line flags, such as a scene or camera |
| `sheet` | 12 frames | The contact sheet: `from`, `to`, `count`, `frames`, `columns`, `crop`, `baseline`, `diff` |
| `name` | `<game>-<time>` | Output folder; only for a capture to keep for good |
| `detail` | `brief` | `brief`: one line per check. `full`: `summary.json` itself |
| `configuration` | `Debug` | Build configuration; others need `AgentToolsEnabled` |
| `framework` | the first listed | For a game with several `TargetFrameworks`, which one to build and run |
| `timeoutSeconds` | 300 | Kill the game after this long |

The brief result is one plain-text line per check, about 1 KB, with each verdict stated. There's an
example in the [README](../README.md#capture). Model clients keep images up to 1568 px on the long edge,
so sheets stay within that.

Examples:

```
capture({ "duration": "2s" })
capture({ "duration": "2s", "sheet": { "from": 0.4, "to": 0.9, "count": 12, "crop": "400,150,480,360" } })
capture({ "duration": "2s", "gameArgs": ["--level", "3"] })
capture({ "duration": "2s", "gameArgs": ["--level", "3"], "sheet": { "baseline": "MyGame-20261121-101500" } })
capture({ "input": "f30 Space down\nf45 Space up" })
capture({ "input": "MyGame-20261121-093000" })
capture({ "timing": "real", "duration": "10s" })
capture({ "duration": "2s", "name": "release-1.0" })
capture({ "duration": "2s", "hud": true, "save": "60" })
```

### profile

Runs the game paced to its step in real time, as your frames are when you play, with a hidden window and
no frames saved: the run for performance numbers ([Performance](performance.md)). It takes the same
options as `capture` except `save` and `sheet`, and runs `8s` by default; under 5 s the warm-up gates may
not open, and the notes say so. It returns the brief and the game's own 12-frame `sheet.png`, to confirm
what ran.

```
profile({ })
profile({ "duration": "30s", "gameArgs": ["--level", "3"] })
profile({ "input": "MyGame-20261121-093000" })
```

### contact_sheet

Makes another sheet from a capture's saved frames without running the game again: zoom into a moment or
an effect after looking at the first sheet. Tiles are labeled with frame number and game time; small crops
are enlarged by a whole factor so pixels stay crisp.

Evenly spaced frames can miss the ones that matter in a scripted run, just before and after an input.
`frames` shows exactly the ones listed, in that order. A frame that wasn't
saved is an error that names the nearest saved ones. `capture` takes it in `sheet`, and fails before running
the game if `save` leaves out a listed frame or the baseline didn't save it. If the sheet can't be
made once the game has run, say because the run ended before a listed frame, `capture` says why and still
returns the run's other results.

| Option | Default | |
|---|---|---|
| `capture` | | The capture's name, or a folder |
| `from`, `to` | the whole capture | Time range in game seconds |
| `count` | 12 (6 when comparing) | Frames, picked evenly with both ends included, at most 48. When comparing, the most rows to show, at most 12 |
| `frames` | | Exact frames, such as `5,45,60,100`, or pairs to compare, such as `15:75`, instead of `from`, `to` and `count`; at most 48 (12 when comparing) |
| `columns` | 4 | Frames per row |
| `crop` | | `x,y,width,height` in frame pixels |
| `baseline` | | A capture to compare every saved frame with |
| `diff` | on | When comparing, show the changed pixels beside A and B; off shows just A and B, larger, to judge by eye |

With `baseline`, every frame saved in both captures is compared, within `from`, `to` and `crop`, so a change
that lasts one frame is found. The result's first line is the verdict (in `capture`'s result too):

```
212 frames compared, 3 differ: f63-f65 (worst f64, 2.10%)
212 frames compared, all identical
200 of 212 frames compared, those 200 identical; not compared: 12 saved only in A (f201-f212)
```

Neighboring saved frames are joined into ranges, and after 8 ranges the line says how many more there are. The
worst frame is the one with the most pixels changed. When every frame is identical the result is only text.
With `diff` off it always has an image, of evenly spaced frames if nothing changed. With `frames`, the rows are
the listed frames, identical or not, and the first line still covers every saved frame.

Otherwise the image shows the frames that differ most, in time order. Each row is one moment: the baseline (A),
this capture (B), and the pixels that changed, in red, brighter for larger changes, with the percentage
changed. Any changed pixel counts, since the same build and arguments draw the same frames. A HUD drawn with `hud` in either capture is left out and
shows in blue, since its numbers differ from run to run.

A pair in `frames` compares two different frames. Without a baseline both come from this capture, to check
that a reset gives the picture it started with (`15:75`), or that something has stopped moving (`50:55`). Each pair
is a row like the ones above, shown even if identical, and the first line says which differ:

```
2 pairs compared, 1 differs: f50:f55 (0.03%)
```

Numbers and pairs can't be mixed there. With `baseline`, they can: `15:75` is the baseline's frame 15 beside
this capture's 75, for an event that moved, and a number is the same frame from both. The first line still
compares every frame by number, and each pair's result is listed with the rows.

```
contact_sheet({ "capture": "slam-heavy", "frames": "5,45,60,100" })
contact_sheet({ "capture": "slam-heavy", "frames": "15:75,50:55" })
contact_sheet({ "capture": "slam-heavy", "baseline": "slam-floaty", "frames": "54,75,96", "crop": "240,40,800,600" })
```

![Three rows comparing a floaty and a heavy earth slam, with the changed pixels on the rocks](images/earth-slam-comparison.png)

*A floaty Earth Slam (A) against the shipped one (B). Only the rocks changed.*

### gif

Makes an animated GIF from a capture's saved frames and returns its path. The agent can't watch it, so
the tool is for showing you motion, such as an A/B choice. The GIF plays on a double-click in Windows, in
browsers and in chat apps.

| Option | Default | |
|---|---|---|
| `capture` | | The capture's name, or a folder |
| `from`, `to` | the whole capture | Time range in game seconds |
| `fps` | 30 | Frames of game time per second, at most 50 (browsers slow down shorter GIF delays) |
| `speed` | 1 | Playback speed; 0.25 is quarter-speed slow motion |
| `width` | 640 | Width of each frame |
| `crop` | | `x,y,width,height` in frame pixels |
| `baseline` | | A capture to play beside this one, A on the left |
| `diff` | off | With `baseline`, a third panel of the changed pixels, as `contact_sheet` shows them |

Playback keeps game time: at 30 fps the frame delays run 3, 4, 3 hundredths of a second. A GIF has 256
colors, so smooth gradients are dithered and look slightly grainy; judge fine color from the PNG frames.
GIFs are saved in the capture's `gifs/` folder.

```
gif({ "capture": "after", "from": 0.2, "to": 1.5, "speed": 0.5 })
gif({ "capture": "after", "baseline": "before", "crop": "370,110,540,500", "width": 300 })
gif({ "capture": "after", "baseline": "before", "diff": true, "width": 300 })
```

`diff` is off by default because people judge motion best from A and B alone. When a change is small
(the comparison sheet reports a small fraction of pixels changed, but not none), it's easy to miss in
motion, and the third panel shows where A and B differ, brighter red for larger changes:

```
gif({ "capture": "slam-edge-hard", "baseline": "slam-edge-soft", "diff": true, "from": 0, "to": 2, "fps": 20, "crop": "390,190,500,375", "width": 300 })
```

![Two earth slams side by side, the crack soft-edged in A and crisp in B, with a third panel marking the change in red](images/earth-slam-diff.gif)

*After "make the crack's edges harder", only the crack decal changes, about 1 to 6% of the pixels.*

### delete_captures

Deletes captures and profiles by `names`, for good, and says how much space that freed. It takes the names of
folders in `.agenttools/captures` that hold a run's files, never a path or a pattern, so it can't reach sessions
or anything else. If one of the names isn't a capture, or a run in progress is using it (as its baseline,
say), it deletes nothing and says why.

```
delete_captures({ "names": ["slam-floaty", "slam-heavy"] })
```

### guide

Explains Synthapixel.MonoGame.AgentTools in depth for the agent, by topic: `setup`, `capture`,
`contact-sheets` and `performance`. Called without a topic, it lists them. The server's always-loaded
instructions stay a few lines long; the guide holds the rest, so agents read it only when they need it.

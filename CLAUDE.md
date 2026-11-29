# Synthapixel.MonoGame.AgentTools

Tools that let a coding agent run, capture, measure and drive a MonoGame game. They observe the game; they don't change it.

- **Never fix the game.** The tools never patch, work around or correct a game's behaviour, and they're compiled out of Release builds (`[Conditional("AGENTTOOLS")]`), so a fix made here would vanish in the shipped game. A MonoGame bug a game must work around belongs in that game and its docs; the tools may report it.
- **Match MonoGame and established tools.** Where the tools stand in for part of the game loop, do what MonoGame does (for example, an `Exit()` ends a capture as `Game.Tick` would). Follow the conventions of established tools (Unity Recorder, Unreal, Godot's `--write-movie`, PIX, Playwright MCP) and record each decision, its precedent and the alternatives rejected in `docs/design.md`. A decision with no precedent is labelled as a judgment there.
- **Don't disturb what's measured.** No allocations in per-frame paths of the capture loop, since the capture reports the game's allocations. Work the tools must do per frame (frame readback, saving) is counted separately, as it is now.
- **Standalone docs.** Docs, comments and tests don't name the projects the tools were developed against, unless that project is a sample in this repo. Write as for a polished standalone project.
- **Before a PR:** `dotnet format --verify-no-changes` and `dotnet test` pass. The probe tests (`tests/InputProbe`) run a real game window, so they need a Windows desktop.
- **Command-line contract.** CI's `tools/CommandLineContract.cs` fails when the options the MCP server passes the game change without a minor version bump, since the server refuses a game whose library is on another minor. Bump `VersionPrefix` in `Directory.Build.props` when it fails.
- **Releases.** A PR bumps `VersionPrefix` and the versions in `README.md`, `docs/mcp.md` and `docs/package-readme.md`; after it merges, the tag `vX.Y.Z` on main publishes both packages to nuget.org. Local builds are `X.Y.Z-dev`; only a tag clears the suffix.

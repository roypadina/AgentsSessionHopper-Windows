# For coding agents

AgentsSessionHopper for Windows is the C# and WPF twin of the Mac menu-bar app.
See [CONTRIBUTING.md](CONTRIBUTING.md) for setup and layout, [PORTING.md](PORTING.md)
for engine rules and [FILES.md](FILES.md) for files shared by its processes.

On Windows 11 x64 with the .NET 10 SDK and submodules checked out, run:

```powershell
dotnet build
tests/Core/bin/Debug/net10.0/SessionHopper.Core.Tests.exe
tests/App/bin/Debug/net10.0/SessionHopper.App.Tests.exe
dotnet publish src/Cli -p:PublishProfile=win -o tests/Windows/bin/Debug/net10.0/engine
dotnet publish src/Cli -p:PublishProfile=win -p:Version=99.0.0 -p:PublishTrimmed=false -o tests/Windows/bin/Debug/net10.0/engine-next
tests/Windows/bin/Debug/net10.0/SessionHopper.Windows.Tests.exe
```

On a Mac, [Scripts/parity.sh](Scripts/parity.sh) runs the Mac integration tests
against the C# program with a fake `claude`.

Never test against real Claude Code profiles. Use temporary test folders. Every
real `claude` a test starts must have `DISABLE_UPDATES=1` and its own config folder.
The Agents workflow runs the published command from Windows PowerShell,
PowerShell 7, Command Prompt and Git Bash, then checks the Claude plugin in two
test profiles. It refuses to run outside Windows, outside CI and without its own
made-up home. On a test PC with Node.js and Git for Windows, never on your own, run
`pwsh -NoProfile -File tests/Agents/agents.ps1 -OutsideCi`. Never run a copy or a
part of it elsewhere: by name it finds the real app. `tests/Agents/refusal.ps1`
checks the refusal and is safe on every system.

Keep the app generic. Use settings for personal setups and keep personal paths,
account names and project folders out of code, defaults and docs. Features must
work without any particular terminal, editor or companion app.

This is a public repo. Keep credentials, private data and personal paths out of the
repo, including tests and vectors. Use made-up data.

A change to what the app decides, stores or says is done when both repos have it. The Mac repo is the source of the shared files (`shared.txt`): change them there, never inside the submodule. Order: 1. Mac commit. 2. Here: move the pin (`external/AgentsSessionHopper`), change the C# code, run the tests, push. A fix that starts here: push it, bring it to the Mac repo, then set `twin-seen` there. Every Mac change gets a line in [MAC-CHANGES.md](MAC-CHANGES.md) before the pin passes it: `to do`, `done` or `not for Windows`. The maintainer decides; ask, never answer for them. A change here that the Mac does not need: move `twin-seen` there and say why in the commit.

The `Twin` workflow is red when shared files have moved on or the pin has passed a change without an answer. Its run summary lists
the Mac changes that have no answer, and it opens one issue labelled `twin` when a change has waited for a day. When Windows cannot follow at once,
note the gap in [Differences from the Mac app](README.md#differences-from-the-mac-app).

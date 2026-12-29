# Contributing to AgentsSessionHopper for Windows

Bug reports, feature ideas, docs and code are welcome.

## Ground rules

- Submit changes to `main` by pull request for the maintainer to review.
- Be respectful. See the [Code of Conduct](CODE_OF_CONDUCT.md).
- Keep changes focused. One logical change per PR, with the smallest diff that solves it.
- Leave Claude Code's own login, binary and traffic alone. Use its status line and
  hooks for session usage. Keep the app's own update, feedback and usage data
  requests in the shared kit.
- This repo is public. Keep credentials, account details and personal paths out of
  code, fixtures, screenshots and issues.

## Getting started

Use Windows 11 x64 and the .NET 10 SDK. From PowerShell:

```powershell
git clone --recurse-submodules https://github.com/roypadina/AgentsSessionHopper-Windows.git
cd AgentsSessionHopper-Windows
dotnet build
tests/Core/bin/Debug/net10.0/SessionHopper.Core.Tests.exe
tests/App/bin/Debug/net10.0/SessionHopper.App.Tests.exe
dotnet publish src/Cli -p:PublishProfile=win -o tests/Windows/bin/Debug/net10.0/engine
dotnet publish src/Cli -p:PublishProfile=win -p:Version=99.0.0 -p:PublishTrimmed=false -o tests/Windows/bin/Debug/net10.0/engine-next
tests/Windows/bin/Debug/net10.0/SessionHopper.Windows.Tests.exe
```

The Windows suite uses both published builds to test updates during a session.
Tests that require Claude Code are skipped when its executable is unavailable.
Never test against real Claude Code profiles. For manual tries, set
`SESSIONHOPPER_STATE_DIR` and `SESSIONHOPPER_HOME` to temporary directories and
`SESSIONHOPPER_CLAUDE_BIN` to a fake Claude Code executable.

Build the setup from PowerShell:

```powershell
./publish.ps1 -Out artifacts/program
./external/PadinaDesignSystem/windows/Setup/build-setup.ps1 -Script ./setup.iss -Source artifacts/program -Out artifacts/setup
```

The output is `artifacts/setup/AgentsSessionHopper-Setup.exe`. See the
[install instructions](README.md#install-update-and-remove). The **Windows app**
workflow runs the shared update test and a separate setup test with the wrapper on.
Its logs are in the `windows-wrapper-logs` artifact. **Test build** accepts a test
version and optional feed, public key and reporting endpoint. CI also uploads
`windows-pictures`.
On a Mac, [Scripts/parity.sh](Scripts/parity.sh) runs the Mac integration tests
against the C# command.

## Layout

- `src/Core` contains profiles, limits, move rules, hooks and the supervisor.
- `src/Cli` builds the `sessionhopper` command.
- `src/AppModel` holds the tray app logic. `src/App` is the WPF app.
- `tests/Core` and `tests/App` cover engine and app logic. `tests/Windows` tests
  Windows integration and whole sessions in a pseudo console.
- `external/AgentsSessionHopper` supplies shared test files from the Mac repo.
- `setup.iss` uses the Windows setup from `external/PadinaDesignSystem`.

## Workflow

1. Fork and branch with `git checkout -b feat/my-thing`.
2. Make your change, run the tests and try it in the packaged Windows app where applicable.
3. Match the surrounding style. See [AGENTS.md](AGENTS.md) for changes that affect both apps.
4. Update the README and the changelog's `[Unreleased]` section for user-visible changes.
5. Open a pull request against `main`. CI must pass and the maintainer must approve.

## Commit messages

Use [Conventional Commits](https://www.conventionalcommits.org), such as
`feat: ...`, `fix: ...` or `docs: ...`.

## Feature requests and bugs

- **Feature requests.** Search the [open requests](https://github.com/roypadina/AgentsSessionHopper-Windows/issues?q=is%3Aissue+is%3Aopen+label%3Aenhancement)
  and add a reaction if yours is already there. Otherwise, say what you're trying
  to do in the [feature request form](https://github.com/roypadina/AgentsSessionHopper-Windows/issues/new?template=feature_request.yml).
- **Bugs.** Use the [bug report form](https://github.com/roypadina/AgentsSessionHopper-Windows/issues/new?template=bug_report.yml).
- **Ko-fi supporters.** You can add your Ko-fi name to put your request at the
  front of the queue. Timing and scope still depend on the change.
- **Bigger changes.** Open an issue before the PR so we can agree on the approach.
  Small, focused PRs can come straight in.
- Replies are best effort.

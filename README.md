# AgentsSessionHopper for Windows

AgentsSessionHopper is a Windows tray app and command that let you continue a Claude Code conversation on another of your accounts.

No download yet. The first release is being prepared. Until then, build it yourself.
The program is unsigned and has been tested on Windows 11 x64.

[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![CI](https://github.com/roypadina/AgentsSessionHopper-Windows/actions/workflows/ci.yml/badge.svg)](https://github.com/roypadina/AgentsSessionHopper-Windows/actions/workflows/ci.yml)

## What it does

- Keep several of your own Claude accounts, each in its own Claude Code profile.
- See each profile's usage and reset times, as reported by Claude Code.
- Move a running conversation to another profile when your turn ends. A move
  restarts Claude Code and resumes the same conversation from shared history.
- Use the tray panel to see profiles and running sessions, act on move requests,
  or open Settings. By default, the app asks before moving a session.
- Use the optional shim to supervise interactive `claude` commands in new
  terminals. Commands such as `claude --version` still go to Claude Code.
- Use Claude Code hooks to track turn boundaries and limit stops. You can also
  install hooks and a status line to report usage from sessions started directly.

Use AgentsSessionHopper only with accounts you own. Each account keeps its own
limits.

## Set up

1. Install Claude Code. After installing AgentsSessionHopper, open it from the
   Start menu and choose **Setup**.
2. Import profiles it finds or choose **Add Profile…**. Sign each profile in
   through Claude Code.
3. Close running sessions on the profiles you want to share. In **Share history
   between profiles**, preview the changes and share with the first profile so
   conversations can resume on another account. Existing folders are backed up.
4. If you want `claude` in new terminals to use the shim, review the changes
   under **Make claude use AgentsSessionHopper** and click **Turn on**. Use
   **Turn off** to undo that setup. Start a fresh session to make it movable.
5. Select **Run the checks** to check your setup. For an IDE that asks for the
   Claude binary path, **Make the file** creates a shim you can point it at.
   In the VS Code side panel, set **Claude Process Wrapper** to the full path
   of `sessionhopper.exe`.

## The `sessionhopper` command

With terminal setup on, open a new terminal and run `sessionhopper` by name.
Otherwise, copy its full path from **Settings → Command line**. In PowerShell
put `&` before the quoted path.

- `sessionhopper` starts a session on the first profile with room.
- `sessionhopper -P work` starts with the profile named `work` if it has room.
- `sessionhopper --resume` lets you pick a conversation to resume.
- `sessionhopper status` shows profiles, usage and live sessions.
- `sessionhopper switch work --session <id>` requests a move at turn end.
- `sessionhopper doctor` checks the setup. `sessionhopper --help` lists the commands.

## Build and install

On macOS, Linux or Windows with Git Bash, use the .NET 10 SDK and run:

```bash
git clone --recurse-submodules https://github.com/roypadina/AgentsSessionHopper-Windows.git
cd AgentsSessionHopper-Windows
bash Scripts/build.sh artifacts/package
```

The script prints the path to the self-contained `AgentsSessionHopper-win-x64.zip`.
Extract it on Windows. In PowerShell, from the extracted `AgentsSessionHopper`
folder, run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

The installer adds a Start menu entry for your Windows account. See the
[install guide](install/README.md) for updates and removal and
[Contributing](CONTRIBUTING.md) for build and test commands.

## Differences from the Mac app

Windows has a Welcome window and Ko-fi links. The full Guide, What's New,
automatic support card, feedback form, usage-data reporting and in-app updates
are unavailable. Shared MCP logins (`mcp share`) are also unavailable.
After an update, open sessions continue with the program version they started with.

## Privacy

- **What it reads.** AgentsSessionHopper reads Claude Code profile settings,
  the account email from `.claude.json` when present, session transcripts for
  session details, and usage data from the status line and hooks. It checks sign-in
  through `claude auth status`. It never opens `.credentials.json`.
- **Servers.** Claude Code handles sign-in and sessions, including short usage
  refreshes and optional warm-up. With API-key spend enabled, the app sends the
  OpenRouter profile key to `openrouter.ai` or the Anthropic Admin key to
  `api.anthropic.com` for the configured providers. With
  ntfy enabled, it sends alert text, a short PC name and a log path to the
  configured server and topic, with an optional fallback.
- **Local files.** `%LOCALAPPDATA%\AgentsSessionHopper` holds settings, usage
  snapshots, session records and event and alert logs. Claude Code keeps
  conversation history in the profiles' `projects` folder, which Setup can
  link between profiles.
- **Secrets.** API keys, setup-tokens and optional ntfy secrets you give the app
  go in private files under `secrets` in the data folder. Windows Data
  Protection API (DPAPI) encrypts them for your Windows account.
- **Usage data and updates.** The app sends no data about how you use it and
  makes no update checks.

## Source and history

The [Mac repo](https://github.com/roypadina/AgentsSessionHopper) is pinned as
`external/AgentsSessionHopper`. It supplies the shared vectors, the source text
for the words test and the Swift integration tests that
[Scripts/parity.sh](Scripts/parity.sh) runs against the C# program on a Mac.
The history came from the Mac repo's `windows/` folder. The last Mac commit
that still held that folder is [`5d25150`](https://github.com/roypadina/AgentsSessionHopper/tree/5d251507b32e35adcc89774d25eac615cf8d0e5c/windows).

AgentsSessionHopper is independent and has no affiliation with or endorsement
from Anthropic. Claude and Claude Code are trademarks of Anthropic, PBC.

## Support

[Support the project on Ko-fi](https://ko-fi.com/roypadina).

## License

[MIT](LICENSE).

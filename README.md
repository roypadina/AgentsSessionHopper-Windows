# AgentsSessionHopper for Windows

AgentsSessionHopper is a Windows tray app and command that let you continue a Claude Code conversation on another of your accounts.

The first release is being prepared. AgentsSessionHopper requires Windows 11 on a 64-bit Intel or AMD PC.

[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![CI](https://github.com/roypadina/AgentsSessionHopper-Windows/actions/workflows/ci.yml/badge.svg)](https://github.com/roypadina/AgentsSessionHopper-Windows/actions/workflows/ci.yml)

## What it does

- Keep several of your own Claude accounts, each in its own Claude Code profile.
- See each profile's usage and reset times, as reported by Claude Code.
- Move a running conversation to another profile when your turn ends. A move
  restarts Claude Code and resumes the same conversation from shared history.
- Use the tray panel to see profiles and running sessions, act on move requests,
  or open Settings. By default, the app asks before moving a session.
  The VS Code side panel moves by itself at a limit.
- Use the optional shim to supervise interactive `claude` commands in new
  terminals. Commands such as `claude --version` still go to Claude Code.
- Use Claude Code hooks to track turn boundaries and limit stops. You can also
  install hooks and a status line to report usage from sessions started directly.
- Move your Claude profile list between Windows and Mac using **Export…** and
  **Import from File…** in **Settings → Profiles**. The file leaves out sign-ins,
  API keys and history. Review additions first. Taking over settings and allowing
  paid extra usage are optional. **Undo Import…** restores the previous list and
  settings when they still match the import and no added profile has a running session.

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

Open AgentsSessionHopper once, then open a new terminal and run `sessionhopper`
by name. The tray app adds its command folder to the end of your Windows user
PATH independently of the optional Claude wrapper. You can remove that entry
from PATH if you prefer. If the command is missing or the terminal finds another
copy, copy the full path from **Settings → Command line**. In PowerShell put
`&` before the quoted path.

- `sessionhopper` starts a session on the first profile with room.
- `sessionhopper -P work` starts with the profile named `work` if it has room.
- `sessionhopper --resume` lets you pick a conversation to resume.
- `sessionhopper status` shows profiles, usage and live sessions.
- `sessionhopper switch work --session <id>` requests a move at turn end.
- `sessionhopper doctor` checks the setup. `sessionhopper --help` lists the commands.
- `sessionhopper profiles export "AgentsSessionHopper profiles.json"` saves a portable list.
  Export to `-` for the JSON on stdout. Use `--force` to replace a file.
- `sessionhopper profiles import "AgentsSessionHopper profiles.json" --dry-run` previews the list
  and says when it asks for paid extra usage (add `--json` for scripts). Use `--yes` to confirm in scripts, `--settings` to take over settings, and
  `--allow-paid` to allow the imported permission for paid extra usage.
  `sessionhopper profiles import --undo` restores the previous settings and leaves folders and sign-ins on disk.

## Install, update and remove

When the first release is ready, download **AgentsSessionHopper-Setup.exe** from
the [Releases page](https://github.com/roypadina/AgentsSessionHopper-Windows/releases).
Run it and open **AgentsSessionHopper** from Start. Setup installs for your Windows
account and leaves the optional terminal wrapper off. On a first install with
usage reporting available, clear the anonymous usage data checkbox to opt out.
Setup saves that choice locally for the tray app.

The setup is unsigned. Windows SmartScreen may say **Windows protected your PC**.
If you trust the download, choose **More info → Run anyway** when that option is
available. Smart App Control can block unsigned apps without a **Run anyway**
option.

Release builds check for updates daily by default. Change automatic checks or
enable automatic downloads and installation in **Settings → General → Software
Update**. In About, **Check for Updates…** checks on demand. You can also run a
newer setup over the existing installation. The tray app
closes and starts again. Open Claude Code sessions continue with the version that
started them, and new sessions use the updated command. If the new tray app exits
with an error during setup's startup check, setup restores the previous version
and its settings.

To remove the app, go to **Windows Settings → Apps → Installed apps**, find
**AgentsSessionHopper**, and choose **Uninstall**. Uninstall removes the optional
wrapper, the command's PATH entry if the app added it, installed hooks and the
start-at-sign-in entry. Settings and saved data
stay in `%LOCALAPPDATA%\AgentsSessionHopper` unless you choose to delete them.
Claude Code profiles and conversation history in those profiles stay. Windows may
clean up program files still in use at the next sign-in.

An open terminal keeps the PATH and shell settings it started with. Open a new
terminal after turning the wrapper on or off, or after uninstalling. For building
from source, see [Contributing](CONTRIBUTING.md).

## Shared MCP logins (opt-in)

Each profile normally keeps its own MCP logins (Atlassian, Slack, Notion, …), so
you sign in to every MCP server once per profile. Profiles that run on a
`claude setup-token` can share one store instead:

```powershell
sessionhopper login work --token       # makes a setup-token; paste it
sessionhopper login work2 --token
sessionhopper mcp share on work work2  # sign in to each server once with /mcp
sessionhopper mcp status               # who shares, and the server names
```

- Each profile stays on its own Claude account, which comes only from its token.
  The shared sessions point Claude Code at one folder, `.claude-mcp-store` in your
  user folder. `mcp store <dir>` picks another one. It must be on this PC, private
  to you and outside every profile folder.
- This uses `CLAUDE_SECURESTORAGE_CONFIG_DIR`, a Claude Code setting that is not
  documented. `sessionhopper doctor` checks that your `claude` still knows it.
- `/login`, `/logout`, `claude auth login`, `claude auth logout` and
  `claude setup-token` are off in those sessions. A logout there would delete the
  MCP logins of all of them.
- The store is checked before each launch, at session start and after each turn.
  An account login in it is removed, and the MCP logins are backed up in a private
  file beside it.
- MCP logins you delete stay deleted. `sessionhopper mcp restore` puts them back
  from the backup, and `sessionhopper mcp clear` deletes the store and the backup.
  Restart open sessions to drop logins they still hold.
- A profile without a setup-token keeps its own MCP logins. An API-key profile never
  gets the shared ones, nor does a session started where `ANTHROPIC_API_KEY`,
  `ANTHROPIC_AUTH_TOKEN` or `ANTHROPIC_BASE_URL` is set. A setup-token has no claude.ai connectors and no
  Remote Control, so leave a profile that needs them out.

## Differences from the Mac app

On Windows, automatic update checks start enabled in release builds. Sessions
already open during an update keep running with the version they started with.

## Privacy

- **What it reads.** AgentsSessionHopper reads Claude Code profile settings,
  the account email from `.claude.json` when present, session transcripts for
  session details, and usage data from the status line and hooks. It checks sign-in
  through `claude auth status`. It never opens a profile's `.credentials.json`.
  With [shared MCP logins](#shared-mcp-logins-opt-in) on, it opens the one in the
  shared store.
- **Claude Code.** Claude Code handles sessions, login checks, sign-in and
  `setup-token`, and connects to the account's service or configured API gateway.
  Usage comes from the status line and hooks. The app also runs a short Haiku
  request for stale or missing usage and when you choose Refresh. Opt-in warm-up
  sends a similar request. Cloud warm-up jobs use Claude Code to manage
  Claude.ai scheduled tasks. The optional skill install uses Claude Code to
  fetch the plugin from its GitHub marketplace.
- **Phone alerts.** The app and CLI send enabled ntfy alerts to the configured
  server and topic, with an optional fallback. Alerts include their text, event
  ID, short PC name and log path. Clear the topic to turn off delivery.
- **API-key spend.** If you turn on **Settings → General → API-Key Spend**, the
  app uses the OpenRouter profile key at `openrouter.ai/api/v1/key` or the
  Anthropic Admin key at `api.anthropic.com` to check spend.
- **Local files.** `%LOCALAPPDATA%\AgentsSessionHopper` holds settings, usage
  snapshots, session records, event and alert logs and a report you typed but did not send. Claude Code keeps
  conversation history in the profiles' `projects` folder, which Setup can
  link between profiles.
- **Secrets.** API keys, setup-tokens and optional ntfy secrets you give the app
  go in private files under `secrets` in the data folder. Windows Data
  Protection API (DPAPI) encrypts them for your Windows account. Claude Code keeps
  its sign-ins as plain text in a file. The shared MCP store and its backup are
  such files, in a folder only you, Windows and administrators can open.
- **Updates.** The tray app fetches its configured release feed and verifies its
  signature. When an update is installed manually or automatically, the app
  downloads and verifies a GitHub release installer. The setup program installs
  the files already in the download.
- **Anonymous usage data.** Builds with the reporting service send a daily report
  to the feedback relay by default, starting after at least 24 hours. It includes
  a random ID, app version and build, Windows version, processor architecture,
  language, an install age range, settings and counts, and which other apps from
  the same developer are installed. It never includes profile names, folders,
  keys, prompts or ntfy topics. Turn it off in **Welcome** or **Settings → General → Usage
  Data** to delete the ID. **Last report** shows what was sent.
- **Bug reports and feature requests.** When you send one from About, the feedback
  relay receives what you wrote, the time the form was open, and any app and
  system details you leave checked. Reports become public GitHub issues. Builds
  without the relay open the prefilled GitHub form in your browser. You can also
  choose that option in builds with the relay.

## Source and history

The [Mac repo](https://github.com/roypadina/AgentsSessionHopper) is pinned as
`external/AgentsSessionHopper`. It supplies the shared vectors, the source text
for the words test and the Swift integration tests that
[Scripts/parity.sh](Scripts/parity.sh) runs against the C# program on a Mac.
The history came from the Mac repo's `windows/` folder. The last Mac commit
that still held that folder is [`5d25150`](https://github.com/roypadina/AgentsSessionHopper/tree/5d251507b32e35adcc89774d25eac615cf8d0e5c/windows).

AgentsSessionHopper is independent and has no affiliation with or endorsement
from Anthropic. Claude and Claude Code are trademarks of Anthropic, PBC.

## License

[MIT](LICENSE).

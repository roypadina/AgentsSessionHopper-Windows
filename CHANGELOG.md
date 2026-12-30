# Changelog

All notable changes to AgentsSessionHopper for Windows are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- First version of AgentsSessionHopper for Windows, a tray app and command for moving Claude Code conversations between your accounts.
- Install from `AgentsSessionHopper-Setup.exe`. Check for updates in the app. Open sessions keep running and `claude` stays available while setup replaces the tray app.
- Share MCP logins between profiles that run on a setup-token: `sessionhopper mcp share on <profile...>`. Sign in to each MCP server once.
- Open the AgentsSessionHopper Guide from Settings or About.
- Report a problem or request a feature from About without an account.
- Choose whether to share anonymous usage data in Settings.
- Choose whether to share anonymous usage data in Welcome.
- `sessionhopper alerts status` and `status --json` show only the start of the ntfy topic. The whole topic is in **Settings → Alerts**.
- Run `sessionhopper` by name in new terminals after opening the tray app. The command works independently of the optional Claude wrapper.
- `sessionhopper alerts` calls the pop-up on the PC `popup`. `mac on|off` still works, as in the Mac app.
- Export and import your Claude profile list between Windows and Mac from **Settings → Profiles** or the command line. Preview the changes, opt in to settings or paid extra usage, and undo the latest import when available. `profiles import --dry-run` says when the file asks for paid extra usage, also with `--json`.
- The command line is native code, so `claude` started while an update replaces it no longer ends with an error, and turning the wrapper off puts your PATH back byte for byte.
- A long profile name in the panel takes the free room of its row, and is cut in the middle only when there is none.

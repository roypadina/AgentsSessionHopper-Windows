# Security Policy

## Reporting a Vulnerability

AgentsSessionHopper starts Claude Code, writes hook and status-line settings
into profiles you choose, and supervises those processes. Please keep security
reports private.

Use [GitHub private vulnerability reporting](https://github.com/roypadina/AgentsSessionHopper-Windows/security/advisories/new)
(**Security → Report a vulnerability**).

You'll get an acknowledgement within a few days. Once a fix is available it will be released
and the report disclosed, with credit unless you prefer otherwise.

## Scope

- The `sessionhopper` supervisor, including process launch, signals and relaunch.
- The `hook` and `statusline` commands Claude Code runs, and edits to profile
  `settings.json` by `install-hooks` and `uninstall-hooks`.
- The terminal shim, shell setup and edits it makes to PATH and shell files.
- State under `%LOCALAPPDATA%\AgentsSessionHopper`, including files encrypted
  for your Windows account with Windows Data Protection API (DPAPI).
- The Windows setup, update downloads and signature checks for the update feed.
- Optional ntfy alerts, API-key spend requests, anonymous usage data and reports you send.

See [Privacy](README.md#privacy) for local files and data sent over the network.

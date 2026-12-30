# Changelog

All notable changes to AgentsSessionHopper for Windows are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.34.6] - 2026-12-30

The first public version, a beta. AgentsSessionHopper keeps your own Claude accounts side by side in Claude Code and continues a conversation on another one when an account runs low. It is a tray app and the command `sessionhopper`. It is not affiliated with Anthropic.

### Added

- One Claude Code profile per account, each with its own sign-in. The panel shows how much every account has left.
- Move an open conversation to another account, by hand or when a limit is near. Paid extra usage is used only when you allow it.
- The command `sessionhopper`, in every new terminal, also for scripts and agents. The wrapper around `claude` is optional and off at first.
- Alerts as notifications, as pop-ups on the PC or through ntfy.
- Shared sign-ins for MCP servers between profiles that run on a setup token.
- Export and import of the profile list between Windows and Mac, with a preview and undo.
- A Welcome, a guide, bug reports without a GitHub account, and anonymous usage data that you can look at and turn off, from the Welcome on.
- A setup for one user without administrator rights, and signed updates. Open sessions go on during an update, and a new version that does not start is replaced by the one before.

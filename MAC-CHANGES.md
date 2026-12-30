# Changes in the Mac app, and what happens with them here

One line for each change in the [Mac app](https://github.com/roypadina/AgentsSessionHopper) since the first Windows version, and for each known gap.
The maintainer decides which changes come to Windows. The Twin workflow lists the changes that have no answer, and is red when the
pin `external/AgentsSessionHopper` has passed one. States: `to do`, `done` and the commit here, `not for Windows:` and the reason, `no answer yet`.

| What | Mac | Date | State |
|---|---|---|---|
| Anonymous usage data switch in Welcome | – | 2026-12-30 | done `4403f7f` |
| An update reaches sessions that are already open (live update) | – | 2026-12-28 | not for Windows: open sessions finish on the version they started with |
| Percent per profile beside the icon; Windows shows it in the tooltip | – | 2026-12-28 | not for Windows: the tooltip shows it |
| Shared MCP logins (`mcp share`), with the fixes of the Mac version | `2f6a15f` | 2026-12-29 | done `81b18a6` |
| Three account fixes: runs started inside an API-key session, `login --token`, tokens of a removed profile | `2f6a15f` | 2026-12-29 | done `15717c8` |
| Guide and other texts: the VS Code side panel moves by itself at a limit | `813ff76` | 2026-12-29 | done `7258f11` |
| Shared MCP logins: sessions with an API key or address of their own, the store folder check, the store a session started with, and what `mcp restore` brings back | `0e30b4a` | 2026-12-29 | done `44e54d9` |
| A `CLAUDE_CODE_OAUTH_TOKEN` from the shell stays with its profile when the profiles are reordered | `0e30b4a`, `9b7efaf` | 2026-12-29 | done `f95cde8` |
| Version numbers and release texts of 1.34.1 | `2c1a25c`, `4dc2090` | 2026-12-29 | not for Windows: only the Mac app's version, texts and pictures |
| A warm-up pass keeps a `CLAUDE_CODE_OAUTH_TOKEN` from the shell with its profile | `bd87d9e` | 2026-12-29 | done `48caf4b` |
| The end of a turn is noted before the shared MCP logins are checked | `a0504c3` | 2026-12-29 | done `44e54d9` |
| Quit, update and log-out wait for a cloud job change or a skill installation | `2b1340f` | 2026-12-29 | done `41b2954` |
| Settings that cannot be read are named at the start, and no usage data is sent then | `2b1340f` | 2026-12-29 | done `a794e3a` |
| A session that recovers does not hide the failure of another one | `2b1340f` | 2026-12-29 | done `a794e3a` |
| The ntfy text in Settings no longer says that ntfy is one of the only requests | `2b1340f` | 2026-12-29 | done `c672167` |
| The other texts (help, Setup, General) name everything that uses the network | `2b1340f`, `2ad3343` | 2026-12-29 | done `5ca6e6f` |
| Only commands in the form the app writes count as its own hook or status line; settings that cannot be read are left alone | `a0504c3` | 2026-12-29 | done `5ca6e6f` |
| Two profiles on one folder: removing the hooks under either name brings back the status line | `a0504c3` | 2026-12-29 | done `5ca6e6f` |
| Runs from an open session after its profile was removed | `bd87d9e` | 2026-12-29 | done `5ca6e6f` |
| `alerts status` shows only the start of the ntfy topic | `bd87d9e` | 2026-12-29 | done `5ca6e6f` |
| Version 1.34.2 and a new picture of the Alerts page | `1d10e43`, `4d243ac` | 2026-12-29 | not for Windows: the release of the Mac app and its picture |
| A typed report (bug or feature request) is back after a quit, an update or a crash | `e3e5469` | 2026-12-29 | done `3ff4815` |
| `status --json` shows only the start of the ntfy topic | `acbc778` | 2026-12-29 | done `3e17bd2` |
| Export and import of the profile list, and `profiles key <name> --remove` | `1353f97`, `f8e4ccb` | 2026-12-30 | done `6928aa5` |
| Long profile names use the free room of their row and are cut in the middle; the import dry run says when the file asks for paid use, also with `--json` | `1b4c101` | 2026-12-30 | done `9ed0784` |

# Changes in the Mac app, and what happens with them here

One line for each change in the [Mac app](https://github.com/roypadina/AgentsSessionHopper) since the first Windows version, and for each known gap.
The maintainer decides which changes come to Windows. The Twin workflow lists the changes that have no answer, and is red when the
pin `external/AgentsSessionHopper` has passed one. States: `to do`, `done` and the commit here, `not for Windows:` and the reason, `no answer yet`.

| What | Mac | Date | State |
|---|---|---|---|
| An update reaches sessions that are already open (live update) | – | 2026-12-28 | not for Windows: open sessions finish on the version they started with |
| Percent per profile beside the icon; Windows shows it in the tooltip | – | 2026-12-28 | not for Windows: the tooltip shows it |
| Shared MCP logins (`mcp share`), with the fixes of the Mac version | `2f6a15f` | 2026-12-29 | done `81b18a6` |
| Three account fixes: runs started inside an API-key session, `login --token`, tokens of a removed profile | `2f6a15f` | 2026-12-29 | done `15717c8` |
| Guide and other texts: the VS Code side panel moves by itself at a limit | `813ff76` | 2026-12-29 | done `7258f11` |
| Shared MCP logins: sessions with an API key or address of their own, the store folder check, the store a session started with, and what `mcp restore` brings back | `0e30b4a` | 2026-12-29 | done `44e54d9` |
| A `CLAUDE_CODE_OAUTH_TOKEN` from the shell stays with its profile when the profiles are reordered | `0e30b4a`, `9b7efaf` | 2026-12-29 | done `f95cde8`, `48caf4b` |
| Version numbers and release texts of 1.34.1 | `2c1a25c`, `4dc2090` | 2026-12-29 | not for Windows: only the Mac app's version, texts and pictures |

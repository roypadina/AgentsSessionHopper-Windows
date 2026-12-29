#Requires -Version 7.2
# Where does the official Claude Code keep sign-ins on Windows, and does CLAUDE_SECURESTORAGE_CONFIG_DIR move them? `mcp share` stands on the
# answer, and nothing promises it. Only for a throwaway computer (the workflow "Claude store"): every account, server and sign-in is made up.
param([Parameter(Mandatory)][string]$Claude, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true') { throw 'Run this only on a disposable CI runner.' }
[void][IO.Directory]::CreateDirectory($Out)
$port = 47911
$log = Join-Path $Out 'server.log'
foreach ($name in @(Get-ChildItem Env: | Where-Object Name -Match '^(ANTHROPIC_|CLAUDE)' | ForEach-Object Name)) { Remove-Item -LiteralPath "Env:$name" }
$env:DISABLE_UPDATES = '1'
function Folder([string]$name) { [IO.Directory]::CreateDirectory((Join-Path $Out $name)).FullName }
function Run([string]$config, [string]$store, [string[]]$arguments, [hashtable]$more = @{}) {
    $start = [Diagnostics.ProcessStartInfo]::new($Claude)
    foreach ($a in $arguments) { $start.ArgumentList.Add($a) }
    $start.WorkingDirectory = Folder 'work'
    $start.Environment['CLAUDE_CONFIG_DIR'] = $config
    if ($store) { $start.Environment['CLAUDE_SECURESTORAGE_CONFIG_DIR'] = $store }
    foreach ($k in $more.Keys) { $start.Environment[$k] = $more[$k] }
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($start)
    $err = $p.StandardError.ReadToEndAsync()
    $p.StandardInput.Close()
    $rest = $p.StandardOutput.ReadToEndAsync()
    if (-not $p.WaitForExit(90000)) { $p.Kill($true); "TIMEOUT $arguments" }
    "exit $($p.ExitCode): $($rest.Result)$($err.Result)".Trim()
}
function Show([string]$title) {
    "--- $title"
    foreach ($f in Get-ChildItem -LiteralPath $Out -Recurse -File -Force | Where-Object { $_.FullName -match 'credential|storage|oauth' -and $_.Name -ne 'server.log' }) {
        $o = try { Get-Content -LiteralPath $f.FullName -Raw | ConvertFrom-Json -AsHashtable } catch { $null }
        $what = if ($o) { ($o.Keys | ForEach-Object { $v = $o[$_]; if ($v -is [Collections.IDictionary]) { "$_{$($v.Keys -join ', ')}" } else { $_ } }) -join '; ' } else { "$($f.Length) bytes, not JSON" }
        "file $($f.FullName.Substring($Out.Length)): $what"
    }
    cmdkey /list | Select-String -Pattern 'claude|anthropic' | ForEach-Object { "credential manager: $($_.Line.Trim())" }
    'end'
}
$a, $b, $c = (Folder 'A'), (Folder 'B'), (Folder 'C')
"version $(Run $a '' @('--version'))"
$account = @{ claudeAiOauth = @{ accessToken = 'sk-ant-oat01-fake'; refreshToken = 'sk-ant-ort01-fake'; expiresAt = 4102444800000; scopes = @('user:inference', 'user:profile'); subscriptionType = 'max' } } | ConvertTo-Json -Depth 5
'=== account sign-in: which folder is read'
"nothing anywhere:           $(Run $a '' @('auth', 'status'))"
[IO.File]::WriteAllText("$a/.credentials.json", $account)
"only in A, no override:     $(Run $a '' @('auth', 'status'))"
"only in A, override to B:   $(Run $a $b @('auth', 'status'))"
[IO.File]::Move("$a/.credentials.json", "$b/.credentials.json")
"only in B, no override:     $(Run $a '' @('auth', 'status'))"
"only in B, override to B:   $(Run $a $b @('auth', 'status'))"
Show 'after the account cases'
[IO.File]::Delete("$b/.credentials.json")
"token, override to B:       $(Run $a $b @('auth', 'status') @{ CLAUDE_CODE_OAUTH_TOKEN = 'sk-ant-oat01-fake-token' })"

'=== MCP sign-in: which folder is written'
$server = Start-Process node -ArgumentList (Join-Path $PSScriptRoot 'server.mjs'), $port, $log -PassThru -NoNewWindow
Start-Sleep -Seconds 2
$token = @{ CLAUDE_CODE_OAUTH_TOKEN = 'sk-ant-oat01-fake-token' }
try {
    foreach ($config in $a, $c) { Run $config $b @('mcp', 'add', '--scope', 'user', '--transport', 'http', 'fake', "http://127.0.0.1:$port/mcp") $token }
    "A before:  $(Run $a $b @('mcp', 'list') $token)"
    Show 'before the sign-in'
    # Signing in needs a person at a terminal, so the sign-in is put there as Claude Code writes one. The first is over: it has to be renewed.
    $file = "$b/.credentials.json"
    $o = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -AsHashtable
    $entry = $o.mcpOAuth[@($o.mcpOAuth.Keys)[0]]
    $entry.accessToken = 'old'; $entry.refreshToken = 'fake-refresh-0'; $entry.expiresAt = 1000; $entry.clientId = 'fake-client'
    [IO.File]::WriteAllText($file, ($o | ConvertTo-Json -Depth 9))
    "A, store B:             $(Run $a $b @('mcp', 'list') $token)"
    "C, store B:             $(Run $c $b @('mcp', 'list') $token)"
    "C, its own store:       $(Run $c '' @('mcp', 'list') $token)"
    $o = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -AsHashtable
    "store B now holds:      $($o.mcpOAuth[@($o.mcpOAuth.Keys)[0]].accessToken)"
    Show 'after the lists'
    foreach ($f in Get-ChildItem -LiteralPath $b -Force -File) { "rights $($f.Name): $((Get-Acl -LiteralPath $f.FullName).Access | ForEach-Object { "$($_.IdentityReference)=$($_.FileSystemRights)" })" }
    "sign-out on C, store B: $(Run $c $b @('mcp', 'logout', 'fake') $token)"
    Show 'after signing out of the last server'
    "A, store B:             $(Run $a $b @('mcp', 'list') $token)"
} finally {
    Stop-Process -Id $server.Id
    '--- server'; Get-Content -LiteralPath $log
}

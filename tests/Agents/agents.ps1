#Requires -Version 7.2

param([switch]$OutsideCi)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$utf8 = [Text.UTF8Encoding]::new($false)
$root = Join-Path ($env:RUNNER_TEMP ?? [IO.Path]::GetTempPath()) "agent checks $([Guid]::NewGuid().ToString('N'))"
$published = Join-Path $root 'published app'
$npmPrefix = Join-Path $root 'npm programs'
$fixtureHome = Join-Path $root 'test home'
$state = Join-Path $root 'app state'
$bin = Join-Path $state 'bin'
$hopper = Join-Path $bin 'sessionhopper.exe'
$profileNames = 'sample', 'second'
$plugin = 'agents-session-hopper@padina'
$label = 'two  spaces "double" ''single'' & % $ שלום'
$rules = Join-Path $root 'rules input.md'
$env:SESSIONHOPPER_HOME = $fixtureHome
$env:SESSIONHOPPER_STATE_DIR = $state

# Everything this check starts goes through here first, also when someone runs only a copy of its functions.
# A copy of PullPing's check once ran on a Mac, found the real app's command on PATH and wrote test data into it.
function Assert-TestHome {
    if (-not $IsWindows) { throw 'REFUSED: this check runs only on Windows.' }
    if ($env:CI -ne 'true' -and -not $OutsideCi) { throw 'REFUSED: this check runs in CI. On a test PC, never your own, add -OutsideCi.' }
    foreach ($name in 'SESSIONHOPPER_HOME', 'SESSIONHOPPER_STATE_DIR') {
        $folder = [Environment]::GetEnvironmentVariable($name)
        if (-not $root -or -not $folder -or -not $folder.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw "REFUSED: $name must be a made-up folder of this check, not '$folder'."
        }
    }
}
Assert-TestHome

function Invoke-Checked($Exe, [string[]]$Arguments, [int]$ExitCode = 0) {
    Assert-TestHome
    $start = [Diagnostics.ProcessStartInfo]::new($Exe)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = $root
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.Close()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $out = $stdout.GetAwaiter().GetResult().TrimEnd()
        $err = $stderr.GetAwaiter().GetResult().TrimEnd()
        if ($process.ExitCode -ne $ExitCode) {
            throw "$Exe $Arguments returned $($process.ExitCode), expected ${ExitCode}.`n$out`n$err"
        }
        [pscustomobject]@{ Out = $out; Err = $err }
    } finally {
        $process.Dispose()
    }
}

function Find-GitBash($GitExe) {
    for ($folder = Split-Path $GitExe; $folder; $folder = Split-Path $folder) {
        $bash = Join-Path $folder 'bin\bash.exe'
        if (Test-Path -LiteralPath $bash -PathType Leaf) { return $bash }
    }
    throw "Git for Windows Bash was not found in the installation containing $GitExe."
}

function Install-TestPrograms {
    # npm's global layout under an isolated prefix, with no user npm configuration.
    $env:NPM_CONFIG_USERCONFIG = Join-Path $root 'empty npm config'
    [IO.File]::WriteAllText($env:NPM_CONFIG_USERCONFIG, '', $utf8)
    & npm.cmd install -g --prefix $npmPrefix --no-audit --no-fund '@anthropic-ai/claude-code@2.1.358' '@openai/codex@0.180.0' *> (Join-Path $root 'npm.log')
    if ($LASTEXITCODE -ne 0) { throw ("npm install failed:`n" + (Get-Content -Raw (Join-Path $root 'npm.log'))) }

    $script:claude = Join-Path $npmPrefix 'node_modules\@anthropic-ai\claude-code\bin\claude.exe'
    if (!(Test-Path -LiteralPath $claude -PathType Leaf)) { throw "npm Claude executable is missing at $claude." }
    $claudeVersion = (Invoke-Checked $claude @('--version')).Out
    if ($claudeVersion -notmatch '^2\.1\.358\b') { throw "Unexpected Claude version: $claudeVersion" }
    $codexVersion = (& (Join-Path $npmPrefix 'codex.cmd') --version 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $codexVersion -notmatch '\b0\.180\.0\b') { throw "Unexpected Codex version: $codexVersion" }
    $mcp = (& (Join-Path $npmPrefix 'codex.cmd') mcp list 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $mcp -notmatch 'No MCP servers configured') { throw "Unexpected Codex MCP list: $mcp" }
    Write-Output "ok: isolated npm Claude and Codex versions and empty Codex MCP list"
}

function Publish-TestProgram {
    $log = Join-Path $root 'publish.log'
    try { & (Join-Path $PSScriptRoot '..\..\publish.ps1') -Out $published *> $log }
    catch { throw "Publish failed: $_`n$(Get-Content -Raw $log)" }
    if (!(Test-Path -LiteralPath (Join-Path $published 'sessionhopper.exe') -PathType Leaf)) {
        throw ("Publish did not produce sessionhopper.exe:`n" + (Get-Content -Raw (Join-Path $root 'publish.log')))
    }
    Copy-Item -LiteralPath (Join-Path $published 'sessionhopper.exe') -Destination $hopper
    # The test double supplies exit 2 without a real Claude login, print or API call.
    $build = Join-Path $root 'fake build'
    & dotnet build (Join-Path $PSScriptRoot '..\FakeClaude') --artifacts-path $build *> (Join-Path $root 'fake.log')
    if ($LASTEXITCODE -ne 0) { throw ("Fake Claude build failed:`n" + (Get-Content -Raw (Join-Path $root 'fake.log'))) }
    $script:fake = (Get-ChildItem -LiteralPath (Join-Path $build 'bin') -Filter claude.exe -File -Recurse | Select-Object -First 1).FullName
    if (!$fake) { throw 'Fake Claude build did not produce claude.exe.' }
    [IO.File]::WriteAllText((Join-Path $env:FAKE_CLAUDE_DIR 'auth-exit'), '2', $utf8)
    Write-Output 'ok: published command and built the exit-code test double'
}

function New-TestProfiles {
    foreach ($name in $profileNames) {
        $dir = [IO.Directory]::CreateDirectory((Join-Path $fixtureHome ".claude-$name")).FullName
        [IO.File]::WriteAllText((Join-Path $dir 'settings.json'), '{}', $utf8)
    }
    $result = Invoke-Checked $hopper @('profiles', 'import')
    if ($result.Out -notmatch 'Added: sample .*second') { throw "Profile import returned: $($result.Out)" }
    Write-Output 'ok: two isolated Hopper profiles'
}

function Invoke-ShellCommand($Shell, [string]$Command, [int]$ExitCode = 0) {
    switch ($Shell) {
        'Windows PowerShell' { $exe = $windowsPowerShell }
        'PowerShell 7' { $exe = $powerShell }
        'Command Prompt' {
            $batch = Join-Path $root 'agent-command.cmd'
            [IO.File]::WriteAllText($batch, "@echo off`r`nchcp 65001 >nul`r`n$Command`r`nexit /b %errorlevel%`r`n", [Text.Encoding]::ASCII)
            # The batch file is in the child's working directory.
            return Invoke-Checked $cmd @('/d', '/c', 'agent-command.cmd') $ExitCode
        }
        'Git Bash' { return Invoke-Checked $bash @('--noprofile', '--norc', '-c', $Command) $ExitCode }
    }
    $body = "[Console]::OutputEncoding = [Text.UTF8Encoding]::new(); $Command; exit `$LASTEXITCODE"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($body))
    Invoke-Checked $exe @('-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded) $ExitCode
}

function Check-PathDiscovery($Shell) {
    $lookup = switch ($Shell) {
        'Command Prompt' { 'where.exe sessionhopper' }
        'Git Bash' { 'found=$(command -v sessionhopper) && /usr/bin/cygpath -w "${found%.exe}.exe"' }
        default { '(Get-Command sessionhopper -CommandType Application).Source; exit 0' }
    }
    $found = (Invoke-ShellCommand $Shell $lookup).Out -split '\r?\n'
    if ($found.Count -ne 1 -or $found[0] -ine $hopper) { throw "$Shell found: $found. Expected $hopper." }
    $version = (Invoke-ShellCommand $Shell 'sessionhopper --version').Out
    if ($version -notmatch '^sessionhopper \d+\.') { throw "$Shell returned: $version" }
    Write-Output "ok: $Shell finds and runs the installed command by name"
}

function Check-Rules($Shell) {
    $null = Invoke-ShellCommand $Shell 'sessionhopper config rules --reset'
    $null = Invoke-ShellCommand $Shell 'sessionhopper config rules --file "rules input.md"'
    $read = (Invoke-ShellCommand $Shell 'sessionhopper config rules').Out
    if (!$read.EndsWith("`n$label", [StringComparison]::Ordinal)) { throw "$Shell rules read returned: $read" }
    Write-Output "ok: $Shell round-trips UTF-8 rules through a file"
}

function Check-Label($Shell) {
    $expected = $label
    $command = switch ($Shell) {
        'Command Prompt' { 'sessionhopper profiles label sample "%AGENT_CMD_LABEL%"' }
        'Git Bash' { 'sessionhopper profiles label sample "$AGENT_LABEL"' }
        'Windows PowerShell' {
            # 5.1 strips embedded double quotes in native arguments. Check the full text via the rules file above.
            $expected = $label.Replace('"', '')
            'sessionhopper profiles label sample ($env:AGENT_LABEL.Replace([string][char]34, ""))'
        }
        default { 'sessionhopper profiles label sample $env:AGENT_LABEL' }
    }
    $null = Invoke-ShellCommand $Shell 'sessionhopper profiles label sample --clear'
    $result = Invoke-ShellCommand $Shell $command
    if ($result.Out -cne "sample: label `"$expected`"") { throw "$Shell label returned: $($result.Out)" }
    $status = (Invoke-ShellCommand $Shell 'sessionhopper status --json').Out
    try { $profile = ($status | ConvertFrom-Json).config.profiles | Where-Object name -CEQ 'sample' }
    catch { throw "$Shell status returned invalid JSON:`n$status" }
    if ($profile.label -cne $expected) { throw "$Shell status returned: $status" }
    Write-Output "ok: $Shell sets a label and reads it back from status JSON"
}

function Check-ExitCodes($Shell) {
    $unknown = Invoke-ShellCommand $Shell 'sessionhopper profiles unknown-verb' 1
    if (($unknown.Out + $unknown.Err) -notmatch 'unknown: profiles unknown-verb') {
        throw "$Shell unknown verb returned: $($unknown.Out)`n$($unknown.Err)"
    }
    $env:SESSIONHOPPER_CLAUDE_BIN = $fake
    try { $null = Invoke-ShellCommand $Shell 'sessionhopper shim auth status' 2 }
    finally { Remove-Item Env:SESSIONHOPPER_CLAUDE_BIN }
    Write-Output "ok: $Shell receives exits 0, 1 and 2"
}

function Check-AlertWords {
    foreach ($word in 'mac', 'popup') {
        $null = Invoke-Checked $hopper @('alerts', 'set', 'all', 'switch', $word, 'off')
        $off = (Invoke-Checked $hopper @('status', '--json')).Out | ConvertFrom-Json
        $status = (Invoke-Checked $hopper @('alerts', 'set', 'all', 'switch', $word, 'on')).Out
        $on = (Invoke-Checked $hopper @('status', '--json')).Out | ConvertFrom-Json
        if ($off.config.alerts.rules.'*'.switch.mac -ne $false -or $on.config.alerts.rules.'*'.switch.mac -ne $true) { throw "$word on|off did not change the rule." }
        if ($status -cmatch '\bmac\b' -or $status -cnotmatch '\bpopup\b') { throw "Alerts status returned: $status" }
    }
    Write-Output 'ok: alerts take popup and the word of the Mac app, and show popup'
}

function Check-PluginInstall {
    # Let Hopper resolve the npm launcher through PATH, as it does outside CI.
    $result = Invoke-Checked $hopper @('plugin', 'install')
    foreach ($name in $profileNames) {
        if ($result.Out -notmatch "(?m)^${name}: $([regex]::Escape($plugin)) installed\s*$") {
            throw "Hopper plugin install returned: $($result.Out)"
        }
    }
    Write-Output 'ok: Hopper installs the marketplace plugin in both profiles'
}

function Check-PluginValidation($Name) {
    $env:CLAUDE_CONFIG_DIR = Join-Path $fixtureHome ".claude-$Name"
    $list = (Invoke-Checked $claude @('plugin', 'list', '--json')).Out
    try { $installed = @($list | ConvertFrom-Json) | Where-Object id -CEQ $plugin }
    catch { throw "Claude plugin list returned invalid JSON for ${Name}:`n$list" }
    $prefix = $env:CLAUDE_CONFIG_DIR + [IO.Path]::DirectorySeparatorChar
    if (!$installed.installPath -or
        ![IO.Path]::GetFullPath($installed.installPath).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -or
        !(Test-Path -LiteralPath $installed.installPath -PathType Container)) {
        throw "Claude plugin list returned for ${Name}:`n$list"
    }
    $null = Invoke-Checked $claude @('plugin', 'validate', $installed.installPath)
    Write-Output "ok: Claude validates the installed plugin in $Name"
}

function Check-PluginStatus {
    $status = (Invoke-Checked $hopper @('plugin', 'status')).Out
    foreach ($name in $profileNames) {
        if ($status -notmatch "(?m)^$name\s+installed\s*$") { throw "Hopper plugin status returned: $status" }
    }
    Write-Output 'ok: Hopper reports the plugin installed in both profiles'
}

$windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$powerShell = (Get-Command pwsh.exe -CommandType Application | Select-Object -First 1).Source
$cmd = Join-Path $env:SystemRoot 'System32\cmd.exe'
$git = (Get-Command git.exe -CommandType Application | Select-Object -First 1).Source
$bash = Find-GitBash $git
$nodeFolder = Split-Path (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
$dotnetFolder = Split-Path (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
try {
    foreach ($dir in @($bin, $fixtureHome, (Join-Path $root 'fake data'), (Join-Path $root 'codex home'), (Join-Path $root 'claude config'))) {
        $null = [IO.Directory]::CreateDirectory($dir)
    }
    $env:FAKE_CLAUDE_DIR = Join-Path $root 'fake data'
    $env:CODEX_HOME = Join-Path $root 'codex home'
    $env:CLAUDE_CONFIG_DIR = Join-Path $root 'claude config'
    $env:HOME = $fixtureHome
    $env:USERPROFILE = $fixtureHome
    $env:GIT_CONFIG_GLOBAL = Join-Path $root 'git config'
    $env:GIT_TERMINAL_PROMPT = '0'
    $env:NPM_CONFIG_CACHE = Join-Path $root 'npm cache'
    foreach ($name in 'CLAUDE_CODE_PLUGIN_CACHE_DIR', 'CLAUDE_CODE_OAUTH_TOKEN', 'CLAUDECODE',
        'ANTHROPIC_API_KEY', 'ANTHROPIC_AUTH_TOKEN', 'SESSIONHOPPER_CLAUDE_BIN', 'SESSIONHOPPER_SESSION_ID') {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    $env:DISABLE_AUTOUPDATER = '1'
    $env:DISABLE_UPDATES = '1'
    $env:CLAUDE_CODE_GIT_BASH_PATH = $bash
    $env:AGENT_LABEL = $label
    # The batch file uses an environment variable so cmd need not read Hebrew from the file.
    $env:AGENT_CMD_LABEL = $label.Replace('"', '\"')
    [IO.File]::WriteAllText($rules, $label + "`n", $utf8)

    Publish-TestProgram
    Install-TestPrograms
    # A made-up PATH for fresh shells, with the test user's command folder appended.
    $env:PATH = @($npmPrefix, (Split-Path $git), $nodeFolder, $dotnetFolder, (Split-Path $cmd), $env:SystemRoot, $bin) -join ';'
    New-TestProfiles
    foreach ($shell in 'Windows PowerShell', 'PowerShell 7', 'Command Prompt', 'Git Bash') {
        Check-PathDiscovery $shell
        Check-Rules $shell
        Check-Label $shell
        Check-ExitCodes $shell
    }
    Check-AlertWords
    Check-PluginInstall
    foreach ($name in $profileNames) { Check-PluginValidation $name }
    Check-PluginStatus
} finally {
    # A program can stay behind for a moment. Only what runs from this check's own new folder is its own to end.
    $own = $root + [IO.Path]::DirectorySeparatorChar
    foreach ($attempt in 1..20) {
        if (-not [IO.Directory]::Exists($root)) { break }
        Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($own, [StringComparison]::OrdinalIgnoreCase) } | ForEach-Object {
            Write-Warning "Ending a left-over process of this check: $($_.Name) ($($_.Id))"
            Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
        }
        # A folder that stays for 10 seconds is a real leftover: the last failure is the check's.
        try { Remove-Item -LiteralPath $root -Recurse -Force; break }
        catch { if ($attempt -eq 20) { throw }; Start-Sleep -Milliseconds 500 }
    }
}

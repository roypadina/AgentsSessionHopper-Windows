#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Out)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or $env:CI -ne 'true') { throw 'Run this test only on a disposable Windows CI runner.' }

$root = Split-Path -Parent $PSScriptRoot
$kit = Join-Path $root 'external/PadinaDesignSystem/windows/Setup'
. (Join-Path $kit 'test-tools.ps1')
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$logs = Join-Path $Out 'logs'
$phases = Join-Path $Out 'phases'
$fake = Join-Path $Out 'own'
$setupName = 'AgentsSessionHopper-Setup.exe'
$install = Join-Path $env:LOCALAPPDATA 'Programs\AgentsSessionHopper'
$exe = Join-Path $install 'AgentsSessionHopper.exe'
$data = Join-Path $env:LOCALAPPDATA 'AgentsSessionHopper'
$bin = Join-Path $data 'bin\sessionhopper.exe'
$shim = Join-Path $data 'bin\shim'
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{17EA4840-D9B3-4DDF-AD30-1B63FB01EB84}_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'AgentsSessionHopper.lnk'
$cmd = Join-Path ([Environment]::SystemDirectory) 'cmd.exe'
$fakeVersion = '9.9.9 (stub)'
$versionA, $versionB, $versionC = '1.0.0', '1.0.1', '1.0.2'

Assert-That (-not (Test-Path $install) -and -not (Test-Path $data) -and -not (Test-Path $registry) -and
    -not (Get-Command claude.exe, sessionhopper.exe -CommandType Application -ErrorAction SilentlyContinue)) 'Expected a clean Windows runner.'
[void][IO.Directory]::CreateDirectory($logs)
[void][IO.Directory]::CreateDirectory($phases)

function Invoke-CommandLine([string]$File, [string[]]$Arguments, [string]$PathValue = $env:PATH) {
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    $start.WorkingDirectory = $Out
    $start.Environment['PATH'] = $PathValue
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $p = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        if (-not $p.WaitForExit(20000) -or -not [Threading.Tasks.Task]::WaitAll(@($stdout, $stderr), 2000)) {
            throw "$File $Arguments timed out."
        }
        if ($p.ExitCode -ne 0) { throw "$File $Arguments exited $($p.ExitCode): $($stdout.Result) $($stderr.Result)" }
        $stdout.Result.Trim()
    } finally {
        if (-not $p.HasExited) { $p.Kill($true) }
        $p.Dispose()
    }
}

function Read-UserPath {
    $key = Get-Item -LiteralPath 'HKCU:\Environment'
    try {
        $key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    } finally { $key.Dispose() }
}

function New-Path {
    "$([Environment]::GetEnvironmentVariable('Path', 'Machine'));$([Environment]::ExpandEnvironmentVariables((Read-UserPath)))"
}

function Shell-Snapshot {
    $key = Get-Item -LiteralPath 'HKCU:\Environment'
    try { $kind = $key.GetValueKind('Path') } finally { $key.Dispose() }
    @("$kind $(Read-UserPath)"; foreach ($file in $shellFiles) {
        if ([IO.File]::Exists($file)) { "$file $([Convert]::ToBase64String([IO.File]::ReadAllBytes($file)))" }
        else { "$file absent" }
    }) -join "`n"
}

function Check-Claude([string]$First) {
    $path = New-Path
    $found = (Invoke-CommandLine $cmd @('/d', '/c', 'where claude') $path) -split '\r?\n'
    Assert-That ($found[0] -ieq $First) "A new cmd finds $($found[0]) before $First."
    Assert-That ((Invoke-CommandLine $cmd @('/d', '/c', 'claude --version') $path) -ceq $fakeVersion) 'claude --version failed.'
}

function Check-Version([string]$Version) {
    $installedVersion = (Get-ItemProperty -LiteralPath $registry).DisplayVersion
    Assert-That ($installedVersion -ceq $Version) "Installed apps says $installedVersion instead of $Version."
    Assert-That ((Get-FileHash -LiteralPath $exe).Hash -ceq (Get-FileHash -LiteralPath "$Out/publish-$Version/AgentsSessionHopper.exe").Hash) "The installed app differs from the published $Version."
    Wait-Until "The installed app $Version did not start." {
        Get-Process AgentsSessionHopper -ErrorAction SilentlyContinue | Where-Object { $_.Path -ieq $exe }
    } 20
    $hash = (Get-FileHash -LiteralPath "$Out/publish-$Version/sessionhopper.exe").Hash
    foreach ($file in $bin, "$shim\claude.exe", "$shim\sessionhopper.exe") {
        Assert-That ((Get-FileHash -LiteralPath $file).Hash -ceq $hash) "$file is different from the published $Version."
    }
    Assert-That ((Invoke-CommandLine $cmd @('/d', '/c', 'sessionhopper --version') (New-Path)) -ceq "sessionhopper $Version") 'Wrong PATH version.'
    Assert-That ((Invoke-CommandLine $bin @('shell', 'status')) -match 'The wrapper is on\b') 'The wrapper is off.'
    Assert-That ((Shell-Snapshot) -ceq $enabled) 'The update changed PATH or the shell files.'
    Check-Claude "$shim\claude.exe"
}

function Invoke-Update([string]$Version, [string]$Name) {
    $app = @(Get-Process AgentsSessionHopper -ErrorAction SilentlyContinue | Where-Object { $_.Path -ieq $exe })
    Assert-That ($app.Count -eq 1) 'Expected one running copy of the installed app.'
    $setup = Start-Setup $Version $Name @('/UPDATE=1', "/WAITPID=$($app[0].Id)", '/WAITSECONDS=30', '/WATCHSECONDS=15', '/BACKGROUND=1')
    Wait-Until 'The setup did not signal that it was ready.' {
        $setup.HasExited -or (Test-Path -LiteralPath "$Out/$Version/$setupName.ready")
    } 20
    Assert-That (-not $setup.HasExited) "Setup exited early with $($setup.ExitCode)."
    Quit-App
    Wait-Setup $setup
}

function Wait-Phase([string]$Name) {
    Wait-Until "The session test did not reach $Name. See the session test log." {
        if ($bench.HasExited) { throw "The session test exited with $($bench.ExitCode) before $Name." }
        Test-Path -LiteralPath "$phases/$Name"
    } 45
}

function Mark-Phase([string]$Name) { [IO.File]::WriteAllText("$phases/$Name", '') }

# Compile before starting sessions so that build time cannot consume their waits.
foreach ($version in $versionA, $versionB, $versionC) {
    $program = Join-Path $Out "publish-$version"
    & "$root/publish.ps1" -Version $version -Out $program
    & "$kit/build-setup.ps1" -Script "$root/setup.iss" -Source $program -Out "$Out/$version"
}

dotnet build "$root/tests/Windows" -v q --artifacts-path "$Out/bench"
if ($LASTEXITCODE -ne 0) { throw 'The Windows test build failed.' }
$test = (Get-ChildItem -Path "$Out/bench/bin" -Filter 'SessionHopper.Windows.Tests.exe' -File -Recurse | Select-Object -First 1).FullName
Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $test) 'fakeclaude') -Destination $fake -Recurse
$env:SESSIONHOPPER_STATE_DIR = $data
Remove-Item Env:SESSIONHOPPER_HOME, Env:SESSIONHOPPER_CLAUDE_BIN -ErrorAction SilentlyContinue
$env:DISABLE_UPDATES = '1'
$env:FAKE_CLAUDE_DIR = Join-Path $Out 'fake-probes'
$env:CLAUDE_CONFIG_DIR = Join-Path $Out 'claude-config'
$env:HOME = Join-Path $Out 'bash-home'
foreach ($dir in $env:FAKE_CLAUDE_DIR, $env:CLAUDE_CONFIG_DIR, $env:HOME) { [void][IO.Directory]::CreateDirectory($dir) }

$policy = '$PROFILE.CurrentUserCurrentHost; $PROFILE.CurrentUserAllHosts; $PROFILE.AllUsersCurrentHost; $PROFILE.AllUsersAllHosts'
$shellFiles = @('.bashrc', '.bash_profile', '.bash_login', '.profile', '.bash_aliases' | ForEach-Object { Join-Path $env:HOME $_ })
foreach ($ps in (Get-Command powershell.exe, pwsh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -Unique)) {
    $shellFiles += (Invoke-CommandLine $ps @('-NoProfile', '-NonInteractive', '-Command', $policy)) -split '\r?\n'
}
$shellFiles = @($shellFiles | Where-Object { $_ } | Sort-Object -Unique)
$rc = Join-Path $env:HOME '.bashrc'
[IO.File]::WriteAllText($rc, "alias ll='ls -l'`n")
# Git Bash searches this ahead of Windows PATH and needs its startup line.
Copy-Item -LiteralPath $fake -Destination (Join-Path $env:HOME 'bin') -Recurse

$key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
$hadPath = 'Path' -in $key.GetValueNames()
$oldPath = Read-UserPath
$oldKind = if ($hadPath) { $key.GetValueKind('Path') }
$runnerPath = $env:PATH
$bench = $null
$probe = $null
$crash = $null
try {
    $key.SetValue('Path', "$fake;$oldPath", [Microsoft.Win32.RegistryValueKind]::ExpandString)
    $env:PATH = "$fake;$runnerPath"
    $before = Shell-Snapshot
    Check-Claude "$fake\claude.exe"
    Write-Host 'Install A with the wrapper off.'
    Assert-That ((Wait-Setup (Start-Setup $versionA 'install-A')) -eq 0) 'First install failed.'
    Wait-Until 'The app did not put the CLI in the data folder.' { Test-Path -LiteralPath $bin }
    Assert-That ((Shell-Snapshot) -ceq $before) 'Installation changed PATH or the shell files.'
    Assert-That ((Invoke-CommandLine $bin @('shell', 'status')) -match 'The wrapper is off\b') 'The wrapper is on after a fresh install.'

    Write-Host 'Enable the wrapper and start two sessions.'
    Write-Host (Invoke-CommandLine $bin @('shell', 'install'))
    $enabled = Shell-Snapshot
    Assert-That ([IO.File]::ReadAllText($rc).Contains('# AgentsSessionHopper')) 'Setup did not add the Git Bash startup line.'
    Assert-That ($enabled -cne $before) 'Turning on the wrapper changed no shell settings.'
    Check-Version $versionA
    # Leave a real sign-in entry for the uninstaller to remove.
    $start = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    try { $start.SetValue('AgentsSessionHopper', "`"$exe`" --background") } finally { $start.Dispose() }
    $env:ASH_WRAPPER_TEST = $phases
    $env:ASH_WRAPPER_PATH = New-Path
    $env:ASH_BENCH_NOTES = "$logs/sessions-notes.log"
    $bench = Start-Process -FilePath $test -ArgumentList '--filter-method *.Real_setup_keeps_two_sessions_open --progress off' `
        -WorkingDirectory $Out -PassThru -RedirectStandardOutput "$logs/sessions.log" -RedirectStandardError "$logs/sessions-error.log"
    Wait-Phase 'sessions-ready'

    Write-Host 'Update to B and back from C while both names are called from a new cmd in a loop.'
    $probe = Start-Job -ArgumentList $Out, $phases, $cmd, (New-Path), ${function:Invoke-CommandLine}.ToString(), "$shim\claude.exe", $fakeVersion -ScriptBlock {
        param($Out, $phases, $cmd, $path, $invoke, $first, $fakeVersion)
        $ErrorActionPreference = 'Stop'
        $call = [scriptblock]::Create($invoke)
        $deadline = [DateTime]::UtcNow.AddSeconds(240)
        $count = 0
        do {
            # Without the wrapper cmd would find the other claude, which says the same: so ask where it is too.
            $output = & $call $cmd @('/d', '/c', 'where claude && claude --version && sessionhopper --version') $path
            if ($output -notmatch ('\A' + [regex]::Escape($first) + '\r?\n(.+\r?\n)*' + [regex]::Escape($fakeVersion) + '\r?\nsessionhopper 1\.0\.[012]\z')) {
                throw "Unexpected probe output: $output"
            }
            # As a person or a hook does it. Without a pause there is no moment in which the file can be replaced safely.
            Start-Sleep -Milliseconds 500
            if (++$count -eq 1) { [IO.File]::WriteAllText("$phases/probing", '') }
            if ([DateTime]::UtcNow -ge $deadline) { throw 'The probe never received its stop signal.' }
        } until ([IO.File]::Exists("$phases/stop-probing"))
        if ($count -lt 2) { throw "Only $count PATH probes ran." }
        "Both commands worked in each of $count new cmd processes."
    }
    Wait-Until 'The PATH probe did not start.' {
        if ($probe.State -eq 'Failed') { Receive-Job $probe }
        Test-Path -LiteralPath "$phases/probing"
    } 20
    Assert-That ((Invoke-Update $versionB 'update-B') -eq 0) 'Update failed.'
    Check-Version $versionB
    Mark-Phase 'updated'
    Wait-Phase 'moved'

    Write-Host 'C ends with an error after it has brought its command line into place: B comes back, with its own.'
    $crash = Start-Job -ArgumentList $bin, $exe, (Get-FileHash -LiteralPath "$Out/publish-$versionC/sessionhopper.exe").Hash -ScriptBlock {
        param($bin, $exe, $hash)
        $deadline = [DateTime]::UtcNow.AddSeconds(120)
        while ((Get-FileHash -LiteralPath $bin -ErrorAction SilentlyContinue).Hash -cne $hash) {
            if ([DateTime]::UtcNow -ge $deadline) { throw 'C never brought its command line into place.' }
            Start-Sleep -Milliseconds 100
        }
        Get-Process AgentsSessionHopper | Where-Object { $_.Path -ieq $exe } | Stop-Process -Force
        'C was ended after its command line was in place.'
    }
    $result = Invoke-Update $versionC 'rollback-C'
    Assert-That ($null -ne (Wait-Job $crash -Timeout 10)) 'C was not ended.'
    Receive-Job $crash
    Assert-That ($result -ne 0) 'Broken setup succeeded.'
    Assert-That ((Get-Content -LiteralPath "$logs/rollback-C.log" -Raw) -match 'Program ended with exit code') 'C did not reach the watched startup failure.'
    # B starts again and puts its own command line back.
    $hashB = (Get-FileHash -LiteralPath "$Out/publish-$versionB/sessionhopper.exe").Hash
    Wait-Until 'B did not bring its command line back.' { (Get-FileHash -LiteralPath "$shim\claude.exe").Hash -ceq $hashB -and (Get-FileHash -LiteralPath $bin).Hash -ceq $hashB } 30
    Check-Version $versionB
    Mark-Phase 'stop-probing'
    Assert-That ($null -ne (Wait-Job $probe -Timeout 25)) 'The PATH probe did not stop.'
    Receive-Job $probe
    Assert-That ($probe.State -eq 'Completed') 'A PATH probe failed.'
    Mark-Phase 'rolled-back'
    Wait-Phase 'rollback-checked'

    Write-Host 'Uninstall while both sessions are still open.'
    $configHash = (Get-FileHash -LiteralPath "$data/config.json").Hash
    $uninstall = Start-Program "$install/unins000.exe" @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$logs/uninstall.log")
    Wait-Until 'The uninstaller did not finish cleanup.' {
        (Test-Path -LiteralPath "$logs/uninstall.log") -and
            (Get-Content -LiteralPath "$logs/uninstall.log" -Raw) -match 'Padina uninstall finished'
    } 75
    Assert-That ($uninstall.WaitForExit(10000) -and $uninstall.ExitCode -eq 0) 'Uninstall failed.'
    Assert-That ((Shell-Snapshot) -ceq $before) 'Uninstall did not restore PATH and the shell files.'
    Check-Claude "$fake\claude.exe"
    Assert-That ($null -eq (Get-Item -LiteralPath $runKey).GetValue('AgentsSessionHopper')) 'The sign-in entry was left behind.'
    Assert-That (-not (Test-Path $registry) -and -not (Test-Path $shortcut)) 'The uninstall registration was left behind.'
    Assert-That (-not (Test-Path $install) -or -not (Get-ChildItem -LiteralPath $install -File -Recurse |
        Where-Object Name -NotMatch '^(claude|sessionhopper)\.(exe\.)?old-')) 'Uninstall left program files that were not in use.'
    Assert-That ((Get-FileHash -LiteralPath "$data/config.json").Hash -ceq $configHash) 'Uninstall did not keep the data.'
    Mark-Phase 'removed'
    Assert-That ($bench.WaitForExit(20000) -and $bench.ExitCode -eq 0) 'The session test failed. See sessions.log.'
    Write-Host 'Setup and both sessions passed.'
} finally {
    foreach ($job in $probe, $crash) { if ($job) { Remove-Job $job -Force } }
    if ($bench -and -not $bench.HasExited) { $bench.Kill($true) }
    if ($hadPath) { $key.SetValue('Path', $oldPath, $oldKind) } else { $key.DeleteValue('Path', $false) }
    $key.Dispose()
    $env:PATH = $runnerPath
}

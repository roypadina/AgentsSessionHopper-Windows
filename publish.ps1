#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?\z')][string]$Version,
    [Parameter(Mandatory)][string]$Out,
    [string[]]$Properties = @()
)

$ErrorActionPreference = 'Stop'
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if ([IO.Directory]::Exists($Out) -and (Get-ChildItem -LiteralPath $Out -Force | Select-Object -First 1)) {
    throw "The output folder must be empty: $Out"
}

$work = Join-Path $Out ".publish-$([Guid]::NewGuid().ToString('N'))"
$cli = Join-Path $work 'cli'
$build = @('-c', 'Release', '-v', 'q', '-p:DebugType=None', '-p:DebugSymbols=false',
    '-p:CopyOutputSymbolsToPublishDirectory=false', '--artifacts-path', (Join-Path $work 'build'))
if ($Version) { $build += "-p:Version=$Version" }

Push-Location $PSScriptRoot
try {
    dotnet publish src/App @build @Properties -r win-x64 --self-contained -o $Out `
        -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishReadyToRun=false
    if ($LASTEXITCODE -ne 0) { throw 'App publish failed.' }

    dotnet publish src/Cli @build @Properties -p:PublishProfile=win -o $cli -p:IncludeNativeLibrariesForSelfExtract=true
    if ($LASTEXITCODE -ne 0) { throw 'Command line publish failed.' }
    $files = @(Get-ChildItem -LiteralPath $cli -Force)
    if ($files.Count -ne 1 -or $files[0].PSIsContainer -or $files[0].Name -cne 'sessionhopper.exe') {
        throw "Expected only sessionhopper.exe in the command line publish. Found: $($files.Name -join ', ')"
    }
    Copy-Item -LiteralPath $files[0].FullName -Destination $Out
} finally {
    Pop-Location
    if ([IO.Directory]::Exists($work)) { [IO.Directory]::Delete($work, $true) }
}

Get-ChildItem -LiteralPath $Out -Filter '*.pdb' -File -Recurse | Remove-Item -Force

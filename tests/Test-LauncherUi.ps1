# Compile the UI harness against a private copy of the current x86 build.
[CmdletBinding()]
param(
    [string]$RetailDir,
    [string]$CompatibleExe,
    [string]$PatchDir,
    [string]$DgVoodoo
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$work = Join-Path ([IO.Path]::GetTempPath()) ('CZ-UiTest-' + [Guid]::NewGuid().ToString('N'))
$launcher = Join-Path $work 'ConflictZone_LaunchCN.exe'
$game = Join-Path $work 'Test Game'
$full = $RetailDir -or $CompatibleExe -or $PatchDir -or $DgVoodoo
if ($full -and !($RetailDir -and $CompatibleExe -and $PatchDir -and $DgVoodoo)) {
    throw 'Provide all four fixture paths for the installation tests, or omit all for the routing tests.'
}
[void][IO.Directory]::CreateDirectory($work)
try {
    Copy-Item -LiteralPath (Join-Path $repo 'dist\ConflictZone_LaunchCN.exe') -Destination $launcher
    & "$fw\csc.exe" /nologo /target:exe /platform:x86 /codepage:65001 /warnaserror '/r:System.dll,System.Core.dll,System.Xml.dll' `
        "/r:$fw\System.Xaml.dll" "/r:$fw\WPF\WindowsBase.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\PresentationFramework.dll" `
        "/r:$launcher" "/win32manifest:$repo\src\Resources\launcher.manifest" "/out:$work\UiTest.exe" "$PSScriptRoot\LauncherUiTests.cs"
    if ($LASTEXITCODE) { throw 'Cannot compile UI tests.' }
    if ($full) {
        [void][IO.Directory]::CreateDirectory($game)
        Copy-Item -LiteralPath (Join-Path $RetailDir 'DATA') -Destination $game -Recurse
        Copy-Item -LiteralPath (Join-Path $RetailDir 'EdLand.exe') -Destination $game
        Copy-Item -LiteralPath $CompatibleExe -Destination (Join-Path $game 'CONFLICT ZONE.exe')
        foreach ($file in Get-ChildItem -LiteralPath $game -Recurse -File) { $file.IsReadOnly = $false }
        & "$work\UiTest.exe" (Resolve-Path -LiteralPath $PatchDir).ProviderPath (Resolve-Path -LiteralPath $DgVoodoo).ProviderPath
    } else {
        & "$work\UiTest.exe"
    }
    if ($LASTEXITCODE) { throw "UI tests failed ($LASTEXITCODE)" }
} finally {
    $scratch = Get-Item -LiteralPath $work
    if ($scratch.Parent.FullName -eq [IO.Path]::GetTempPath().TrimEnd('\') -and $scratch.FullName -eq $work -and
        $scratch.Name -match '^CZ-UiTest-[a-f0-9]{32}$' -and !($scratch.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    }
}

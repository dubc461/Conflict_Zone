# The x86 launcher is inspected in memory. No game files are written or launched.
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Installed')][string]$GameDir,
    [Parameter(Mandatory, ParameterSetName='Original')][string]$OriginalExe,
    [string]$PreviousExe
)
$ErrorActionPreference = 'Stop'
if ([IntPtr]::Size -ne 4 -or $PSVersionTable.PSEdition -eq 'Core') {
    $system = if ([Environment]::Is64BitOperatingSystem) { 'SysWOW64' } else { 'System32' }
    $hostPath = Join-Path $env:WINDIR "$system\WindowsPowerShell\v1.0\powershell.exe"
    $options = if ($GameDir) { @('-GameDir', $GameDir) } else { @('-OriginalExe', $OriginalExe) }
    if ($PreviousExe) { $options += @('-PreviousExe', $PreviousExe) }
    & $hostPath -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $PSCommandPath @options
    if ($LASTEXITCODE) { throw "DirectSound tests failed ($LASTEXITCODE)" }
    return
}
$launcher = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\ConflictZone_LaunchCN.exe'
$assembly = [Reflection.Assembly]::LoadFrom($launcher)
$patcher = $assembly.GetType('ConflictZoneLaunchCN.StaticAllPatcher', $true)
if ($GameDir) {
    $GameDir = (Resolve-Path -LiteralPath $GameDir).ProviderPath
    $OriginalExe = Join-Path $GameDir '_backup_EN_v1.5\CONFLICT ZONE.exe.orig'
}
$base = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $OriginalExe).ProviderPath)
if (!$patcher::IsOriginalGameExe($base)) { throw 'Invalid game backup' }
$built = $patcher::PatchExe($base)
if (!$patcher::IsFullyPatched($built)) { throw 'Fresh patch failed verification' }
if ($GameDir) {
    $installed = [IO.File]::ReadAllBytes((Join-Path $GameDir 'CONFLICT ZONE.EXE'))
    if (![Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($built,$installed)) {
        throw 'Installed image differs from a fresh patch'
    }
    Write-Output 'PASS: installed image matches a fresh patch'
}
if ($PreviousExe) {
    $old = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $PreviousExe).ProviderPath)
    $check = $patcher.GetMethod('IsFullyPatched', [Reflection.BindingFlags]'NonPublic, Static')
    $values = [object[]]@($old,$false)
    if ($check.Invoke($null,$values) -or !$values[1]) { throw 'Old installation was not marked for audio repair' }
}
if ([Text.Encoding]::ASCII.GetString($built).Contains('CZSound.log')) { throw 'Audio file logging is still present' }
foreach ($va in 0x690829,0x690854,0x692778) {
    $offset = $va - 0x400000
    if ($built[$offset] -ne 0xe9) { throw "Missing site $va" }
    $broken = $built.Clone()
    $broken[$offset+1] = $broken[$offset+1] -bxor 1
    if ($patcher::IsFullyPatched($broken)) { throw "Accepted an invalid target at $va" }
}
foreach ($va in 0x45198e,0x4140b6,0x47c38f,0x690810,0x69088b,0x6927ed,0x692a21,0x693183,0x692f31,0x4140f6,0x4140d0,0x693b3d) {
    $offset = $va - 0x400000
    for ($i=0; $i -lt 6; $i++) {
        if ($built[$offset+$i] -ne $base[$offset+$i]) { throw "Unexpected audio change at $va" }
    }
}
Write-Output 'PASS: DirectSound patch, target validation and original volume scaling'

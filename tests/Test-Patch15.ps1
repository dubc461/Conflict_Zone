# Integration test on a private copy of the English retail DATA. Never execute the game.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RetailDir,
    [Parameter(Mandatory)][string]$CompatibleExe,
    [Parameter(Mandatory)][string]$PatchDir
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
$launcher = Join-Path $repo 'dist\ConflictZone_LaunchCN.exe'
$build = Join-Path $repo 'build'
$work = Join-Path $build ('_work-' + [Guid]::NewGuid().ToString('N'))
$game = Join-Path $work 'Test 1.0'
function Assert-UpdateCheck([bool]$ok, [string]$message) {
    if (!$ok) { throw $message }
}
function Invoke-UpdateTest([int]$expected, [string[]]$options, [string[]]$messages) {
    $output = & $launcher --dir $game --lang en @options | Out-String
    $actual = $LASTEXITCODE
    Assert-UpdateCheck ($actual -eq $expected) ("Unexpected exit $actual, expected $expected. " + $output)
    foreach ($part in $messages) { Assert-UpdateCheck ($output.Contains($part)) ("Missing '$part' in " + $output) }
    Write-Host "PASS $($options[0]) ($actual) $($messages -join ', ')"
}
function Get-TestDigest([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function Set-TestByte([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $bytes[-1] = $bytes[-1] -bxor 1
    [IO.File]::WriteAllBytes($path, $bytes)
}

[void](New-Item -ItemType Directory -Path $work)
try {
    [void][IO.Directory]::CreateDirectory($game)
    $exe = Join-Path $game 'Conflict Zone.exe'
    $original = Join-Path $game '_backup_EN_v1.5\Conflict Zone.exe.orig'
    $wave = Join-Path $game 'DATA\Music\Bataille.wav'
    $track = [IO.Path]::ChangeExtension($wave, '.mp3')
    $scriptFile = Join-Path $game 'DATA\Missions\mission13.csc'
    $map = Join-Path $game 'DATA\Land\project0.dat\PatchFq.dat'
    $tutorial = Join-Path $game 'DATA\Missions\Textes\mission61T.csc'
    $upgrade = @('--upgrade','--patch-dir',$PatchDir)
    $combined = @('--install','--patch-dir',$PatchDir,'--arch','none')
    Copy-Item -LiteralPath (Join-Path $RetailDir 'DATA') -Destination $game -Recurse
    Copy-Item -LiteralPath (Join-Path $RetailDir 'EdLand.exe') -Destination $game
    Copy-Item -LiteralPath (Join-Path $RetailDir 'Conflict Zone.exe') -Destination $exe
    foreach ($f in Get-ChildItem -LiteralPath $game -Recurse -File) { $f.IsReadOnly = $false }
    $initial = Get-TestDigest $map
    $raw = Get-TestDigest $track
    Assert-UpdateCheck (!(Test-Path -LiteralPath $wave)) 'Use an unconverted retail copy'
    [IO.File]::WriteAllText($wave, 'invalid existing output')
    $oldWave = Get-TestDigest $wave

    Invoke-UpdateTest 2 @('--verify') @('EXE=RETAIL_INCOMPATIBLE','AUDIO=INCOMPLETE','DATA=INCOMPLETE')
    Invoke-UpdateTest 2 $combined @('ERROR')
    Invoke-UpdateTest 2 @('--install','--arch','none','--force') @('ERROR')
    Copy-Item -LiteralPath $CompatibleExe -Destination $exe -Force
    (Get-Item -LiteralPath $exe).IsReadOnly = $false
    $compatible = Get-TestDigest $exe

    Copy-Item -LiteralPath (Join-Path $PatchDir 'files.bf') -Destination $work
    [IO.File]::WriteAllText((Join-Path $work 'US.bf'), 'damaged')
    Invoke-UpdateTest 4 @('--upgrade','--patch-dir',$work) @('US.bf')
    Set-TestByte $track
    Invoke-UpdateTest 4 $upgrade @('Bataille.mp3')
    Set-TestByte $track
    Assert-UpdateCheck ((Get-TestDigest $map) -eq $initial) 'Preflight changed the game'

    # A write denial at the first audio destination must roll back all earlier DATA and backup writes.
    $lock = [IO.File]::Open($wave, 'Open', 'Read', 'Read')
    try { Invoke-UpdateTest 4 $combined @('ERROR') } finally { $lock.Dispose() }
    Assert-UpdateCheck ((Get-TestDigest $map) -eq $initial -and (Get-TestDigest $wave) -eq $oldWave -and
        !(Test-Path -LiteralPath $original) -and !(Test-Path -LiteralPath "$game\_backup_CZ15\update.txt")) 'Rollback failed'

    Invoke-UpdateTest 0 $combined @('331 WAV converted')
    Invoke-UpdateTest 0 @('--verify') @('EXE=LOCALIZED','EXE_BACKUP=OK','AUDIO=OK','PCM 331/331','MP3 331/331','DATA=OK','US.bf=20/20','EDLAND=OK','INTEGRITY=OK')
    $localized = Get-TestDigest $tutorial
    Assert-UpdateCheck ((Get-TestDigest $original) -eq $compatible -and (Get-TestDigest $track) -eq $raw) 'Originals changed'
    Invoke-UpdateTest 4 @('--undo-upgrade') @('Restore localization first')
    Invoke-UpdateTest 0 $upgrade @('0 files written, 0 WAV converted')
    Set-TestByte $scriptFile
    Invoke-UpdateTest 4 @('--verify') @('DATA_LAYOUT=Update15','DATA=INCOMPLETE','US.bf=19/20','AUDIO=OK','EXE=LOCALIZED')
    Set-TestByte $wave
    Invoke-UpdateTest 4 @('--verify') @('PCM 330/331','AUDIO=INCOMPLETE','EXE=LOCALIZED')
    Invoke-UpdateTest 0 $upgrade @('2 files written, 1 WAV converted')
    Assert-UpdateCheck ((Get-TestDigest $tutorial) -eq $localized) 'Tutorial was overwritten'
    Set-TestByte $original
    Invoke-UpdateTest 2 @('--verify') @('EXE_CHECK_ERROR','DATA=OK','AUDIO=OK')
    Invoke-UpdateTest 4 @('--uninstall') @('ERROR')
    Set-TestByte $original
    Invoke-UpdateTest 0 @('--uninstall') @('Restore complete')
    Assert-UpdateCheck ((Get-TestDigest $exe) -eq $compatible) 'Restore did not return the supplied executable'
    Invoke-UpdateTest 0 @('--verify') @('EXE=OFFICIAL_15_UNPACKED','AUDIO=OK','DATA=OK','INTEGRITY=BACKUP_OK')
    Copy-Item -LiteralPath (Join-Path $RetailDir 'Conflict Zone.exe') -Destination $exe -Force
    $retailHash = Get-TestDigest $exe
    Invoke-UpdateTest 0 $upgrade @('0 files written, 0 WAV converted')
    Assert-UpdateCheck ((Get-TestDigest $exe) -eq $retailHash -and (Get-TestDigest $original) -eq $compatible) 'Upgrade replaced EXE or its backup'
    Invoke-UpdateTest 2 @('--verify','--patch-dir',$PatchDir) @('PACKAGE=OK','EXE=RETAIL_INCOMPATIBLE','DATA=OK','AUDIO=OK')
    Copy-Item -LiteralPath $CompatibleExe -Destination $exe -Force
    Invoke-UpdateTest 0 @('--undo-upgrade') @('Upgrade undone')
    Assert-UpdateCheck ((Get-TestDigest $exe) -eq $compatible -and (Get-TestDigest $map) -eq $initial -and
        (Get-TestDigest $wave) -eq $oldWave -and (Get-TestDigest $track) -eq $raw -and
        (Get-TestDigest $original) -eq $compatible) 'Round trip mismatch'
    Assert-UpdateCheck (!(Test-Path -LiteralPath "$game\DATA\Music\Bataille2.wav")) 'Generated WAV left after undo'
    Write-Host 'PASS upgrade, repair, independent verification, rollback and undo'
} finally {
    $scratch = Get-Item -LiteralPath $work
    if ($scratch.Parent.FullName -eq $build -and $scratch.Name -match '^_work-[a-f0-9]{32}$' -and
        $scratch.FullName -eq $work -and !($scratch.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    }
}

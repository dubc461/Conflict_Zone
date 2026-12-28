[CmdletBinding()]
param([switch]$Test)

$ErrorActionPreference = 'Stop'
# Use the same Framework compiler and ZIP implementation from both PowerShell hosts.
if ($PSVersionTable.PSEdition -eq 'Core') {
    $options = @()
    if ($Test) { $options += '-Test' }
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $PSCommandPath @options
    if ($LASTEXITCODE) { throw "Build failed (exit code $LASTEXITCODE)" }
    return
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$srcDir = Join-Path $repoRoot 'src'
$resourceDir = Join-Path $srcDir 'Resources'
$modules = 'Launcher','UI','Installation','Update','Patches'
$assetsDir = Join-Path $repoRoot 'assets'
$distDir = Join-Path $repoRoot 'dist'
$workDir = Join-Path $PSScriptRoot ('_work-' + [Guid]::NewGuid().ToString('N'))
$payloadZip = Join-Path $workDir 'payload.zip'
$checks = Join-Path $workDir 'LaunchFiles.g.cs'
$bindings = Join-Path $workDir 'LauncherWindow.g.cs'
$launcherXaml = Join-Path $srcDir 'UI\LauncherWindow.xaml'
$compiled = Join-Path $workDir 'ConflictZone_LaunchCN.exe'
$launcherOut = Join-Path $distDir 'ConflictZone_LaunchCN.exe'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'

$dgManifest = Join-Path $resourceDir 'dgvoodoo2-2.87.8.txt'
$patchManifest = Join-Path $resourceDir 'Patch15_Manifest.csv'
$audioManifest = Join-Path $resourceDir 'Audio15.txt'
$decoder = Join-Path $srcDir 'vendor\NLayer\NLayer.dll'
if ((Get-FileHash -LiteralPath $decoder).Hash -ne '510D912D3941E31393AD00C3C201C351022B590C03E11C6E51034B0A99BBF93E') {
    throw 'Unexpected NLayer decoder'
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Add-PayloadEntry([string]$name, [byte[]]$bytes) {
    $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
    $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    $stream = $entry.Open()
    try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
}

# Compile only the expected on-disk digests into the fast path. Keep the ZIP closed on launch.
function Write-LaunchChecks {
    $required = @('files/chn14.bmp','files/eng14.bmp','files/ijl15.dll','files/DATA/Lang/lang_eng.dll')
    $entries = foreach ($line in $lines) {
        $name, $hash = $line.Split('|')
        if ($required -contains $name) {
            '            { @"' + $name.Substring(6).Replace('/','\') + '", "' + $hash + '" },'
        }
    }
    $graphics = foreach ($line in [IO.File]::ReadLines($dgManifest)) {
        $name, $group, $length, $md5, $hash = $line.Split('|')
        if ($name -in 'DDraw.dll','D3DImm.dll') {
            '            { "' + $name + '|' + $hash + '", "' + $group + '" },'
        }
    }
    if ($entries.Count -ne $required.Count -or $graphics.Count -ne 4) { throw 'Incomplete launch file list' }
    [IO.File]::WriteAllLines($checks, @(
        'using System.Collections.Generic;'
        'namespace ConflictZoneLaunchCN { internal static class LaunchFiles {'
        "    internal const int Count = $($lines.Count);"
        '    internal static readonly Dictionary<string,string> Required = new Dictionary<string,string> {'
        $entries
        '    };'
        '    internal static readonly Dictionary<string,string> Graphics = new Dictionary<string,string> {'
        $graphics
        '    };'
        '}}'
    ))
}

# Bind the compiled page by name, excluding template-local names.
function Write-WindowBindings {
    $xml = [xml][IO.File]::ReadAllText($launcherXaml)
    $ns = [Xml.XmlNamespaceManager]::new($xml.NameTable)
    $ns.AddNamespace('x', 'http://schemas.microsoft.com/winfx/2006/xaml')
    $fields = [Collections.Generic.List[string]]::new()
    $links = foreach ($node in $xml.SelectNodes('//*[@x:Name and not(ancestor::*[local-name()="ControlTemplate"])]', $ns)) {
        $type = $node.LocalName
        $name = $node.GetAttribute('x:Name')
        $fields.Add("$type $name;")
        "$name = ($type)root.FindName(""$name"");"
    }
    [IO.File]::WriteAllLines($bindings, @(
        'using System.Windows.Controls; using System.Windows.Documents; using System.Windows.Shapes;'
        'namespace ConflictZoneLaunchCN { public partial class LauncherWindow {'
        $fields
        'void BindControls(System.Windows.FrameworkElement root) {'
        $links
        '}}}'
    ))
}

# Framework csc has no /deterministic. Derive the module ID from the unsigned build
# after removing the compiler clock and random ID. Leave all code and resources intact.
function Set-StableBuildId {
    $image = [IO.File]::ReadAllBytes($compiled)
    $latin = [Text.Encoding]::GetEncoding(28591)
    $bytes = $latin.GetString($image)
    # C# 5 puts the same GUID in the name of the compiler-generated array holder.
    # Read it there so repeated builds never load the output assembly into PowerShell.
    $prefix = '<PrivateImplementationDetails>'
    $holder = $bytes.LastIndexOf($prefix + '{', [StringComparison]::Ordinal)
    if ($holder -lt 0) { throw 'Unexpected compiler metadata' }
    $holder += $prefix.Length
    $id = [Guid]::ParseExact($bytes.Substring($holder, 38), 'B')
    $key = $latin.GetString($id.ToByteArray())
    $pos = $bytes.IndexOf($key, [StringComparison]::Ordinal)
    if ($pos -lt 0 -or $pos -ne $bytes.LastIndexOf($key, [StringComparison]::Ordinal)) { throw 'Ambiguous module ID' }
    [Array]::Clear($image, [BitConverter]::ToInt32($image, 60) + 8, 4)
    [Array]::Clear($image, $pos, 16)
    [Array]::Clear($image, $holder, 38)
    $hash = $sha.ComputeHash($image)
    $hash[7] = ($hash[7] -band 15) -bor 64
    $hash[8] = ($hash[8] -band 63) -bor 128
    [Array]::Copy($hash, 0, $image, $pos, 16)
    $stableId = [Guid]::new([byte[]]$hash[0..15]).ToString('B').ToUpperInvariant()
    $latin.GetBytes($stableId).CopyTo($image, $holder)
    [IO.File]::WriteAllBytes($compiled, $image)
}

[IO.Directory]::CreateDirectory($distDir) | Out-Null
[IO.Directory]::CreateDirectory($workDir) | Out-Null
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $zip = [IO.Compression.ZipFile]::Open($payloadZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $paths = [IO.Directory]::GetFiles((Join-Path $assetsDir 'files'), '*', [IO.SearchOption]::AllDirectories)
        [Array]::Sort($paths, [StringComparer]::Ordinal)
        $lines = foreach ($path in $paths) {
            $name = $path.Substring($assetsDir.Length + 1).Replace('\', '/')
            if ([IO.Path]::GetFileName($path) -in 'dgVoodooCpl.exe','DDraw.dll','D3DImm.dll') { continue }
            $data = [IO.File]::ReadAllBytes($path)
            $hash = [BitConverter]::ToString($sha.ComputeHash($data)).Replace('-', '')
            Add-PayloadEntry $name $data
            "$name|" + $hash
        }
        if ($lines.Count -ne 330 -or !($lines -like 'files/dgVoodoo.conf|*')) { throw 'Incomplete patch assets' }
        Add-PayloadEntry 'hashes.txt' ([Text.Encoding]::UTF8.GetBytes($lines -join "`r`n"))
        Add-PayloadEntry 'dgvoodoo2.txt' ([IO.File]::ReadAllBytes($dgManifest))
    } finally { $zip.Dispose() }
    Write-Host "Packed $($lines.Count) embedded files with SHA-256 manifest. dgVoodoo2 binaries excluded."

    # Build WPF markup in the isolated work directory. The launcher uses the stream
    # resource convention expected by Application.LoadComponent.
    Copy-Item -LiteralPath $launcherXaml -Destination $workDir
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Wpf.proj') -Destination $workDir
    & "$fw\MSBuild.exe" (Join-Path $workDir 'Wpf.proj') /nologo /v:q
    if ($LASTEXITCODE) { throw "WPF compilation failed (exit code $LASTEXITCODE)" }
    $resources = Join-Path $workDir 'ConflictZone_LaunchCN.g.resources'
    $writer = [Resources.ResourceWriter]::new($resources)
    try {
        $writer.AddResource('launcherwindow.baml', [IO.File]::OpenRead((Join-Path $workDir 'obj\LauncherWindow.baml')), $true)
    } finally { $writer.Dispose() }
    Write-WindowBindings
    Write-LaunchChecks
    # Keep third-party files and generated code outside the compilation list.
    [string[]]$sources = foreach ($module in $modules) {
        [IO.Directory]::GetFiles((Join-Path $srcDir $module), '*.cs')
    }
    [Array]::Sort($sources, [StringComparer]::Ordinal)
    $refs = @(
        '/r:System.dll,System.Core.dll,System.Xml.dll,Microsoft.CSharp.dll'
        "/r:$fw\System.Xaml.dll", "/r:$fw\System.IO.Compression.dll"
        "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\PresentationFramework.dll"
    )
    & "$fw\csc.exe" /nologo /target:winexe /platform:x86 /optimize+ /warn:4 /warnaserror /codepage:65001 `
        "/win32manifest:$resourceDir\launcher.manifest" "/win32icon:$resourceDir\app.ico" `
        "/resource:$payloadZip,payload.zip" "/resource:$resources,ConflictZone_LaunchCN.g.resources" `
        "/resource:$patchManifest,Patch15.csv" "/resource:$audioManifest,Audio15.txt" `
        "/resource:$decoder,NLayer.dll" "/resource:$srcDir\vendor\NLayer\LICENSE.txt,NLayer.LICENSE.txt" `
        "/resource:$resourceDir\app.ico,app.ico" "/out:$compiled" @refs @sources $bindings $checks
    if ($LASTEXITCODE) { throw "csc.exe failed (exit code $LASTEXITCODE)" }
    Set-StableBuildId
    $hash = (Get-FileHash -LiteralPath $compiled).Hash
    if (!(Test-Path -LiteralPath $launcherOut)) {
        [IO.File]::Move($compiled, $launcherOut)
    } elseif ($hash -ne (Get-FileHash -LiteralPath $launcherOut).Hash) {
        [IO.File]::Replace($compiled, $launcherOut, (Join-Path $workDir 'previous.exe'))
    }
    Write-Host "Built $launcherOut | SHA256=$hash (in-process SafeDisc converter)"

} finally {
    $sha.Dispose()
    $work = Get-Item -LiteralPath $workDir
    if ($work.Parent.FullName -eq $PSScriptRoot -and $work.Name -match '^_work-[0-9a-f]{32}$' -and
        $work.FullName -eq $workDir -and !($work.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}

if ($Test) {
    & (Join-Path $repoRoot 'tests\Test-LauncherUi.ps1')
}

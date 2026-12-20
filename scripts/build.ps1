[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',
    [string] $ArchivePath
)

# Build with the compiler included in 64-bit Windows, even without Visual Studio.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$framework = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'
if ($framework.Release -lt 528040 -or !(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'This project requires Windows x64 with .NET Framework 4.8 or later.'
}

$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' |
    Sort-Object Name | Select-Object -ExpandProperty FullName)
if (!$sources.Count) { throw 'No C# source files found in src.' }
$engineFiles = & (Join-Path $PSScriptRoot 'restore-engine.ps1') -ArchivePath $ArchivePath -PassThru

$outDir = Join-Path $root "bin\$Configuration"
$engineDir = Join-Path $outDir 'engine'
$exe = Join-Path $outDir 'LazyTyper中文字幕.exe'
[void][IO.Directory]::CreateDirectory($engineDir)
$options = @(
    '/nologo', '/noconfig', '/target:winexe', '/platform:x64', '/langversion:5',
    '/codepage:65001', '/warn:4', "/out:$exe",
    '/reference:Accessibility.dll', '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll', '/reference:System.Web.Extensions.dll',
    "/r:$wpf\WindowsBase.dll", "/r:$wpf\UIAutomationClient.dll", "/r:$wpf\UIAutomationTypes.dll",
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    "/resource:$root\vendor\lexicons\english-notices.txt,english-notices.txt",
    "/resource:$root\vendor\lexicons\names-notices.txt,names-notices.txt"
)
if ($Configuration -eq 'Debug') {
    $options += '/debug:full', '/optimize-', '/define:DEBUG;TRACE'
} else {
    $options += '/debug-', '/optimize+', '/define:TRACE'
}
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw "C# compilation failed (exit $LASTEXITCODE)." }
Copy-Item -LiteralPath $engineFiles -Destination $engineDir -Force
Write-Host "Built $exe"

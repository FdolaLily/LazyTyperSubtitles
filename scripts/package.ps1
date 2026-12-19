[CmdletBinding()]
param([string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'bin\Packages' }
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
& (Join-Path $PSScriptRoot 'build.ps1')
$files = & (Join-Path $PSScriptRoot 'restore-engine.ps1') -PassThru
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $OutputDirectory 'LazyTyperSubtitles-Win64.zip'
$setup = Join-Path $OutputDirectory 'LazyTyperSubtitles-Setup.exe'
# Whitelist package inputs. No user settings, test data, GGUF or download cache.
$stream = [IO.File]::Open($zip,[IO.FileMode]::Create,[IO.FileAccess]::Write)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true,[Text.Encoding]::UTF8)
    try {
        $exe = Join-Path $root 'bin\Release\LazyTyper中文字幕.exe'
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$exe,'LazyTyper中文字幕.exe')
        $guide = Join-Path $root 'installer\QuickStart.txt'
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$guide,'使用说明.txt')
        foreach ($file in $files) {
            $name = 'engine/' + [IO.Path]::GetFileName($file)
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file,$name)
        }
        foreach ($entry in 'portable.flag','models/asr/','models/translation/') { [void]$archive.CreateEntry($entry) }
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$manifest = Join-Path $root 'installer\app.manifest'
& $csc /nologo /target:winexe /langversion:5 /platform:x64 /optimize+ /codepage:65001 /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll "/out:$setup" "/resource:$zip,payload.zip" "/win32manifest:$manifest" (Join-Path $root 'installer\Setup.cs')
if ($LASTEXITCODE -ne 0) { throw 'Failed to build installer.' }
Get-Item -LiteralPath $zip,$setup | Select-Object FullName,Length

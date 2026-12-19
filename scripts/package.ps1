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

# The setup program must distribute the exact ZIP offered for direct download.
$payload = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($setup)).GetManifestResourceStream('payload.zip')
if (!$payload) { throw 'Missing installer payload.' }
try {
    if ((Get-FileHash -InputStream $payload -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash) {
        throw 'Installer payload differs from the portable ZIP.'
    }
} finally { $payload.Dispose() }

$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if ($archive.Entries.FullName -match '(?:^|/)(?:lexicons?\.|.*\.tsv(?:\.gz)?$|.*\.sqlite3)') {
        throw 'Unexpected dictionary or user data in the portable ZIP.'
    }
    $expected = @('LazyTyper中文字幕.exe','使用说明.txt','portable.flag','models/asr/','models/translation/')
    $expected += @($files | ForEach-Object { 'engine/' + [IO.Path]::GetFileName($_) })
    if (Compare-Object -ReferenceObject $expected -DifferenceObject $archive.Entries.FullName -CaseSensitive) {
        throw 'Missing or unexpected file in the portable ZIP.'
    }
} finally { $archive.Dispose() }

# Use LF and no BOM so sha256sum can validate the same file on Linux.
$checksums = Join-Path $OutputDirectory 'SHA256SUMS.txt'
$lines = foreach ($path in $setup,$zip) {
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($path))"
}
[IO.File]::WriteAllText($checksums, ($lines -join "`n") + "`n", [Text.Encoding]::ASCII)
Get-Item -LiteralPath $setup,$zip,$checksums | Select-Object FullName,Length

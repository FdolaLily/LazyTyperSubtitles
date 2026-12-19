[CmdletBinding()]
param(
    [string] $ModelPath = (Join-Path $env:APPDATA 'com.lazytyper.desktop\local-models\polish-qwen35-4b\qwen3.5-4b-q4_k_m.gguf'),
    [switch] $Streaming,
    [switch] $Dialog,
    [switch] $SettingsOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $root 'bin\Tests'
[void][IO.Directory]::CreateDirectory($out)
$src = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$options = @('/nologo','/target:exe','/platform:x64','/codepage:65001','/optimize+','/langversion:5',
    '/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')

function Invoke-CaptionCheck([string] $Name, [string[]] $Arguments) {
    $exe = Join-Path $out "$Name.exe"
    $test = @(Join-Path $root "tests\$Name.cs")
    if ($Name -eq 'StreamingSmoke') { $test += (Join-Path $root 'tests\SpeechSmoke.cs') }
    & $compiler @options "/out:$exe" "/main:$Name" @src @test
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed for $Name" }
    & $exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Check failed for $Name" }
}

Invoke-CaptionCheck 'SettingsSmoke'
Invoke-CaptionCheck 'CleanupSmoke'
Invoke-CaptionCheck 'PacingSmoke'
Invoke-CaptionCheck 'LanguageSmoke'
if ($Dialog) { Invoke-CaptionCheck 'DialogSmoke'; return }
if ($SettingsOnly) { return }
$speech = Get-ChildItem -LiteralPath "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter 'System.Speech.dll' -File -Recurse | Select-Object -First 1
if (!$speech) { throw 'System.Speech is missing.' }
$options += "/r:$($speech.FullName)"
if (!$Streaming) { Invoke-CaptionCheck 'SpeechSmoke' }
$engine = Join-Path $out 'engine'
[void][IO.Directory]::CreateDirectory($engine)
$files = & (Join-Path $PSScriptRoot 'restore-engine.ps1') -PassThru
Copy-Item -LiteralPath $files -Destination $engine -Force
if ($Streaming) { Invoke-CaptionCheck 'StreamingSmoke'; return }
Invoke-CaptionCheck 'TranslationSmoke' @((Resolve-Path -LiteralPath $ModelPath).ProviderPath)

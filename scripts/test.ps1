[CmdletBinding()]
param(
    [string] $ModelPath,
    [switch] $Streaming,
    [switch] $CompareVoice,
    [switch] $VoiceTyping,
    [switch] $Dialog,
    [switch] $SettingsOnly,
    [ValidateNotNullOrEmpty()] [string] $PortableDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$out = Join-Path $root 'bin\Tests'
$src = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$options = @('/nologo','/target:exe','/platform:x64','/codepage:65001','/optimize+','/langversion:5',
    '/r:Accessibility.dll','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
    "/r:$wpf\WindowsBase.dll", "/r:$wpf\UIAutomationClient.dll", "/r:$wpf\UIAutomationTypes.dll",
    '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',
    "/resource:$root\vendor\lexicons\english-notices.txt,english-notices.txt",
    "/resource:$root\vendor\lexicons\names-notices.txt,names-notices.txt")

function Get-SpeechReference {
    $speech = Get-ChildItem -LiteralPath "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter 'System.Speech.dll' -File -Recurse | Select-Object -First 1
    if (!$speech) { throw 'System.Speech is missing.' }
    return "/r:$($speech.FullName)"
}

function Invoke-CaptionCheck([string] $Name, [string[]] $Arguments, [string] $Exe = (Join-Path $out "$Name.exe")) {
    $test = @(Join-Path $root "tests\$Name.cs")
    if ($Name -eq 'LexiconSmoke') {
        $test += (Join-Path $root 'tests\EnglishLexiconSourceSmoke.cs')
        $test += (Join-Path $root 'tests\NamesLexiconSmoke.cs')
    }
    if ($Name -eq 'PacingSmoke') {
        $test += (Join-Path $root 'tests\SongGateSmoke.cs')
        $test += (Join-Path $root 'tests\SessionSmoke.cs')
    }
    if ($Name -in 'StreamingSmoke','PortableSmoke','VoiceComparison','VoiceTypingSmoke') { $test += (Join-Path $root 'tests\SpeechSmoke.cs') }
    if ($Name -eq 'StreamingSmoke') { $test += (Join-Path $root 'tests\VoiceRecognitionSmoke.cs') }
    if ($Name -in 'VoiceSmoke','DialogSmoke','VoiceTypingSmoke') { $test += (Join-Path $root 'tests\VoiceOutputSmoke.cs') }
    & $compiler @options "/out:$exe" "/main:$Name" @src @test
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed for $Name" }
    & $exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Check failed for $Name" }
}

function Copy-TestEngine {
    $engine = Join-Path $out 'engine'
    [void][IO.Directory]::CreateDirectory($engine)
    $files = & (Join-Path $PSScriptRoot 'restore-engine.ps1') -PassThru
    Copy-Item -LiteralPath $files -Destination $engine -Force
}

if ($CompareVoice -or $VoiceTyping) {
    if ($PSBoundParameters.Count -ne 1) { throw 'Use -CompareVoice or -VoiceTyping on its own.' }
    $options += Get-SpeechReference
    Copy-TestEngine
    if ($CompareVoice) { Invoke-CaptionCheck 'VoiceComparison' }
    else { Invoke-CaptionCheck 'VoiceTypingSmoke' }
    return
}

if ($PSBoundParameters.ContainsKey('PortableDirectory')) {
    if ($Streaming -or $Dialog -or $SettingsOnly -or $PSBoundParameters.ContainsKey('ModelPath')) {
        throw 'Use -PortableDirectory on its own.'
    }
    $directory = (Get-Item -LiteralPath $PortableDirectory).FullName
    if (![IO.File]::Exists((Join-Path $directory 'portable.flag'))) {
        throw "Missing portable.flag in $directory"
    }
    foreach ($folder in 'engine','models\asr','models\translation') {
        if (![IO.Directory]::Exists((Join-Path $directory $folder))) {
            throw "Missing $folder in $directory"
        }
    }
    $options += Get-SpeechReference
    # Portable discovery is relative to the executable. Reserve only our own file.
    $probe = Join-Path $directory ("PortableSmoke-" + [Guid]::NewGuid().ToString('N') + '.exe')
    [IO.File]::Open($probe, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write).Dispose()
    try {
        Invoke-CaptionCheck -Name 'PortableSmoke' -Exe $probe
    } finally {
        if ([IO.File]::Exists($probe)) { Remove-Item -LiteralPath $probe -Force }
    }
    return
}

[void][IO.Directory]::CreateDirectory($out)
Invoke-CaptionCheck 'LexiconSmoke'
Invoke-CaptionCheck 'PersonalLexiconSmoke'
Invoke-CaptionCheck 'SettingsSmoke'
Invoke-CaptionCheck 'VoiceSmoke'
Invoke-CaptionCheck 'CleanupSmoke'
Invoke-CaptionCheck 'PacingSmoke'
Invoke-CaptionCheck 'LanguageSmoke'
Invoke-CaptionCheck 'ModelSourcesSmoke'
Invoke-CaptionCheck 'DownloadSmoke'
if ($Dialog) {
    Invoke-CaptionCheck 'LexiconDialogSmoke'
    Invoke-CaptionCheck 'DialogSmoke'
    Invoke-CaptionCheck 'OverlaySmoke'
    Invoke-CaptionCheck 'SetupSmoke'
    return
}
if ($SettingsOnly) { return }
$options += Get-SpeechReference
if (!$Streaming) { Invoke-CaptionCheck 'SpeechSmoke' }
Copy-TestEngine
if ($Streaming) { Invoke-CaptionCheck 'StreamingSmoke'; return }
if (!$PSBoundParameters.ContainsKey('ModelPath')) {
    $ModelPath = Join-Path $env:APPDATA 'com.lazytyper.desktop\local-models\polish-qwen35-4b\qwen3.5-4b-q4_k_m.gguf'
}
Invoke-CaptionCheck 'TranslationSmoke' @((Resolve-Path -LiteralPath $ModelPath).ProviderPath)

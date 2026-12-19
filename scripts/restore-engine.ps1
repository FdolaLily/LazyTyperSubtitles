[CmdletBinding()]
param(
    [string] $ArchivePath,
    [string] $OnnxArchivePath,
    [switch] $PassThru
)

$ErrorActionPreference = 'Stop'
$engine = Join-Path (Split-Path -Parent $PSScriptRoot) 'vendor\engine'
$url = 'https://github.com/ggml-org/llama.cpp/releases/download/b13494/llama-b13494-bin-win-vulkan-x64.zip'
$archiveHash = '8f818781ad7e71cd4456761a57a8dde9b070dc4ec925d8aa76fc5ba84985452f'
$onnxUrl = 'https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime/1.32.0/microsoft.ml.onnxruntime.1.32.0.nupkg'
$onnxHash = 'A9150BC2992CBBB6722070DA9910E1FFA989A8BFC67BDD5BB8E745CA755641DB'
$onnxFiles = [ordered]@{
    'onnxruntime.dll' = '348C3D29D6995EEE37E3451825EADDB7EA7400BE3AFDA6CA2286B12BC775F042'
    'onnxruntime_providers_shared.dll' = '6CAF57AC07C9CF72FB4E73C5BB0FE156F02DD60BBBD7385530C9A5654F10F950'
}

# LocalQwen uses the b13494 native ABI. Also check cached files on offline builds.
$hashes = [ordered]@{
    'mtmd.dll'             = '0FBDC041237AE070987F9B39A9CA67308F2C040BB058D1116F9414EF0E190314'
    'ggml-base.dll'        = '6101E831E01ACDC7A85F28FDE632290602D1C682FB7B9D407FFC4F32BDD2FEFD'
    'ggml-cpu-haswell.dll' = '9EB4433412F66D6AFC4CCBAC7BE02B18C9D5B1FC103A69019110511FE500E3A7'
    'ggml-cpu-x64.dll'     = '3559483E736A19E1B5ACE6920041AC24F8A442C89E2239133C9E5D545925BF7A'
    'ggml-cpu-zen4.dll'    = '32387A9D13C3BE363238145B73803024E399227DA151DAAEB519B36C3ADC998E'
    'ggml-vulkan.dll'      = 'AEE130429C3D97855142BD8B7AC48736B97BACD12A282340A0CB550E4194439A'
    'ggml.dll'             = '4C5C05F5A6182753FA0758B89B9396CC89877AA7FC5F1CCE2322B67ECB91310C'
    'libomp.dll'           = '1E4222F195D84E7355109D778E751DFE3C085E42C947F7FE3D7853181329DD40'
    'llama.dll'            = '7B9F17D1C4C14F1266B5118BF4F3413C65ADFF461FFA375599FB2A405DD55BC3'
}
$licenses = 'LICENSE-llama.cpp', 'LICENSE-LLVM-OpenMP', 'LICENSE-Silero', 'silero_vad.onnx',
    'LICENSE-ONNXRuntime', 'LICENSE-ONNXRuntime-ThirdPartyNotices.txt', 'LICENSE-ONNXRuntime-Privacy.md'
if ((Get-FileHash -LiteralPath (Join-Path $engine 'silero_vad.onnx') -Algorithm SHA256).Hash -ne '59892301a48e373121ff29ef512598b4e5ff7ebba1a461e05d490fb3c21b354b') {
    throw 'Restore the pinned Silero VAD model from the repository.'
}
foreach ($name in $licenses) {
    if (!(Test-Path -LiteralPath (Join-Path $engine $name) -PathType Leaf)) {
        throw "Restore vendor\engine\$name from the repository before building."
    }
}
function Restore-EngineFiles($Title, $SourceUrl, $PackagePath, $PackageHash, $FileHashes, $EntryPrefix) {
    $needed = foreach ($name in $FileHashes.Keys) {
        $path = Join-Path $engine $name
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $FileHashes[$name]) {
            $name
        }
    }
    if (!$needed) { return }
    $temporary = $null
    try {
        if (!$PackagePath) {
            Write-Host "Downloading $Title..."
            $temporary = [IO.Path]::GetTempFileName()
            $PackagePath = $temporary
            Invoke-WebRequest -Uri $SourceUrl -OutFile $PackagePath -UseBasicParsing
        }
        $archive = (Resolve-Path -LiteralPath $PackagePath).ProviderPath
        if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $PackageHash) {
            throw "SHA256 mismatch. Rejected $Title before extraction."
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        try {
            foreach ($name in $needed) {
                $entry = $zip.GetEntry($EntryPrefix + $name)
                if (!$entry) { throw "Missing $name in $Title." }
                $dest = Join-Path $engine $name
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest, $true)
                if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $FileHashes[$name]) {
                    throw "SHA256 mismatch for $name."
                }
            }
        } finally {
            $zip.Dispose()
        }
    } finally {
        if ($temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}
Restore-EngineFiles 'llama.cpp b13494 (Windows x64)' $url $ArchivePath $archiveHash $hashes ''
Restore-EngineFiles 'Microsoft.ML.OnnxRuntime 1.32.0 (Windows x64 CPU)' $onnxUrl $OnnxArchivePath $onnxHash $onnxFiles 'runtimes/win-x64/native/'
if ($PassThru) {
    foreach ($name in (@($hashes.Keys) + @($onnxFiles.Keys) + $licenses)) { Join-Path $engine $name }
}

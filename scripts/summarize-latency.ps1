# Summarize the timing-only CSV produced by LazyTyperSubtitles --measure.
# Each latency percentage uses its own observed count. Missing paints are
# counted by segment and never converted to an artificial zero latency.
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [string] $Path,
    [ValidateRange(0, 2147483647)]
    [double] $WarmupSec = 0
)

$ErrorActionPreference = 'Stop'

function Get-LatencySummary([double[]] $Milliseconds, [switch] $IncludeMin) {
    $values = @($Milliseconds | Sort-Object)
    $n = $values.Count
    $stats = [ordered]@{
        count = $n
        medianMs = $null
        p90Ms = $null
        sub1sCount = 0
        sub1sPct = $null
    }
    if ($IncludeMin) { $stats.minMs = if ($n) { $values[0] } else { $null } }
    if ($n) {
        $mid = [int][Math]::Floor($n / 2)
        $stats.medianMs = if ($n % 2) { $values[$mid] } else {
            ($values[$mid - 1] + $values[$mid]) / 2
        }
        # Nearest-rank percentile, with exactly 1000 ms excluded from sub-1s.
        $stats.p90Ms = $values[[int][Math]::Ceiling(0.9 * $n) - 1]
        $stats.sub1sCount = @($values | Where-Object { $_ -lt 1000 }).Count
        $stats.sub1sPct = [Math]::Round(100.0 * $stats.sub1sCount / $n, 2)
    }
    return $stats
}

function Get-SegmentSummary([object[]] $Segments) {
    $firstHan = @()
    $twoHan = @()
    $afterVoice = @()
    $afterOnset = @()
    $speechMs = 0
    $drafts = 0
    foreach ($s in $Segments) {
        $speechMs += [Math]::Max(0.0, $s.voiceEnd - $s.onset)
        $drafts += $s.previews
        if ($null -ne $s.first) { $firstHan += $s.first - $s.onset }
        if ($null -ne $s.two) { $twoHan += $s.two - $s.onset }
        if ($null -ne $s.last) {
            $afterVoice += $s.last - $s.voiceEnd
            $afterOnset += $s.last - $s.onset
        }
    }
    return [ordered]@{
        completeSegments = $Segments.Count
        speechMs = $speechMs
        partialHanPaints = $drafts
        partialHanPaintsPerSpeechMinute = if ($speechMs) { [Math]::Round(60000.0 * $drafts / $speechMs, 2) }
        withoutChinesePaint = $Segments.Count - $firstHan.Count
        withoutFinalChinesePaint = $Segments.Count - $afterVoice.Count
        onsetToFirstHan = Get-LatencySummary $firstHan
        onsetToFirstTwoHan = Get-LatencySummary $twoHan
        voiceEndToFinalPaint = Get-LatencySummary $afterVoice
        onsetToFinalPaint = Get-LatencySummary $afterOnset
    }
}

$rows = @(Import-Csv -LiteralPath $Path)
if (!$rows.Count) { throw 'Empty measurement trace.' }
foreach ($column in 'event','t','segment','onset','voiceEnd','chars','final','continuation') {
    if ($column -notin $rows[0].PSObject.Properties.Name) { throw "Missing CSV field '$column'." }
}
$ready = $rows | Where-Object { $_.event -eq 'ready' } | Select-Object -First 1
if (!$ready) { throw 'No ready event. Audio capture did not start.' }
$end = $rows | Where-Object { $_.event -eq 'end' } | Select-Object -First 1
$from = [long]$ready.t + 1000 * $WarmupSec
$until = if ($end) { [long]$end.t } else { [long]$rows[-1].t }

# Pace covers all display activity since ready, even unfinished segments.
# Only explicit change events count. Older traces cannot establish this rate.
$paceMs = [Math]::Max(0.0, $until - [long]$ready.t)
$previews = $changes = $filtered = $cleaned = 0
$previousChange = $null
$intervals = [Collections.Generic.List[double]]::new()

# Use the final step to define the cohort, including segments with no text.
# A first paint can occur much earlier, so collect paints in a second pass.
$complete = @{}
$oldLengths = @()
foreach ($row in $rows) {
    $time = [long]$row.t
    if ($time -lt [long]$ready.t -or $time -gt $until) { continue }
    switch ($row.event) {
        'paint'    { if ($row.final -eq '0') { $previews++ } }
        'filtered' { if ($row.final -eq '1') { $filtered++ } }
        'cleaned'  { if ($row.final -eq '1') { $cleaned++ } }
        'change'   {
            $changes++
            if ($null -ne $previousChange) { $intervals.Add($time - $previousChange) }
            $previousChange = $time
        }
    }
    if ($time -lt $from) { continue }
    if ($row.event -eq 'old_audio') {
        # The baseline has no onset field. chars holds the emitted clip length.
        $oldLengths += [long]$row.chars
    } elseif ($row.event -eq 'step' -and $row.final -eq '1' -and
        [long]$row.onset -ge $from -and [long]$row.onset -le $time) {
        $complete[$row.segment] = [pscustomobject]@{
            onset = [long]$row.onset
            voiceEnd = [long]$row.voiceEnd
            continuation = $row.continuation -eq '1'
            first = $null
            two = $null
            last = $null
            previews = 0
        }
    }
}
foreach ($row in $rows) {
    # A matching final caption may already be on screen, without a repaint.
    if ($row.event -ne 'paint' -and !($row.event -eq 'confirmed' -and $row.final -eq '1')) { continue }
    if ([int]$row.chars -lt 1) { continue }
    $s = $complete[$row.segment]
    $time = [long]$row.t
    if (!$s -or $time -lt $s.onset -or $time -gt $until) { continue }
    if ($row.event -eq 'paint' -and $row.final -eq '0') { $s.previews++ }
    if ($null -eq $s.first -or $time -lt $s.first) { $s.first = $time }
    if ([int]$row.chars -ge 2 -and ($null -eq $s.two -or $time -lt $s.two)) { $s.two = $time }
    if ($row.final -eq '1' -and ($null -eq $s.last -or $time -lt $s.last)) { $s.last = $time }
}

$segments = @($complete.Values)
[ordered]@{
    readyMs = [long]$ready.t
    warmupSec = $WarmupSec
    measurementStartMs = $from
    measurementEndMs = $until
    durationMs = [Math]::Max(0.0, $until - $from)
    traceEnded = [bool]$end
    all = Get-SegmentSummary $segments
    natural = Get-SegmentSummary @($segments | Where-Object { !$_.continuation })
    continuation = Get-SegmentSummary @($segments | Where-Object { $_.continuation })
    oldAudioLength = Get-LatencySummary $oldLengths
    pace = [ordered]@{
        durationMs = $paceMs
        previewCount = $previews
        previewsPerMinute = if ($paceMs) { [Math]::Round(60000.0 * $previews / $paceMs, 2) }
        changeCount = $changes
        changesPerMinute = if ($paceMs -and $changes) { [Math]::Round(60000.0 * $changes / $paceMs, 2) }
        changeInterval = Get-LatencySummary $intervals.ToArray() -IncludeMin
        filteredFinalCount = $filtered
        cleanedFinalCount = $cleaned
    }
} | ConvertTo-Json -Depth 5

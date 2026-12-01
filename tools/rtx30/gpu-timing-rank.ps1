param([string]$Log, [int]$MinDraws = 2000, [int]$Top = 40)
# Ranks the card's time per pipeline from a timing run (VICTORY_GPU_TIMING=1 with VICTORY_D3D12_DRED=1, diagnostics build).
# Each frame-rate line is followed by up to 40 lines "the card's time by command (timing run): X ms a frame in N commands
# a frame, the longest Y ms: <what>". Only the blocks after frame-rate lines with at least $MinDraws draws a frame count.
$esc = [char]27
$sum = @{}; $cnt = @{}; $longest = @{}; $kinds = @{}
$blocks = 0; $inBlock = $false; $totals = New-Object System.Collections.Generic.List[double]
foreach ($l in [IO.File]::ReadLines($Log)) {
    if ($l.IndexOf('victory_gpu') -lt 0) { continue }
    $t = $l -replace "$esc\[[0-9;]*m", ''
    if ($t -match 'host: [\d.]+ fps, [\d.]+ ms/frame .*?, (\d+) draws/frame') {
        $inBlock = ([int]$matches[1] -ge $MinDraws)
        if ($inBlock) { $blocks++ }
        continue
    }
    if (-not $inBlock) { continue }
    if ($t -match "the card's time by command \(timing run\), all \d+ kinds together: ([\d.]+) ms a frame; by first word: (.*)$") {
        $totals.Add([double]$matches[1])
        foreach ($part in ($matches[2] -split ', ')) {
            if ($part -match '^(\S+) ([\d.]+) ms in') { $k = $matches[1]; $kinds[$k] = [double]$kinds[$k] + [double]$matches[2] }
        }
        continue
    }
    if ($t -match "the card's time by command \(timing run\): ([\d.]+) ms a frame in ([\d.]+) commands a frame, the longest ([\d.]+) ms: (.*)$") {
        $what = $matches[4].Trim()
        $sum[$what] = [double]$sum[$what] + [double]$matches[1]
        $cnt[$what] = [double]$cnt[$what] + [double]$matches[2]
        $longest[$what] = [math]::Max([double]$longest[$what], [double]$matches[3])
    }
}
if ($blocks -eq 0) { "no timing blocks after frame lines with $MinDraws draws or more"; return }
$avgTotal = ($totals | Measure-Object -Average).Average
"timing blocks: $blocks (frame lines with >= $MinDraws draws); the card's time by command, all kinds: {0:N1} ms a frame on average" -f $avgTotal
"by first word (ms a frame, averaged over the blocks): " + (($kinds.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { "{0} {1:N1}" -f $_.Key, ($_.Value / $blocks) }) -join ', ')
""
"{0,8} {1,6} {2,8} {3,9}  {4}" -f 'ms/frame', 'share', 'cmds/fr', 'longest', 'pipeline'
$sum.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First $Top | ForEach-Object {
    $ms = $_.Value / $blocks
    "{0,8:N2} {1,5:N1}% {2,8:N1} {3,9:N2}  {4}" -f $ms, (100 * $ms / $avgTotal), ($cnt[$_.Key] / $blocks), $longest[$_.Key], $_.Key
}

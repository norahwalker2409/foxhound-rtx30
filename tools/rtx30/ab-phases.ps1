param([string]$Log, [int]$MinFrames = 20)
# Reads the built-in A/B lines (VICTORY_AB=<seconds>,<switch>,..., diagnostics build): "A/B phase N bits B on [..]:
# F frames, mean X ms, median Y, p90 Z, D draws a frame". For each switch, every phase with it on is set against the
# phases right next to it in the cycle that differ in that switch alone (the same scene, seconds apart).
$esc = [char]27
$ph = New-Object System.Collections.Generic.List[object]
$names = $null
foreach ($l in [IO.File]::ReadLines($Log)) {
    if ($l.IndexOf('A/B phase') -lt 0) {
        if ($null -eq $names -and $l -match 'VICTORY_AB=([^ ]+)') { $names = ($matches[1] -split ',') | Select-Object -Skip 1 }
        continue
    }
    $t = $l -replace "$esc\[[0-9;]*m", ''
    if ($t -match 'A/B phase (\d+) bits (\d+) on \[([^\]]*)\]: (\d+) frames, mean ([\d.]+) ms, median ([\d.]+), p90 ([\d.]+), (\d+) draws') {
        $ph.Add([pscustomobject]@{ n = [int]$matches[1]; bits = [int]$matches[2]; frames = [int]$matches[4]; mean = [double]$matches[5]; median = [double]$matches[6]; p90 = [double]$matches[7]; draws = [int]$matches[8] })
    }
}
if ($ph.Count -eq 0) { 'no A/B phase lines'; return }
"switches: $($names -join ', ')"
"phases: $($ph.Count) (with >= $MinFrames frames: $(@($ph | Where-Object { $_.frames -ge $MinFrames }).Count))"
'{0,5} {1,4} {2,6} {3,8} {4,8} {5,8} {6,6}' -f 'phase', 'bits', 'frames', 'mean', 'median', 'p90', 'draws'
foreach ($p in $ph) { '{0,5} {1,4} {2,6} {3,8:N1} {4,8:N1} {5,8:N1} {6,6}' -f $p.n, $p.bits, $p.frames, $p.mean, $p.median, $p.p90, $p.draws }
$byN = @{}; foreach ($p in $ph) { if ($p.frames -ge $MinFrames) { $byN[$p.n] = $p } }
$count = if ($names) { $names.Count } else { 1 }
$cycle = [math]::Pow(2, $count)
for ($s = 0; $s -lt $count; $s++) {
    $d = @(); $dm = @(); $dp = @()
    foreach ($p in $byN.Values) {
        if ((($p.bits -shr $s) -band 1) -ne 1) { continue }
        # The nearest phases before and after whose bits differ in switch s alone.
        $near = @($byN.Values | Where-Object { $_.bits -eq ($p.bits -bxor (1 -shl $s)) -and [math]::Abs($_.n - $p.n) -lt $cycle } )
        if ($near.Count -eq 0) { continue }
        $off = ($near | Measure-Object median -Average).Average
        $offMean = ($near | Measure-Object mean -Average).Average
        $offP90 = ($near | Measure-Object p90 -Average).Average
        $d += $p.median / $off - 1; $dm += $p.mean / $offMean - 1; $dp += $p.p90 / $offP90 - 1
    }
    if ($d.Count -gt 0) {
        $sorted = $d | Sort-Object
        "{0}: on against off nearby, {1} phases: frame time median {2:+0.0;-0.0}% (mean of phases), its median {3:+0.0;-0.0}%; mean frame {4:+0.0;-0.0}%; p90 {5:+0.0;-0.0}%; better in {6} of {1}" -f $(if ($names) { $names[$s] } else { "switch $s" }), $d.Count, (100 * ($d | Measure-Object -Average).Average), (100 * $sorted[[int][math]::Floor($sorted.Count / 2)]), (100 * ($dm | Measure-Object -Average).Average), (100 * ($dp | Measure-Object -Average).Average), @($d | Where-Object { $_ -lt 0 }).Count
    }
}
"(negative = shorter frames with the switch on)"

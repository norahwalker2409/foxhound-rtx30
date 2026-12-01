param([string]$Log, [int]$MinDraws = 1500)
# Compares the four barrier experiments of one run with VICTORY_BARRIER_CYCLE (diagnostics build): each frame-rate line
# goes to the experiment that was on when it was written; the first line after each change is left out (its interval
# holds both).
$esc = [char]27
$changes = New-Object System.Collections.Generic.List[object]
$lines = New-Object System.Collections.Generic.List[object]
foreach ($l in [IO.File]::ReadLines($Log)) {
    if ($l.IndexOf('victory_gpu') -lt 0) { continue }
    $t = $l -replace "$esc\[[0-9;]*m", ''
    if ($t -match '^(\S+)Z .*barrier experiment now \(VICTORY_BARRIER_CYCLE\) test=(\d) name="?(\w+)"?') {
        $changes.Add([pscustomobject]@{ at = [datetime]$matches[1]; test = [int]$matches[2]; name = $matches[3] }); continue
    }
    if ($t -match '^(\S+)Z .*host: ([\d.]+) fps, ([\d.]+) ms/frame \(([\d.]+) preparing: .*?; ([\d.]+) on the GPU; ([\d.]+) copying back [^)]*\), (\d+) draws/frame') {
        $lines.Add([pscustomobject]@{ at = [datetime]$matches[1]; fps = [double]$matches[2]; ms = [double]$matches[3]; prep = [double]$matches[4]; gpu = [double]$matches[5]; draws = [int]$matches[7] })
    }
}
if ($changes.Count -eq 0) { "no 'barrier experiment now' lines: was VICTORY_BARRIER_CYCLE set (diagnostics build)?"; return }
$names = @('none', 'groups', 'indirect', 'both')
$by = @{ 0 = @(); 1 = @(); 2 = @(); 3 = @() }
$prevLine = $null
foreach ($fl in $lines) {
    $c = $changes | Where-Object { $_.at -le $fl.at } | Select-Object -Last 1
    if ($null -ne $c -and $fl.draws -ge $MinDraws) {
        # Left out when a change fell between the line before and this one.
        $mixed = $null -ne $prevLine -and ($changes | Where-Object { $_.at -gt $prevLine.at -and $_.at -le $fl.at })
        if (-not $mixed) { $by[$c.test] += $fl }
    }
    $prevLine = $fl
}
function Get-Med($v) { $s = @($v | Sort-Object); if ($s.Count -eq 0) { return [double]::NaN }; $s[[int][math]::Floor($s.Count / 2)] }
$base = Get-Med ($by[0] | ForEach-Object fps)
"changes logged: $($changes.Count); frame lines with >= $MinDraws draws used per experiment (first after a change left out)"
"{0,-9} {1,5} {2,9} {3,8} {4,8} {5,8} {6,7}  {7}" -f 'test', 'lines', 'fps(med)', 'vs none', 'ms/frm', 'GPU ms', 'prep', 'draws(med)'
foreach ($i in 0..3) {
    $b = $by[$i]
    if ($b.Count -eq 0) { "{0,-9} {1,5}" -f $names[$i], 0; continue }
    $f = Get-Med ($b | ForEach-Object fps)
    "{0,-9} {1,5} {2,9:N1} {3,7:N0}% {4,8:N1} {5,8:N1} {6,7:N1}  {7}" -f $names[$i], $b.Count, $f, (100 * ($f / $base - 1)), (Get-Med ($b | ForEach-Object ms)), (Get-Med ($b | ForEach-Object gpu)), (Get-Med ($b | ForEach-Object prep)), (Get-Med ($b | ForEach-Object draws))
}

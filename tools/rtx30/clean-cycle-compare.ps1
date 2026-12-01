param([string]$Log, [int]$MinDraws = 1500)
# Compares VICTORY_BARRIER_CLEAN off and on in one run (VICTORY_BARRIER_CLEAN_CYCLE, diagnostics build): frame-rate lines go
# to the state that was on when written, the first after each change is left out; the title's waits (met, recorded, left
# out) are summed per state from their lines.
$esc = [char]27
$changes = New-Object System.Collections.Generic.List[object]
$lines = New-Object System.Collections.Generic.List[object]
$waits = New-Object System.Collections.Generic.List[object]
foreach ($l in [IO.File]::ReadLines($Log)) {
    if ($l.IndexOf('victory_gpu') -lt 0) { continue }
    $t = $l -replace "$esc\[[0-9;]*m", ''
    if ($t -match '^(\S+)Z .*barrier clean now \(VICTORY_BARRIER_CLEAN_CYCLE\) on=(true|false)') {
        $changes.Add([pscustomobject]@{ at = [datetime]$matches[1]; on = ($matches[2] -eq 'true') }); continue
    }
    if ($t -match "^(\S+)Z .*the title's waits for shader writes .* seconds=([\d.]+) met=(\d+) recorded=(\d+) left_out=(\d+)") {
        $waits.Add([pscustomobject]@{ at = [datetime]$matches[1]; met = [int]$matches[3]; rec = [int]$matches[4]; out = [int]$matches[5] }); continue
    }
    if ($t -match '^(\S+)Z .*host: ([\d.]+) fps, ([\d.]+) ms/frame \(([\d.]+) preparing: .*?; ([\d.]+) on the GPU; ([\d.]+) copying back [^)]*\), (\d+) draws/frame') {
        $lines.Add([pscustomobject]@{ at = [datetime]$matches[1]; fps = [double]$matches[2]; ms = [double]$matches[3]; prep = [double]$matches[4]; gpu = [double]$matches[5]; draws = [int]$matches[7] })
    }
}
if ($changes.Count -eq 0) { "no 'barrier clean now' lines: was VICTORY_BARRIER_CLEAN_CYCLE set (diagnostics build)?"; return }
function Get-State($at) { $c = $changes | Where-Object { $_.at -le $at } | Select-Object -Last 1; if ($null -eq $c) { $null } else { $c.on } }
$by = @{ 'off' = @(); 'on' = @() }
$prev = $null
foreach ($fl in $lines) {
    $s = Get-State $fl.at
    $mixed = $null -ne $prev -and ($changes | Where-Object { $_.at -gt $prev.at -and $_.at -le $fl.at })
    if ($null -ne $s -and -not $mixed -and $fl.draws -ge $MinDraws) { $by[$(if ($s) { 'on' } else { 'off' })] += $fl }
    $prev = $fl
}
# A waits line counts the period before it: the state of its middle.
$w = @{ 'off' = @(0, 0, 0); 'on' = @(0, 0, 0) }
foreach ($x in $waits) { $s = Get-State ($x.at.AddSeconds(-1)); if ($null -eq $s) { continue }; $k = $(if ($s) { 'on' } else { 'off' }); $w[$k][0] += $x.met; $w[$k][1] += $x.rec; $w[$k][2] += $x.out }
function Get-Med($v) { $s = @($v | Sort-Object); if ($s.Count -eq 0) { return [double]::NaN }; $s[[int][math]::Floor($s.Count / 2)] }
$base = Get-Med ($by['off'] | ForEach-Object fps)
"changes: $($changes.Count); frame lines with >= $MinDraws draws (first after a change left out)"
"{0,-4} {1,5} {2,9} {3,8} {4,8} {5,8} {6,7} {7,7}   {8}" -f 'mode', 'lines', 'fps(med)', 'vs off', 'ms/frm', 'GPU ms', 'prep', 'draws', 'title waits: met / waited on the card / left out'
foreach ($k in 'off', 'on') {
    $b = $by[$k]
    if ($b.Count -eq 0) { "{0,-4} {1,5}" -f $k, 0; continue }
    $f = Get-Med ($b | ForEach-Object fps)
    "{0,-4} {1,5} {2,9:N1} {3,7:N0}% {4,8:N1} {5,8:N1} {6,7:N1} {7,7}   {8} / {9} / {10}" -f $k, $b.Count, $f, (100 * ($f / $base - 1)), (Get-Med ($b | ForEach-Object ms)), (Get-Med ($b | ForEach-Object gpu)), (Get-Med ($b | ForEach-Object prep)), (Get-Med ($b | ForEach-Object draws)), $w[$k][0], $w[$k][1], $w[$k][2]
}
"--- pairs: each 'on' line against the 'off' lines next to it in time (same place if you stood still) ---"
foreach ($x in $by['on']) {
    $near = $by['off'] | Sort-Object { [math]::Abs(($_.at - $x.at).TotalSeconds) } | Select-Object -First 2
    if ($near) { "{0}  on {1,5} fps ({2} draws)   off nearby {3}" -f $x.at.ToString('HH:mm:ss'), $x.fps, $x.draws, (($near | ForEach-Object { "{0} fps ({1})" -f $_.fps, $_.draws }) -join ', ') }
}

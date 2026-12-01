param([string]$Log, [int]$MinDraws = 1500, [ValidateSet('clean', 'content')][string]$Switch = 'clean')
# Per-phase medians for a VICTORY_BARRIER_CLEAN_CYCLE run (diagnostics build), and each 'on' phase against the mean of the
# 'off' phases right before and after it, which cancels a slow drift of the scene.
$esc = [char]27
$changeLine = '^(\S+)Z .*barrier ' + $Switch + ' now \(VICTORY_BARRIER_' + $Switch.ToUpper() + '_CYCLE\) on=(true|false)'
$ch = New-Object System.Collections.Generic.List[object]
$fr = New-Object System.Collections.Generic.List[object]
foreach ($l in [IO.File]::ReadLines($Log)) {
    if ($l.IndexOf('victory_gpu') -lt 0) { continue }
    $t = $l -replace "$esc\[[0-9;]*m", ''
    if ($t -match $changeLine) {
        $ch.Add([pscustomobject]@{ at = [datetime]$matches[1]; on = ($matches[2] -eq 'true') }); continue
    }
    if ($t -match '^(\S+)Z .*host: ([\d.]+) fps, ([\d.]+) ms/frame \(([\d.]+) preparing: .*?; ([\d.]+) on the GPU; ([\d.]+) copying back [^)]*\), (\d+) draws/frame') {
        $fr.Add([pscustomobject]@{ at = [datetime]$matches[1]; fps = [double]$matches[2]; ms = [double]$matches[3]; prep = [double]$matches[4]; gpu = [double]$matches[5]; back = [double]$matches[6]; draws = [int]$matches[7] })
    }
}
function Get-Med($v) { $s = @($v | Sort-Object); if ($s.Count -eq 0) { return [double]::NaN }; $s[[int][math]::Floor($s.Count / 2)] }
$ph = @()
for ($i = 0; $i -lt $ch.Count; $i++) {
    $at = $ch[$i].at; $end = $(if ($i + 1 -lt $ch.Count) { $ch[$i + 1].at } else { [datetime]::MaxValue })
    $xs = @($fr | Where-Object { $_.at -gt $at -and $_.at -le $end })
    if ($xs.Count -gt 0) { $xs = @($xs | Select-Object -Skip 1) }  # the first line after a change mixes both states
    $xs = @($xs | Where-Object { $_.draws -ge $MinDraws })
    if ($xs.Count -eq 0) { continue }
    $ph += [pscustomobject]@{ at = $at; on = $ch[$i].on; n = $xs.Count; fps = (Get-Med ($xs | ForEach-Object fps)); ms = (Get-Med ($xs | ForEach-Object ms)); prep = (Get-Med ($xs | ForEach-Object prep)); gpu = (Get-Med ($xs | ForEach-Object gpu)); back = (Get-Med ($xs | ForEach-Object back)); draws = (Get-Med ($xs | ForEach-Object draws)) }
}
"{0,-8} {1,-4} {2,2} {3,5} {4,6} {5,5} {6,5} {7,5} {8,6}" -f 'start', 'mode', 'n', 'fps', 'ms', 'prep', 'gpu', 'back', 'draws'
foreach ($p in $ph) { "{0,-8} {1,-4} {2,2} {3,5:N1} {4,6:N1} {5,5:N1} {6,5:N1} {7,5:N1} {8,6}" -f $p.at.ToString('HH:mm:ss'), $(if ($p.on) { 'on' } else { 'off' }), $p.n, $p.fps, $p.ms, $p.prep, $p.gpu, $p.back, $p.draws }
"--- each 'on' phase against the mean of the 'off' phases right before and after ---"
$g = @(); $gg = @(); $gm = @(); $gp = @()
for ($i = 0; $i -lt $ph.Count; $i++) {
    $p = $ph[$i]; if (-not $p.on) { continue }
    $nb = @(); if ($i -gt 0 -and -not $ph[$i - 1].on) { $nb += $ph[$i - 1] }; if ($i + 1 -lt $ph.Count -and -not $ph[$i + 1].on) { $nb += $ph[$i + 1] }
    if ($nb.Count -lt 2) { continue }
    $f0 = ($nb | Measure-Object fps -Average).Average; $g0 = ($nb | Measure-Object gpu -Average).Average; $m0 = ($nb | Measure-Object ms -Average).Average; $p0 = ($nb | Measure-Object prep -Average).Average; $d0 = ($nb | Measure-Object draws -Average).Average
    $g += $p.fps / $f0 - 1; $gg += $p.gpu / $g0 - 1; $gm += $p.ms / $m0 - 1; $gp += $p.prep / $p0 - 1
    "{0}  fps {1,5:N1} vs {2,5:N1} ({3,6:+0.0;-0.0}%)  gpu {4,5:N1} vs {5,5:N1} ({6,6:+0.0;-0.0}%)  prep {7,5:N1} vs {8,5:N1}  draws {9,6} vs {10,6:N0}" -f $p.at.ToString('HH:mm:ss'), $p.fps, $f0, (100 * ($p.fps / $f0 - 1)), $p.gpu, $g0, (100 * ($p.gpu / $g0 - 1)), $p.prep, $p0, $p.draws, $d0
}
if ($g.Count -gt 0) {
    "phases {0}: fps mean {1:+0.0;-0.0}% (median {2:+0.0;-0.0}%), GPU ms {3:+0.0;-0.0}%, prep {4:+0.0;-0.0}%, ms/frame {5:+0.0;-0.0}%; fps better in {6} of {0}" -f $g.Count, (100 * ($g | Measure-Object -Average).Average), (100 * (Get-Med $g)), (100 * ($gg | Measure-Object -Average).Average), (100 * ($gp | Measure-Object -Average).Average), (100 * ($gm | Measure-Object -Average).Average), @($g | Where-Object { $_ -gt 0 }).Count
}

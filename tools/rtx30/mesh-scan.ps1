param([string]$Dir = (Join-Path $env:LOCALAPPDATA 'victory\cache\shaders'))
# Reads every cached translation (VSH1: stage word, DXIL container) of a mesh program (stage index 6) and tallies the
# declared mesh state from its PSV0 part: threads, the vertex and primitive maxima, and the output bytes the maxima reserve
# (4 bytes a component of every vertex and primitive element, the maxima rounded up to 32, as the validator counts).
$rows = New-Object System.Collections.Generic.List[object]
$files = [IO.Directory]::EnumerateFiles($Dir, '*', [IO.SearchOption]::AllDirectories)
$seen = 0
foreach ($f in $files) {
    $seen++
    $fs = [IO.File]::OpenRead($f)
    try {
        $head = New-Object byte[] 8
        if ($fs.Read($head, 0, 8) -lt 8) { continue }
        if ([Text.Encoding]::ASCII.GetString($head, 0, 4) -ne 'VSH1') { continue }
        if ([BitConverter]::ToUInt32($head, 4) -ne 6) { continue }
    } finally { $fs.Dispose() }
    $b = [IO.File]::ReadAllBytes($f)
    $dxLen = [BitConverter]::ToUInt32($b, 8); $c = 12
    if ([Text.Encoding]::ASCII.GetString($b, $c, 4) -ne 'DXBC') { continue }
    $parts = [BitConverter]::ToUInt32($b, $c + 28)
    $psv = -1
    for ($i = 0; $i -lt $parts; $i++) {
        $off = $c + [BitConverter]::ToUInt32($b, $c + 32 + 4 * $i)
        if ([Text.Encoding]::ASCII.GetString($b, $off, 4) -eq 'PSV0') { $psv = $off + 8; break }
    }
    if ($psv -lt 0) { continue }
    $infoSize = [BitConverter]::ToUInt32($b, $psv); $info = $psv + 4
    $shared = [BitConverter]::ToUInt32($b, $info)
    $maxV = [BitConverter]::ToUInt16($b, $info + 12); $maxP = [BitConverter]::ToUInt16($b, $info + 14)
    $nIn = $b[$info + 28]; $nOut = $b[$info + 29]; $nPrim = $b[$info + 30]
    $tx = [BitConverter]::ToUInt32($b, $info + 36); $ty = [BitConverter]::ToUInt32($b, $info + 40); $tz = [BitConverter]::ToUInt32($b, $info + 44)
    $p = $info + $infoSize
    $nb = [BitConverter]::ToUInt32($b, $p); $p += 4
    if ($nb -gt 0) { $bs = [BitConverter]::ToUInt32($b, $p); $p += 4 + $nb * $bs }
    $sl = [BitConverter]::ToUInt32($b, $p); $p += 4 + $sl
    $ni = [BitConverter]::ToUInt32($b, $p); $p += 4 + 4 * $ni
    $vs = 0; $ps = 0
    $ne = $nIn + $nOut + $nPrim
    if ($ne -gt 0) {
        $es = [BitConverter]::ToUInt32($b, $p); $p += 4
        for ($k = 0; $k -lt $ne; $k++) {
            $cols = $b[$p + $k * $es + 10] -band 0x0f
            if ($k -ge $nIn -and $k -lt $nIn + $nOut) { $vs += $cols } elseif ($k -ge $nIn + $nOut) { $ps += $cols }
        }
    }
    $al = { param($n) [math]::Ceiling($n / 32) * 32 }
    $bytes = 4 * ($vs * (& $al $maxV) + $ps * (& $al $maxP))
    $rows.Add([pscustomobject]@{ threads = $tx * $ty * $tz; maxV = $maxV; maxP = $maxP; vScalars = $vs; pScalars = $ps; outKB = [math]::Round($bytes / 1024, 1); sharedKB = [math]::Round($shared / 1024, 1); file = [IO.Path]::GetFileName($f) })
}
"files read: $seen; mesh translations: $($rows.Count)"
"--- by threads / maxima ---"
$rows | Group-Object threads, maxV, maxP | Sort-Object Count -Descending | Select-Object -First 15 | ForEach-Object { "{0,5}x  {1}" -f $_.Count, $_.Name }
"--- output bytes the maxima reserve (KB), with group-shared ---"
$rows | Group-Object { [math]::Floor($_.outKB / 4) * 4 } | Sort-Object { [double]$_.Name } | ForEach-Object { "{0,5}x  {1,3}-{2,3} KB  shared median {3} KB" -f $_.Count, $_.Name, ([double]$_.Name + 4), (($_.Group | Sort-Object sharedKB)[[int][math]::Floor($_.Count / 2)].sharedKB) }
"--- vertex scalars (outputs per vertex) ---"
$rows | Group-Object vScalars | Sort-Object { [int]$_.Name } | ForEach-Object { "{0,5}x  {1} scalars" -f $_.Count, $_.Name }

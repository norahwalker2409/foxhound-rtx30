# Builds the Onyx launcher (launcher\Launcher.cs) into target\launcher\Onyx.exe with the C# compiler of the
# .NET Framework that Windows 10 and 11 have; nothing to install.
#   .\scripts\build-launcher.ps1
#   .\scripts\build-launcher.ps1 -Package     also builds victory.exe (profile dist: one optimized unit, x86-64-v3; without this PC's paths in it)
#                                             and puts both, a README.txt and the licence into
#                                             target\onyx-windows-x64 and its .zip
#   -Unlocker <MFGUnlocker-v1.7.2.zip>        also puts MFG Unlocker (dashdogy, MIT) in as winmm.dll, with its licence
#   -Profile <folder>                         also puts a title profile (profile.toml and its table files) in as profile\,
#                                             which the launcher installs by itself when no profile is loaded
param([switch]$Package, [string]$Unlocker, [string]$Profile)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "No $csc (the .NET Framework 4 compiler)." }
$out = Join-Path $repo 'target\launcher'
New-Item -ItemType Directory -Force $out | Out-Null
$exe = Join-Path $out 'Onyx.exe'
& $csc -nologo -target:winexe -platform:x64 -optimize+ "-out:$exe" -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll (Join-Path $repo 'launcher\Launcher.cs')
if ($LASTEXITCODE -ne 0) { throw 'the launcher did not compile' }
"built $exe"
if ($Package) {
    # The layer, built here so that no path of this PC is left in the program (the compiler writes source paths
    # into it for its error messages): into a target folder of its own, so the usual one keeps its build.
    # CARGO_ENCODED_RUSTFLAGS and not RUSTFLAGS: cargo splits RUSTFLAGS at spaces, so a user name or a checkout
    # path with a space in it reaches the compiler in pieces ("--remap-path-prefix must contain '=' between FROM
    # and TO"). The encoded form is split at U+001F instead, which no path can hold, so the paths arrive whole.
    $sep = [char]0x1f
    $env:CARGO_ENCODED_RUSTFLAGS = "--remap-path-prefix=$($env:USERPROFILE)=~${sep}--remap-path-prefix=$repo=.${sep}-C${sep}target-cpu=x86-64-v3"
    Push-Location $repo
    # (cargo writes its progress to the error stream: that must not end this script)
    $ErrorActionPreference = 'Continue'
    try { & cargo build --profile dist --locked -p victory --target-dir (Join-Path $repo 'target\dist'); $built = $LASTEXITCODE }
    finally { Pop-Location; Remove-Item Env:CARGO_ENCODED_RUSTFLAGS; $ErrorActionPreference = 'Stop' }
    if ($built -ne 0) { throw 'the layer did not build' }
    $victory = Join-Path $repo 'target\dist\dist\victory.exe'
    $dir = Join-Path $repo 'target\onyx-windows-x64'
    Remove-Item -Recurse -Force $dir -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item $exe, $victory $dir
    Copy-Item (Join-Path $repo 'launcher\README.txt') $dir
    # MFG Unlocker (third party, MIT): its release zip as published, its DLL under the name a program loads early.
    if ($Unlocker) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $z = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Unlocker))
        try { [IO.Compression.ZipFileExtensions]::ExtractToFile($z.GetEntry('MFGUnlocker.dll'), (Join-Path $dir 'winmm.dll'), $true) } finally { $z.Dispose() }
        Copy-Item (Join-Path $repo 'launcher\MFG-Unlocker-LICENSE.txt') $dir
    }
    if ($Profile) {
        if (-not (Test-Path (Join-Path $Profile 'profile.toml'))) { throw "No profile.toml in $Profile." }
        $pd = Join-Path $dir 'profile'
        New-Item -ItemType Directory -Force $pd | Out-Null
        Copy-Item (Join-Path $Profile '*') $pd
    }
    Copy-Item (Join-Path $repo 'LICENSE') $dir
    Copy-Item (Join-Path $repo 'THIRD_PARTY_NOTICES.md') $dir
    # Windows-10-Patch: the Agility SDK runtime beside victory.exe (see apps\victory\src\agility.rs)
    $agility = Join-Path $repo 'agility\D3D12'
    if (Test-Path $agility) { Copy-Item -Recurse $agility $dir }
    $zip = "$dir.zip"
    Remove-Item $zip -ErrorAction SilentlyContinue
    Compress-Archive -Path (Join-Path $dir '*') -DestinationPath $zip
    Get-ChildItem $dir, $zip | ForEach-Object { '{0,12:N0}  {1}  {2}' -f $_.Length, (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name }
}

# Onyx

**Onyx is a build of the [foxhound](https://github.com/readmet3xt-lab/foxhound) compatibility layer (v0.8.2,
GPL-3.0-or-later) with a launcher of its own, tuned for PCs where the graphics card itself is the limit (GeForce
RTX 30 class).** It is developed from foxhound: `victory.exe` is foxhound's layer with the changes listed below, and
`Onyx.exe` is foxhound's launcher, renamed and reworked. It is not made or endorsed by foxhound's authors; report
problems of Onyx here, not upstream.

Tested on one PC: RTX 3060 12 GB, Core i5-13500, 32 GB DDR4, Windows 11. Not tested on other hardware yet (a 6 GB
laptop card and 16 GB of RAM are the next to try).

## What Onyx changes

- **Presets in the launcher: Auto, Low, Medium, High** (or Custom). Each sets only settings that ran in play on the
  test PC. **Auto** (where a new install starts) looks at the graphics card at every start and takes the preset
  that suits it, so a copy moved to another PC follows that PC; settings taken over from foxhound stay Custom.

  | Preset | For | Settings |
  |---|---|---|
  | Low | 6-8 GB cards, laptops, 16 GB of RAM | Series S profile, DLSS Performance with model E, smaller textures on cards under 8.5 GB, the title's 30 fps |
  | Medium | 8-12 GB cards (RTX 3060 class) | Series S profile, DLSS Quality with model K, the title's 30 fps |
  | High | 12 GB and more (RTX 4070 class and up) | Series X profile at 1440p, DLSS Balanced, up to 60 fps |

- **DLSS frame generation on RTX 20/30, 3x by default:** the release zip carries MFG Unlocker (third party,
  below) as `winmm.dll`, so a new install on these cards starts with **DLSS 3x**. Presets do not change frame
  generation; also offered: DLSS 2x, AMD FSR 3 2x, Lossless Scaling, Off (to see the rendered frame rate).
- **No keep-awake loop on cards that are the limit:** on the RTX 3060 frames were 2-3 ms shorter without it, and
  the card draws less power.
- **Aliased textures copied texture to texture** (after ProjectLeonida/mandy), checked bit for bit on the card.
- **Light cards send each part of a frame alone** (`VICTORY_JOIN_PARTS=1`): 8-10 % shorter frames on the RTX 3060.
- **Smaller textures for small cards** ("Texture size", Auto: up to 1024 pixels under 6.5 GB of card memory, 2048
  under 8.5 GB).
- **Its own settings folder,** `%LOCALAPPDATA%\onyx`; a foxhound launcher's settings on the same PC are taken
  over at the first start. Shader and pipeline caches and the game's saves stay shared with foxhound
  (`%LOCALAPPDATA%\victory`, the same translator), so there is no new 40-minute warm-up.
- Experimental, off unless set in *Further switches*: `CUT_SHADOWS=1` (no shadows, 5-7 % shorter frames),
  `SHADOW_RES=1024|1280|1536|2048` and `LOW_VOLUMETRIC=1` (the title's shadow map and volumetric sizes; not tested
  in play), `SKIP_NAMES=<names>`.

## How fast it is

| RTX 3060 12 GB, preset Medium | Rendered frames a second |
|---|---|
| Busy streets | 13-16 |
| Quiet places | 26-28 |
| With DLSS 3x through MFG Unlocker | 10-14 rendered, 33-42 shown |

30 rendered frames a second in the busy city is not reached on these cards, by this build or by the other ports
of the game (ProjectLeonida/mandy reports 16-18 on an RTX 4060 Ti). The card's time goes to the translated shaders
of 6,000-9,000 draws a frame, with no single place to fix; the measurements are in
[docs/rtx30-status.md](docs/rtx30-status.md). Lower resolutions add little (about one frame a second for DLSS
Performance against Quality), and the title's own settings file does not change what the Xbox build draws.

## Quick start

1. Download the release zip and unpack it, for example to `D:\Onyx`.
2. Start `Onyx.exe` and choose the folder of your own copy of the title (version 1.0.2.1).
3. NVIDIA cards: set the folder of NVIDIA's Streamline SDK (`bin\x64`) for DLSS.
4. Leave the preset on Auto (or pick one) and press Play. The first start translates the title's shaders
   (minutes; much longer if no earlier foxhound build has filled the cache on this PC).

Everything else (requirements, keys, switches) is as in foxhound's README below.

**Included, third party: MFG Unlocker** v1.7.2 by dashdogy ([github.com/dashdogy/MFG-Unlocker](https://github.com/dashdogy/MFG-Unlocker),
MIT, not signed, not ours): the release zip's `winmm.dll` is its `MFGUnlocker.dll` as published (SHA-256
`a9b1c017…f28f`, from its release `MFGUnlocker-v1.7.2.zip`), with its licence in `MFG-Unlocker-LICENSE.txt`. It
lets DLSS frame generation run on RTX 20/30 (DLSS on). Delete `winmm.dll` to go without it. Generated frames look
smoother but do not make the game respond faster, and at these frame rates they show artefacts in fast camera
turns. On RTX 40/50 the cards' own DLSS frame generation is used; the file does nothing there.

Known: black textures on NVIDIA in some places (upstream issue #105) are not fixed here.

## Credits

- [foxhound](https://github.com/readmet3xt-lab/foxhound) by readmet3xt-lab: the layer and the launcher Onyx is
  built from; and [VIctory](https://github.com/Marvisak/VIctory) by Marvisak and its forks, which foxhound grew from.
- [ProjectLeonida/mandy](https://github.com/ProjectLeonida/mandy): texture-to-texture alias copies, and its
  measurements on NVIDIA cards, which settled what not to try.
- [Lanza17/VIctory-GTX1060-ES](https://github.com/Lanza17/VIctory-GTX1060-ES) (from ToLIManl/VIctory-Hydra and
  HSgod's ps5-fpsunlocker-gta6): the title's code sites behind `SHADOW_RES` and `LOW_VOLUMETRIC`.
- [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) by dashdogy (MIT): shipped unmodified as `winmm.dll`.

Onyx's own commits are on the `rtx30` branch; its earlier builds were published under the name `foxhound-rtx30`.

---

# foxhound

A fork of [VIctory](https://github.com/Marvisak/VIctory), a compatibility layer that runs an Xbox Series title
natively on Windows from files **you** supply. foxhound is tuned for **NVIDIA RTX** GPUs: DLSS Super Resolution and
DLSS Frame Generation in place of the title's own upscaling, the Series X profile at a native 2560x1440, and fewer
stalls at scene cuts.

> **This repository contains no game files, code or assets.** You need your own legally obtained copy of the
> title. foxhound is not affiliated with or endorsed by the title's developer or publisher, Microsoft/Xbox,
> NVIDIA or AMD. Official downloads come only from this repository's
> [Releases](https://github.com/readmet3xt-lab/foxhound/releases); bundles elsewhere that include game files are
> not ours. See [What is and is not here](#what-is-and-is-not-here) and [docs/asset-policy.md](docs/asset-policy.md).

## Quick start: the ready-made program

No tools, no build, no AI assistant. You need your own copy of the title and about 10 minutes.

1. Download `foxhound-windows-x64.zip` from the [latest release](https://github.com/readmet3xt-lab/foxhound/releases)
   and unpack it anywhere. It holds `Foxhound.exe` (the launcher), `victory.exe` (the layer), a README and the
   licence. Nothing of the title and nothing of NVIDIA's is in it.
2. Start `Foxhound.exe`. Windows may warn about an unknown publisher (the programs are not signed): "More info",
   then "Run anyway". The release notes give each file's SHA-256, and you can build both programs yourself
   (below).
3. The first start asks once for **the folder that holds your copy of the title** (the folder with its `.exe`;
   the folder above it is found too) and puts a shortcut "Foxhound" on the desktop.
4. Choose your settings and press **Play**:

   | Setting | Choices |
   |---|---|
   | Resolution | 1080p class (Series S profile: lightest), 1440p (Series X profile, the tested one), 4K (Series X profile) |
   | DLSS | Off, DLAA, Quality, Balanced, Performance (NVIDIA; needs the Streamline folder, see *Set up*) |
   | Frame Generation | Off / On (RTX 40 or later, with DLSS) |
   | Display | Fullscreen (borderless), borderless window, window with a title bar |
   | VRAM limit | Auto (what Windows reports for your card), 6 to 24 GB |
   | Texture loading | Auto, all detail loaded (12 GB or more), detail on demand (less VRAM, can blur) |
   | Dark areas | how much of the indirect-light estimate is used (ray tracing is off) |
   | Frame rate | 30 fps (the title's own), 40, 60 (see *What frame rate will I get?*) |
   | Process priority, Log, further switches | as named |
   | Layer build | Release, or Diagnostics if you built `victory-diag.exe` and put it beside the launcher: F2 then saves the frame being drawn for a bug hunt |

   **DLSS and Frame Generation are greyed out** until the launcher knows where NVIDIA's Streamline SDK is.
   NVIDIA's licence does not let us ship it, so you download it once: `streamline-sdk-v2.14.16.zip` from
   <https://github.com/NVIDIA-RTX/Streamline/releases>, unpack it anywhere, then in the launcher window press the
   button in the **Streamline folder** row and choose the unpacked folder (or its `bin\x64`, which holds
   `sl.interposer.dll`). A folder named `streamline` beside `Foxhound.exe` is found without asking. No other
   DLL is needed.

5. Behind a loading screen the launcher translates the title's shaders (2 to 5 minutes, once per version of
   foxhound) and compiles the pipelines earlier runs asked for (seconds; minutes after an update of foxhound or
   of the graphics driver). Then the game starts.
6. While playing, **F1** opens the settings. Each one says whether it takes effect "at once" or "after restart";
   "Restart the game" and "Quit the game" are in the same menu.

**The very first run is slow, once.** A scene shown for the first time on your PC compiles its pipelines while
you play: for about a minute each the picture runs at a few frames a second and objects (faces too) are missing.
Every pipeline is written down; from the second start on the launcher compiles them all on the loading screen.
The list cannot be shipped: it is made from your copy of the title.

### Build it yourself instead

You need about 30 minutes and 10 GB of free disk space.

1. **Install the tools** (once). In a PowerShell window:

   ```powershell
   winget install Git.Git
   winget install Rustlang.Rustup
   winget install Microsoft.VisualStudio.2022.BuildTools --override "--add Microsoft.VisualStudio.Workload.VCTools --includeRecommended --passive"
   ```

   Close the window and open a new one, so that `git` and `cargo` are found.

2. **Get foxhound and build the release folder** (10-15 minutes the first time):

   ```powershell
   git clone https://github.com/readmet3xt-lab/foxhound
   cd foxhound
   .\scripts\build-launcher.ps1 -Package
   ```

   If PowerShell answers that running scripts is disabled, allow your own scripts once with
   `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` and start again. The folder
   `target\foxhound-windows-x64` is what the release's .zip holds: start `Foxhound.exe` in it.

Without the launcher: `cargo build --release --locked -p victory`, then `scripts\play-foxhound.ps1 -Exe <your
copy's folder or .exe>` (see *Run*).

## Questions people asked

**Is ray tracing on or off?** Off. The title does its ray tracing (indirect light, reflections, lamp shadows) in
its own compute shaders, which this layer cannot run fast enough yet. An estimate stands in for indirect light and
for reflections on opaque surfaces and glass. Water reflects the sky only; it does not mirror boats or islands yet.

**Is DLSS on?** With Streamline set up, DLSS Super Resolution (Balanced by default) replaces the title's own upscaler by
default; the launcher has the other modes (Balanced and Performance take load off the card: fewer slow seconds
in cutscenes, see the table above). Frame Generation is off unless you turn it on. DLSS gets the title's own
motion vectors and depth: the layer answers the title's FidelityFX upscaler call with DLSS.

**I built the shaders and it still stutters at every new scene.** Two causes, both fixed in the launcher now.
(1) A translation is only found again by a run with the same switches; the older instructions translated with
other switches than the launcher sets, so the run translated everything again while playing. (2) The GPU driver
compiles a pipeline the first time it is drawn; the launcher now compiles every pipeline earlier sessions used
before the game starts. A scene you enter for the first time ever can still stutter once.

**It gets smoother after a few launches. Why?** That is (2) above: each session writes down the pipelines it
needed, and the next start compiles them ahead.

**Can it do 60 fps?** Not yet as rendered frames: the layer needs 26 ms a frame in the lightest gameplay. What
works today is DLSS Frame Generation (launcher: on), which shows 60 from 30 rendered, with NVIDIA Reflex on. The
launcher's 40 and 60 fps settings change what the title asks for; they help only where the layer is faster than
33 ms.

**The game looks like slow motion.** The title advances its world by a fixed step per frame and expects 30 frames
a second. Below 30 fps everything, sound aside, runs slower than real time.

**What frame rate will I get?** One CPU thread of the layer limits the frame rate in most scenes, so a CPU with
fast cores and a large cache matters more than the GPU. Reports from the first public build (not measured by us):

| GPU | CPU | RAM | Reported |
|---|---|---|---|
| RTX 4070 Ti | Ryzen 7 9800X3D | 48 GB | "nice frames", playable |
| RTX 4070 SUPER | Ryzen 7 7800X3D | 32 GB | 30 fps (this is the PC it is tuned on) |
| RTX 4070 SUPER | Ryzen 7 5800X3D | 32 GB DDR4 | about 30 fps, frequent stutter |
| RTX 4070 SUPER | Core i5-12600KF | 32 GB DDR4 | 10-15 fps in the prologue, 30 in the opening |
| RTX 4090 | not given | 64 GB | below 30 half of the time, some stutter |
| RTX 3080 12 GB | Ryzen 7 5700X | 32 GB DDR4 | about 15 fps |
| RTX 2080 SUPER | Ryzen 5 2600 | not given | about 12 fps |
| RX 9060 XT 16 GB | Ryzen 5 7500F | 32 GB DDR5 | 10-25 fps |

**I have an AMD card.** It runs, but this fork's choices are made for NVIDIA cards. Try
[Belobug/VIctory-Belobug-AMD](https://github.com/Belobug/VIctory-Belobug-AMD), which is tuned on AMD cards.

**Does the game save?** Yes. Saves are in `%LOCALAPPDATA%\victory\data` and are kept between builds.

**Is this safe to run?** The release's two programs are built from this source by `scripts\build-launcher.ps1
-Package`; the release notes give their SHA-256, and you can build them yourself and compare what they do. They
are not signed, so Windows SmartScreen warns once. Neither goes online. They read your copy of the title and
write caches, logs and saves under `%LOCALAPPDATA%\victory` and settings and logs under
`%LOCALAPPDATA%\foxhound`; the launcher also makes one desktop shortcut. Nothing else.

**"My antivirus flags Foxhound.exe."** The launcher of 0.2.0-pre.2 was flagged by 3 of 68 engines on
VirusTotal (Symantec ML.Attribute.HighConfidence, Bkav and SecureAge: machine-learning and generic verdicts). It
did things malware also does: it read F1 and F2 while another program was in front, forced its menu to the front,
changed another program's window, made the desktop shortcut through the Windows Script Host and ended processes
with `taskkill`. Since 0.2.0-pre.3 the game's own window handles F1, F2 and its display mode, and the launcher does
none of those things. Neither program is signed (a code-signing certificate costs money every year). The release
lists the SHA-256 of every file, and the source builds both programs with one script, so you can compare.

**"Error: reading ...: Access is denied. (os error 5)".** `victory run` was given a folder where it wanted the
title's `.exe` (Windows answers a read of a folder that way). Since 2026-11-27 a folder is accepted and the
executable in it is used; the launcher asks for the folder only.

**I get 10 to 15 fps on a card like yours.** Three things to check. (1) The first run compiles pipelines while
you play (see *Quick start*): judge the second run. (2) The switch set matters: started with plain `victory run`
or another fork's script, most of what makes this fork fast is off. The launcher sets all of it. (3) Under 32 GB
of RAM or under 12 GB of VRAM the Series X profile swaps: choose "1080p class". If it is still slow, open an
issue with the newest file of `%LOCALAPPDATA%\foxhound\logs` (launcher: "Logs").

**Where do I get the title?** From your own console and your own purchase. No game files are here, none are
linked, and requests for them are closed without an answer.

## What you need

- **Windows 11 or Windows 10** (x64), a CPU with AVX2, 32 GB of RAM or more, an SSD. Windows 10's own Direct3D 12
  lacks the Shader Model 6.6 descriptor heaps that every translated shader uses. There `victory.exe` loads
  Microsoft's newer runtime (the D3D12 Agility SDK) from a `D3D12` folder beside it: `scripts\get-d3d12.ps1 -Dir
  <the folder of victory.exe>` fetches it from nuget.org and keeps it only when Microsoft signed it
  (`build-launcher.ps1 -Package` puts `agility\D3D12` into the release folder). On Windows 10 without it the
  launcher offers to fetch it before the first start; without the folder the program says so and stops. Tested on
  Windows 10 22H2.
- **RAM and page file together at least 52 GB**, or a page file whose size Windows manages (the default). While
  the game runs the test PC commits about 48 GB in all; past Windows' limit the title stops ("Failed to
  allocate ..."). The launcher warns before Play when the page file is off or too small, and says how to fix it.
- An NVIDIA GeForce RTX GPU with a recent driver for DLSS (RTX 40 or later for Frame Generation, with
  hardware-accelerated GPU scheduling on). Any Direct3D 12 GPU with shader model 6.6 and mesh shaders runs the
  layer without DLSS.
- **Your own dump** of the title's Xbox Series build v1.0.2.1 (the folder with `game_scarlett_master.exe`).
  Other builds may start, but the image patches (1440p output, FidelityFX path, frame rate) check every byte
  they change and leave a differing build alone.
- [Rust](https://rustup.rs) (the toolchain is pinned in `rust-toolchain.toml`; rustup fetches it), and the
  **Visual Studio Build Tools** with "Desktop development with C++" (MSVC and a Windows SDK).
- For DLSS: NVIDIA's **Streamline SDK** (below). You download it yourself; nothing of NVIDIA's is in this
  repository.

## Build

```powershell
git clone https://github.com/readmet3xt-lab/foxhound
cd foxhound
cargo build --release --locked -p victory
```

The diagnostics build (frame timelines, captures, GPU timing) is optional:
`cargo build --locked --profile diag -p victory --features diagnostics`.

## Set up

1. **Point it at your copy.** Copy `victory.example.toml` to `victory.toml` (git-ignored) and set `game_dir` to
   your dump's folder. Keep your files **outside** this repository; the tools refuse otherwise.

   ```toml
   [paths]
   game_dir = 'D:\Games\MyDump'
   ```

2. **DLSS (optional, recommended on RTX).** Download the Streamline SDK release from
   <https://github.com/NVIDIA-RTX/Streamline/releases> (tested: `streamline-sdk-v2.14.16.zip`; it comes under
   NVIDIA's RTX SDK license, which you accept yourself), unpack it **outside** the repository, and point foxhound
   at its `bin\x64` folder:

   ```powershell
   [Environment]::SetEnvironmentVariable('VICTORY_STREAMLINE_DIR', 'D:\sdk\streamline-sdk-v2.14.16\bin\x64', 'User')
   ```

   Check it without the title: `target\release\victory.exe upscaler-check --device` (and `--present` for Frame
   Generation). Details: [docs/dlss.md](docs/dlss.md). Without Streamline the launcher runs without DLSS.

3. **Nothing else.** The launcher translates the shaders and compiles the pipelines before each start
   (`-PrepareOnly` does only that; `-NoPrepare` skips it).

## Run

`Foxhound.exe` (see *Quick start*) is the way meant for playing. `Foxhound.exe --play` starts at once with the
saved settings; `--game <folder>` sets the game folder. The script below does the same from PowerShell, for
development:

```powershell
.\scripts\play-foxhound.ps1 -Exe 'D:\Games\MyDump\game_scarlett_master.exe'
```

| Option | What |
|---|---|
| *(none)* | Series X profile, 2560x1440, DLSS Balanced (if Streamline is set up), all fixes on |
| `-Dlss off` / `dlaa` / `balanced` / `performance` | the title's own upscaling, or another DLSS mode |
| `-FrameGen` | DLSS Frame Generation (about +1.4 GB of VRAM) |
| `-SeriesS` | the Series S profile: 1280x720 inside, faster, softer |
| `-Res 1080to1440` / `4k` | scene at 1080p upscaled by the title / the stock 3840x2160 output |
| `-Build diag` | the diagnostics build |
| `-More @{VICTORY_X='1'}` | add or override any switch |
| `-PrepareOnly` / `-NoPrepare` | only translate shaders and compile pipelines / start without doing so |

Full screen: start the game, then run `.\scripts\fullscreen.ps1` in another window (borderless, the size of the
monitor the game is on).

Logs go to `%LOCALAPPDATA%\victory\logs`, saves to `%LOCALAPPDATA%\victory\data`. Close the game window to quit.

### Shaders and pipelines

Before the game window opens the launcher runs `victory.exe shaders` (the title's shaders translated, once per
build of foxhound and per set of switches: 2-4 minutes) and `victory.exe warm` (every pipeline that earlier sessions
asked for, compiled by the GPU driver: seconds, or minutes after a new build or driver). It runs both with the
switches of the run itself; translations made with other switches are not found by the run. Runs write down every
pipeline the title makes (`VICTORY_PIPELINE_BOOK=1`), so a scene stutters at most the first time it is ever seen.

The NVIDIA driver keeps its compiled pipelines **per program path**: a build run from another folder starts cold.

## Switches worth knowing

Every `VICTORY_...` switch is described in a comment where the code reads it. The launcher's full set is in
`scripts/play-foxhound.ps1`; these are the ones foxhound added or changed:

| Switch | Launcher | What |
|---|---|---|
| `VICTORY_DLSS`, `VICTORY_DLSS_MODE` | `quality` | DLSS Super Resolution through the title's FidelityFX dispatch |
| `VICTORY_FRAMEGEN` | off (`-FrameGen`) | DLSS Frame Generation, with the picture before the HUD tagged |
| `VICTORY_NATIVE_1440P` | on | Series X renders and outputs 2560x1440 (image patched) |
| `VICTORY_SOFT_VIEWS` | `copies` | the title's tiled-heap page mappings kept without Windows views: no freezes at scene cuts |
| `VICTORY_WC_NO_BACK`, `_MIN_KB` | `1`, `1024` | shader writes into big write-combined copies are not copied back |
| `VICTORY_AMBIENT`, `VICTORY_AMBIENT_SPECULAR` | `0.8`, `1` | estimates of indirect light and of reflections (no ray tracing) |
| `VICTORY_EARLY_DEPTH` | on | pixel programs keep the console's early depth test |
| `VICTORY_LOOPS_WAVE` | `1` (in the code) | compute programs that depend on the GPU's waves keep each wave together through their loops (`2`: every compute program, `0`: off); fixes water tiles dropped on NVIDIA |
| `VICTORY_LDS_FIRST_INIT` | on (in the code) | a thread group's first thread always sets up its shared memory (`0`: only if its lane runs, as the console); fixes dark water tiles at edges |
| `VICTORY_DSTORAGE_PRIORITY`, `VICTORY_DSTORAGE_WORKERS` | `-1`, all processors (in the code) | the threads that unpack streamed assets run below normal priority, so the frame's threads get the processors first (`0`: normal, as before) |
| `VICTORY_PLACED_READS` | off | experimental: a fill of constants that reads what a buffer copy earlier in the same submission wrote is done on the card out of that copy's source, instead of waiting about 30 ms for the card. It takes 9 to 14 ms off every frame of the opening's boat cutscene (slow seconds 61 to 28 of 256), but in two of four runs one character's skin was drawn as coloured noise and dark blocks showed on water around boats. A guard for the cause found is in; it is not tested enough to be on |
| `VICTORY_BUFFERS_AHEAD` | 4096 (in the code) | buffers of 64 KiB made by a background thread before the title asks for thousands of them in one frame (`0`: each made when asked for) |
| `VICTORY_VRAM_BUDGET_MB` | launcher: "VRAM limit" | the most video memory the layer plans with (not given: what Windows reports) |
| `VICTORY_TEXTURE_MAX_SIZE` | launcher: "Texture size" (RTX 30 test build) | the largest side a block-compressed texture the title fills keeps on the card; larger ones leave out their largest levels (1024 or 2048; not given: full size). Untested |
| `VICTORY_TEXTURE_DROP_MIPS` | not set (RTX 30 test build) | `N` (at most 4): every such texture of 512 texels or more leaves out its `N` largest levels (as fxceless/victory-fork PR #610). Untested |
| `VICTORY_LDS_BOUNDS` | on (in the code) | compute programs' reads outside their shared memory give 0 and writes are dropped, as on the console (`0`: as before) |
| `VICTORY_RAW_VIEW_CLAMP` | on (in the code) | raw buffer views stay inside their buffer (from fxceless/victory-fork) |
| `VICTORY_LDS_LOOP_ATOMICS` | on (in the code) | shared-memory atomics in loops do not wait for the whole thread group (`0`: they do, as before): the cloud tiles' sort keeps all its tiles |
| `VICTORY_ACTIVATE_RAYS` | on (in the code) | the screen probes' ray activation pass runs (`0`: left out, as before: magenta and violet casts) |
| `VICTORY_SAMPLER_ORDER` | on (in the code) | static samplers are given to the driver in one fixed order in every process (list in the cache folder), so its shader cache finds the title's pipelines again (`0`: in the order each run makes them, as before) |
| `VICTORY_ADAPTER` | not set | the graphics card to run on, by a part of its name (not given: the card with the most memory of its own; the launcher shows the same one) |
| `VICTORY_TEXSPK_PASS_MS` | launcher: `8` | a frame's runs of the pass over textures picked by index take at most this many ms together; the rest waits a frame (`0`: each run 16 ms on its own). By Dastano (PR #13) |
| `VICTORY_PASSES_HOT` | launcher: `1` | the helper threads are woken at each submission's start (µs they wait awake; `0`: off). By Dastano (PR #13) |
| `VICTORY_PRELUDE_POOL` | on (in the code) | the small lists that run before a list's work come from a shared pool while that work runs (`0`: each list keeps its own: about 1,100 alive instead of about 190) |
| `VICTORY_WIDE_THREADS` | three eighths of the logical processors, 2 to 8 | the threads that copy changed title buffers for a submission (it was a quarter, 2 to 6) |
| `VICTORY_HELPER_PRIORITY` | `1` | the layer's threads that a frame waits for run above normal priority (`0`: normal) |
| `VICTORY_PRELUDE_UPLOADS`, `VICTORY_SHOW_NEW_LATER`, `VICTORY_TABLED_REREAD` | on | texture upload order and slot changes (flicker, device losses) |
| `VICTORY_SYNC_IN_PLACE`, `VICTORY_SPANS_QUICK`, `VICTORY_HEAP_SYNC_AT_SUBMIT` | on | cheaper descriptor-heap bookkeeping |
| `VICTORY_PORT_CONSTANTS` | off | the title's constants heap read in place: less CPU, but on a 12 GB card the GPU then waits (slower overall; measured again 2026-11-28: constant fills 4,693 to 68 a frame, the submitting thread 31.5 to 27.5 ms, the frame 34.3 to 37.2 ms) |
| `VICTORY_BURY_ASIDE` | on (in the code) | objects the layer let go are released by a thread of their own, not by the thread that tells the title the card is done (`0`: as before) |
| `VICTORY_PLANE_SAME` | on (in the code) | single-channel one-level textures are uploaded again only when their bytes changed (`0`: by every list, every frame) |
| `VICTORY_FAULT_ASK` | off | `1`: a write fault on a block another thread is opening asks Windows whether it is writable, as before (slow in cutscenes) |
| `VICTORY_PLANE_PIN` | off | `1`: uploads of CPU-written planes always take the runtime's mapping lock, as before |
| `VICTORY_STORE_BESIDE`, `VICTORY_GUARD_HOT` | launcher: `1`, `50` | the title's single stores into guarded memory are done beside the guard; a block written again and again is left open for that many ms |
| `VICTORY_TEXTURES_BACK` | on (in the code) | textures made in the PC's memory are made in the card's again once it has room (`0`: they stay) |
| `VICTORY_ALLOCATOR` | mimalloc (in the code) | the allocator of the layer's own code (`system`: the Windows heap, as before); the title's and the driver's memory are not touched |
| `VICTORY_ROOM_REAL` | on (in the code) | no room for new textures while the card's memory in use is within 256 MB of its budget, whatever lies free inside texture blocks (`0`: as before) |
| `VICTORY_DSP_CONVOLVE`, `VICTORY_DSP_GAIN` | on, `2` | the audio DSP's mono convolutions (TVs, phone calls, reverb); `0` turns them off, the gain sets their level |
| `VICTORY_SPLIT_SUBMIT` | off | `N`: a submission goes to the card as one call per N runs instead of one call; against device losses near a full card on AMD RDNA2 (PR #30, by Ingenioeren, after Belobug) |
| `VICTORY_RESIDENCY_LIMITED` | RAM test | `1`: the memory budgets of a PC with 32 GB or less, whatever the RAM (`0`: never); against device losses as the world streams in on AMD RDNA2 (PR #31, by Ingenioeren, after Belobug) |
| `VICTORY_FSR_RESET` | off | `1`: the title's own FidelityFX upscaling runs with its history reset every frame, against trails behind moving people on that path (PR #32, by Ingenioeren) |
| `VICTORY_HID_PADS` | on | `0`: gamepads from XInput only; on, DualShock 4, DualSense and DualSense Edge are also read over raw HID (USB and Bluetooth) in the slots XInput leaves free (PR #59, by hatefulpineapple) |
| `VICTORY_KEEP_AWAKE` | on | `0`: Windows may sleep while the game runs (a gamepad does not reset its idle timer) |
| `VICTORY_HDR_INFO`, `VICTORY_HDR_ENABLED` | off | tests only: fill the title's HDR display information, or answer that HDR is on (the picture is still SDR) |
| `VICTORY_ASK_HOLD_ALL` | off | `1`: a write-watch asking holds all memory, as before |
| `VICTORY_SCRATCH_WB` | on (in the code) | the lists' scratch memory is write-back memory the card reads (`0`: write-combined, as before) |
| `VICTORY_EXACT_POOL_MB` | 256-320 | buffers for card compares kept for reuse (`0`: none) |
| `VICTORY_LIBRARY_SAVE_BUSY_S` | `180` | how often the pipeline library may be saved while new pipelines keep coming (20: as before) |
| `VICTORY_SETTINGS_DUMP`, `VICTORY_SETTINGS_SET` | not set | diagnostics: the title's graphics settings written to a file when they change; single fields of them set (hex `offset:value`) |
| `VICTORY_WC_BAR`, `VICTORY_COPY_BESIDE` | off | measured 2026-11-28 and left off: the first flickers and breaks faces, the second makes textures load late |
| `VICTORY_FRAME_INTERVAL_MS` | off | experimental: the title's own 30 fps setting patched to a higher rate |
| `VICTORY_BVH_BUILDER` | off | the title's ray tracing (slow, broken) |

## How it works, and the findings

- [docs/architecture.md](docs/architecture.md): the layer's parts.
- [docs/findings.md](docs/findings.md): measurements behind the choices.
- [docs/dlss.md](docs/dlss.md): DLSS and Frame Generation.
- [docs/fork-ray-tracing.md](docs/fork-ray-tracing.md): the title's ray tracing and the light estimate.
- [docs/replay.md](docs/replay.md): recording a frame and replaying it.
- [docs/asset-policy.md](docs/asset-policy.md): what may and may not be in this repository.

## Contributing

Issues and pull requests are welcome. Never attach or commit anything from the game: files, dumps, shader dumps
or extracted data. Describe faults technically. `cargo xtask policy` (also the pre-commit hook in `.githooks/`)
checks the asset policy.

## Credits

A tree of other people's work with more on top. This repository starts from one commit; the history of the work
before it is in the projects named here, whose authors wrote most of this code.

- **[VIctory](https://github.com/Marvisak/VIctory)** by Marvisak and its contributors: the loader, the runtime
  services, the Direct3D 12 back end and the shader recompiler.
- **[fxceless/victory-fork](https://github.com/fxceless/victory-fork)** and the people whose pull requests it carries.
- **[avatarmanz/VIctory-7900XTX](https://github.com/avatarmanz/VIctory-7900XTX)**: the submission line, write
  guards, relay and much of the speed work this fork starts from.
- **[codec-d/cool_fox](https://github.com/codec-d/cool_fox)**: the base this fork was taken from.
- **[DexNom/VIctory](https://github.com/DexNom/VIctory)**: native 1440p output, the FidelityFX path on Series X,
  ray tracing fixes.
- **[Belobug/VIctory-Belobug-AMD](https://github.com/Belobug/VIctory-Belobug-AMD)**: the light estimate, renderer
  ports (constants heap in place, heap records), texture upload order, the frame rate switch; ported commits name
  their source.
- Fixes taken as source patches, each read line by line: the BC7 rotation fix (fxceless), violet probe leftovers
  dropped from the light estimate (Ahyildiz, after Belobug), raw buffer views kept inside their buffer
  (lichenlang89, by way of CuteBooty/victory-8gb), dynamic descriptor slots given back only to their own heap
  (fxceless/victory-fork#1324), statistics kept out of release builds (LucaruluDev).
- **[trustno1-coder/VIctory-NVIDIA](https://github.com/trustno1-coder/VIctory-NVIDIA)** and the authors of the
  commits ported from it in v0.8, named in each commit: Yve (audio DSP convolution), qlfu, Ethan Anderson,
  Wiktorxd-1, 0xkn0wh3r3, harrisotiropoulos-jpg, mint17, BE29ZZ (with ToolxMaster, Miquella135, adrianmjim and
  Robotniq), Capt-Speed, henriazz10 and shawn.
- **[FQY55kai/ZJOU-VICTORY](https://github.com/FQY55kai/ZJOU-VICTORY)**, **[myokex/victory-amd](https://github.com/myokex/victory-amd)**
  (with Spexivus, joroyt and tightfall), Joshua Odom, **Geckomacabre** and **cxy0072019-sketch**.
- **[XCL](https://github.com/ivall/xcl)** (GPL-2.0-only) was read for how the same title behaves under another
  layer; no code of it is here.
- NVIDIA Streamline, DLSS and Reflex are NVIDIA's; they are loaded at run time from a folder you supply.
- Much of this fork's code was written with [Claude Code](https://claude.com/claude-code).

## Mods

Every `.dll` in `%LOCALAPPDATA%\victory\mods` is loaded, in name order, just before the title starts (PR #37, by
openragee). Each is named in the log, loaded or not. A mod runs inside the game's process with full access: only
put DLLs there that you trust, and say so when you report a crash.

## What is and is not here

- **No part of the title is in this repository or its releases**: no files, code, shaders, textures, audio,
  screenshots or footage, and no links to any of them. The places the image patches change are checked against
  the length and BLAKE3 hash of the stock bytes, not against copies of them; shader identifiers in the code are
  hashes and short names the layer looks for in your copy at run time.
- foxhound is a compatibility layer: it reads the files of **your own, legally obtained copy**, translates its
  graphics commands and shaders on your PC while it runs, and keeps the translations in a cache folder on your PC.
  Nothing it makes from your copy is uploaded or shared, and the title's own crash uploads are blocked.
- It is meant only for a copy of the title that you own and may run. It contains no game files, keys or
  decryption, and no tools or instructions to obtain, decrypt or extract a copy. Requests for game files, or posts
  that link to them, are deleted.
- **Official downloads come only from this repository's
  [Releases](https://github.com/readmet3xt-lab/foxhound/releases).** Repacks or bundles distributed elsewhere,
  especially ones that include game files, are not made, checked or endorsed by this project.
- foxhound is not affiliated with or endorsed by the title's developer or publisher, Microsoft/Xbox, NVIDIA or AMD.
  Names and trademarks belong to their owners.
- It is provided as is, without warranty of any kind (see [LICENSE](LICENSE)). Nothing here is legal advice.

## License

GPL-3.0-or-later, as VIctory. See [LICENSE](LICENSE); the one file that is not covered is named in
[docs/asset-policy.md](docs/asset-policy.md).

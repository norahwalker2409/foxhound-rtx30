# foxhound for RTX 30 cards (local fork)

A branch of foxhound v0.8.2 (`7281175`) tuned for GeForce RTX 30 cards, where the
graphics card, not the processor, sets the frame rate. foxhound and VIctory-NVIDIA
(which is built on foxhound) are measured on an RTX 4070 SUPER and an RTX 5070.

## Test PC

Core i5-13500 (6 fast + 8 efficient cores, 20 threads), GeForce RTX 3060 12 GB
(driver 610.88), 32 GB DDR4-4000, Windows 11. The card's link trains at PCIe 3.0
x16 (the card can do 4.0). The title's Xbox Series build v1.0.2.1, Series S profile.

## Measured (2026-11-30, layer's own frame lines, median per band of draws a frame)

| Session | < 2,000 | 2,000-4,000 | 4,000-7,000 | > 7,000 |
|---|---|---|---|---|
| DLSS Performance, NVIDIA's model (M), no frame generation | 26.0 | 20.8 | 13.8 | - |
| + DLSS Frame Generation through MFG Unlocker (model K) | 22.9 | 15.7 | 12.4 | 10.0 |
| + AMD FSR 3 frame generation, model E, water light, CPU switches | 20.2 | 18.0 | 14.8 | 13.2 |

Rendered frames a second. With FSR 3 frame generation about 1.85 to 2 frames are
shown for each one rendered (median 31 shown in the city). In the city the card is
busy 91-94 % of each frame; the layer's own card work (heap buffers, depth twins,
compares) is 1-2 ms of the 35-40 ms: the time is the title's translated shaders.

DLSS cost on this card, 960x540 to 1920x1080 (`upscaler-check` with
`VICTORY_CHECK_ROUNDS=300`, fastest / median ms): NVIDIA's pick in Performance
mode (preset M) 2.6 / 3.1-3.7, L 3.2 / 4.5, K 1.5 / 2.0, J 1.5 / 2.2, E 0.65 / 1.1,
F 0.63 / 0.9. At 1706x960 to 2560x1440 (Quality): NVIDIA's pick (K) 2.36, E 0.98.

## What this branch changes

- **Launcher**
  - **DLSS model** choice (`VICTORY_DLSS_PRESET`): auto is K on RTX 20 and 30
    (NVIDIA's own pick in Performance mode is M, the heaviest there); the
    recommendation for cards that are the limit is E.
  - DLSS Frame Generation hidden on RTX 20/30 (a stored choice is not passed on);
    AMD FSR 3 frame generation offered instead.
  - Recommended settings know card classes (`Card.Light`: RTX 3060-class and below
    of each series), check the PCIe link through NVML, keep the water's light on
    (it costs little since v0.8.2's fix), and warn at Play about programs that
    share the card (Magpie, Lossless Scaling, video editors).
  - DLSS Ultra Performance is not offered: tried in 0.8.2.4, the game's picture
    broke up in play (DLSS itself ran).
  - Switches that change no translation are kept out of the shader stamp
    (`VICTORY_DLSS_PRESET`, `VICTORY_TITLE_AFFINITY`, `VICTORY_PRIORITY_BOOST`).
- **Layer** (`victory-hle/src/modules/topology.rs`)
  - Logs how the title lays out its threads: the processors it is shown, the threads
    it makes, the cores it keeps them on, their priorities. On this CPU the title
    keeps its main thread (time-critical) and ten workers on two fast cores and one
    slow one, and one time-critical thread on a slow core alone; six slow cores stay
    nearly idle. It also turns the system's priority boosts off for the process.
  - `VICTORY_TITLE_AFFINITY=none` (the title's choice of cores is not applied) and
    `VICTORY_PRIORITY_BOOST=1` (the boosts stay on). In the city the layer's
    preparing went from 31.5 to 27.2 ms a frame with both (with other changes in the
    same run). `fast` shows the title the fast cores only.
- **Tools**
  - `victory upscaler-check --device` times DLSS with `VICTORY_CHECK_ROUNDS=<n>`.
  - `scripts/build-launcher.ps1` passes its flags through `CARGO_ENCODED_RUSTFLAGS`
    (a folder with a space in its name broke `RUSTFLAGS`).

The translator is untouched so far: builds of this branch keep the shader and
pipeline caches of v0.8.2 (translator hash `dfb27ca3...`).

## Measuring the card's time

The frame recorder (F2) needs 6-7 GB copied out of the card at once; on this PC
that takes longer than the title's 30-second watchdog allows. Measure in play
instead: Layer build "Diagnostics", frame generation off, and in Further switches

    GPU_TIMING=1
    D3D12_DRED=1

Each list then runs and is timed on its own (the game is much slower), and every
frame-rate line is followed by the card's time per pipeline.

## Next

The heaviest pipelines of a city frame on this card, then their translation.
A change to the translator re-translates every shader and makes the driver compile
every pipeline again (about 40 minutes on this PC, once per change).

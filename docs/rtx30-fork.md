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

## Where the card's time goes (city, timing run, 2026-12-01)

About 62 ms a frame in timing blocks of 2,000 draws or more (the timing itself
adds to it). By kind: indirect executions 38.9 ms, dispatches 13.4, mesh dispatches
5.6, alias copies 2.0, plain draws 1.5. The pipelines with a mesh program take the
largest share: 18.7 ms in about 3,000 indirect executions a frame plus 2.4 ms of
direct mesh dispatches, spread over many pipelines (the heaviest is 4.8%).

The game's mesh programs all translate the same way: 8,765 cached mesh
translations, every one a group of 128 threads that declares 128 vertices and 128
primitives (lane n writes vertex n and primitive n). The output that reserves runs
from under 4 KB to over 32 KB a group (26-56 scalars a vertex is common). That
shape suits AMD's mesh hardware; NVIDIA prefers groups of 32 and keeps a group's
output on chip, so large outputs leave fewer groups resident. The translator also
declares the maxima as the counts and culls the unused primitives
(`mesh_prologue`), so the card handles 128 primitives a group whatever the program
asked for.

## Barrier waits (`VICTORY_BARRIER_CLEAN`)

The title asks for 850-1,000 waits on earlier shader writes a frame (barrier groups
and pipeline syncs); the layer turns each into a UAV barrier for the whole list.
On by default since the measurement below (`VICTORY_BARRIER_CLEAN=0` turns it
off), the layer leaves out a wait when nothing was recorded since the
list's last one that writes through views (dispatches, draws whose programs store
to buffers or images, upscaler steps). Measured with
`VICTORY_BARRIER_CLEAN_CYCLE=20` (off and on in turns of 20 s, diagnostics build,
city, standing still):

- 16% of the waits were left out (about 15,000 of 100,000 every 10 s).
- Each "on" turn against the two "off" turns around it: frame rate +4%, -7%,
  -5%, +11%, +16%, +21% (one more turn left out: the scene changed under it).
  Better in 5 of 7 turns; the draws a frame moved too much to call it closer
  than "about +5-10%".
- The picture in the "on" turns still has to be checked by eye. Leaving every
  wait out (`VICTORY_BARRIER_CYCLE`) washed it out to white now and then: the
  exposure pass read unfinished data.

A draw that only reads through a view, followed by a dispatch that writes what
it read, is not waited for in this mode (write after read).

**Brake lights (fixed 2026-12-01).** With the mode on, car brake lights stayed
dark the whole time; with `VICTORY_BARRIER_CLEAN=0` they lit. The mode counted
shader writes only. The title's buffer copies, done on the card at their place
in the list (`host/place.rs`), wait for what came before them but leave the
wait after them to the title's next barrier, and the mode had left that one
out: the draws read the copy's destination before the copy landed. Copies
(buffer and texture), resolves and clears now count as writes
(`State::copied`, `State::wrote`).

**Measured again with the fix, and turned off.** `VICTORY_AB=20,VICTORY_JOIN_PARTS,
VICTORY_BARRIER_CLEAN` (diagnostics build, city, standing still, 29 phases of
20 s): with copies counted the mode leaves out about 9% of the waits, and
against the phases around it the median frame changed -0.4%, the mean +4.6%,
the slowest tenth +10.3% (better in 7 of 14). No gain, so it is off by
default now (`VICTORY_BARRIER_CLEAN=1` turns it on).

## Parts of a frame joined (`VICTORY_JOIN_PARTS`)

The card waited 8.8 ms a frame on average in play (busy 90%), 6.7 ms of it
while the layer's sending thread worked: recording what goes up to copies
(2.8 ms), waiting for the heaps' records (1.9 ms), handing lists to the queue
(1.8 ms). The launcher's base set joins up to eight parts of a frame into one
submission (measured on a processor-bound RTX 4070 SUPER). In the same A/B as
above, eight against one: the median frame 9.8% longer (13.8% as the mean of
the phases' changes), the mean frame 8.3% longer, the slowest tenth 4.4%
shorter; one part at a time was faster in 13 of 14 phases. Launcher 0.8.2.6
sets `VICTORY_JOIN_PARTS=1` on light cards (`Card.Light`).

### What the title's barriers say (`VICTORY_BARRIER_CONTENT`, measured 2026-12-01)

The groups read with the PC's `D3D12_BARRIER_GROUP` layout give plausible values
(syncs render target 0x40, all shading 0x1000, copy 0x200, indirect 0x800;
accesses render target 0x8, unordered 0x10, shader resource 0x80, copy dest
0x400, none 0x80000000; layouts 2, 3, 6, plus 0x1f, which the PC does not have:
render targets go there with no access after them and come back from it). In
the city, of about 22,000 barriers a second the most met are writes through
views: buffers and textures unordered access to unordered access or to shader
resource, and back (write after read). Only 17% have nothing but reads and
target writes on both sides.

`VICTORY_BARRIER_CONTENT=1` left out about 10,000 waits every 10 s, but most of
them the clean mode left out anyway: the waits recorded fell by only about 5%.
Each "on" turn against the "off" turns around it: -9%, -3%, -12%, -1%, +3%,
+12%, -4% frames a second (draws steady at 6,200-7,800). No gain: it stays off.

## The view heap on NVIDIA (black surfaces)

NVIDIA's view heaps hold 1,000,000 views; the title's has 1,245,184 slots, and
the layer keeps 393,216 at the top of the host heap for tables it makes per
draw (`capped_dynamic`). Title slots at or past 606,783 have no host view: a
shader that picks one by an index it computes reads a slot of those tables or
the null slot (black). The log's census of the title's heap (16 lines a run,
`slots_in_use`) found 15,000-17,000 views, 11,600-12,000 of them below 65,536
and the rest spread over slots 327,680-1,245,183, 240-370 in every 65,536: about
2,300-3,400 of them (15-20%) past 606,783. Upstream issue #105 (black patches
on beach terrain) suspects the same cap; AMD hosts make heaps of 2^21 views and
do not have it. A fix needs the translator to send title indices past the
host's slots through a table of slots the layer fills.

Those census lines were from loading. In play (census every 25 s, 328 samples
over 16 minutes, 2026-12-01) the heap holds 600,000-730,000 views, and
260,000-446,000 of them (about 60%) lie past slot 606,783: buffer views
165,000-290,000, constant buffers 63,000-99,000, unordered views 15,000-80,000,
textures 24,000-57,000. Views fill each 65,536 slots from about offset 3,400 to
65,437 (no formula folds them). Slots 131,072-327,679 never held a view in any
sample; the rest of the heap is used throughout. Most of what lies up there is
per-draw tables, which the layer copies into its dynamic slots per draw; what
breaks is a shader picking such a view by an index it computes. A table of
slots for all of them cannot fit: the title's used ranges (1,048,576 slots) and
the dynamic slots (at least 262,144) are more than the host's 1,000,000. A fix
needs slots handed out to the views that are read and taken back (with the
card's fences), or the dynamic slots moved into the unused 196,608 slots so
the title is shown up to about 800,000 (a part of the views, not all).

## Next

The view heap remap above. The mesh programs: the program's own counts instead of the maxima, and outputs
the pixel program never reads left out. A change to the translator re-translates
every shader and makes the driver compile every pipeline again (about 40 minutes
on this PC, once per change).

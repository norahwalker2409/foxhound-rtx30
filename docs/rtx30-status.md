# foxhound RTX 30: state of the work (2026-12-01)

Fork of readmet3xt-lab/foxhound v0.8.2 (upstream `main` = 7281175), tuned for GPU-limited
NVIDIA cards (tested: RTX 3060 12 GB, Core i5-13500, 32 GB DDR4, PCIe Gen3 x16).
Work branch: `rtx30` (11 commits on top of 7281175). Detailed measurements:
`docs/rtx30-fork.md`.

## Where things are

- Source: this repository, branch `rtx30` (upstream `main` = 7281175 plus the commits of this fork).
- Ready-made builds: the [Releases](https://github.com/norahwalker2409/onyx/releases) page of the
  repository, renamed `onyx` on 2026-12-02: **Onyx 1.0** (`v1.0.0`). The earlier releases
  (`v0.8.2.6-rtx30`, `v0.8.2.7-rtx30-test`) were removed then; their tags stay.
- CI: `.github/workflows/rtx30-build.yml` runs clippy (release and diagnostics), all workspace
  tests and the package on every push to `rtx30` and `rtx30-*`; the package is the run's
  artifact (`gh run download <run> -n foxhound-rtx30-windows-x64`). Releases are made from it
  by hand. Useful where no Rust toolchain is installed.
- Log analysis scripts used for the measurements: `tools/rtx30/*.ps1` (see *Measuring*).
- Optional, third party: MFG Unlocker v1.7.2 by dashdogy (MIT, unsigned, not shipped here):
  https://github.com/dashdogy/MFG-Unlocker. Its `MFGUnlocker.dll` renamed `winmm.dll` beside
  victory.exe; launcher 0.8.2.7 offers "DLSS 2x through MFG Unlocker" on RTX 20/30 when it
  finds it (0.8.2.6: Frame Generation Off and `FRAMEGEN=1` in Further switches).

## Build (Windows)

Needs VS Build Tools 2022 (VCTools), Git, rustup (toolchain from `rust-toolchain.toml`).

- Release package: `.\scripts\build-launcher.ps1 -Package` (about 5 min; outputs
  `target\foxhound-windows-x64\` and its zip).
- Diagnostics layer: `cargo build --locked --profile diag -p victory --features diagnostics`
  (output `target\diag\victory.exe`, install it as `victory-diag.exe` beside the launcher).
- If the path has a space in it, pass flags through `CARGO_ENCODED_RUSTFLAGS`
  (0x1f-separated), not `RUSTFLAGS` (the build script already does).
- Tests: `cargo test --locked -p victory-gpu --lib` (476 pass, 37 ignored, on the CI runner).

**Translator fingerprint:** `crates/victory-gpu/build.rs` hashes `crates/victory-shader/**`,
`crates/victory-gpu/src/shader_cache.rs`, `Cargo.lock`, `rust-toolchain.toml`. Builds of this
branch keep hash `dfb27ca3…8655` (same as official v0.8.2), so players keep their shader and
pipeline caches. Any change to those files makes every shader translate again and every
pipeline compile again (about 40 min on the test PC, once).

## What the branch changes (in effect now)

| Change | Where | Default |
|---|---|---|
| Launcher: card classes (`Card.Light`, `RtxSeries`), DLSS model option (`auto` = K on RTX 20/30), Ultra Performance removed, water light for all | `launcher/Launcher.cs` | on |
| `VICTORY_JOIN_PARTS=1` on light cards (8 kept elsewhere): about 8-10 % shorter frames on the RTX 3060 | launcher 0.8.2.6 | on (light cards) |
| Title thread placement / priority boost switches (`VICTORY_TITLE_AFFINITY`, `VICTORY_PRIORITY_BOOST`) + logging | `crates/victory-hle/src/modules/topology.rs` | off (user sets `TITLE_AFFINITY=none`, `PRIORITY_BOOST=1`) |
| DLSS cost timing (`VICTORY_CHECK_ROUNDS`) | `crates/victory-gpu/src/streamline.rs` | tool only |
| Barrier "clean" mode: skip the title's barrier waits when nothing was written on the card since the last wait (shader writes, copies, resolves, clears) | `draw.rs` `barrier_clean`, `State::wait_needed` | **off** (`VICTORY_BARRIER_CLEAN=1`): no measurable gain after the brake-light fix |
| Barrier content mode: read the title's enhanced barrier groups (PC `D3D12_BARRIER_GROUP` layout, verified) | `list.rs` `barriers_order_writes` | off (`VICTORY_BARRIER_CONTENT=1`), no gain |
| Diagnostics: GPU timing rank, barrier A/B cycles, `VICTORY_AB` can switch `VICTORY_BARRIER_CLEAN`, view-heap census by kind | `copystat.rs`, `descriptor.rs`, `ab.rs` | diag builds |

Lesson from the brake-light bug: the layer's placed buffer copies (`host/place.rs`) wait before
themselves but rely on the title's next barrier after them. Anything that removes title
barriers must count copies as writes.

## 2026-12-03: ProjectLeonida/mandy's picture fixes and memory sections

Read again at b41763227 (origin/main of 2026-12-03). Testers rate its picture well above
foxhound's: the difference is not a better translator overall (the same code base) but a set
of guards around what the translation cannot reproduce without the console's rays, its NaN
behaviour and its HDR formats, plus the paired form for wave64 programs and the console's
sample mask (both below).
Taken from it (GPL-3.0-or-later, each credited where it is in the code):

| Change | Where | Default |
|---|---|---|
| Float compares and the 16-bit conversions tell a NaN by its bits (`\|x\| > infinity`), not by an unordered `fcmp` the NVIDIA driver may fold away under fast math: a NaN let through spreads in the temporal filters as black blocks. `v_cmp_f32`/`v_cmp_tru` become constants. All 16 compares checked against the console's answers for four kinds of NaN on the RTX 3060 and WARP (`v_cmp_f32_answers_a_nan_as_the_console`) | `victory-shader` `lower.rs` `nan_exact` | on (`VICTORY_NAN_EXACT=0` off) |
| Float colours a pixel program writes held to [-65024, 65024]: the title's R9G9B9E5 targets clamp at 65408 on the console, their 16-bit float stand-ins store infinity past 65504, and the tonemap makes black of an infinity (black sun, black glitter on water and bright sky) | `lower.rs` `clamp_hdr` | on (`VICTORY_HDR_CLAMP=0` off) |
| NaN guard reworked: colours NaN -> 0, infinity -> +-65504; image stores NaN -> 0 with the infinity kept (the water's volumetrics store one toward the sun: held at 65504 it was a black disc), and for 32 bits that may be an integer's only the GPUs' own NaN patterns (0x7FFFFFFF, +-0x7FC00000; the old guard also took 0xFFFFFFFF, an integer -1) | `lower.rs` `nan_guard`, `nan_guard_stored` | on in the launcher (`VICTORY_NAN_GUARD=1`) |
| The reflections' history (`CS_UpdateHistory`, R9G9B9E5 in R32_UINT at table (1,40)) bounded by 0.5 times the ambient light, colours far from grey pulled toward it (white eyes, oily white floors indoors), after direct and indirect dispatches (the title dispatches it indirectly) | `victory-gpu` `ambient.rs` `Role::Reflect`, `shader_sources.rs` `guard_reflect`, `draw.rs` | launcher `VICTORY_REFLECT_MOST=0.5` |
| The light of particles, glass and a room's dust (`CS_SpatialFilterAlpha`, 3D R11G11B10 at (1,24)) bounded by 4 times the light around (white specks all over rooms) | `ambient.rs` `Role::Alpha` | launcher `VICTORY_AMBIENT_ALPHA=4` |
| The title's own indirect light kept up to 2 times the stand-in's estimate, not 4 (rooms seen toward a window went very bright) | `ambient.rs` `most` | launcher `VICTORY_AMBIENT_MOST=2` |
| The air's light pass makes a NaN cell 0 (one NaN cell spreads along every view ray through it) | `shader_sources.rs` `clear_air` | on with the stand-in |
| Motion blur left out (the game's blur is made for 30 frames a second; with frame generation it smears and blocks on camera turns). Launcher row "Motion blur" | launcher, `VICTORY_LEAVE_OUT` of the four downsample variants | off |
| The title's physical memory in sections of 16 MiB instead of one of 6 GiB with ~100,000 views that Windows walks under the section's lock at every map and unmap (mandy: mean 111.6 -> 94.4 ms a frame, the title's memory held 43.2 -> 8.9 ms a frame); placeholders that a run of pages spans are joined before mapping (MEM_COALESCE_PLACEHOLDERS), page by page as the last resort | `victory-hle` `xmem.rs`, `victory-gpu` `inplace.rs` | launcher `VICTORY_SECTION_MB=16` |

Every change to the translator makes the shaders translate again on the first start.

Not taken: `STATIC_SAMPLERS_LINEAR` (foxhound fixed the cause, `VICTORY_LIBRARY_STATIC_SAMPLERS`),
its CPU-side ports (`PORT_DESCRIPTORS`, `INDEX_HEAP_SPANS`, `COPY_SCOPED`, `QUICK_FIND_WINDOWS`,
`AHEAD_SPLIT`, `TEXTURE_HASH_BACKOFF`, `THIN_THREADS`), which belong to its own renderer.

**The paired form** (mandy `paired.rs`, after TaynanGT/Vice-Tay 5e588e8): one 32-lane host
wave runs a whole console wave of 64, each thread two console lanes, so a wave-wide value is
the host wave's own: exact, with no group barriers. Our chain falls back for those programs
to `local waves (APPROXIMATE)`, where each half-wave gets results of its own: the shadow
masks (the player's cap black in sunlight), the light clustering (each half of a cell gets
half the lights), the decal heap's defragmentation (white blotches) and particle emitters
dropped. mandy names 44 programs for it (`LEONIDA_PAIRED_FOR`).

Taken here (`victory-shader` `emit/paired.rs`, `emit::paired`): the 44 programs are named by
the launcher (`VICTORY_PAIRED_FOR`) and take the form first, cached apart from their usual
translation; any other console wave64 compute program takes it only where every other form
refuses it, so nothing that translated before changes. Groups of several console waves take
the console thread from the host's flat id, every per-lane branch is made wave-wide first, and
the form is refused for dispatches counted in threads, groups that are not whole console waves,
shared-memory operations it does not pair, and several waves with barriers that not every way
passes. `VICTORY_PAIRED_LANES=0` turns it off. Checked on the RTX 3060 with mandy's fixtures
(`paired_tests`: shared memory, barriers, readlane, bpermute, ballots, f16 sums, 8x8 groups:
15 of 15 as the console computes them).

**The console's sample mask** (mandy, after trustno1-coder/VIctory-NVIDIA 0938dd9): newer
lists' slot 0x470 is `OMSetSampleMaskX(u64)`, ignored until now. The title fades an object
between its levels of detail by drawing both with complementary masks, a pixel of each 2x2 quad
more every few frames; ignored, both drew every pixel and the object flickered while it faded.
A host pipeline has no per-pixel mask, so a draw under a mask that leaves pixels out takes its
pipeline's masked twin: the pixel program translated again with a discard at entry where the
pixel's bit (sample 0 of each pixel) is clear in a root constant (`USER_PIXEL_MASK`), and
without the early depth test. The twin is made on the first such draw, before it is recorded;
its translation is cached apart. A graphics pipeline set brings every pixel back. Checked on the
RTX 3060 and WARP (`a_pixel_mask_draws_only_its_pixels_of_each_quad`: complementary masks
cover every pixel once). `VICTORY_SAMPLE_MASK=0`: ignored, as before. Not seen in play yet.

## 2026-12-02: pass groups measured, ProjectLeonida/mandy read, the title's settings file

**Pass groups (b54acdb), A/B of 20 s on the RTX 3060** (Series S, DLSS Quality K, no frame
generation, standing in the city, 11 phases in the world): `VICTORY_CUT_SHADOWS` left out
2,450-3,140 draws a frame and made the frame only 4.7-6.8 % shorter (median of phases);
`VICTORY_CUT_EXTRAS` (reflections, volumetrics, post, detail: 90-280 dispatches a frame)
-0.3 % and the picture looked broken. Not worth it: the groups stay for experiments only.
With nothing left out: 68.5-68.9 ms median (14.6 fps), 6,100-7,100 draws, the card busy 94 %
(4.3 ms of a 75 ms frame with nothing of ours queued), the submitting thread 70 ms in its
submissions, 33 of them waiting for the card.

**ProjectLeonida/mandy** (`d3d12/`, "Leonida Continued", GPL-3.0-or-later, read at 7fbdf851
of 2026-12-01) is another VIctory descendant; its shader translator is the same code as ours
(the same clean-up passes, plus `GUARDS` 128 and `CHAINS` 256, exchange sites and uniform
loads for wave64 on 32-lane hosts). Its own numbers: 16-18 fps on an RTX 4060 Ti 16 GB
(Series X, 1080 lines), the card 92 % busy and the submitting thread 55-65 ms, both walls.
Its `d3d12/docs/findings.md` measured on NVIDIA what not to do again: the mesh programs'
own output counts (no gain, 49.8 -> 51.5 ms), the paired form for the heaviest compute
passes (no clear gain), leaving out every barrier wait (under 2 ms), a second queue for the
title's compute queue (at most 1.6 ms), legacy multiplies (about 1 %). The card draws two
thirds of its power at full clocks: it waits inside the translated programs.
Taken from it:

| Change | Where | Default |
|---|---|---|
| Aliased views (R32_UINT written, read as R9G9B9E5) copied texture to texture, not through a buffer (mandy `LEONIDA_ALIAS_DIRECT`: the frame -2.6 ms there); checked bit for bit on the RTX 3060 (`alias_direct_tests`) | `texture.rs` `alias`, `direct_pair` | on (`VICTORY_ALIAS_DIRECT=0` off; A/B-able) |
| `VICTORY_CARD_AWAKE` switchable by `VICTORY_AB` (mandy: +2.1 ms a frame with it on a card busy 86-99 %) | `host/awake.rs` | as the launcher sets it |
| Launcher: no keep-awake loop on light cards (RTX 3060, A/B 2026-12-02: frames 2-3 ms longer with it once the scene settled, 61.2 -> 64.3 and 62.3 -> 64.2 ms medians) | `launcher/Launcher.cs` | on light cards |

A/B of 2026-12-02 (`VICTORY_ALIAS_DIRECT`, `VICTORY_CARD_AWAKE`, 20 s, 10 phases in the world,
7,800-8,700 draws): all 59 aliased views of the place were direct pairs; texture to texture
against through the buffer -4.0 and -10.2 ms while the scene settled, then +1.1, -0.1, -0.1:
no difference to tell here (its 1-2 ms are under the scene's swings), no fault, so it stays on
(it also needs no buffer per view).

**The title's own settings file:** `%LOCALAPPDATA%\victory\data\7952987A\storage\settings\settings.xml`
(profile 1; `data-profile<n>` for the others), `rage__fwSystemSettingsCollection`: `lodScale`,
`grassLod`, `vehicleHDCount`, `decorationResolutionShift`, `motionBlur`, shadow options,
`texLodScale_*`, `manualMipBias`, `smallCullThreshold` and more. The title writes it with its
console defaults when it exits by itself. On the test PC profile 1 held the Series X defaults
(grassLod 1.0, vehicleHDCount 2, decorationResolutionShift 0, alpha-tinted shadows) while the
layer ran the Series S profile, whose own defaults (profile 4's file) are lighter. mandy
measured a lighter set on Series X without gain; aki-runtime reported the card's wait 50-69 ->
about 10 ms on Series S. On the RTX 3060 (the original kept as `settings.xml.original`), the
lighter set written into the Series X file (`lodScale` 0.6, `grassLod` 0.3, `motionBlur` false
and four more) did nothing: the motion blur programs (`CS_MotionBlurDownSampleWithVBD`
51e19585b4753814, `PS_MotionBlurLowRes` c19a0b6c544d5e78) were bound in the first world frame as
before, and the draws were 7,800-8,700 a frame. The same set over the file the title itself
wrote on Series S (profile 4's, "Xbox Series S", its video section too) did nothing either
(2026-12-02, run 033022: the motion blur programs bound in the first world frame, 7,300-9,100
draws). The console build does not take its advanced graphics from this file: a lighter
picture needs the values found in the title's memory or code. The original file is back.

**DLSS 3x through MFG Unlocker v1.7.2 on the RTX 3060** (2026-12-02, run 035016, release
build, `FRAMEGEN_FRAMES=3`): Streamline took 2 generated frames for each rendered one and said up
to 5 (`generated=2 most=5`); in the city 10-14 frames rendered a second (about 15 without frame
generation) and 33-42 shown; 231 "frame rate over ... ms, resetting" warnings of Streamline's
pacing at these rates; the card's memory in use 6.8 -> 8.2 GB over the first 240 presents. The
player found it fine to play.

## Onyx 1.0 (2026-12-02)

The fork's launcher renamed and reworked as **Onyx** (`Onyx.exe`, settings in
`%LOCALAPPDATA%\onyx`, taken over from `%LOCALAPPDATA%\foxhound` at the first start; caches and saves
stay in `%LOCALAPPDATA%\victory`): presets Auto / Low / Medium / High / Custom (`Settings.ApplyPreset`,
`PresetFor`, `AtStart`: a new install starts on Auto, which takes the card's preset at every start;
settings taken over stay Custom), "DLSS 3x through MFG Unlocker" on RTX 20/30 (`framegen=unlocker3`,
the default of a new install where the unlocker's file is found). Presets leave frame generation as
the player set it. Package: `target\onyx-windows-x64` (`scripts\build-launcher.ps1 -Package`).

## Settings used on the test PC (launcher)

Series S (1080p), DLSS Quality, model K, Frame Generation FSR (in-layer FSR 3), water light,
textures sharp, fps = title, priority high, profile 1. Further switches:
`TITLE_AFFINITY=none`, `PRIORITY_BOOST=1`. Optional: MFG Unlocker (third party, unsigned,
dashdogy v1.7.2) renamed `winmm.dll` beside victory.exe + `FRAMEGEN=1` + Frame Generation
Off: DLSS FG on RTX 30; measured earlier as more costly than FSR 3 FG in the city (not
re-measured since JOIN_PARTS=1).

Results on the test PC: light areas 26-28 fps real; busy city 11-14 fps real before
JOIN_PARTS=1 (expect ~8-10 % more now), ~22-27 shown with FSR 3 FG. The card is the limit
(busy ~90 %).

## Findings to build on

1. **Where the card's time goes (city, timing run):** indirect draws with mesh programs
   ~18.7 ms + direct mesh 2.4 ms of ~62 ms; compute ~13 ms; alias copies 2 ms. Heaviest
   passes: `CS_ShadowRenderTiledCascades*` (spikes to 16 ms, wave64 programs lowered to
   wave32), indirect lighting (`ScreenProbes_TemporalResolve`, `FinalGather`), the layer's
   ray-tracing stand-in (`CS_RayMiss`), foliage G-buffer.
2. **Mesh programs:** all 8,765 are the title's vertex shaders wrapped as mesh shaders
   (`MS_VS_*_Wrapped`), 128 threads, max 128 vertices / 128 primitives. The translator
   (`victory-shader/src/emit/lower.rs` `mesh_prologue`) declares the maxima as the counts and
   culls unused primitives. The real counts are known early (readfirstlane into SGPRs;
   `m0 = (prims << 12) | verts` at `s_sendmsg GS_ALLOC_REQ`, thread 0 only, then an
   `s_barrier` all lanes reach). Plan: store m0 in groupshared at the alloc, barrier, read,
   `SetMeshOutputCounts(real)`, drop the out-of-range path's exports, fall back to maxima when
   the pattern is not found. Needs the translator change (re-warm). Gain unknown.
3. **Card idle:** ~8.8 ms a frame idle, 6.7 ms of it while the layer's sending thread works
   (copies recording 2.8, heap records 1.9, ExecuteCommandLists 1.8). JOIN_PARTS=1 took part
   of it; `VICTORY_SPLIT_SUBMIT=N` not yet tried.
4. **Black textures (NVIDIA only, upstream issue #105):** host view heap capped at 1,000,000;
   title heap 1,245,184 slots; the layer keeps 393,216 dynamic slots, so title slots ≥ 606,783
   are unreachable for shaders that index the heap (`ResourceHeap` root; the translator gives
   it base 0, so those indices are title slots). In play 260-446 k of 600-730 k views sit
   there (mostly per-draw tables, which are copied to dynamic slots and work). Title slots
   131,072-327,679 were never used (328 samples). A full fix needs an on-demand slot pool with
   fence-safe recycling + a translator remap (multi-day); partial: move dynamic slots into the
   unused range. Not started.
5. Alias copies (2 ms/frame): format reinterpretation through a buffer; could use castable
   formats (`CreatePlacedResource2`). Not started.

## Measuring

- A/B in one run (diagnostics build, launcher "Diagnostics", Frame Generation Off, stand still
  in a busy spot 5-6 min): Further switches `AB=20,VICTORY_X,VICTORY_Y` → analyse with
  `tools/rtx30/ab-phases.ps1 -Log <log>`.
- GPU per pipeline: Further switches `GPU_TIMING=1` and `D3D12_DRED=1` →
  `tools/rtx30/gpu-timing-rank.ps1 -Log <log>`.
- Older cycle switches: `tools/rtx30/phase-bracket.ps1 -Log <log> -Switch clean|content`.
- `tools/rtx30/mesh-scan.ps1`: reads `%LOCALAPPDATA%\victory\cache\shaders` and tallies mesh translations.
- Shader disassembly: `VICTORY_SHADER_ONLY=<hash>[,..]` (+ `VICTORY_SHADER_SAVE=<dir>`)
  `victory shader-info <game>\shaders.rpf --disasm`; translate as NVIDIA:
  `VICTORY_HOST_MAX_WAVE=32 VICTORY_WAVE_WHY=1 victory translate <dir> --list`.
- Logs: `%LOCALAPPDATA%\foxhound\logs\foxhound-*.log`; launcher settings
  `%LOCALAPPDATA%\foxhound\launcher.ini` (the launcher rewrites it on Play and on close, so
  edit it only while the launcher is closed).

## Test build 0.8.2.7 (2026-12-01, not tested in play)

For 6-8 GB cards and 16 GB of RAM (the next test machine: RTX 3060 Laptop 6 GB, Ryzen 7 4800H,
16 GB, Windows page file 15 GB at the time). Details: `docs/rtx30-lowmem.md`.

| Change | Where | Default |
|---|---|---|
| Texture size limit: large BC textures the title fills get host copies from a later level (`HostTexture::base`, as held levels), never grown back | `resource.rs` `size_limit`, `limit_base`, `hosted`, `want_level`, `placed_bytes_from` | off in the layer; launcher "Texture size" Auto: 1024 under 6.5 GB, 2048 under 8.5 GB |
| Copies, read-backs, resolves and alias copies with host copies that start at a later level: mapped or level by level | `list.rs`, `texture.rs` `alias` | always (also fixes held-level copies) |
| Array and cube views shifted for such copies | `descriptor/host.rs` `from_base` | always |
| Launcher 0.8.2.7: "Texture size", "DLSS 2x through MFG Unlocker" (RTX 20/30, file found by version info), laptop and 16 GB notes, test-build warning | `launcher/Launcher.cs` | |

To check first on the 6 GB laptop: that it starts and the world shows with Texture size Auto;
then Full vs Auto at one spot (frame rate, "Dedicated GPU memory", faces and ground up close,
the log line "texture size limit ... host copies without their largest levels"); then FSR 3 vs
DLSS through MFG Unlocker (memory may not fit on 6 GB).

## Suggested next steps

1. Test 0.8.2.7 on the 6 GB laptop (above); if the limit works, measure 2048 vs 1024.
2. Re-measure normal play with JOIN_PARTS=1 (FSR 3 FG vs DLSS FG via the unlocker).
3. Mesh real counts (finding 2), as an A/B-able translation if possible.
4. Try `VICTORY_SPLIT_SUBMIT` against the card idle.
5. Black-texture mitigation (finding 4), starting with the unused slot range.
6. XeSS frame generation in the layer (Intel XeSS SDK 3, needs XeLL too), only if MFG Unlocker's
   XeSS mode looks better than FSR 3 on these cards; MRSEEO/VIctory-Intel-Arc has a start.

## Level of detail and culling in the title's code (2026-12-02)

`crates/victory-loader/src/detail.rs`: `VICTORY_LOD_SCALE` (0.05-1.0; the distance detailed models
reach, `clamp(s,0,1)*950+50` m), `VICTORY_SMALL_CULL` (0.25-16), `VICTORY_VEHICLE_LOD_BIAS` (-2..4),
set where `CSettingsManager::ApplySettings` (+0x22434a0) copies them into the engine's globals, and kept
there twice a second (the title stores 1.0 again some 40 s in). The places are ToLIManl/VIctory-Hydra's,
by way of American Victory, anoyarou/VIctory-RDNA4-linux and lobomfz/VIctory-xmem (df5e808, GPL-3.0);
checked byte for byte against 1.0.2.1 here. In a diagnostics build `VICTORY_AB` can name them (the title's
own value in the phases they are off). Hydra reported an RTX 3060 at 0.35 / 2.5 / 0.5: world draws
4,069 -> 2,674, median 17.4 -> 21.7 fps.

Correction to the settings file note above: trustno1-coder/VIctory-NVIDIA#446 measured the settings file
route working on an RTX 3060 (`lodScale` 0.6, `grassLod` 0.4: 5,945 -> 4,212 draws at one spot). The two
runs here were at other places and the motion blur programs are bound whether or not it blurs, so they did
not show that the file is ignored; the switches above do not depend on it either way.

Memory (diagnostics builds): `crates/victory-loader/src/memstat.rs` says every 30 s
(`VICTORY_MEMSTAT_S`) what is in RAM and committed, at the title's addresses or not, mapped or private.
Read from Task Manager's counters while playing the release build (2026-12-02, RTX 3060, Series S,
DLSS 3x): working set 19.3 GB, of it 12.6 GB private (Task Manager's "Memory" column); 25.2 GB committed;
the title itself asks for about 9.8 GB.

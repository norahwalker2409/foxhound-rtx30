# foxhound-rtx30: small cards, 16 GB of RAM, and frame generation (test build 0.8.2.7)

> [!WARNING]
> Everything on this page is **untested in play**. The code builds and its unit tests pass; nobody has run the
> game with it yet. (Superseded: the current release is Onyx 1.0, `v1.0.0`.)

The target is a PC like an RTX 3060 Laptop GPU with 6 GB of video memory, a Ryzen 7 4800H and 16 GB of RAM. The
stable build was tuned on an RTX 3060 desktop card with 12 GB and 32 GB of RAM, where the card is the limit:
26-28 rendered frames a second in light areas and 12-15 in the busy city. A 6 GB laptop card is slower and has
half the memory, so two things decide whether the game is playable there: that what the game needs fits in the
card's memory (once it does not, Windows moves card memory into the PC's and frame times triple), and that the
PC's own memory and page file hold the rest.

30 rendered frames a second in the city is not reached on these cards with this layer. Frame generation can
show twice as many frames, with the limits below.

## Texture size limit (`VICTORY_TEXTURE_MAX_SIZE`, launcher "Texture size")

### What it does

The largest textures the game fills itself, in block-compressed formats (BC1 to BC7: its materials' colours,
normals, roughness), get a host copy on the card that starts at a smaller level: with a limit of 1024, a 4096 x
4096 texture is put on the card from its 1024 x 1024 level down, a 2048 x 2048 one from 1024 x 1024. Each level
left out is three quarters of that texture's bytes. Textures at or under the limit are not touched. The memory
saved is on the card and in the PC's RAM (the upload buffers the layer keeps per texture are laid out from the
host copy).

Launcher "Texture size": Auto (1024 under 6.5 GB of card memory, 2048 under 8.5 GB, full above), Full, 2048,
1024. `VICTORY_TEXTURE_MAX_SIZE=<texels>` in Further switches sets any limit (256 at least).
`VICTORY_TEXTURE_DROP_MIPS=<n>` (at most 4) leaves out `n` levels of every such texture of 512 texels or more on
its shorter side, as the switch of the same name in fxceless/victory-fork PR #610 does; both can be combined.

### How it works

It rides on what foxhound already does for textures the title streams (`VICTORY_HELD_LEVELS`, on by default):
a host copy whose level 0 is a later level of the title's texture (`HostTexture::base`). For those, the layer
already shifts the levels of shader views, uploads from the first level kept, and makes the copy again with more
levels when a view asks for them. The size limit sets that base for every eligible texture, whatever its views
ask, and never lets the copy grow past it.

Eligible are the textures `base_level` already accepts (2D, one layer, one sample, a console layout without XOR
swizzling, whole 4x4 blocks at the new size) that the title fills (no render target, depth or unordered access)
and that are block-compressed. Not eligible: tables and data the title reads texel by texel (height maps,
look-up tables, page tables: other formats), textures another texture's memory is viewed as (`alias_of`), and
textures on the levels-on-demand tile path.

Changes made for it, in `crates/victory-gpu/src`:

- `resource.rs`: `size_limit`, `levels_over`, `limit_base`; `hosted` sets the base (and keeps such textures off
  the tile path); `want_level` never grows a copy past the limit; `placed_bytes_from` counts only the levels kept
  when it asks whether a streamed texture's memory is there; `host_base`, `host_subresource`,
  `title_subresources` for the copy paths; counters in the memory line of the log.
- `descriptor/host.rs`: `from_base` also shifts array and cube views (a one-layer texture viewed as an array
  of one was left unshifted before: the view named levels the host copy does not have).
- `list.rs`: whole-texture copies between host copies that start at different levels go level by level; region
  copies, read-backs and resolves map the subresource to the host copy's, and skip a level it leaves out (counted:
  "copies into or out of a level a host copy leaves out").
- `texture.rs`: the alias copy falls back to the title-memory upload when the two copies start at different
  levels.

These copy-path fixes also apply to the held-levels copies the stable build already makes.

### Risks

- Shaders see such a texture at half the size per level left out. Code that samples it loses only detail. Code
  that reads texels at integer coordinates computed from the title's own sizes could read past the edge (PR #610
  saw none in the first room; this build keeps such tables out by format, which PR #610 did not).
- The title copies its baked decorations (tattoos, dirt, blood) level by level into a 2048 x 2048 BC3 atlas.
  With a limit of 1024 the bake's largest level is skipped and its next level is what the card shows: softer
  decorations, not missing ones (if they go missing, that is a finding).
- Upload and copy paths of held-level copies were tested in play only for placed textures the title streams;
  this build gives the same kind of copy to textures the title creates whole.

### What to check and report

Turn it on (Auto on a 6 or 8 GB card), play for 10-20 minutes in the same place with Full and with the limit, and
compare: frame rate, the card's memory (Task Manager, "Dedicated GPU memory"), faces, clothes, ground and walls up
close, and the interface. The log (`%LOCALAPPDATA%\foxhound\logs`) has a line "texture size limit ..., since the
start: N host copies without their largest levels (X MB on the card, Y MB of title memory whole)". If anything
looks broken, set Texture size to Full and report it with the log.

## 16 GB of RAM

The game committed about 48 GB in all on the 32 GB test PC (RAM and page file together), with 14-21 GB of RAM in
use. With 16 GB of RAM:

- Keep the page file managed by Windows, on the SSD (it grows up to three times the RAM). A fixed small page file
  ends the game ("Failed to allocate ...").
- Use the Series S profile (1080p class): the title keeps less in memory on it.
- The texture size limit shrinks the layer's upload buffers too.
- Close the browser, launchers and overlays before Play. The layer already throttles its texture prefetch and
  frees idle upload buffers sooner when under 3 GB of RAM is free (`residency.rs`); expect pauses while the world
  streams in.

## Frame generation on RTX 20/30

### Why FSR 3's frames smear shadows

AMD's FidelityFX SDK (2.4) picks its newest frame generation (4.0.x) on Radeon RX 9000 cards only; on every other
card it runs FSR 3.1.6 frame generation. That one moves pixels by the game's motion vectors and by its own optical
flow (a coarse, block-wise match of the two frames' brightness). A shadow cast by a car or
a character falls on ground whose motion vectors say "still": only the coarse optical flow can tell it moved, and
at 12-15 rendered frames a second it moves far between frames, so the generated frame shows it torn or doubled.
This is the method's limit at a low base rate, not a fault of the layer's inputs as far as is known. AMD and Intel
both recommend 60 or at least 40 rendered frames a second before frame generation.

### What this build offers

| Choice | What it is | Cost | Shadows and moving cars |
|---|---|---|---|
| AMD FSR 3, 2x | in the layer (AMD's DLLs in a `fidelityfx` folder) | lightest | smeared at low rates |
| DLSS 2x through MFG Unlocker | NVIDIA's DLSS frame generation, let run on RTX 20/30 by MFG Unlocker | more card time, more memory (1.4 GB on the 4070 SUPER at 1440p) | usually steadier (hardware optical flow and a trained network); not measured in this game |
| XeSS frame generation | Intel's, from MFG Unlocker's menu (Backspace) while the DLSS choice runs | unknown here | unknown here |

MFG Unlocker ([github.com/dashdogy/MFG-Unlocker](https://github.com/dashdogy/MFG-Unlocker)) is open source under
the MIT licence, by dashdogy, not by us, and not signed. To use it: download `MFGUnlocker-v1.7.2.zip` from its
Releases page (SHA-256 `E002D624E3E7BA5CEDAB7211043C096FE8F555C30FF43500235A0686C7893F22`; the DLL inside,
`A9B1C01727FA72763BEF8F604E44EC165CE1C98272DE00719572B766A11CF28F`), rename `MFGUnlocker.dll` to `winmm.dll`, put
it beside `victory.exe`, turn DLSS on, and pick "DLSS 2x through MFG Unlocker" (the launcher finds the file by
its version information). On the 12 GB RTX 3060 test PC this ran before (as `FRAMEGEN=1` in Further switches) and
cost more than FSR 3 in the city; on a 6 GB card its memory may not fit together with the game: use it with the
texture size limit, and go back to FSR 3 if the frame rate collapses.

### Considered and not done (yet)

- **Intel XeSS frame generation built into the layer.** Since XeSS SDK 2.1 it runs on any card with shader model
  6.4 (one generated frame on non-Intel cards), and it needs Intel's low-latency library (XeLL) wired in as well.
  A VIctory fork for Intel Arc has a start of it (MRSEEO/VIctory-Intel-Arc, `crates/victory-gpu/src/xess`, GPL-3.0).
  Written blind, without a PC to test on, it would most likely not work the first time; MFG Unlocker's menu
  already offers XeSS frame generation over the DLSS path, so that is the way to try it first.
- **AMD's machine-learning frame generation:** Radeon RX 9000 only.
- **Driver-level frame generation** (NVIDIA Smooth Motion, AMD Fluid Motion Frames) and **Lossless Scaling** see
  only the finished picture and are not open source; Lossless Scaling stays a launcher choice.

## Sources

- fxceless/victory-fork PR #610 (ofc0urse, with fixes by Filip722 and tests on 6 and 8 GB cards by lucaseddd,
  sagouindupm, CuteBooty, laptopnotebook): the texture-level idea and its measurements.
- AMD FidelityFX SDK 2.4 release notes on GPUOpen: frame generation 4.0.2 on RDNA 4, 3.1.6 elsewhere.
- Intel XeSS SDK (github.com/intel/xess) and its XeSS-FG developer guide: requirements, XeLL, frame-rate advice.
- MFG Unlocker README (github.com/dashdogy/MFG-Unlocker).

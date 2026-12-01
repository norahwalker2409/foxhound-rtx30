foxhound-rtx30 0.8.2.7 TEST BUILD
=================================

WARNING: this build has NOT been tested in play. It was built and its unit
tests pass, but nobody has run the game with it yet. If you want something
that works, use the stable release v0.8.2.6-rtx30 instead:
https://github.com/norahwalker2409/foxhound-rtx30/releases

Unofficial branch of foxhound v0.8.2 for GeForce RTX 20/30 cards and other
PCs where the graphics card is the limit. Use it exactly like the upstream
package (see README.txt). Source and issues:
https://github.com/norahwalker2409/foxhound-rtx30

New in this build (all untested)
--------------------------------
- Texture size (launcher list): the largest block-compressed textures go on
  the card without their largest level(s). Auto: up to 1024 pixels on cards
  under 6.5 GB, up to 2048 under 8.5 GB, full size above. Less memory on the
  card and in the PC's RAM; textures are softer up close. If anything looks
  broken, set Texture size to Full.
- Frame Generation on RTX 20/30: "DLSS 2x through MFG Unlocker". MFG
  Unlocker is a third-party open-source file (github.com/dashdogy/MFG-Unlocker,
  MIT licence, not signed, not ours). Download MFGUnlocker-v1.7.2.zip from its
  Releases page, rename MFGUnlocker.dll to winmm.dll and put it beside
  victory.exe. DLSS must be on. Its in-game menu (Backspace) can also switch
  to Intel XeSS frame generation. It needs more of the card's memory than
  AMD FSR 3.
- Recommended settings know 6 GB cards, laptops and 16 GB of RAM.

Suggested start on a 6 GB card with 16 GB of RAM (e.g. RTX 3060 Laptop)
-----------------------------------------------------------------------
Resolution       1080p class (Series S profile)
DLSS             Performance, DLSS model E (lightest) or K (sharper)
Texture size     Auto (up to 1024 pixels)
Frame Generation Off at first; then AMD FSR 3 (lighter on memory) or DLSS
                 through MFG Unlocker (steadier shadows, more memory)
VRAM limit       Auto
Page file        managed by Windows, on the SSD
Laptop           charger in, Windows power mode "Best performance", and the
                 discrete-GPU-only (MUX) mode if the laptop has one

What to expect: on an RTX 3060 desktop card (12 GB) the stable build ran
26-28 rendered frames a second in light areas and 12-15 in the busy city.
A 6 GB laptop card is slower. Frame generation doubles what is shown, not
what is rendered, and under about 30 rendered frames a second every kind of
frame generation shows artefacts (moving shadows, cars, thin details).

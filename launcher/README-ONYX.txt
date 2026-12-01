Onyx 1.0
===========

A build of the foxhound compatibility layer (readmet3xt-lab/foxhound v0.8.2,
GPL-3.0-or-later) with a launcher of its own, tuned for PCs where the
graphics card is the limit (GeForce RTX 30 class). Developed from foxhound;
not made or endorsed by foxhound's authors. Use it like the upstream package
(README.txt). Your own copy of the title (1.0.2.1) only.

Tested on one PC: RTX 3060 12 GB, Core i5-13500, 32 GB of RAM, Windows 11.

Presets (launcher, first list)
------------------------------
Auto    a new install starts here: the preset that suits the graphics
        card found, chosen again at every start.
Low     6-8 GB cards, laptops, 16 GB of RAM: Series S profile, DLSS
        Performance (model E), smaller textures under 8.5 GB, 30 fps.
Medium  8-12 GB cards (RTX 3060 class): Series S profile, DLSS Quality
        (model K), 30 fps.
High    12 GB and more (RTX 4070 class and up): Series X profile at 1440p,
        DLSS Balanced, up to 60 fps.
Custom  the lists one by one, as before.

Presets do not change Frame Generation: it stays as you set it. On RTX
20/30 with MFG Unlocker beside victory.exe a new install starts with DLSS
3x; set it to Off to see the rendered frame rate.

How fast (RTX 3060 12 GB, Medium)
---------------------------------
Busy streets   13-16 rendered frames a second
Quiet places   26-28
DLSS 3x through MFG Unlocker: 10-14 rendered, 33-42 shown

30 rendered frames a second in the busy city is not reached on these cards
(the translated shaders of 6,000-9,000 draws a frame are the limit).

Frame Generation (optional)
---------------------------
- AMD FSR 3, 2x: any card; needs AMD's FidelityFX files (see the hint).
- DLSS 2x or 3x through MFG Unlocker (RTX 20/30): MFG Unlocker by dashdogy,
  github.com/dashdogy/MFG-Unlocker (MIT, not signed, not ours, not shipped
  here). Rename MFGUnlocker.dll to winmm.dll, put it beside victory.exe,
  DLSS on. Smoother to look at, not faster to respond; artefacts in fast
  camera turns at these frame rates.
- Lossless Scaling: the app, started by yourself.

Folders
-------
Settings  %LOCALAPPDATA%\onyx (a foxhound launcher's settings are taken
          over at the first start)
Caches    %LOCALAPPDATA%\victory (shared with foxhound: no new warm-up)

Source, notes and issues: the Onyx repository on GitHub (branch rtx30).

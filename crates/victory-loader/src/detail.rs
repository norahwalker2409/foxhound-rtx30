//! The title's level-of-detail and culling settings, set at load
//! (`VICTORY_LOD_SCALE`, `VICTORY_SMALL_CULL`, `VICTORY_VEHICLE_LOD_BIAS`;
//! each off without it): fewer and cheaper draws, which is what limits a card
//! of the RTX 3060 class in this title.
//!
//! `CSettingsManager::ApplySettings` (+0x22434a0, game_scarlett_master.exe
//! 1.0.2.1) copies each value from the live settings into the global the
//! engine reads; the places that do are made to store the value asked for
//! instead. Each place is compared byte for byte first and left alone, said
//! so, if it differs.
//!
//! The places and globals are ToLIManl/VIctory-Hydra's (ecbd78be7), by way of
//! American Victory (c573c523), anoyarou/VIctory-RDNA4-linux and
//! lobomfz/VIctory-xmem (df5e808, GPL-3.0), whose `detail.rs` this follows;
//! what they measured: an RTX 3060 at 0.35 / 2.5 / 0.5 drew 4,069 -> 2,674
//! world draws a frame, the median 17.4 -> 21.7 fps (self-reported, one PC,
//! with other changes in the same step).
//!
//! The title does not leave the scale there: its LOD start-up (+0x1df5040)
//! stores 1.0 into it again some 40 s into a run, while the distance made of
//! it stays. So the globals are kept at what was asked for the rest of the
//! run ([`hold`]), twice a second; in a diagnostics build `VICTORY_AB` can
//! name the switches, and the values then follow its phases (the title's own
//! value in the phases a switch is off), for measuring them in one run.
//!
//! What the picture loses: `lodScale` sets the distance to which the
//! detailed models are drawn, `clamp(lodScale, 0, 1) * 950 + 50` metres (the
//! title's 1.0 is 1,000 m; 0.35 is 382 m), so lower-detail models and their
//! pop come nearer. `smallCullThreshold` (1.0 as the title ships) culls small
//! objects sooner the higher it is. `vehicleLodBias` (0.0) picks lower
//! vehicle models the higher it is.

use crate::engine::Site;
#[cfg(windows)]
use crate::engine::Written;

/// The global the engine reads the world LOD scale from; written by
/// [`LOD_SCALE`], then turned into a distance (`clamp(s, 0, 1) * 950 + 50`
/// into [`LOD_METRES_GLOBAL`]) by the call that follows it (+0x5edebc0),
/// from `xmm0`.
pub const LOD_SCALE_GLOBAL: usize = 0xa15e200;
/// The distance detailed models reach, in metres, made of it.
pub const LOD_METRES_GLOBAL: usize = 0x6b520b0;
/// The small-object cull threshold's global ([`SMALL_CULL`]).
pub const SMALL_CULL_GLOBAL: usize = 0x684984c;
/// The vehicle LOD bias's global, stored by its setter +0x5eef340 (`vmovss
/// [+0x8fe0850], xmm0; ret`), which [`VEHICLE_LOD_BIAS`] calls.
pub const VEHICLE_LOD_BIAS_GLOBAL: usize = 0x8fe0850;
#[cfg(test)]
const VEHICLE_LOD_BIAS_SETTER: usize = 0x5eef340;

/// +0x224360a: `vmovss xmm0, [rsi+0xd4]` (the settings' `lodScale`) ;
/// `vmovss [+0xa15e200], xmm0`.
pub const LOD_SCALE: Site = Site {
    at: 0x224360a,
    what: "world LOD scale",
    bytes: &[
        0xc5, 0xfa, 0x10, 0x86, 0xd4, 0x00, 0x00, 0x00, // vmovss xmm0, [rsi+0xd4]
        0xc5, 0xfa, 0x11, 0x05, 0xe6, 0xab, 0xf1, 0x07, // vmovss [rip+0x7f1abe6], xmm0
    ],
};

/// +0x2243651: `vmovss xmm0, [rsi+0x10c]` (`smallCullThreshold`) ;
/// `vmovss [+0x684984c], xmm0`.
pub const SMALL_CULL: Site = Site {
    at: 0x2243651,
    what: "small-object cull threshold",
    bytes: &[
        0xc5, 0xfa, 0x10, 0x86, 0x0c, 0x01, 0x00, 0x00, // vmovss xmm0, [rsi+0x10c]
        0xc5, 0xfa, 0x11, 0x05, 0xeb, 0x61, 0x60, 0x04, // vmovss [rip+0x46061eb], xmm0
    ],
};

/// +0x2243720: `vmovss xmm0, [rsi+0x184]` (`vehicleLodBias`) ; `call
/// +0x5eef340`.
pub const VEHICLE_LOD_BIAS: Site = Site {
    at: 0x2243720,
    what: "vehicle LOD bias",
    bytes: &[
        0xc5, 0xfa, 0x10, 0x86, 0x84, 0x01, 0x00, 0x00, // vmovss xmm0, [rsi+0x184]
        0xe8, 0x13, 0xbc, 0xca, 0x03, // call +0x5eef340
    ],
};

/// The title's own values (its settings file holds them; the Xbox builds
/// ship with them).
pub const TITLE_LOD_SCALE: f32 = 1.0;
pub const TITLE_SMALL_CULL: f32 = 1.0;
pub const TITLE_VEHICLE_LOD_BIAS: f32 = 0.0;

/// The distance detailed models reach at the scale `s`.
pub fn metres(s: f32) -> f32 {
    s.clamp(0.0, 1.0) * 950.0 + 50.0
}

/// `rel32` from the end of an instruction at image offset `next` to `to`.
fn rel(to: usize, next: usize) -> [u8; 4] {
    ((to as i64 - next as i64) as i32).to_le_bytes()
}

/// What goes at [`LOD_SCALE`] (16 bytes): `mov eax, scale ; mov
/// [+0xa15e200], eax ; vmovd xmm0, eax ; nop`, so the call after it is
/// handed the same value in `xmm0`.
pub fn lod_scale_code(scale: f32) -> Vec<u8> {
    let mut c = vec![0xb8];
    c.extend(scale.to_bits().to_le_bytes());
    c.extend([0x89, 0x05]);
    c.extend(rel(LOD_SCALE_GLOBAL, LOD_SCALE.at + c.len() + 4));
    c.extend([0xc5, 0xf9, 0x6e, 0xc0, 0x90]);
    c
}

/// `mov dword [rip+d], value` storing to `global` from an instruction at
/// `at`, padded with `nop` to `len` bytes.
fn store_code(at: usize, global: usize, value: f32, len: usize) -> Vec<u8> {
    let mut c = vec![0xc7, 0x05];
    // (The displacement counts from the end of the instruction, past its
    // four bytes of value.)
    c.extend(rel(global, at + c.len() + 8));
    c.extend(value.to_bits().to_le_bytes());
    c.resize(len, 0x90);
    c
}

/// What goes at [`SMALL_CULL`] (16 bytes): the threshold stored to its
/// global.
pub fn small_cull_code(threshold: f32) -> Vec<u8> {
    store_code(SMALL_CULL.at, SMALL_CULL_GLOBAL, threshold, SMALL_CULL.bytes.len())
}

/// What goes at [`VEHICLE_LOD_BIAS`] (13 bytes): the bias stored to the
/// global its setter writes, the setter not called.
pub fn vehicle_lod_bias_code(bias: f32) -> Vec<u8> {
    store_code(VEHICLE_LOD_BIAS.at, VEHICLE_LOD_BIAS_GLOBAL, bias, VEHICLE_LOD_BIAS.bytes.len())
}

fn is_off(spec: &str) -> bool {
    let s = spec.trim();
    s.is_empty() || s == "0" || s.eq_ignore_ascii_case("off")
}

/// A number in `range`; empty, `0` or `off` is `None` (the title's own).
pub fn parse(spec: &str, range: std::ops::RangeInclusive<f32>) -> Option<f32> {
    if is_off(spec) {
        return None;
    }
    spec.trim().parse::<f32>().ok().filter(|v| v.is_finite() && *v != 0.0 && range.contains(v))
}

fn asked(var: &str, range: std::ops::RangeInclusive<f32>) -> Option<f32> {
    let spec = std::env::var(var).ok()?;
    let value = parse(&spec, range.clone());
    if value.is_none() && !is_off(&spec) {
        tracing::warn!(var, spec, "detail: expected {} to {}, or 0/off for the title's own", range.start(), range.end());
    }
    value
}

/// `VICTORY_LOD_SCALE=<s>`, 0.05 to 1.0.
pub fn asked_lod_scale() -> Option<f32> {
    asked("VICTORY_LOD_SCALE", 0.05..=1.0)
}

/// `VICTORY_SMALL_CULL=<t>`, 0.25 to 16 (the title's 1.0).
pub fn asked_small_cull() -> Option<f32> {
    asked("VICTORY_SMALL_CULL", 0.25..=16.0)
}

/// `VICTORY_VEHICLE_LOD_BIAS=<b>`, -2 to 4 (the title's 0.0).
pub fn asked_vehicle_lod_bias() -> Option<f32> {
    asked("VICTORY_VEHICLE_LOD_BIAS", -2.0..=4.0)
}

/// Where the A/B phases come from (a diagnostics build sets it: whether a
/// named switch is on in the phase now; `None` when it is not named).
static PHASES: std::sync::OnceLock<fn(&str) -> Option<bool>> = std::sync::OnceLock::new();

/// Lets `VICTORY_AB` turn the switches on and off by its phases.
pub fn set_phases(phase: fn(&str) -> Option<bool>) {
    let _ = PHASES.set(phase);
}

fn phase_on(switch: &str) -> bool {
    PHASES.get().and_then(|f| f(switch)).unwrap_or(true)
}

/// A global kept: its offset, the value asked for, the title's own, and the
/// switch that asked.
#[cfg(windows)]
#[derive(Clone, Copy)]
struct Held {
    offset: usize,
    asked: f32,
    title: f32,
    switch: &'static str,
}

/// Keeps `held` at the values asked for (or, in the A/B phases their switch
/// is off, the title's own): looked at twice a second, put back if the title
/// stored another, said the first times and at every change of phase.
#[cfg(windows)]
fn hold(base: usize, held: Vec<Held>) {
    let spawned = std::thread::Builder::new().name("victory-lod".into()).spawn(move || {
        let mut said = 0;
        let mut was_on: Vec<Option<bool>> = vec![None; held.len()];
        loop {
            for (i, h) in held.iter().enumerate() {
                let on = phase_on(h.switch);
                let value = if on { h.asked } else { h.title };
                if was_on[i] != Some(on) {
                    if was_on[i].is_some() {
                        tracing::info!(switch = h.switch, on, value, "detail: phase changed");
                    }
                    was_on[i] = Some(on);
                }
                let at = (base + h.offset) as *mut u32;
                // SAFETY: an aligned global in the data of the title's image,
                // which stays mapped; the title reads and writes it with
                // plain 32-bit loads and stores as well.
                let now = f32::from_bits(unsafe { at.read_volatile() });
                if now == value {
                    continue;
                }
                // SAFETY: as above.
                unsafe { at.write_volatile(value.to_bits()) };
                if said < 16 && on {
                    said += 1;
                    tracing::info!(global = format_args!("{:#x}", h.offset), was = now, now = value, "detail: put back to what was asked");
                }
            }
            std::thread::sleep(std::time::Duration::from_millis(500));
        }
    });
    if let Err(e) = spawned {
        tracing::warn!(error = %e, "detail: no thread to keep the values asked for");
    }
}

/// Applies what the switches ask for and keeps it so ([`hold`]); a line each
/// in the log and on standard output.
///
/// # Safety
/// The image of `size` bytes at `base` stays mapped and no thread runs its
/// code yet.
#[cfg(windows)]
pub unsafe fn apply_asked(base: usize, size: usize) {
    let mut asked: Vec<(&Site, Vec<u8>, String, Vec<Held>)> = Vec::new();
    if let Some(s) = asked_lod_scale() {
        let switch = "VICTORY_LOD_SCALE";
        asked.push((
            &LOD_SCALE,
            lod_scale_code(s),
            format!("{s} ({:.0} m)", metres(s)),
            vec![
                Held { offset: LOD_SCALE_GLOBAL, asked: s, title: TITLE_LOD_SCALE, switch },
                Held { offset: LOD_METRES_GLOBAL, asked: metres(s), title: metres(TITLE_LOD_SCALE), switch },
            ],
        ));
    }
    if let Some(t) = asked_small_cull() {
        let switch = "VICTORY_SMALL_CULL";
        asked.push((&SMALL_CULL, small_cull_code(t), format!("{t}"), vec![Held { offset: SMALL_CULL_GLOBAL, asked: t, title: TITLE_SMALL_CULL, switch }]));
    }
    if let Some(b) = asked_vehicle_lod_bias() {
        let switch = "VICTORY_VEHICLE_LOD_BIAS";
        asked.push((
            &VEHICLE_LOD_BIAS,
            vehicle_lod_bias_code(b),
            format!("{b}"),
            vec![Held { offset: VEHICLE_LOD_BIAS_GLOBAL, asked: b, title: TITLE_VEHICLE_LOD_BIAS, switch }],
        ));
    }
    let mut held = Vec::new();
    for (site, code, value, globals) in asked {
        // SAFETY: the caller's promise.
        let done = unsafe { crate::engine::write(base, size, site, &code) };
        let offset = format!("{:#x}", site.at);
        match done {
            Written::Done => tracing::info!(site = %offset, what = site.what, value, "detail: set"),
            Written::Differs => tracing::warn!(site = %offset, what = site.what, "detail: not set, the title's bytes there are not those of 1.0.2.1"),
            Written::Failed(why) => tracing::warn!(site = %offset, what = site.what, why, "detail: not set"),
        }
        println!("detail: {} ({value}) at title+{offset}: {done:?}", site.what);
        // (Only in the build whose code writes these globals.)
        if done == Written::Done {
            held.extend(globals);
        }
    }
    if !held.is_empty() {
        hold(base, held);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Where the `rel32` ending at `end` of `code` placed at `at` points.
    fn target(at: usize, code: &[u8], end: usize) -> usize {
        (at as i64 + end as i64 + i64::from(i32::from_le_bytes(code[end - 4..end].try_into().unwrap()))) as usize
    }

    #[test]
    fn the_places_store_to_the_globals_named() {
        assert_eq!(target(LOD_SCALE.at, LOD_SCALE.bytes, 16), LOD_SCALE_GLOBAL);
        assert_eq!(target(SMALL_CULL.at, SMALL_CULL.bytes, 16), SMALL_CULL_GLOBAL);
        assert_eq!(target(VEHICLE_LOD_BIAS.at, VEHICLE_LOD_BIAS.bytes, 13), VEHICLE_LOD_BIAS_SETTER);
    }

    #[test]
    fn the_codes_store_the_value_where_the_title_did() {
        let lod = lod_scale_code(0.35);
        assert_eq!(lod.len(), LOD_SCALE.bytes.len());
        assert_eq!(lod[0], 0xb8);
        assert_eq!(f32::from_bits(u32::from_le_bytes(lod[1..5].try_into().unwrap())), 0.35);
        assert_eq!(lod[5..7], [0x89, 0x05]);
        assert_eq!(target(LOD_SCALE.at, &lod, 11), LOD_SCALE_GLOBAL);
        assert_eq!(lod[11..], [0xc5, 0xf9, 0x6e, 0xc0, 0x90], "vmovd xmm0, eax ; nop");
        for (site, global, code, value) in [
            (&SMALL_CULL, SMALL_CULL_GLOBAL, small_cull_code(2.5), 2.5f32),
            (&VEHICLE_LOD_BIAS, VEHICLE_LOD_BIAS_GLOBAL, vehicle_lod_bias_code(-0.5), -0.5),
        ] {
            assert_eq!(code.len(), site.bytes.len());
            assert_eq!(code[..2], [0xc7, 0x05], "mov dword [rip+d], imm32");
            let disp = i32::from_le_bytes(code[2..6].try_into().unwrap());
            assert_eq!((site.at as i64 + 10 + i64::from(disp)) as usize, global);
            assert_eq!(f32::from_bits(u32::from_le_bytes(code[6..10].try_into().unwrap())), value);
            assert!(code[10..].iter().all(|&b| b == 0x90));
        }
        assert_eq!(metres(0.35), 382.5);
        assert_eq!(metres(TITLE_LOD_SCALE), 1000.0);
    }

    #[test]
    fn switches_parse() {
        assert_eq!(parse("0.35", 0.05..=1.0), Some(0.35));
        assert_eq!(parse(" 1 ", 0.05..=1.0), Some(1.0));
        assert_eq!(parse("0", 0.05..=1.0), None);
        assert_eq!(parse("off", 0.05..=1.0), None);
        assert_eq!(parse("", 0.05..=1.0), None);
        assert_eq!(parse("1.5", 0.05..=1.0), None);
        assert_eq!(parse("nan", 0.05..=1.0), None);
        assert_eq!(parse("-0.5", -2.0..=4.0), Some(-0.5));
        assert_eq!(parse("3.5", 0.25..=16.0), Some(3.5));
    }
}

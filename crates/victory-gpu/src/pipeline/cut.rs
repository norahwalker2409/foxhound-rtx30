//! Passes of the title left out while it runs, picked by the names in their
//! shaders' containers (`MS_VS_CascadeShadows_draw_…`, `CS_BloomDownsampleKaris_…`):
//! the player's graphics settings for cards that are the limit.
//!
//! A pipeline gets its groups when its host pipeline is made ([`groups`]); a
//! draw or dispatch of a pipeline in a group that is cut now finds no host
//! pipeline (`crate::pipeline::host_pipeline`) and is dropped, as one left
//! out on purpose. Its targets keep what they held.
//!
//! The name lists are those of Lanza17/VIctory-GTX1060-ES (GPL-3.0-or-later,
//! `Jugar-GTX1060-UltraPotato.ps1`, 2026-11-28), there checked in play on a
//! GTX 1060: never the shadow masks, screen probes, local lights, subsurface
//! scattering or alpha passes. Grouped here so that each group can be
//! measured on its own (`VICTORY_AB`, diagnostics builds).
//!
//! Switches (on with `=1`): `VICTORY_CUT_REFLECTIONS`, `VICTORY_CUT_VOLUMETRICS`,
//! `VICTORY_CUT_POST`, `VICTORY_CUT_DETAIL`, `VICTORY_CUT_SHADOWS`;
//! `VICTORY_CUT_EXTRAS` is the first four together.

use std::sync::{Arc, OnceLock};

use super::Shader;

/// Planar mirror reflections and the screen-space reflection passes.
pub(crate) const REFLECTIONS: u8 = 1;
/// Clouds, volumetric light and fog volumes.
pub(crate) const VOLUMETRICS: u8 = 2;
/// Bloom, depth of field tiles, motion blur downsample, lens distortion.
pub(crate) const POST: u8 = 4;
/// Puddles, tyre trails, wind wakes, projected decals, weathering, distant
/// ray-traced shadows.
pub(crate) const DETAIL: u8 = 8;
/// Shadow casters of every kind (cascades, paraboloid, local, traced).
pub(crate) const SHADOWS: u8 = 16;

/// The groups with their switches and the names that put a pipeline in them.
const GROUPS: [(u8, &str, &[&str]); 5] = [
    (
        REFLECTIONS,
        "VICTORY_CUT_REFLECTIONS",
        &[
            "MirrorReflection",
            "CS_RayPrePass_Opaque_SSR",
            "CS_RayPrePass_Alpha_SSR",
            "CS_RayPrePass_Water_SSR",
            "CS_ResolveScreenSpace_GBufferSSR",
        ],
    ),
    (
        VOLUMETRICS,
        "VICTORY_CUT_VOLUMETRICS",
        &[
            "CS_CloudMap",
            "CS_CloudDensityField",
            "CS_TransmissionVolumetrics",
            "CS_ResolveVolumetrics",
            "CS_RayMiss_Volumetrics",
            "CS_WorldSpaceFogVolumeClusters",
            "CS_FogVolumeMixer",
            "PS_FogBlur",
        ],
    ),
    (
        POST,
        "VICTORY_CUT_POST",
        &[
            "CS_MotionBlurDownSample",
            "PS_LensDistortion",
            "CS_BloomDownsampleKaris",
            "PS_DownSampleBloomFilter",
            "PS_UpSampleBloomFilterBlend",
            "CS_DOF2TileClassification",
        ],
    ),
    (
        DETAIL,
        "VICTORY_CUT_DETAIL",
        &[
            "PuddleDetect",
            "TrailmapDeform",
            "CS_ApplyAeroWakesToWindField",
            "CS_ProjDecalClassify",
            "CS_ProjDecalReduceClassification",
            "CS_ProjDecalResolve",
            "CS_ProjDecalCut",
            "CS_ClassifyWeatheringTiles",
            "CS_GenerateWeatheringIndirectArgs",
            "RTDistantShadow",
        ],
    ),
    (
        SHADOWS,
        "VICTORY_CUT_SHADOWS",
        &[
            "CascadeShadows",
            "Cascade_Transform",
            "ParaboloidShadows",
            "PS_shadow_",
            "VS_Cable_LocalShadow",
            "PS_SmhLocalShadow",
            "CS_RTShadowTrace32",
            "CS_RaytraceShadows",
            "CS_TraceShadowRays",
            "CS_LaserLightShadowRaytracing",
            "CS_DensityShadowMap",
        ],
    ),
];

/// The groups of `REFLECTIONS | VOLUMETRICS | POST | DETAIL`, switched together.
const EXTRAS: (&str, u8) = ("VICTORY_CUT_EXTRAS", REFLECTIONS | VOLUMETRICS | POST | DETAIL);

/// Whether `container` holds `name`.
fn holds(container: &[u8], name: &str) -> bool {
    let name = name.as_bytes();
    container.windows(name.len()).any(|w| w == name)
}

/// The groups the pipeline of `shaders` is in (0: none), by the names in
/// any of its shaders' containers.
pub(crate) fn groups(shaders: &[Arc<Shader>]) -> u8 {
    let mut bits = 0;
    for (bit, _, names) in GROUPS {
        if shaders.iter().any(|s| names.iter().any(|n| holds(&s.container, n))) {
            bits |= bit;
        }
    }
    bits
}

/// The groups of `bits` by name, for the log.
pub(crate) fn names(bits: u8) -> String {
    let mut out: Vec<&str> = Vec::new();
    for (bit, switch, _) in GROUPS {
        if bits & bit != 0 {
            out.push(switch.trim_start_matches("VICTORY_CUT_"));
        }
    }
    out.join("+").to_ascii_lowercase()
}

fn on(name: &str) -> bool {
    std::env::var(name).is_ok_and(|v| v.trim() == "1")
}

/// The groups cut by the switches as set when the title started.
fn asked() -> u8 {
    static ASKED: OnceLock<u8> = OnceLock::new();
    *ASKED.get_or_init(|| {
        let mut bits = 0;
        for (bit, switch, _) in GROUPS {
            if on(switch) {
                bits |= bit;
            }
        }
        if on(EXTRAS.0) {
            bits |= EXTRAS.1;
        }
        if bits != 0 {
            tracing::info!(groups = %names(bits), "passes of these groups are left out while the title runs (VICTORY_CUT_*)");
        }
        bits
    })
}

/// The groups cut now. Diagnostics builds: a switch named in `VICTORY_AB`
/// goes on and off with its phases instead.
pub(crate) fn active() -> u8 {
    #[cfg(feature = "diagnostics")]
    {
        // The A/B bit of each group switch and of the extras, once.
        static BITS: OnceLock<([Option<u32>; 5], Option<u32>)> = OnceLock::new();
        let (bits, extras) = BITS.get_or_init(|| {
            (GROUPS.map(|(_, switch, _)| crate::ab::bit(switch)), crate::ab::bit(EXTRAS.0))
        });
        if bits.iter().any(Option::is_some) || extras.is_some() {
            let mut cut = 0;
            for ((bit, switch, _), ab) in GROUPS.iter().zip(bits) {
                let now = match ab {
                    Some(n) => crate::ab::on(*n),
                    None => on(switch),
                };
                if now {
                    cut |= bit;
                }
            }
            match extras {
                Some(n) if crate::ab::on(*n) => cut |= EXTRAS.1,
                None if on(EXTRAS.0) => cut |= EXTRAS.1,
                _ => {}
            }
            return cut;
        }
    }
    asked()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn names_put_pipelines_in_groups() {
        let shader = |stage: &'static str, name: &str| {
            let mut container = b"DXBC....".to_vec();
            container.extend_from_slice(name.as_bytes());
            Arc::new(Shader::for_test(stage, container))
        };
        let shadow = [shader("mesh", "MS_VS_CascadeShadows_draw_f6ce4799_Wrapped"), shader("pixel", "PS_x")];
        assert_eq!(groups(&shadow), SHADOWS);
        let bloom = [shader("compute", "CS_BloomDownsampleKaris_1234_Wrapped")];
        assert_eq!(groups(&bloom), POST);
        let plain = [shader("mesh", "MS_VS_PropFoliageDeferred_7cf79608_Wrapped"), shader("pixel", "PS_PropFoliageDeferredTo_GBuffer")];
        assert_eq!(groups(&plain), 0);
        // The shadow masks stay: no group names them.
        assert_eq!(groups(&[shader("compute", "CS_GenerateShadowMasks_Wrapped")]), 0);
        assert_eq!(names(SHADOWS | POST), "post+shadows");
    }
}

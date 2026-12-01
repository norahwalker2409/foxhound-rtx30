//! The title's own graphics quality, set in its code before it runs
//! (`game_scarlett_master.exe` 1.0.2.1, image offsets): the shadow map
//! resolution and the volumetric and reflection maps' size.
//!
//! The sites and their replacements are those of Lanza17/VIctory-GTX1060-ES
//! (`crates/victory-loader/src/engine.rs`, GPL-3.0-or-later, 2026-11-28),
//! ported there from ToLIManl/VIctory-Hydra (waves 7-9) and first found by
//! HSgod (ps5-fpsunlocker-gta6). A site is written only where the title's
//! bytes are the ones expected; another build is left alone.
//!
//! `VICTORY_SHADOW_RES=1024|1280|1536|2048` (or `stock`): the shadow map tier;
//! `VICTORY_LOW_VOLUMETRIC=1`: volumetric and reflection maps of 128 texels
//! and 7 levels.

/// A place in the title's image and the bytes found there in 1.0.2.1.
pub struct Site {
    pub at: usize,
    pub what: &'static str,
    pub bytes: &'static [u8],
}

/// The function that picks the shadow map resolution by tier: it starts
/// with 1024 in `esi`, then reads a table of four sizes at the tier in `edx`
/// (`cmp edx, 3; ja; mov eax, edx; lea r10, [table]; mov esi, [r10+rax*4]`).
pub const SHADOW_RES: Site = Site {
    at: 0x1ce8bb0,
    what: "shadow map resolution tier lookup",
    bytes: &[
        0x56, 0x57, 0x53, 0x48, 0x83, 0xec, 0x20, // push rsi; push rdi; push rbx; sub rsp, 20h
        0xbe, 0x00, 0x04, 0x00, 0x00, // mov esi, 1024
        0x83, 0xfa, 0x03, // cmp edx, 3
        0x77, 0x0d, // ja +0x0d
        0x89, 0xd0, // mov eax, edx
        0x4c, 0x8d, 0x15, 0x2e, 0x64, 0x6f, 0x04, // lea r10, [table]
        0x41, 0x8b, 0x34, 0x82, // mov esi, [r10+rax*4]
        0x48, 0x8b, 0x7c, 0x24, 0x60, // mov rdi, [rsp+60h]
    ],
};

/// The setter of the volumetric and reflection maps' size: 128 texels, then
/// one level more (`setg al`) where its argument is above zero.
pub const VOLUMETRIC_RES: Site = Site {
    at: 0x1c9bea0,
    what: "volumetric and reflection map size setter",
    bytes: &[
        0x31, 0xc0, // xor eax, eax
        0x85, 0xc9, // test ecx, ecx
        0xb9, 0x80, 0x00, 0x00, 0x00, // mov ecx, 128
        0xc6, 0x05, 0xc4, 0x8b, 0x8b, 0x06, 0x01, // mov byte [..], 1
        0x0f, 0x9f, 0xc0, // setg al
        0xc4, 0xe2, 0x79, 0xf7, 0xc9, // shlx ecx, ecx, eax
        0x89, 0x05, 0x82, 0x57, 0x8b, 0x06, // mov [..], eax
        0x83, 0xc0, 0x07, // add eax, 7
        0x89, 0x0d, 0x61, 0x57, 0x8b, 0x06, // mov [..], ecx
        0x89, 0x05, 0x5f, 0x57, 0x8b, 0x06, // mov [..], eax
        0xc3, // ret
    ],
};

/// A shadow map tier the title has (texels a side).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Shadows {
    /// Tier 1, then past the table: the 1024 the function starts with.
    Res1024,
    /// Tier 1.
    Res1280,
    /// Tier 0.
    Res1536,
    /// Tier 2.
    Res2048,
}

impl Shadows {
    pub fn parse(spec: &str) -> Option<Shadows> {
        match spec.trim().to_ascii_lowercase().as_str() {
            "1024" | "ultralow" => Some(Shadows::Res1024),
            "1280" | "low" => Some(Shadows::Res1280),
            "1536" | "medium" => Some(Shadows::Res1536),
            "2048" | "high" => Some(Shadows::Res2048),
            _ => None,
        }
    }

    pub fn texels(self) -> u32 {
        match self {
            Shadows::Res1024 => 1024,
            Shadows::Res1280 => 1280,
            Shadows::Res1536 => 1536,
            Shadows::Res2048 => 2048,
        }
    }
}

/// The shadow tier asked for (`VICTORY_SHADOW_RES`); `None`: the title's own.
pub fn asked_shadows() -> Option<Shadows> {
    Shadows::parse(&std::env::var("VICTORY_SHADOW_RES").ok()?)
}

/// Whether smaller volumetric and reflection maps are asked for.
pub fn asked_low_volumetric() -> bool {
    std::env::var("VICTORY_LOW_VOLUMETRIC").is_ok_and(|v| matches!(v.trim(), "1" | "on" | "low"))
}

/// [`SHADOW_RES`] with the tier fixed: `cmp edx, 3; ja` becomes
/// `mov edx, tier; mov eax, edx` (the table read follows), or for 1024
/// `mov edx, 1; jmp` past the read (`esi` keeps its 1024).
pub fn shadow_code(shadows: Shadows) -> Vec<u8> {
    let mut code = SHADOW_RES.bytes.to_vec();
    let tail: [u8; 7] = match shadows {
        Shadows::Res1536 => [0xba, 0x00, 0x00, 0x00, 0x00, 0x89, 0xd0],
        Shadows::Res1280 => [0xba, 0x01, 0x00, 0x00, 0x00, 0x89, 0xd0],
        Shadows::Res2048 => [0xba, 0x02, 0x00, 0x00, 0x00, 0x89, 0xd0],
        Shadows::Res1024 => [0xba, 0x01, 0x00, 0x00, 0x00, 0xeb, 0x0b],
    };
    code[12..19].copy_from_slice(&tail);
    code
}

/// [`VOLUMETRIC_RES`] without the extra level: `setg al` becomes three
/// `nop`s, so the maps keep 128 texels and 7 levels.
pub fn low_volumetric_code() -> Vec<u8> {
    let mut code = VOLUMETRIC_RES.bytes.to_vec();
    code[16..19].copy_from_slice(&[0x90, 0x90, 0x90]);
    code
}

/// What became of a site.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Written {
    Done,
    /// The title's bytes there are not the ones expected: left alone.
    Differs,
    Failed(&'static str),
}

/// Writes `code` over `site` in the image of `size` bytes at `base`, if the
/// image holds the site's bytes there.
///
/// # Safety
/// The image stays mapped and no thread runs its code yet.
#[cfg(windows)]
pub unsafe fn write(base: usize, size: usize, site: &Site, code: &[u8]) -> Written {
    use windows_sys::Win32::System::Diagnostics::Debug::FlushInstructionCache;
    use windows_sys::Win32::System::Memory::{PAGE_EXECUTE_READWRITE, VirtualProtect};
    use windows_sys::Win32::System::Threading::GetCurrentProcess;
    let len = site.bytes.len();
    if code.len() != len || site.at.checked_add(len).is_none_or(|end| end > size) {
        return Written::Failed("outside the image");
    }
    let at = base + site.at;
    // SAFETY: inside the mapped image (checked above).
    let there = unsafe { std::slice::from_raw_parts(at as *const u8, len) };
    if there != site.bytes {
        return Written::Differs;
    }
    let mut old = 0;
    // SAFETY: the site's bytes, made writable for this and put back;
    // nothing runs them yet.
    unsafe {
        if VirtualProtect(at as *const _, len, PAGE_EXECUTE_READWRITE, &mut old) == 0 {
            return Written::Failed("Windows would not make it writable");
        }
        std::ptr::copy_nonoverlapping(code.as_ptr(), at as *mut u8, len);
        VirtualProtect(at as *const _, len, old, &mut old);
        FlushInstructionCache(GetCurrentProcess(), at as *const _, len);
    }
    Written::Done
}

/// Applies what the switches ask for, each said in the log and on the
/// console.
///
/// # Safety
/// The image of `size` bytes at `base` stays mapped and no thread runs its
/// code yet.
#[cfg(windows)]
pub unsafe fn apply_asked(base: usize, size: usize) {
    let mut asked: Vec<(&Site, Vec<u8>, String)> = Vec::new();
    if let Some(shadows) = asked_shadows() {
        asked.push((&SHADOW_RES, shadow_code(shadows), format!("{} texels", shadows.texels())));
    }
    if asked_low_volumetric() {
        asked.push((&VOLUMETRIC_RES, low_volumetric_code(), "128 texels, 7 levels".to_owned()));
    }
    for (site, code, label) in asked {
        // SAFETY: as the caller promises.
        let done = unsafe { write(base, size, site, &code) };
        let offset = format!("{:#x}", site.at);
        match done {
            Written::Done => tracing::info!(site = %offset, %label, "engine: {} set", site.what),
            Written::Differs => tracing::warn!(site = %offset, "engine: {} not set: the title's bytes there are not those of 1.0.2.1", site.what),
            Written::Failed(why) => tracing::warn!(site = %offset, why, "engine: {} not set", site.what),
        }
        println!("engine: {} ({label}) at title+{offset}: {done:?}", site.what);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn replacements_keep_the_sites_length_and_change_only_the_tier() {
        for s in [Shadows::Res1024, Shadows::Res1280, Shadows::Res1536, Shadows::Res2048] {
            let code = shadow_code(s);
            assert_eq!(code.len(), SHADOW_RES.bytes.len());
            assert_eq!(code[..12], SHADOW_RES.bytes[..12]);
            assert_eq!(code[19..], SHADOW_RES.bytes[19..]);
        }
        let v = low_volumetric_code();
        assert_eq!(v.len(), VOLUMETRIC_RES.bytes.len());
        assert_eq!(v[16..19], [0x90, 0x90, 0x90]);
        assert_eq!(Shadows::parse("1280"), Some(Shadows::Res1280));
        assert_eq!(Shadows::parse("stock"), None);
    }

    #[cfg(windows)]
    #[test]
    fn a_site_is_written_only_over_its_own_bytes() {
        let mut image = vec![0u8; 0x100];
        let site = Site { at: 0x10, what: "test", bytes: &[1, 2, 3, 4] };
        image[0x10..0x14].copy_from_slice(&[1, 2, 3, 4]);
        let base = image.as_mut_ptr() as usize;
        // SAFETY: the vector's own bytes.
        assert_eq!(unsafe { write(base, image.len(), &site, &[9, 9, 9, 9]) }, Written::Done);
        assert_eq!(image[0x10..0x14], [9, 9, 9, 9]);
        // SAFETY: as above.
        assert_eq!(unsafe { write(base, image.len(), &site, &[7, 7, 7, 7]) }, Written::Differs);
        // SAFETY: as above.
        assert!(matches!(unsafe { write(base, 0x12, &site, &[9, 9, 9, 9]) }, Written::Failed(_)));
    }
}

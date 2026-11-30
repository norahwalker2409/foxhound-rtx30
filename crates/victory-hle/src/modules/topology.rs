//! The processors as the title sees them, and where it keeps its threads.
//!
//! The title counts the cores with `GetLogicalProcessorInformation`, makes
//! its threads with `CreateThread` and keeps them on cores with
//! `SetThreadGroupAffinity`; all of it went to the host as asked. A
//! console's cores are all alike. On a processor with two kinds (Intel's
//! performance and efficient cores, as the i5-13500's 6 + 8) that function
//! does not tell them apart: the title may keep a thread that a frame waits
//! for on a slow core.
//!
//! What the title asks is said in the log (the first calls, then counts).
//! `VICTORY_TITLE_AFFINITY`:
//! - not set, or `keep`: as the title asks (as before);
//! - `none`: the title's choices of cores are not applied: its threads run
//!   where the host's scheduler puts them (it prefers the fast cores for
//!   busy threads);
//! - `fast`: on a processor with two kinds, the title is shown the fast
//!   cores only, and its threads are kept on them.
//!
//! `VICTORY_PRIORITY_BOOST=1`: the title's request to turn the system's short
//! priority boosts off (process-wide: for our own threads too, which a
//! frame waits for once woken) is not applied.
#![allow(non_snake_case)]
// Title code calls these through its import table, passing pointers the real
// API would trust.
#![allow(clippy::not_unsafe_ptr_arg_deref)]

use std::ffi::c_void;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicU32, Ordering};

use windows_sys::Win32::System::SystemInformation::{
    GROUP_AFFINITY, GetSystemCpuSetInformation, RelationCache, RelationProcessorCore,
    SYSTEM_CPU_SET_INFORMATION, SYSTEM_LOGICAL_PROCESSOR_INFORMATION,
};
use windows_sys::Win32::System::Threading as host;

use crate::{HleModule, hle_export, runtime};

/// How many calls of each kind are said one by one; later ones are counted.
const SAID_EACH: u32 = 64;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Placement {
    Keep,
    Free,
    Fast,
}

fn placement() -> Placement {
    static PLACEMENT: OnceLock<Placement> = OnceLock::new();
    *PLACEMENT.get_or_init(|| {
        let asked = std::env::var("VICTORY_TITLE_AFFINITY").unwrap_or_default();
        let placement = match asked.trim() {
            "none" => Placement::Free,
            "fast" if fast_mask() != 0 => Placement::Fast,
            _ => Placement::Keep,
        };
        tracing::info!(
            ?placement,
            asked = asked.trim(),
            fast = %format!("{:#x}", fast_mask()),
            all = %format!("{:#x}", all_mask()),
            "the title's threads: where they run (VICTORY_TITLE_AFFINITY=keep|none|fast; fast: the logical processors of the faster cores, 0x0 when all are alike)"
        );
        placement
    })
}

/// Of group 0: the logical processors of the fastest class, where there is a
/// slower class too (0: all alike, or nothing known), and all of them.
fn masks() -> (usize, usize) {
    static MASKS: OnceLock<(usize, usize)> = OnceLock::new();
    *MASKS.get_or_init(|| {
        let mut bytes = 0u32;
        // SAFETY: a size query, then the call into a buffer of that size.
        unsafe { GetSystemCpuSetInformation(std::ptr::null_mut(), 0, &mut bytes, host::GetCurrentProcess(), 0) };
        let mut buffer = vec![0u64; (bytes as usize).div_ceil(8).max(1)];
        // SAFETY: as above; the buffer holds `bytes` bytes, aligned for the records.
        let ok = unsafe {
            GetSystemCpuSetInformation(buffer.as_mut_ptr().cast(), bytes, &mut bytes, host::GetCurrentProcess(), 0)
        };
        let mut sets = Vec::new();
        let mut at = 0usize;
        while ok != 0 && at + size_of::<SYSTEM_CPU_SET_INFORMATION>() <= bytes as usize {
            // SAFETY: a record inside the buffer; each says its own size.
            let info = unsafe { &*(buffer.as_ptr().cast::<u8>().add(at).cast::<SYSTEM_CPU_SET_INFORMATION>()) };
            if info.Size == 0 {
                break;
            }
            // SAFETY: the record's type is CpuSet (the only one there is).
            let set = unsafe { &info.Anonymous.CpuSet };
            if set.Group == 0 && u32::from(set.LogicalProcessorIndex) < usize::BITS {
                sets.push((set.LogicalProcessorIndex, set.EfficiencyClass));
            }
            at += info.Size as usize;
        }
        split(&sets)
    })
}

/// [`masks`] of (logical processor, efficiency class) pairs.
fn split(sets: &[(u8, u8)]) -> (usize, usize) {
    let all = sets.iter().fold(0usize, |m, &(lp, _)| m | 1 << lp);
    let best = sets.iter().map(|s| s.1).max().unwrap_or(0);
    let fast = sets.iter().filter(|s| s.1 == best).fold(0usize, |m, &(lp, _)| m | 1 << lp);
    (if fast == all { 0 } else { fast }, all)
}

fn fast_mask() -> usize {
    masks().0
}

fn all_mask() -> usize {
    masks().1
}

/// The title's entries cut to the logical processors of `keep`: entries left
/// with none are dropped. Returns how many are left (moved to the front).
fn cut_to(entries: &mut [SYSTEM_LOGICAL_PROCESSOR_INFORMATION], keep: usize) -> usize {
    let mut kept = 0;
    for i in 0..entries.len() {
        let mask = entries[i].ProcessorMask & keep;
        if mask == 0 {
            continue;
        }
        entries[i].ProcessorMask = mask;
        entries[kept] = entries[i];
        kept += 1;
    }
    kept
}

/// The host's answer; with `VICTORY_TITLE_AFFINITY=fast` on a processor with
/// two kinds, the fast cores' part of it only (caches and packages cut to
/// them, the slow cores and their own caches left out).
pub extern "system" fn GetLogicalProcessorInformation(
    buffer: *mut SYSTEM_LOGICAL_PROCESSOR_INFORMATION,
    length: *mut u32,
) -> i32 {
    // SAFETY: the title's own arguments, as the host function takes them.
    let ok = unsafe { windows_sys::Win32::System::SystemInformation::GetLogicalProcessorInformation(buffer, length) };
    if ok == 0 || buffer.is_null() || length.is_null() {
        return ok;
    }
    // SAFETY: the host wrote `*length` bytes of whole entries into the title's buffer.
    let entries = unsafe {
        std::slice::from_raw_parts_mut(buffer, *length as usize / size_of::<SYSTEM_LOGICAL_PROCESSOR_INFORMATION>())
    };
    let host_cores = entries.iter().filter(|e| e.Relationship == RelationProcessorCore).count();
    let kept = if placement() == Placement::Fast { cut_to(entries, fast_mask()) } else { entries.len() };
    if kept != entries.len() {
        // SAFETY: the title's length, which the host just wrote.
        unsafe { *length = (kept * size_of::<SYSTEM_LOGICAL_PROCESSOR_INFORMATION>()) as u32 };
    }
    static CALLS: AtomicU32 = AtomicU32::new(0);
    let n = CALLS.fetch_add(1, Ordering::Relaxed);
    if n < 4 {
        let shown = &entries[..kept];
        let cores: Vec<String> = shown
            .iter()
            .filter(|e| e.Relationship == RelationProcessorCore)
            .map(|e| format!("{:#x}", e.ProcessorMask))
            .collect();
        let caches = shown.iter().filter(|e| e.Relationship == RelationCache).count();
        tracing::info!(
            call = n + 1,
            host_cores,
            shown_cores = cores.len(),
            logical = shown
                .iter()
                .filter(|e| e.Relationship == RelationProcessorCore)
                .map(|e| e.ProcessorMask.count_ones())
                .sum::<u32>(),
            caches,
            cores = %cores.join(" "),
            fast = %format!("{:#x}", fast_mask()),
            "the title asked for the processors' layout (cores: each core's logical processors; it cannot tell the fast ones)"
        );
    }
    ok
}

/// A thread's id and priority, for the log.
fn about(thread: *mut c_void) -> (u32, i32) {
    // SAFETY: a thread handle the title passes.
    unsafe { (host::GetThreadId(thread), host::GetThreadPriority(thread)) }
}

/// See the module's notes.
pub extern "system" fn SetThreadGroupAffinity(
    thread: *mut c_void,
    affinity: *const GROUP_AFFINITY,
    previous: *mut GROUP_AFFINITY,
) -> i32 {
    if affinity.is_null() {
        // SAFETY: the title's own arguments (the host answers the fault).
        return unsafe { host::SetThreadGroupAffinity(thread, affinity, previous) };
    }
    // SAFETY: the title passes a GROUP_AFFINITY.
    let asked = unsafe { *affinity };
    let placement = placement();
    let (result, applied) = match placement {
        // Left where it was; what it was is still told.
        Placement::Free => {
            let told = if previous.is_null() {
                1
            } else {
                // SAFETY: the title's thread handle and its out pointer.
                unsafe { host::GetThreadGroupAffinity(thread, previous) }
            };
            (told, None)
        }
        Placement::Fast if asked.Group == 0 => {
            let mask = match asked.Mask & fast_mask() {
                0 => fast_mask(),
                mask => mask,
            };
            let ours = GROUP_AFFINITY { Mask: mask, ..asked };
            // SAFETY: the title's thread handle and out pointer; our own copy of its affinity.
            (unsafe { host::SetThreadGroupAffinity(thread, &ours, previous) }, Some(mask))
        }
        // SAFETY: the title's own arguments, as the host function takes them.
        _ => (unsafe { host::SetThreadGroupAffinity(thread, affinity, previous) }, Some(asked.Mask)),
    };
    static CALLS: AtomicU32 = AtomicU32::new(0);
    let n = CALLS.fetch_add(1, Ordering::Relaxed) + 1;
    if n <= SAID_EACH {
        let (id, priority) = about(thread);
        // SAFETY: plain query.
        let by = unsafe { host::GetCurrentThreadId() };
        tracing::info!(
            call = n,
            thread = id,
            priority,
            by,
            group = asked.Group,
            asked = %format!("{:#x}", asked.Mask),
            applied = %applied.map_or_else(|| "not applied".to_owned(), |m| format!("{m:#x}")),
            ok = result != 0,
            "the title keeps a thread on these logical processors"
        );
    } else if n.is_power_of_two() {
        tracing::info!(calls = n, "the title has set where its threads run this many times");
    }
    result
}

/// Made as asked; the first threads are said (id, where the title's code
/// for them starts, and the flags), so that the placement lines can be read.
pub extern "system" fn CreateThread(
    attributes: *const c_void,
    stack: usize,
    start: *const c_void,
    parameter: *const c_void,
    flags: u32,
    id: *mut u32,
) -> *mut c_void {
    let mut ours = 0u32;
    let out = if id.is_null() { &raw mut ours } else { id };
    // SAFETY: the title's own arguments, as the host function takes them
    // (its start routine is the title's, called as the host would).
    let thread = unsafe {
        host::CreateThread(
            attributes.cast(),
            stack,
            std::mem::transmute::<*const c_void, host::LPTHREAD_START_ROUTINE>(start),
            parameter,
            flags,
            out,
        )
    };
    static CALLS: AtomicU32 = AtomicU32::new(0);
    let n = CALLS.fetch_add(1, Ordering::Relaxed) + 1;
    if n <= 2 * SAID_EACH {
        let base = runtime::main_image().unwrap_or(0);
        let at = start as usize;
        let place = if base != 0 && at >= base && at - base < 1 << 31 {
            format!("title+{:#x}", at - base)
        } else {
            format!("{at:#x}")
        };
        // SAFETY: `out` is the title's or ours, written by the host if it made the thread.
        let made = if thread.is_null() { 0 } else { unsafe { *out } };
        tracing::info!(
            call = n,
            thread = made,
            start = %place,
            stack,
            flags = %format!("{flags:#x}"),
            "the title made a thread"
        );
    } else if n.is_power_of_two() {
        tracing::info!(calls = n, "the title has made this many threads");
    }
    thread
}

/// See the module's notes (`VICTORY_PRIORITY_BOOST=1`).
pub extern "system" fn SetProcessPriorityBoost(process: *mut c_void, disable: i32) -> i32 {
    let keep_boosts = std::env::var_os("VICTORY_PRIORITY_BOOST").is_some_and(|v| v == "1");
    let skip = keep_boosts && disable != 0;
    static CALLS: AtomicU32 = AtomicU32::new(0);
    if CALLS.fetch_add(1, Ordering::Relaxed) < 8 {
        tracing::info!(
            boosts_off = disable != 0,
            applied = !skip,
            "the title sets the system's short priority boosts for the process (VICTORY_PRIORITY_BOOST=1: they stay on)"
        );
    }
    if skip {
        return 1;
    }
    // SAFETY: the title's own arguments, as the host function takes them.
    unsafe { host::SetProcessPriorityBoost(process, disable) }
}

pub(crate) fn module() -> HleModule {
    HleModule {
        name: "topology",
        dlls: &[
            "kernel32.dll",
            "kernelbase.dll",
            "api-ms-win-core-processthreads-*",
            "api-ms-win-core-processtopology-*",
            "api-ms-win-core-sysinfo-*",
        ],
        exports: vec![
            hle_export!(GetLogicalProcessorInformation),
            hle_export!(SetThreadGroupAffinity),
            hle_export!(CreateThread),
            hle_export!(SetProcessPriorityBoost),
        ],
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_fast_mask_is_the_best_class_where_there_is_a_worse_one() {
        // An i5-13500: six fast cores with two threads each, eight slow ones.
        let mut sets: Vec<(u8, u8)> = (0..12).map(|lp| (lp, 1)).collect();
        sets.extend((12..20).map(|lp| (lp, 0)));
        assert_eq!(split(&sets), (0xfff, 0xf_ffff));
        // All alike: nothing to tell apart.
        assert_eq!(split(&[(0, 0), (1, 0)]), (0, 0b11));
        assert_eq!(split(&[]), (0, 0));
    }

    fn entry(mask: usize, relationship: i32) -> SYSTEM_LOGICAL_PROCESSOR_INFORMATION {
        // SAFETY: plain data; all zeros is a valid entry.
        let mut e: SYSTEM_LOGICAL_PROCESSOR_INFORMATION = unsafe { std::mem::zeroed() };
        e.ProcessorMask = mask;
        e.Relationship = relationship;
        e
    }

    #[test]
    fn cutting_to_the_fast_cores_drops_the_slow_ones_and_their_caches() {
        let mut entries = vec![
            entry(0b11, RelationProcessorCore),
            entry(0b1100, RelationProcessorCore),
            entry(0b1_0000, RelationProcessorCore),
            entry(0b1_0000, RelationCache),
            entry(0b1_1111, RelationCache),
        ];
        let kept = cut_to(&mut entries, 0b1111);
        let left: Vec<(usize, i32)> = entries[..kept].iter().map(|e| (e.ProcessorMask, e.Relationship)).collect();
        assert_eq!(left, [(0b11, RelationProcessorCore), (0b1100, RelationProcessorCore), (0b1111, RelationCache)]);
    }

    #[test]
    fn the_calls_resolve_to_ours() {
        let r = crate::HleResolver::new(crate::HostPolicy::none());
        for (dll, call) in [
            ("api-ms-win-core-sysinfo-l1-1-0.dll", "GetLogicalProcessorInformation"),
            ("api-ms-win-core-processtopology-l1-1-0.dll", "SetThreadGroupAffinity"),
            ("api-ms-win-core-processthreads-l1-1-0.dll", "CreateThread"),
            ("api-ms-win-core-processthreads-l1-1-2.dll", "SetProcessPriorityBoost"),
        ] {
            let symbol = victory_pe::ImportSymbol::Name { hint: 0, name: call.into() };
            assert_eq!(r.classify(dll, &symbol), Some(victory_loader::Provenance::Hle), "{call}");
        }
    }
}

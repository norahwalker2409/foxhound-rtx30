//! Where the process's memory is, said in the log now and then
//! (diagnostics builds; `VICTORY_MEMSTAT_S=<seconds>`, 30 unless set, 0 off).
//!
//! Two counts: what is committed (RAM and page file together), by kind and
//! by whether it lies at the title's addresses; and what of it is in RAM now
//! (the working set, page by page), the same way. The title's memory is the
//! console's, at the addresses the console gives it (4 GiB to 128 GiB here);
//! everything else is the layer's, the driver's and the libraries'.

use std::ffi::c_void;

use windows_sys::Win32::System::Memory::{MEMORY_BASIC_INFORMATION, VirtualQuery};
use windows_sys::Win32::System::ProcessStatus::{K32GetProcessMemoryInfo, K32QueryWorkingSet, PROCESS_MEMORY_COUNTERS, PROCESS_MEMORY_COUNTERS_EX};
use windows_sys::Win32::System::Threading::GetCurrentProcess;

const MEM_COMMIT: u32 = 0x1000;
const MEM_PRIVATE: u32 = 0x20000;
const MEM_MAPPED: u32 = 0x40000;
const MEM_IMAGE: u32 = 0x100_0000;

/// The title's addresses (its allocations seen in the log: 0x1_0000_0000 to
/// about 0x18_7000_0000).
const TITLE: std::ops::Range<usize> = 0x1_0000_0000..0x20_0000_0000;

/// The kinds counted: title memory (mapped or private), the rest mapped,
/// the rest private, images.
const KINDS: [&str; 5] = ["title mapped", "title private", "other mapped", "other private", "images"];

fn kind(base: usize, ty: u32) -> Option<usize> {
    let title = TITLE.contains(&base);
    match ty {
        MEM_MAPPED if title => Some(0),
        MEM_PRIVATE if title => Some(1),
        MEM_MAPPED => Some(2),
        MEM_PRIVATE => Some(3),
        MEM_IMAGE => Some(4),
        _ => None,
    }
}

/// Committed regions, sorted: start, end, kind.
fn regions() -> Vec<(usize, usize, usize)> {
    let mut out = Vec::new();
    let mut at = 0usize;
    loop {
        let mut info: MEMORY_BASIC_INFORMATION = unsafe { std::mem::zeroed() };
        // SAFETY: a plain query about our own address space into our own
        // structure.
        let got = unsafe { VirtualQuery(at as *const c_void, &mut info, std::mem::size_of::<MEMORY_BASIC_INFORMATION>()) };
        if got == 0 {
            break;
        }
        let (base, size) = (info.BaseAddress as usize, info.RegionSize);
        if info.State == MEM_COMMIT
            && let Some(k) = kind(base, info.Type)
        {
            out.push((base, base + size, k));
        }
        match base.checked_add(size) {
            Some(next) if next > at => at = next,
            _ => break,
        }
    }
    out
}

/// The pages in RAM now, as the working set lists them: each page's address
/// and whether it is shareable.
fn resident() -> Vec<(usize, bool)> {
    let mut entries = 1usize << 22;
    for _ in 0..4 {
        let mut buf = vec![0usize; entries + 1];
        // SAFETY: our own buffer of that many bytes; the first word is the
        // count, the others one page each.
        let ok = unsafe { K32QueryWorkingSet(GetCurrentProcess(), buf.as_mut_ptr().cast(), (buf.len() * 8) as u32) };
        let n = buf[0];
        if ok != 0 && n <= entries {
            return buf[1..=n].iter().map(|&w| (w & !0xfff, (w >> 8) & 1 == 1)).collect();
        }
        entries = n.max(entries) + (1 << 18);
    }
    Vec::new()
}

fn say() {
    let mut counters: PROCESS_MEMORY_COUNTERS_EX = unsafe { std::mem::zeroed() };
    counters.cb = std::mem::size_of::<PROCESS_MEMORY_COUNTERS_EX>() as u32;
    // SAFETY: our own process and structure.
    unsafe { K32GetProcessMemoryInfo(GetCurrentProcess(), (&raw mut counters).cast::<PROCESS_MEMORY_COUNTERS>(), counters.cb) };
    let began = std::time::Instant::now();
    let regions = regions();
    let mut committed = [0usize; 5];
    for &(s, e, k) in &regions {
        committed[k] += e - s;
    }
    let pages = resident();
    let mut in_ram = [0usize; 5];
    let mut shared = 0usize;
    for &(page, sharable) in &pages {
        if sharable {
            shared += 4096;
        }
        let i = regions.partition_point(|r| r.1 <= page);
        if let Some(&(s, _, k)) = regions.get(i)
            && s <= page
        {
            in_ram[k] += 4096;
        }
    }
    let mb = |b: usize| b as f64 / (1 << 20) as f64;
    let list = |v: &[usize; 5]| KINDS.iter().zip(v).map(|(n, b)| format!("{n} {:.0}", mb(*b))).collect::<Vec<_>>().join(", ");
    tracing::info!(
        "memory of the process (MB): in RAM {:.0} (peak {:.0}), of it {:.0} shareable; committed {:.0}; in RAM by kind: {}; committed by kind: {} (counted in {} ms)",
        mb(counters.WorkingSetSize),
        mb(counters.PeakWorkingSetSize),
        mb(shared),
        mb(counters.PrivateUsage),
        list(&in_ram),
        list(&committed),
        began.elapsed().as_millis()
    );
}

/// Starts the counting thread, unless `VICTORY_MEMSTAT_S=0`.
pub fn memory_on_schedule() {
    let seconds = std::env::var("VICTORY_MEMSTAT_S").ok().and_then(|v| v.trim().parse::<u64>().ok()).unwrap_or(30);
    if seconds == 0 {
        return;
    }
    let _ = std::thread::Builder::new().name("victory-memstat".into()).spawn(move || {
        loop {
            std::thread::sleep(std::time::Duration::from_secs(seconds));
            say();
        }
    });
}

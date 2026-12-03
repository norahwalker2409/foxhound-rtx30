// Onyx: the launcher of this fork of foxhound (readmet3xt-lab/foxhound v0.8.2, GPL-3.0-or-later),
// tuned for cards that are the limit themselves (RTX 30 class): rendered frames first, presets by
// the card, frame generation only when asked for. One window for everything a player sets before
// the title starts.
//
//  - asks once for the folder of the player's own copy of the title (a folder is enough: the
//    executable in it is found);
//  - a preset (Low, Medium, High) or the settings one by one;
//  - settings: resolution and console profile, DLSS, frame generation, display mode, the card's
//    memory limit, texture loading, frame-rate target, priority, log, further switches;
//  - before the title starts, behind a loading screen: the title's shaders are translated (once
//    per build of the layer and set of switches) and the pipelines earlier runs asked for are
//    compiled, with the very switches of the run;
//  - starts the title, makes its window what "Display" says, and stays in the background:
//    F1 while playing opens the settings (each marked "at once" or "after restart"), with
//    "Restart the game" and "Quit the game";
//  - makes a desktop shortcut on the first start.
//
// It only starts victory.exe (beside it) with environment switches; nothing of the title is in
// it. Settings: %LOCALAPPDATA%\onyx\launcher.ini (a foxhound launcher's settings on the same PC are
// taken over at the first start). Logs: %LOCALAPPDATA%\onyx\logs.
//
// Built by scripts\build-launcher.ps1 with the C# compiler of the .NET Framework that every
// Windows 10/11 has (C# 5: no newer syntax here).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Onyx launcher")]
[assembly: AssemblyProduct("Onyx")]
[assembly: AssemblyDescription("Onyx: settings and start for the foxhound layer, tuned for RTX 30 class cards")]
[assembly: AssemblyCompany("Onyx, based on readmet3xt-lab/foxhound")]
[assembly: AssemblyCopyright("GPL-3.0-or-later")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace Onyx
{
    // The launcher reads no keys, changes no other program's window and starts no system tools: the
    // game's own window tells it of F1 and F2 (VICTORY_LAUNCHER_KEYS) and takes its display mode itself
    // (VICTORY_DISPLAY). Those things, done from outside the game, made antivirus programs flag it.
    // Authenticode, as the layer checks AMD's and NVIDIA's DLLs before loading them: the file's
    // signature valid (no revocation lookup), and here also its signer named.
    static class Trust
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfo { public uint Size; public string Path; public IntPtr Handle; public IntPtr Subject; }
        [StructLayout(LayoutKind.Sequential)]
        struct Data
        {
            public uint Size; public IntPtr Policy, Sip; public uint Ui, Revocation, Choice; public IntPtr File;
            public uint StateAction; public IntPtr State, Url; public uint ProvFlags, UiContext; public IntPtr Settings;
        }
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref Data data);
        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        static readonly Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        // Whether `path` carries a valid signature whose signer's name holds `signer` (kept per file and time).
        public static bool SignedBy(string path, string signer)
        {
            string key;
            try { key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            bool ok;
            if (seen.TryGetValue(key, out ok)) return ok;
            FileInfo file = new FileInfo { Size = (uint)Marshal.SizeOf(typeof(FileInfo)), Path = path };
            IntPtr filePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
            try
            {
                Marshal.StructureToPtr(file, filePtr, false);
                // WTD_UI_NONE, WTD_REVOKE_NONE, WTD_CHOICE_FILE, WTD_STATEACTION_VERIFY then CLOSE,
                // WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL.
                Data data = new Data { Size = (uint)Marshal.SizeOf(typeof(Data)), Ui = 2, Revocation = 0, Choice = 1, File = filePtr, StateAction = 1, ProvFlags = 0x10 | 0x1000 };
                ok = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data) == 0;
                data.StateAction = 2;
                WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
                Marshal.DestroyStructure(filePtr, typeof(FileInfo));
            }
            finally { Marshal.FreeHGlobal(filePtr); }
            if (ok)
            {
                try { ok = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path).Subject.IndexOf(signer, StringComparison.OrdinalIgnoreCase) >= 0; }
                catch (System.Security.Cryptography.CryptographicException) { ok = false; }
            }
            seen[key] = ok;
            return ok;
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dxgi.dll")] public static extern int CreateDXGIFactory1([In] ref Guid iid, out IDxgiFactory1 factory);
    }

    // DXGI's list of graphics adapters (only the calls the card choice makes; the others hold their
    // places in the interfaces' tables).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("29038f61-3839-4626-91fd-086879011a05")]
    interface IDxgiAdapter1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out DxgiAdapterDesc1 desc);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("770aae78-f26f-4dba-a829-253c83d1b387")]
    interface IDxgiFactory1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, out IDxgiAdapter1 adapter);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkObject { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    // launcher.ini: key=value lines; in a value a line break is written as \n, a backslash as two.
    class Store
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "onyx");
        public static readonly string LogDir = Path.Combine(Dir, "logs");
        // The folder of the launcher Onyx grew from: its settings are taken over once ([`TakeOver`]).
        static readonly string FoxhoundDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "foxhound");
        readonly Dictionary<string, string> values = new Dictionary<string, string>();
        static string File_ { get { return Path.Combine(Dir, "launcher.ini"); } }

        // The first start on a PC where a foxhound launcher ran: its settings (the game folder, the Streamline
        // folder, the choices, further switches) and key bindings are copied here; foxhound's own folder is left
        // as it is. The layer's caches and the title's saves are shared anyway (%LOCALAPPDATA%\victory).
        static void TakeOver()
        {
            try
            {
                if (File.Exists(File_) || !File.Exists(Path.Combine(FoxhoundDir, "launcher.ini"))) return;
                Directory.CreateDirectory(Dir);
                foreach (string name in new string[] { "launcher.ini", "controls.txt" })
                {
                    string from = Path.Combine(FoxhoundDir, name);
                    if (File.Exists(from)) File.Copy(from, Path.Combine(Dir, name), false);
                }
                // (A desktop shortcut of Onyx's own is made at its first start, as foxhound made its.)
                List<string> kept = new List<string>();
                foreach (string line in File.ReadAllLines(File_, Encoding.UTF8))
                    if (!line.StartsWith("shortcut_made=", StringComparison.Ordinal)) kept.Add(line);
                File.WriteAllLines(File_, kept.ToArray(), new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static Store Load()
        {
            TakeOver();
            Store s = new Store();
            try
            {
                foreach (string line in File.ReadAllLines(File_, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) s.values[line.Substring(0, eq)] = Unescape(line.Substring(eq + 1));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        // \\ is a backslash, \n a line break (a path may hold "\n" itself).
        static string Unescape(string v)
        {
            StringBuilder b = new StringBuilder(v.Length);
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] == '\\' && i + 1 < v.Length) { i++; b.Append(v[i] == 'n' ? '\n' : v[i]); }
                else b.Append(v[i]);
            }
            return b.ToString();
        }

        public string Get(string key, string otherwise)
        {
            string v;
            return values.TryGetValue(key, out v) ? v : otherwise;
        }

        public bool Has(string key) { return values.ContainsKey(key); }

        public void Set(string key, string value) { values[key] = value ?? ""; }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> p in values) lines.Add(p.Key + "=" + p.Value.Replace("\r", "").Replace("\\", "\\\\").Replace("\n", "\\n"));
                lines.Sort(StringComparer.Ordinal);
                File.WriteAllLines(File_, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Whether Windows can give programs the memory the game needs: RAM and page file together (the
    // commit limit). While the game runs the test PC commits about 48 GB in all (31 GB of RAM, the rest
    // in its page file); past the limit allocations fail and the title stops ("Failed to allocate ...").
    // A page file whose size Windows manages grows as needed: no warning then.
    // Windows 10's own Direct3D 12 refuses the root signatures every translated shader uses (descriptor
    // heaps indexed directly); victory.exe then loads Microsoft's newer runtime (the D3D12 Agility SDK)
    // from a D3D12 folder beside it (apps\victory\src\agility.rs). `victory get-d3d12` fetches it.
    static class D3d12Check
    {
        static bool Windows10()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    return k != null && int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber", "")), out build) && build < 22000;
                }
            }
            catch (Exception) { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);

        // Under Wine or Proton (its ntdll exports wine_get_version, as xmem.rs asks). Proton
        // says it is Windows 10, but its Direct3D 12 (vkd3d-proton) takes the root signatures
        // and reads no D3D12 folder, and the fetch needs Windows PowerShell and Microsoft's
        // signature check, which Wine has not: asking for it only stopped the start (#79).
        static bool Wine()
        {
            try
            {
                IntPtr ntdll = GetModuleHandleW("ntdll.dll");
                if (ntdll != IntPtr.Zero && GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero) return true;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Wine")) { return k != null; }
            }
            catch (Exception) { return false; }
        }

        // True on Windows 10 (not Wine) while D3D12\D3D12Core.dll is not beside victory.exe.
        // VICTORY_D3D12_CHECK=0 skips the question (victory.exe then starts with Windows' own).
        public static bool Missing(string here)
        {
            if (Environment.GetEnvironmentVariable("VICTORY_D3D12_CHECK") == "0") return false;
            return Windows10() && !Wine() && !File.Exists(Path.Combine(Path.Combine(here, "D3D12"), "D3D12Core.dll"));
        }

        // The launcher started on its own, away from its folder (opened from inside the zip,
        // which Windows unpacks one file at a time into a temporary folder): victory.exe is
        // not beside it, and neither is the D3D12 folder (#79, "victory.exe from the same
        // folder works").
        public static string Away(string here)
        {
            if (File.Exists(Path.Combine(here, "victory.exe"))) return null;
            return "victory.exe is not beside Onyx.exe (" + here + ").\n\n" +
                "Unpack the whole release zip into one folder first, then start Onyx.exe from there (not from inside the zip).";
        }

        public const string Question =
            "This is Windows 10. Its own Direct3D 12 refuses the root signatures the game's translated shaders need, and the game would stop at the start.\n\n" +
            "Microsoft's newer runtime (the D3D12 Agility SDK, D3D12Core.dll) takes them. Download it now from nuget.org (about 20 MB, once)?\n\n" +
            "It goes into the D3D12 folder beside victory.exe and is kept only when Microsoft signed it. It is Microsoft's, under Microsoft's licence (saved beside it).";
    }

    static class MemoryCheck
    {
        [StructLayout(LayoutKind.Sequential)]
        class Status
        {
            public uint Length = 64;
            public uint Load;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
        }

        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] Status s);

        // RAM and page file at least, in GB.
        const double Needed = 52;

        // The PC's RAM in GB (0: not known).
        public static double RamGb()
        {
            Status s = new Status();
            return GlobalMemoryStatusEx(s) ? s.TotalPhys / 1073741824.0 : 0;
        }

        // Null when there is enough, else the warning's text.
        public static string Warning()
        {
            Status s = new Status();
            if (!GlobalMemoryStatusEx(s)) return null;
            double ram = s.TotalPhys / 1073741824.0;
            double most = MostPageFileGb();
            if (most < 0) return ManagedWarning(s, ram);
            if (ram + most >= Needed) return null;
            string file = most == 0 ? "no page file" : string.Format("a page file of at most {0:0} GB", most);
            return string.Format(
                "Windows can give programs at most {0:0} GB of memory on this PC: {1:0} GB of RAM and {2}.\n\n" +
                "While the game runs, the test PC uses about 48 GB of it. When Windows runs out, the game stops, often with \"Failed to allocate\".\n\n" +
                "Fix: Start, type \"View advanced system settings\", then Performance: Settings, Advanced, Virtual memory: Change. Tick \"Automatically manage paging file size for all drives\" (or set a maximum of at least {3:0} MB), then restart Windows.\n\n" +
                "Play anyway?",
                ram + most, ram, file, Math.Ceiling(Needed - ram) * 1024);
        }

        // For a page file whose size Windows manages: null when it can grow far enough, else the
        // warning's text. Windows grows such a file only as far as the drive's free space and its own
        // cap (three times the RAM or 4 GB, at most an eighth of the drive) let it. Issue #9: a PC with
        // 32 GB of RAM stood at a limit of 35 GB, 3.3 GB of it left, when the title stopped with
        // "Failed to allocate upload buffer" as its world loaded.
        static string ManagedWarning(Status s, double ram)
        {
            // (The commit limit less the RAM: the page files' present size.)
            return ManagedWarning(PagingFiles(), ram, Math.Max(0, (s.TotalPageFile - s.TotalPhys) / 1073741824.0), DriveGb);
        }

        // A drive's free space and size in GB, null when they cannot be read.
        static double[] DriveGb(string drive)
        {
            try
            {
                DriveInfo info = new DriveInfo(drive);
                return new double[] { info.AvailableFreeSpace / 1073741824.0, info.TotalSize / 1073741824.0 };
            }
            catch (Exception) { return null; }
        }

        // ManagedWarning for the page file entries `files`, `ram` and `now` GB of RAM and page files,
        // and drives as `readDrive` reads them (free space, size).
        static string ManagedWarning(string[] files, double ram, double now, Func<string, double[]> readDrive)
        {
            if (files == null) return null;
            List<string> drives = new List<string>();
            foreach (string f in files)
            {
                string[] p = f.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                long min = 0, max = 0;
                bool managed = p[0].StartsWith("?") || p.Length < 3
                    || (long.TryParse(p[1], out min) && long.TryParse(p[2], out max) && min == 0 && max == 0);
                if (!managed) return null;                                  // fixed and managed together: not judged
                if (!p[0].StartsWith("?") && (p[0].Length < 2 || p[0][1] != ':')) return null;
                string drive = p[0].StartsWith("?") ? (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") : p[0].Substring(0, 2);
                if (!drives.Contains(drive.ToUpperInvariant())) drives.Add(drive.ToUpperInvariant());
            }
            if (drives.Count == 0) return null;
            double free = 0, cap = 0;
            foreach (string d in drives)
            {
                double[] gb = readDrive(d);
                if (gb == null) return null;
                free += gb[0];
                cap += Math.Min(Math.Max(3 * ram, 4), gb[1] / 8);
            }
            double reach = ram + Math.Min(now + free, cap);
            if (reach >= Needed) return null;
            string where = string.Join(", ", drives.ToArray());
            // (Space freed helps only while Windows' own cap is far enough off.)
            bool byDisk = now + free < cap && ram + cap >= Needed;
            return string.Format(
                "Windows manages the page file's size, but it can grow only so far: Windows can give programs at most about {0:0} GB of memory on this PC ({1:0} GB of RAM, a page file of {2:0} GB now on {3}, {4}).\n\n" +
                "While the game runs, the test PC uses about 48 GB of it. When Windows runs out, the game stops, often with \"Failed to allocate\".\n\n" +
                "Fix: {5}, then restart Windows.\n\n" +
                "Play anyway?",
                reach, ram, now, where,
                byDisk ? string.Format("{0:0} GB free there", free) : string.Format("Windows grows it to at most {0:0} GB there", cap),
                byDisk
                    ? string.Format("free at least {0:0} GB on {1}, or put the page file on a drive with more free space (Start, type \"View advanced system settings\", then Performance: Settings, Advanced, Virtual memory: Change)", Math.Ceiling(Needed - reach), where)
                    : string.Format("set a page file of a fixed size instead (Start, type \"View advanced system settings\", then Performance: Settings, Advanced, Virtual memory: Change; untick \"Automatically manage\", choose \"Custom size\" with a maximum of at least {0:0} MB)", Math.Ceiling(Needed - ram) * 1024));
        }

        // The registry's page file entries ("path min max" in MB), null when they cannot be read.
        static string[] PagingFiles()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management"))
                {
                    return k == null ? null : k.GetValue("PagingFiles") as string[];
                }
            }
            catch (Exception) { return null; }
        }

        // The most the page files may grow to, in GB: -1 when Windows manages a size (it grows as
        // needed, ManagedWarning) or the setting cannot be read.
        static double MostPageFileGb()
        {
            string[] files = PagingFiles();
            if (files == null) return -1;
            double sum = 0;
            foreach (string f in files)
            {
                string[] p = f.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                if (p[0].StartsWith("?") || p.Length < 3) return -1;    // managed by Windows
                long min, max;
                if (!long.TryParse(p[1], out min) || !long.TryParse(p[2], out max)) return -1;
                if (min == 0 && max == 0) return -1;                    // "System managed size"
                sum += max / 1024.0;
            }
            return sum;                                                 // 0: no page file
        }
    }

    // Programs that use the graphics card beside the game. Where the card sets the frame rate (Card.Light) they take
    // frames from it: one session on an RTX 3060 12 GB (2026-11-30) with Magpie's frame generation on the game's window
    // and Premiere Pro open ran at 8 to 15 fps, the card busy 80 to 100 ms a frame. Only the process list is read.
    static class SharedCard
    {
        // Process name (no .exe) and what to call it. The frame tools are not named when "Lossless Scaling" is chosen.
        static readonly string[][] FrameTools = {
            new string[] { "Magpie", "Magpie" },
            new string[] { "LosslessScaling", "Lossless Scaling" },
        };
        static readonly string[][] Heavy = {
            new string[] { "Adobe Premiere Pro", "Adobe Premiere Pro" },
            new string[] { "AfterFX", "Adobe After Effects" },
            new string[] { "Resolve", "DaVinci Resolve" },
            new string[] { "blender", "Blender" },
        };

        static void Find(string[][] list, List<string> found)
        {
            foreach (string[] app in list)
            {
                Process[] running = null;
                try { running = Process.GetProcessesByName(app[0]); }
                catch (Exception) { }
                if (running == null) continue;
                if (running.Length > 0 && !found.Contains(app[1])) found.Add(app[1]);
                foreach (Process p in running) p.Dispose();
            }
        }

        // Null when none runs or the card is not a light one, else the warning's text.
        public static string Warning(Store s, Card card)
        {
            if (!card.Light) return null;
            List<string> tools = new List<string>(), heavy = new List<string>();
            if (s.Get("framegen", "0") != "lossless") Find(FrameTools, tools);
            Find(Heavy, heavy);
            if (tools.Count + heavy.Count == 0) return null;
            List<string> all = new List<string>(tools);
            all.AddRange(heavy);
            int n = all.Count;
            StringBuilder text = new StringBuilder();
            text.AppendFormat("{0} {1} running. On this graphics card ({2}) the card, not the processor, sets the game's frame rate, and {3} the card beside the game.",
                string.Join(", ", all.ToArray()), n == 1 ? "is" : "are", card.Name, n == 1 ? "it uses" : "they use");
            if (tools.Count > 0)
                text.Append(" A scaler or frame generator works on the game's window every frame while it is on; for generated frames on this card choose \"AMD FSR 3, 2x\" under Frame Generation instead, once the game holds 30 fps without it.");
            text.Append("\n\nMeasured: one session on an RTX 3060 with Magpie's frame generation on the game and Premiere Pro open ran at 8 to 15 fps, the card busy 80 to 100 ms a frame.");
            text.AppendFormat("\n\nClose {0} for the best frame rate.\n\nPlay anyway?", n == 1 ? "it" : "them");
            return text.ToString();
        }
    }

    // The graphics card a run uses, by the layer's rule: the first hardware adapter whose name holds
    // VICTORY_ADAPTER (a further switch or the environment), else the one with the most memory of its own.
    // The choice is DXGI's: the registry's figure for an integrated GPU can be larger than a graphics
    // card's (issue #14). The size is the registry's for the chosen card where it has one.
    class Card
    {
        public string Name = "";
        public double Gb;   // 0: not found
        public bool Nvidia { get { return Name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0; } }
        // DLSS Multi Frame Generation (3x to 6x): GeForce RTX 50 cards.
        public bool Rtx50 { get { return Nvidia && System.Text.RegularExpressions.Regex.IsMatch(Name, @"RTX\s*50\d\d"); } }
        public bool Amd { get { return Name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || Name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0; } }

        // 20, 30, 40, 50 for a GeForce RTX card of that series; 0: another card.
        public int RtxSeries
        {
            get
            {
                if (!Nvidia) return 0;
                Match m = Regex.Match(Name, @"RTX\s*(\d\d)\d\d");
                return m.Success ? int.Parse(m.Groups[1].Value) : 0;
            }
        }

        // DLSS Frame Generation: GeForce RTX 40 and later. An RTX 20 or 30 card has DLSS Super Resolution only and a GTX
        // card no DLSS, so VICTORY_FRAMEGEN on one only costs Streamline's set-up (true for cards not known by name).
        public bool DlssFrameGen
        {
            get
            {
                if (!Nvidia) return true;
                if (Name.IndexOf("GTX", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                return RtxSeries == 0 || RtxSeries >= 40;
            }
        }

        // A card that, not the processor, sets the frame rate: by name, GeForce RTX 20, RTX 30 up to the 3070 Ti, the 50
        // and 60 tiers of RTX 40 and RTX 50, and GTX cards. Measured on an RTX 3060 12 GB with a Core i5-13500
        // (2026-11-30, Series S profile, the title's own upscaling): the card worked 40 to 100 ms a frame in the world, the
        // preparing thread 17 to 46 ms; on the RTX 4070 SUPER the rules below were made on, the processor is the limit.
        // Other cards (AMD, Intel, unknown names) are not judged.
        public bool Light
        {
            get
            {
                if (!Nvidia) return false;
                Match m = Regex.Match(Name, @"RTX\s*(\d\d)(\d)\d");
                if (!m.Success) return Name.IndexOf("GTX", StringComparison.OrdinalIgnoreCase) >= 0;
                int series = int.Parse(m.Groups[1].Value), tier = int.Parse(m.Groups[2].Value);
                if (series <= 20) return true;
                if (series == 30) return tier <= 7;
                return tier <= 6;
            }
        }

        public static Card Detect()
        {
            string named = Environment.GetEnvironmentVariable("VICTORY_ADAPTER") ?? "";
            foreach (string raw in Store.Load().Get("extra", "").Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.StartsWith("#")) continue;
                string key = line.Substring(0, eq).Trim().ToUpperInvariant();
                if (key == "VICTORY_ADAPTER" || key == "ADAPTER") named = line.Substring(eq + 1).Trim();
            }
            named = named.Trim();
            Card best = new Card();
            try
            {
                Guid iid = typeof(IDxgiFactory1).GUID;
                IDxgiFactory1 factory;
                if (Native.CreateDXGIFactory1(ref iid, out factory) == 0 && factory != null)
                {
                    long most = -1;
                    for (uint i = 0; i < 64; i++)
                    {
                        IDxgiAdapter1 a;
                        if (factory.EnumAdapters1(i, out a) != 0 || a == null) break;
                        DxgiAdapterDesc1 d;
                        int hr = a.GetDesc1(out d);
                        Marshal.ReleaseComObject(a);
                        if (hr != 0 || (d.Flags & 2) != 0) continue;   // 2: the software adapter
                        long own = (long)d.DedicatedVideoMemory.ToUInt64();
                        string name = (d.Description ?? "").Trim();
                        if (named.Length > 0 && name.IndexOf(named, StringComparison.OrdinalIgnoreCase) >= 0) { best.Name = name; best.Gb = own / 1073741824.0; break; }
                        if (own > most) { most = own; best.Name = name; best.Gb = own / 1073741824.0; }
                    }
                    Marshal.ReleaseComObject(factory);
                }
            }
            catch (Exception) { }
            if (best.Name.Length == 0) return FromRegistry(null);
            Card listed = FromRegistry(best.Name);
            if (listed.Gb > 0) best.Gb = listed.Gb;
            return best;
        }

        // The registry's cards: the one named (null: the one with the most memory).
        static Card FromRegistry(string only)
        {
            Card best = new Card();
            try
            {
                using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return best;
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey k = cls.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                object size = k.GetValue("HardwareInformation.qwMemorySize");
                                object name = k.GetValue("DriverDesc");
                                if (size == null || name == null) continue;
                                if (only != null && !string.Equals(name.ToString().Trim(), only, StringComparison.OrdinalIgnoreCase)) continue;
                                double gb = Convert.ToInt64(size) / 1073741824.0;
                                if (gb > best.Gb) { best.Gb = gb; best.Name = name.ToString(); }
                            }
                        }
                        catch (Exception) { }   // subkeys this user may not open
                    }
                }
            }
            catch (Exception) { }
            return best;
        }
    }

    // The processor: its name, its cores and of them the fast ones, and its threads. A processor with two kinds of
    // cores (Intel's 12th generation and later with E-cores) is told apart by the efficiency class Windows gives
    // each core (the fast cores have the higher one).
    class Cpu
    {
        public string Name = "";
        public int Cores, FastCores, Threads;

        public bool Hybrid { get { return FastCores > 0 && FastCores < Cores; } }

        public string Text
        {
            get
            {
                if (Cores <= 0) return Name.Length > 0 ? Name : "processor not found";
                string kinds = Hybrid ? string.Format("{0}P + {1}E cores", FastCores, Cores - FastCores) : Cores + " cores";
                return string.Format("{0}  ·  {1}, {2} threads", Name, kinds, Threads);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

        static Cpu current;

        // Looked at once a run.
        public static Cpu Current { get { if (current == null) current = Detect(); return current; } }

        static Cpu Detect()
        {
            Cpu c = new Cpu();
            c.Threads = Environment.ProcessorCount;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    if (k != null) c.Name = Regex.Replace(Regex.Replace(Convert.ToString(k.GetValue("ProcessorNameString", "")), @"\(R\)|\(TM\)|\d+(st|nd|rd|th) Gen |Core\b|CPU|Processor|@.*$", "", RegexOptions.IgnoreCase), @"\s+", " ").Trim();
            }
            catch (Exception) { }
            // RelationProcessorCore (0): one entry a core; its PROCESSOR_RELATIONSHIP starts 8 bytes in with the
            // flags (SMT) and the efficiency class.
            uint length = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref length);
            if (length == 0) return c;
            IntPtr buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buffer, ref length)) return c;
                List<int> classes = new List<int>();
                int at = 0;
                while (at + 10 <= (int)length)
                {
                    int size = Marshal.ReadInt32(buffer, at + 4);
                    if (size <= 0) break;
                    classes.Add(Marshal.ReadByte(buffer, at + 9));
                    at += size;
                }
                c.Cores = classes.Count;
                int top = 0;
                foreach (int k in classes) top = Math.Max(top, k);
                foreach (int k in classes) if (k == top) c.FastCores++;
            }
            catch (Exception) { }
            finally { Marshal.FreeHGlobal(buffer); }
            return c;
        }
    }

    class Opt
    {
        public string Key, Label, Otherwise, Hint;
        public string[] Values, Names;
        public bool Live;   // takes effect at once, in a running game
        public Opt(string key, string label, bool live, string otherwise, string[] values, string[] names, string hint)
        {
            Key = key; Label = label; Live = live; Otherwise = otherwise; Values = values; Names = names; Hint = hint;
        }
    }

    static class Settings
    {
        // Hardware ray tracing: the "Ray tracing" row's third choice, hidden (and not passed on) until its release.
        // (static readonly, not const: a const false here makes the compiler warn of unreachable choices.)
        public static readonly bool HwRtShown = false;

        public static Opt[] Options(Card card)
        {
            string cardText = card.Gb > 0 ? string.Format("{0}, {1:0.#} GB", card.Name, card.Gb) : "not found";
            return new Opt[] {
                new Opt("preset", "Preset", false, "custom",
                    new string[] { "auto", "custom", "low", "medium", "high" },
                    new string[] { "Auto: by this PC (" + Settings.PresetName(Settings.PresetFor(card)) + " here)", "Custom (the settings below as you set them)", "Low: 6-8 GB cards and laptops, 16 GB of RAM", "Medium: 8-12 GB cards (RTX 3060 class)", "High: 16 GB and more with 8 cores or more" },
                    "Sets the lists below at once; change any of them afterwards and the preset becomes Custom. Auto picks Low, Medium or High by the graphics card found, at every start (so a copy moved to another PC follows it); a new install starts on Auto. " +
                    "No preset changes Frame Generation: it stays as you set it (on RTX 20 and 30 with MFG Unlocker beside victory.exe a new install starts with DLSS 3x). " +
                    "Low: the Series S profile, DLSS Performance with its lightest network (E), smaller textures on cards under 8.5 GB, the title's own 30 fps. " +
                    "Medium: the Series S profile, DLSS Quality with the sharp network (K), the title's own 30 fps (an RTX 3060 12 GB renders 13-16 frames a second in the busiest streets and 26-28 in quiet places with it, measured 2026-12-02). " +
                    "High: the Series X profile at 1440p, DLSS Balanced, frame rate up to 60 (Auto picks it only with 16 GB of card memory and a processor of 8 cores or more). Auto also sets what the processor asks: on one with fast and slow cores the title's thread placement is left to Windows, and on one of six cores or fewer with a strong card the texture pass keeps to 16 ms. " +
                    "No preset changes how many objects the game draws, which is what limits these cards most: Low saves the card's memory more than it adds frames. " +
                    "For this card (" + cardText + "): " + Settings.PresetName(Settings.PresetFor(card)) + "."),
                new Opt("resolution", "Resolution", false, "1440",
                    new string[] { "1080", "1440", "3440", "4k" },
                    new string[] { "1080p class: Series S profile (lightest)", "1440p: Series X profile (tested)", "3440x1440 ultrawide: Series X profile (one display)", "4K: Series X profile" },
                    "The console profile the program is told it runs on, and its output size. Series S: the program's own low-resolution scene (1080p output), the lightest on the card's memory; for cards under 12 GB, with DLSS and Frame Generation as on Series X. 1440p on the Series X profile is the tested choice. 3440x1440 ultrawide is the same Series X profile at a wider output, run on one 3440x1440 display with DLSS on. 4K is the profile's stock output (scene 1440p unless DLSS sets it)."),
                new Opt("dlss", "DLSS", false, "balanced",
                    new string[] { "off", "dlaa", "quality", "balanced", "performance" },
                    new string[] { "Off (the title's own upscaling)", "DLAA (scene at full size)", "Quality (scene at 67%)", "Balanced (scene at 58%)", "Performance (scene at 50%)" },
                    "NVIDIA RTX cards, both profiles (on Series S it takes the place of the title's own upscaling to 1080p). Needs the folder of NVIDIA's Streamline SDK (set above; NVIDIA's licence does not let it be shipped here). A smaller scene is less work for the card; where the processor is the limit it changes nothing. " +
                    "(Ultra Performance, a third of the output, was offered in 0.8.2.4: the layer runs it, but the game's picture broke up in play on an RTX 3060, 2026-11-30, so it is not offered.)"),
                new Opt("dlss_model", "DLSS model", false, "auto",
                    new string[] { "auto", "default", "k", "e" },
                    new string[] { "Auto (K on RTX 20 and 30, NVIDIA's pick on later cards)", "NVIDIA's pick (preset M in Performance: the heaviest)", "Transformer K (sharp; about 1 ms lighter than M on an RTX 3060)", "CNN E (lightest; softer in motion)" },
                    "The network DLSS upscales with (VICTORY_DLSS_PRESET), for every DLSS mode. Measured on an RTX 3060, 960 x 540 to 1920 x 1080, 300 runs each (2026-11-30): NVIDIA's pick in Performance mode is preset M, 2.6 ms a frame (median 3.1 to 3.7); K 1.5 ms (2.0); E 0.65 ms (1.1). RTX 20 and 30 cards lack the number formats the newest models are made for and pay most for them. Where the card is the limit, every ms counts; elsewhere the sharper model costs little."),
                new Opt("fsr", "FSR upscaling", false, "off",
                    new string[] { "off", "auto", "3" },
                    new string[] { "Off", "FSR (FSR 4 where the driver offers it, else FSR 3.1)", "FSR 3.1" },
                    "AMD FSR upscales the program's scene on the PC, on any card and both profiles, in the place of the program's own (which on the Series X profile upscales nothing). Used only when DLSS is off. FSR 4 runs only where AMD's driver offers it (Radeon RX 9000 with a current driver); elsewhere FSR 3.1 runs and the log says which. Needs AMD's FidelityFX upscaler DLL (amd_fidelityfx_upscaler_dx12.dll from AMD's FidelityFX SDK) in the fidelityfx folder beside victory.exe; it is not shipped here. With it, AMD FSR 3 frame generation also works on the Series X profile."),
                new Opt("framegen", "Frame Generation", false, "0",
                    card.Rtx50 ? new string[] { "0", "1", "3", "4", "5", "6", "fsr", "lossless" }
                        : card.DlssFrameGen ? new string[] { "0", "1", "fsr", "lossless" }
                        : card.RtxSeries >= 20 ? new string[] { "0", "fsr", "unlocker", "unlocker3", "lossless" }
                        : new string[] { "0", "fsr", "lossless" },
                    card.Rtx50
                        ? new string[] { "Off", "2x (needs DLSS)", "3x (Multi Frame Generation, untested)", "4x (Multi Frame Generation, untested)", "5x (Multi Frame Generation, untested)", "6x (Multi Frame Generation, untested)", "AMD FSR 3, 2x", "Lossless Scaling (start it yourself)" }
                        : card.DlssFrameGen ? new string[] { "Off", "On (RTX 40 or later, needs DLSS)", "AMD FSR, 2x (needs DLSS or FSR upscaling)", "Lossless Scaling (start it yourself)" }
                        // RTX 20 and 30: DLSS Frame Generation through MFG Unlocker (Onyx's package carries it).
                        : card.RtxSeries >= 20 ? new string[] { "Off", "AMD FSR, 2x (needs DLSS or FSR upscaling)", Settings.UnlockerThere() ? "DLSS 2x through MFG Unlocker (third party, found)" : "DLSS 2x through MFG Unlocker (not found: see the hint)", Settings.UnlockerThere() ? "DLSS 3x through MFG Unlocker (third party, found)" : "DLSS 3x through MFG Unlocker (not found: see the hint)", "Lossless Scaling (start it yourself)" }
                        : new string[] { "Off", "AMD FSR, 2x (needs DLSS or FSR upscaling)", "Lossless Scaling (start it yourself)" },
                    "DLSS Frame Generation: frames between the program's are made by the card (smoother, not more responsive; best from a steady 30 fps up). Needs DLSS on, hardware-accelerated GPU scheduling in Windows, and full screen (in a window it shows no extra frames). 3x to 6x (RTX 50 only) are DLSS Multi Frame Generation, not tested here; the game asks for no more than the card and driver report, so a choice above that gives what they offer. " +
                    "DLSS 3x through MFG Unlocker, RTX 3060 12 GB in the city (2026-12-02): 10-14 frames rendered and 33-42 shown a second (about 15 rendered without it), the unlocker offering up to 6x; smoother to look at, as responsive as the rendered frames. " +
                    "DLSS through MFG Unlocker (RTX 20 and 30): MFG Unlocker by dashdogy (open source, MIT, github.com/dashdogy/MFG-Unlocker, not ours and not signed) lets DLSS Frame Generation run on these cards; its menu (Backspace) can also switch to Intel's XeSS frame generation. DLSS's frames usually keep shadows and moving cars steadier than FSR 3's (not measured in this game), but it costs the card more time and more of its memory (DLSS Frame Generation took 1.4 GB on the development PC at 1440p). Onyx's package carries it as winmm.dll beside victory.exe (MFG Unlocker v1.7.2 as published; delete that file to go without); needs DLSS on. " +
                    "AMD FSR frame generation (FSR 4 where AMD's driver offers it, on Radeon RX 9000; FSR 3 elsewhere, and the log says which): frames between the program's made in the game from its depth and motion vectors, with the picture without the interface (any card; it needs DLSS or FSR upscaling on either profile, which feeds it: without one the game can stop on its own check, so it stays off and the log says why. AMD and Intel cards have no DLSS: choose FSR upscaling). Needs AMD's FidelityFX files (amd_fidelityfx_loader_dx12.dll and amd_fidelityfx_framegeneration_dx12.dll from AMD's FidelityFX SDK, MIT licence) in a fidelityfx folder beside victory.exe. On the development PC: about 27 rendered and 54 shown a second, smoother, but with artefacts where frames differ most at this base rate (rain, hard edges, thin details); with DLSS Quality the whole PC froze after a few minutes of busy play, with Balanced not in 14 minutes. " +
                    "Lossless Scaling: the game is set up for the Lossless Scaling app's frame generation, which you start yourself (LSFG, X2 or Adaptive, then Scale and click the game): borderless full screen, DLSS Frame Generation off, frames shown at the next refresh. It sees the finished picture, so the interface and small bright details can smear, and it shares the card with the game: on the development PC busy scenes fell to 15 rendered and 30 shown a second. This choice sets the game up as in the one session that did not freeze there (a window, DLSS Balanced, 2.5 GB of the card left to the app, our helper threads at normal priority); with DLSS Quality and full screen two sessions froze the whole PC. " +
                    "Experimental: reports of the program stopping at its first loading with DLSS on: with the 60 fps frame rate (RTX 4090, RTX 5070 Ti), and with 30 fps on a PC whose memory for programs (RAM and page file) was nearly used up (RTX 5070, issue #9)."),
                new Opt("fg_min", "FG under 30 fps", false, "on",
                    new string[] { "on", "30" },
                    new string[] { "Keep it on", "Turn frame generation off while the game runs under 30 fps" },
                    "Your choice: by default frame generation runs whenever you turn it on. With the second choice it is held off while the game's own frames come under a steady 30 a second (a generated frame between two slow ones is shown late) and comes back when 30 holds again; the log says each switch."),
                new Opt("display", "Display", false, "fullscreen",
                    new string[] { "fullscreen", "borderless", "windowed" },
                    new string[] { "Fullscreen (black bars as needed)", "Borderless window", "Window with a title bar (shows fps)" },
                    "How the game's window is shown (the game sets it when it starts). Fullscreen keeps the picture's aspect ratio with black bars when the monitor differs; the explicit 3440x1440 ultrawide resolution keeps its wide output. Exclusive fullscreen is not available."),
                new Opt("vram", "VRAM limit", false, "auto",
                    new string[] { "auto", "6", "8", "10", "12", "16", "20", "24" },
                    new string[] { "Auto (what Windows gives; card: " + cardText + ")", "6 GB", "8 GB", "10 GB", "12 GB", "16 GB", "20 GB", "24 GB" },
                    "The most of the card's memory the layer plans with. Auto: the budget Windows reports. A lower limit leaves memory to other programs and keeps a small card from overflowing into the PC's memory (which is slow). The tested setup uses 11.6 GB at 1440p; under 12 GB choose the Series S profile."),
                new Opt("textures", "Texture loading", false, "auto",
                    new string[] { "auto", "sharp", "ondemand" },
                    new string[] { "Auto (all detail)", "All detail loaded (sharp)", "Detail on demand (less VRAM, blurry or missing textures)" },
                    "All detail loaded: every texture level is put on the card. On demand: levels are loaded as they are needed; less memory, but on a full card textures stay blurry or missing (Series S test at 6 GB, 2026-11-28). Auto: all detail on every card."),
                new Opt("texture_limit", "Texture size", false, "auto",
                    new string[] { "auto", "full", "2048", "1024" },
                    new string[] { "Auto (" + Settings.TextureLimitText(Settings.TextureLimitFor(card)) + " on this card)", "Full (as the title has them)", "Up to 2048 pixels (8 GB cards)", "Up to 1024 pixels (6 GB cards)" },
                    "New in this test build, untested: the largest textures (block-compressed ones the game fills, of 2048 or 4096 pixels) are put on the card without their largest level(s), up to the size chosen. Each level left out is three quarters of that texture's memory, on the card and in the PC's memory that uploads it. " +
                    "Up close they are softer; from a few metres the picture is the same. Measured by others with the same idea (fxceless/victory-fork PR #610): an RTX 3050 8 GB on the Series S profile went from about 355 to about 220 ms a frame and freed about 1 GB. " +
                    "Auto: 1024 under 6.5 GB of card memory, 2048 under 8.5 GB, full above. Tables the game reads texel by texel are never made smaller."),
                new Opt("water", "Water", false, "light",
                    new string[] { "light", "nopatches" },
                    new string[] { "With its light (dark patches can show)", "No dark patches (darker water, faster)" },
                    "The water's see-through light is made tile by tile by two of the game's programs whose translation for NVIDIA cards leaves some tiles black: dark patches around people and floating objects. Leaving them out removes every patch and about 15 ms of the card's work a frame in water scenes, and the water looks darker and bluer (no teal glow). A real fix of the translation would bring the light back without the patches."),
                new Opt("motion_blur", "Motion blur", false, "off",
                    new string[] { "off", "on" },
                    new string[] { "Off (no smears or blocks on camera turns)", "On (the game's own)" },
                    "The game blurs by one frame's movement, made for 30 frames a second: at the 12 to 20 a PC makes, its smears are twice as long or more and break into blocks of an older picture on camera turns (ghosting). Off: its first pass (the downsample, four variants) is left out, so the later passes find no movement and blur nothing (as ProjectLeonida/mandy and voidopcode/vilocity do it; clean in their recorded camera turns). Also a little less work for the card."),
                new Opt("ambient", "Dark areas", false, "0.8",
                    new string[] { "0.6", "0.8", "1.0", "1.3", "1.6" },
                    new string[] { "Darker (0.6)", "As tested (0.8)", "Brighter (1.0)", "Bright (1.3)", "Brightest (1.6)" },
                    "When ray tracing is off: an estimate stands in for the light that reaches rooms and shadows indirectly. This is the share of that estimate that is used; a higher value lifts dark rooms and shadows."),
                // One row, so software and hardware ray tracing exclude each other; "hardware" is listed only with HwRtShown.
                new Opt("rt", "Ray tracing", false, "off",
                    HwRtShown ? new string[] { "off", "software", "hardware" } : new string[] { "off", "software" },
                    HwRtShown
                        ? new string[] { "Off (an estimate lights rooms and shadows)", "Software, experimental (costs frame rate)", "Hardware, experimental (cards with ray-tracing hardware)" }
                        : new string[] { "Off (an estimate lights rooms and shadows)", "Software, experimental (costs frame rate)" },
                    "Experimental, off by default. Software: the program's own ray-traced light (rooms lit by what bounces in, light probes, shadows of its lights) runs as translated programs on any card, with no ray-tracing hardware used. It can cost a lot of frame rate (tens of milliseconds a frame on some cards). While it is on, the \"Dark areas\" setting has no effect (the program's own light takes its place). It also places up to 4 GB more on the card for the program's memory as its shaders read it; on a card with less room that memory stays in the PC's memory, which is slower. Changing this setting makes the shaders go through again once, so the next start takes longer. Known: moving objects can show wrong shadows or light for a moment." +
                    (HwRtShown ? " Hardware: the program's ray-tracing structures are built by the card's own ray-tracing hardware instead (a card with DXR tier 1.1 and shader model 6.5; on another card it stays off and the log says why). It also works on 6 and 8 GB cards: the layer sizes the card memory it takes for this to each card itself, and the launcher sets no limit for it. Software and Hardware are one setting, so only one of them runs." : "")),
                new Opt("fps", "Frame rate", false, "title",
                    new string[] { "title", "40", "60", "none" },
                    new string[] { "30 fps (the program's own)", "40 fps (experimental)", "60 fps (up to 60; uneven in busy scenes)", "No limit (experimental: as fast as frames are made)" },
                    "The rate the program is told to run at (its own setting is 30; its frame time, its limiter and its simulation step follow, so the game is not faster, only smoother). The layer needs about 26 ms a frame in gameplay on the tested PC, so 40 is near what it reaches and 60 is not reached yet; frames then come as fast as they are made. No limit: the layer's clock does not wait at all and the program is given its own no-limit setting; useful only where frames come faster than 60, and pacing follows the scene. Frame Generation doubles what is shown. Experimental: with 60 fps and DLSS two runs stopped where the world first loads (\"Failed to allocate upload buffer\", issue #9); at 30 fps one PC did too, with its memory for programs (RAM and page file) nearly used up."),
                new Opt("profile", "Profile", false, "1",
                    new string[] { "1", "2", "3", "4" },
                    new string[] { "Profile 1 (the saves so far)", "Profile 2", "Profile 3", "Profile 4" },
                    "Separate players on one PC: each profile has its own saves and game settings (a data folder of its own under %LOCALAPPDATA%\victory), and its own name in the game (Player, Player 2, ...). Profile 1 is the folder every earlier version used."),
                new Opt("priority", "Process priority", true, "normal",
                    new string[] { "normal", "above", "high" },
                    new string[] { "Normal", "Above normal", "High" },
                    "The priority Windows gives the game's process. Changes at once. Higher can steady frame times when other programs are busy."),
                new Opt("pads", "PlayStation pads", false, "direct",
                    new string[] { "direct", "windows" },
                    new string[] { "Read directly (USB and Bluetooth)", "Only through Windows (Steam Input, DS4Windows)" },
                    "A DualSense or DualShock 4 is read directly, by cable or Bluetooth, with no other program needed. Choose \"Only through Windows\" when Steam Input, DS4Windows or a similar program already turns the pad into an Xbox one (the pad would otherwise be read twice), or when its buttons come out wrong."),
                new Opt("stats", "Statistics on screen", false, "off",
                    new string[] { "off", "on" },
                    new string[] { "Off", "On (frame rate, memory; F3 hides and shows)" },
                    "A small box in the upper left corner of the picture: frames per second, the longest frame, draws, the card's and the PC's memory in use. For comparing settings and for screenshots in reports. F3 hides and shows it while playing."),
                new Opt("build", "Layer build", false, "release",
                    new string[] { "release", "diag" },
                    new string[] { "Release", "Diagnostics (slower; F2 saves the frame)" },
                    "Diagnostics: for finding faults. Needs victory-diag.exe beside the launcher (built from the source with the diagnostics feature; not in the release). While playing, F2 saves the frame being drawn, with everything needed to look at it later, under %LOCALAPPDATA%\\onyx\\captures (several GB each)."),
                new Opt("log", "Log", false, "full",
                    new string[] { "full", "warn" },
                    new string[] { "Full (for bug reports)", "Warnings only" },
                    "What a run writes to its log file (about 50 MB an hour when full; the last 8 logs are kept)."),
            };
        }

        // The programs VICTORY_PAIRED_FOR names (ProjectLeonida/mandy's LEONIDA_PAIRED_FOR, the hashes the frame
        // listings print). Before Base, which reads it: static fields start in the order they are written.
        static readonly string[] PairedPrograms = {
            "ae0deeafe219c15c", "407eca669212d400", "18d957e62926ed3e", "5e3dd99e0f067aee", "57f1b81de55c2842",
            "02384a60fda6f2d0", "339d476c267c03c7", "39998898c90889b2", "c042a10ed3428758", "c85cb6bc1cd8e2ad",
            "c80d02ddc38ef279", "be6ce5d849d51127", "922e1d0ee1e19a85", "1f1fbd86759b3da2", "0ffd3b911e35e7d0",
            "71883e40620a567a", "3c9d23fa83d63d43", "4031c6c05fa7ec48", "bc76c37f9fa3672b", "0a5ecfee6b79e13b",
            "d3e5b737ea7cc150", "55d2bce91ec9abcc", "f8f712930c606707", "40bc5fd052acfdf4", "294e7cdd91ebd1f1",
            "b7953a05b189dfc1", "a53a7977fe762268", "be14e72d86362031", "0a5d4f9047b3dce4", "8dd8d739047fe557",
            "12b0005a30bc18a9", "2620618869072a85", "eb9a057a81d18c42", "89ed0b981f99573c", "b2711644ca5566cc",
            "0903802745985664", "ce2378e5e8711aad", "136986812880cead", "3c196d81eca7ff15", "acf14a70f37fb012",
            "f79824724d8e2daf", "f0aa2b1e79275592", "c4183d3cbee28e8e", "2e92491c2ae5472b",
        };

        // The switch set tested on a 12 GB RTX card (see scripts\play-foxhound.ps1 for what each is).
        static readonly string[] Base = {
            "VICTORY_THIN=1", "VICTORY_JOIN_PARTS=8", "VICTORY_RELAY=2", "VICTORY_RELAY_COPY=1", "VICTORY_WIDE_BACK=1",
            "VICTORY_CARD_REHASH_RUNS=1", "VICTORY_JOIN_COPIES=1", "VICTORY_CARD_STEPS=2", "VICTORY_CARD_AWAKE=1",
            "VICTORY_CARD_BUFFERS_MIN_KB=64", "VICTORY_INDIRECT_WINDOW=1", "VICTORY_INDIRECT_BATCH=2", "VICTORY_UPLOAD_AHEAD=1",
            "VICTORY_SHOW_AFTER=1", "VICTORY_MAP_THREADS=1", "VICTORY_WC_NO_BACK=1", "VICTORY_WC_NO_BACK_MIN_KB=1024",
            "VICTORY_SOFT_VIEWS=copies", "VICTORY_TEXTURE_POOL=1", "VICTORY_RIPE_BLOCKS=0", "VICTORY_TEXTURE_NO_WAIT=1",
            "VICTORY_TEXTURE_CATCHUP=0", "VICTORY_TEXTURE_STAGE_MS=24", "VICTORY_LEVELS_ON_DEMAND=0", "VICTORY_PRELUDE_UPLOADS=1",
            "VICTORY_SHOW_NEW_LATER=1", "VICTORY_POOL_SMALL=0", "VICTORY_TABLED_REREAD=1", "VICTORY_QUEUE_HOST_TEXTURES=0",
            // A frame's texture passes within 8 ms together; helpers woken at each submission's start (PR #13).
            "VICTORY_TEXSPK_PASS_MS=8", "VICTORY_PASSES_HOT=1",
            // Submissions prepared while the one before is sent, the write watch asked beside the first steps,
            // card steps' slots on the sender (v0.8.2; measured with DLSS Balanced and 60 fps on a 12 GB RTX card).
            "VICTORY_SUBMIT_SPLIT=1", "VICTORY_ASK_FIRST=1", "VICTORY_OFF_LINE=1",
            // Write faults open guarded blocks without the guards' lock (issue #8): the title's threads
            // waited 13-17 ms a frame for it; frame time 2-3 % lower (runs mem5/mem6).
            "VICTORY_FAULT_UNLOCKED=1",
            // Stores of the title's into guarded memory done beside the guard, and blocks written again and again
            // left open for 50 ms (session opt1, 2026-11-28, 34 A/B phases: waits for the guards 8.7 -> 2.5 ms a
            // frame, changes of protection 14.3 -> 8.7 ms; on in every short launch after it, no fault seen).
            "VICTORY_STORE_BESIDE=1", "VICTORY_GUARD_HOT=50",
            "VICTORY_HEAP_SYNC_FIRST=1", "VICTORY_SYNC_IN_PLACE=1", "VICTORY_SPANS_QUICK=1", "VICTORY_SYNC_FINE=1",
            "VICTORY_HEAP_SYNC_AT_SUBMIT=1", "VICTORY_HELPER_PRIORITY=1", "VICTORY_AMBIENT=0.8", "VICTORY_AMBIENT_AIR=1.5",
            "VICTORY_AMBIENT_SPECULAR=1", "VICTORY_EARLY_DEPTH=1",
            "VICTORY_PIPELINE_BOOK=1",
            // A slot written with another texture keeps showing the one it showed (any of the same dimension)
            // until the new one is up; the texture queue taken as a snapshot; texture passes of 24 ms (and,
            // with more than 16 GB of RAM, memory pressure by the PC's own size: below). Short drives at
            // Recommended on a 12 GB RTX card, median / slowest tenth fps: 19.9 / 17.1 without them, 25.1 / 18.9
            // with all four. Each is turned back in "Further switches" (KEEP_SHOWN=1, QUEUE_SNAPSHOT=0,
            // TEXTURE_STAGE_MS=16, PRESSURE_RELATIVE=0).
            "VICTORY_KEEP_SHOWN=2", "VICTORY_QUEUE_SNAPSHOT=1",
            // Onyx, from ProjectLeonida/mandy: the title's physical pages in sections of 16 MiB, not one section of
            // 6 GiB with a hundred thousand views, whose list Windows walks under the section's lock at every map
            // and unmap (mandy, RTX 4060 Ti walking and turning: mean 111.6 -> 94.4 ms a frame, title memory held
            // for mapping changes 43.2 -> 8.9 ms a frame).
            "VICTORY_SECTION_MB=16",
            // Onyx, from ProjectLeonida/mandy: the reflections' history bounded by half the ambient's light (wet
            // roads, glass and paint that flashed white or kept a lit sky inside), and the light of particles and
            // glass by four times the air's (smoke, steam and windows that went white). Both act with "Dark
            // areas" on; 0 turns either back to the title's own.
            "VICTORY_REFLECT_MOST=0.5", "VICTORY_AMBIENT_ALPHA=4",
            // Onyx, from ProjectLeonida/mandy: the title's own indirect light kept up to 2 times the stand-in's
            // estimate, not 4 (a room looked at towards a window or the sky went very bright). And a NaN a shader
            // writes made 0 before the blur and the upscaler spread it as black blocks (an infinity in an image
            // kept as on the console: the water's volumetrics store one toward the sun).
            "VICTORY_AMBIENT_MOST=2", "VICTORY_NAN_GUARD=1",
            // Onyx, from ProjectLeonida/mandy: the console wave64 compute programs that run as one console wave
            // per host wave of 32 on NVIDIA (each thread two console lanes, every branch the wave's), before
            // their own translation: the water, shadows and sky (TaynanGT/Vice-Tay's list) and the decal heap's
            // block movers (white blotches when split into halves). Others only where every form refused them.
            "VICTORY_PAIRED_FOR=" + string.Join(",", PairedPrograms),
        };

        // The game's motion blur downsample, its four variants (the hashes the frame listings print).
        static readonly string[] MotionBlurPasses = { "51e19585b4753814", "aaabcd7a8ec90db8", "9f3ecb8d133084bf", "2a00e6082220d9a5" };

        // Adds shaders to VICTORY_LEAVE_OUT (16 hex digits each, comma separated), keeping what is there.
        static void AddLeaveOut(Dictionary<string, string> env, string[] hashes)
        {
            string was;
            List<string> all = new List<string>();
            if (env.TryGetValue("VICTORY_LEAVE_OUT", out was))
                foreach (string h in was.Split(',')) if (h.Trim().Length > 0) all.Add(h.Trim());
            foreach (string h in hashes) if (!all.Contains(h)) all.Add(h);
            env["VICTORY_LEAVE_OUT"] = string.Join(",", all.ToArray());
        }

        // Switches that do not change a shader's translation: left out of the stamp that decides
        // whether the shaders are gone through again. (VICTORY_BVH_BUILDER is not among them: the
        // shadow rays are translated by it, and the shader cache keys on it. Nor is VICTORY_HW_RT: its ray
        // queries are to be translated in. So a change of the "Ray tracing" row goes through the shaders again.)
        public static readonly string[] NotOfShaders = {
            "VICTORY_DLSS", "VICTORY_DLSS_MODE", "VICTORY_DLSS_PRESET", "VICTORY_FRAMEGEN", "VICTORY_STREAMLINE_DIR", "VICTORY_FIDELITYFX_DIR", "VICTORY_VRAM_BUDGET_MB",
            "VICTORY_FRAME_INTERVAL_MS", "VICTORY_RECORD", "VICTORY_LOG", "VICTORY_GAME_DIR", "VICTORY_LEVELS_ON_DEMAND", "VICTORY_RIPE_BLOCKS",
            "VICTORY_AMBIENT", "VICTORY_AMBIENT_AIR", "VICTORY_AMBIENT_SPECULAR", "VICTORY_DISPLAY", "VICTORY_LAUNCHER_KEYS", "VICTORY_CONTROLS_FILE",
            "VICTORY_PLACED_ORDER", "VICTORY_FRAMEGEN_FRAMES", "VICTORY_DATA_DIR", "VICTORY_GAMERTAG", "VICTORY_TEARING", "VICTORY_FSR_FRAMEGEN", "VICTORY_LEAVE_OUT", "VICTORY_HELPER_PRIORITY", "VICTORY_FG_RECT", "VICTORY_FG_BARS_CLEAR",
            "VICTORY_DLSS_PRESET", "VICTORY_TITLE_AFFINITY", "VICTORY_PRIORITY_BOOST",
            "VICTORY_JOIN_PARTS", "VICTORY_BARRIER_CLEAN", "VICTORY_BARRIER_CONTENT", "VICTORY_AB",
            // (The texture size limit changes what goes on the card, not a shader.)
            "VICTORY_TEXTURE_MAX_SIZE", "VICTORY_TEXTURE_DROP_MIPS",
            // (Onyx: what the title draws and keeps, not a shader.)
            "VICTORY_LOD_SCALE", "VICTORY_SMALL_CULL", "VICTORY_VEHICLE_LOD_BIAS", "VICTORY_SHADOW_RES", "VICTORY_LOW_VOLUMETRIC",
            "VICTORY_CUT_EXTRAS", "VICTORY_CUT_SHADOWS", "VICTORY_CUT_REFLECTIONS", "VICTORY_CUT_VOLUMETRICS", "VICTORY_CUT_POST", "VICTORY_CUT_DETAIL",
            "VICTORY_ALIAS_DIRECT", "VICTORY_MEMSTAT_S", "VICTORY_SECTION_MB", "VICTORY_REFLECT_MOST", "VICTORY_AMBIENT_ALPHA", "VICTORY_AMBIENT_MOST",
            "VICTORY_AMBIENT", "VICTORY_AMBIENT_AIR", "VICTORY_AMBIENT_SPECULAR", "VICTORY_AMBIENT_FLOOR", "VICTORY_AMBIENT_SPECULAR_LAYERS", "VICTORY_DISPLAY", "VICTORY_LAUNCHER_KEYS", "VICTORY_CONTROLS_FILE",
            "VICTORY_PLACED_ORDER", "VICTORY_FRAMEGEN_FRAMES", "VICTORY_DATA_DIR", "VICTORY_GAMERTAG", "VICTORY_TEARING", "VICTORY_FSR_FRAMEGEN", "VICTORY_LEAVE_OUT", "VICTORY_LEAVE_OUT_PROFILE", "VICTORY_MAP_ONCE", "VICTORY_HELPER_PRIORITY", "VICTORY_FG_RECT", "VICTORY_FG_BARS_CLEAR", "VICTORY_BCPACK_SAMPLES", "VICTORY_WATER_LEAVE_OUT", "VICTORY_TITLE_EXE", "VICTORY_BCPACK_TABLES",
            "VICTORY_COMMIT_GROWTH",
            "VICTORY_MESH_ONE_DIM",
            "VICTORY_HID_PADS", "VICTORY_FRAMEGEN_RESERVE_MB", "VICTORY_PANEL", "VICTORY_MEMORY_MAP", "VICTORY_DLSS_SHED",
            "VICTORY_SPARE_WARM_MB", "VICTORY_LOW_SPARE_MB", "VICTORY_TITLE_SPARE_MB",
            "VICTORY_NEUTRAL_PENDING",
            "VICTORY_AMBIENT_FILTER",
            "VICTORY_FSR_UPSCALE", "VICTORY_FSR_SHARPNESS", "VICTORY_FSR_VERSION", "VICTORY_FSR_FRAMEGEN_VERSION", "VICTORY_FRAMEGEN_MIN_FPS",
            "VICTORY_DSTORAGE_LOG", "VICTORY_DSTORAGE_LOG_MEM_KB", "VICTORY_DSTORAGE_TRACE", "VICTORY_DSTORAGE_WORKERS", "VICTORY_DSTORAGE_PRIORITY",
            "VICTORY_DSTORAGE_IO", "VICTORY_DSTORAGE_HALF", "VICTORY_DSTORAGE_RETRIES", "VICTORY_DSTORAGE_STAGING_MB", "VICTORY_CARD_ROOM_FOR_TARGETS_MADE_MB", "VICTORY_CARD_ROOM_FOR_TARGETS_AFTER_MB", "VICTORY_WINDOW_KB", "VICTORY_WINDOW_TAILS", "VICTORY_ASK_NEAR", "VICTORY_LIST_UPLOAD_FLOOR", "VICTORY_FILE_BUFFERED", "VICTORY_FIT_BARS", "VICTORY_FIT_AS", "VICTORY_QUERY_COUNT", "VICTORY_WARM_BAD_SKIP", "VICTORY_MARK_KEY",
            "VICTORY_STALE_TEXTURES", "VICTORY_FLIP_REQUEUE", "VICTORY_TEXTURE_LOOK_MS", "VICTORY_NEUTRAL_ALPHA", "VICTORY_QUERIES",
            "VICTORY_CARD_STEPS_ASIDE",
            "VICTORY_KEEP_SHOWN", "VICTORY_PRESSURE_RELATIVE", "VICTORY_QUEUE_SNAPSHOT", "VICTORY_TEXTURE_STAGE_MS",
        };

        // The texture size limit for a card by its memory (the "Texture size" list's Auto): 1024 under 6.5 GB, 2048
        // under 8.5 GB, else none ("full"). Not measured in this game on this fork: the rule follows the memory a
        // 6 or 8 GB card has left on the Series S profile (fxceless/victory-fork PR #610 reports).
        public static string TextureLimitFor(Card card)
        {
            if (card.Gb > 0 && card.Gb < 6.5) return "1024";
            if (card.Gb > 0 && card.Gb < 8.5) return "2048";
            return "full";
        }

        public static string TextureLimit(Store s, Card card)
        {
            string v = s.Get("texture_limit", "auto");
            return v == "full" || v == "2048" || v == "1024" ? v : TextureLimitFor(card);
        }

        public static string TextureLimitText(string limit)
        {
            return limit == "full" ? "full size" : "up to " + limit + " pixels";
        }

        // MFG Unlocker (dashdogy, MIT, not signed) beside victory.exe under one of the names a program loads early: the
        // file, or null. Known by its version resource (product "MFG Unlocker").
        static readonly string[] UnlockerNames = { "winmm.dll", "version.dll", "dxgi.dll", "dinput8.dll", "winhttp.dll" };

        public static string UnlockerFile()
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            foreach (string name in UnlockerNames)
            {
                string path = Path.Combine(dir, name);
                try
                {
                    if (!File.Exists(path)) continue;
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                    if ((v.ProductName ?? "").IndexOf("MFG Unlocker", StringComparison.OrdinalIgnoreCase) >= 0
                        || string.Equals(v.OriginalFilename, "MFGUnlocker.dll", StringComparison.OrdinalIgnoreCase))
                        return path;
                }
                catch (Exception) { }
            }
            return null;
        }

        public static bool UnlockerThere() { return UnlockerFile() != null; }

        public static bool SeriesS(Store s) { return s.Get("resolution", "1440") == "1080"; }

        // The lists a preset sets (the "preset" option).
        public static readonly string[] PresetKeys = { "resolution", "dlss", "dlss_model", "texture_limit", "textures", "fps", "water" };

        // Sets the lists of `preset` (low, medium, high; custom and auto, which the caller resolves, set nothing).
        // Only settings that ran on the RTX 3060 test PC in play: Low is the Series S profile with DLSS Performance
        // and network E (2026-12-01), Medium the same profile with DLSS Quality and K (the test PC's settings,
        // 2026-12-01 and 02), High the Series X profile at 1440p with DLSS Balanced (the tested setup of the layer
        // this grew from; also run on the RTX 3060). The texture size stays Auto: smaller textures on cards under
        // 8.5 GB only. Frame generation is left as the player set it.
        public static void ApplyPreset(Store s, string preset)
        {
            string[] v;
            if (preset == "low") v = new string[] { "1080", "performance", "e", "title" };
            else if (preset == "medium") v = new string[] { "1080", "quality", "k", "title" };
            else if (preset == "high") v = new string[] { "1440", "balanced", "auto", "60" };
            else return;
            s.Set("resolution", v[0]);
            s.Set("dlss", v[1]);
            s.Set("dlss_model", v[2]);
            s.Set("fps", v[3]);
            s.Set("texture_limit", "auto");
            s.Set("textures", "auto");
            s.Set("water", "light");
        }

        // The preset that suits `card`: Low under 8.5 GB of card memory, Medium on a card that is the limit itself
        // (Card.Light) or under 12 GB, High above.
        // The preset that suits this PC: Low under 8.5 GB of card memory; High only with 16 GB of it, a card that is
        // not the limit itself and a processor of 8 cores or more (the Series X profile at 1440p asks more of the card's
        // memory, the PC's memory and the processor: an RTX 5070 12 GB with a six-core i5 stopped before its first
        // cut-scene on it, 2026-12-02, report); Medium otherwise.
        public static string PresetFor(Card card)
        {
            if (card.Gb <= 0) return "medium";
            if (card.Gb < 8.5) return "low";
            if (card.Light || card.Gb < 15.5) return "medium";
            Cpu cpu = Cpu.Current;
            if (cpu.Cores > 0 && cpu.Cores < 8) return "medium";
            return "high";
        }

        public static string PresetName(string preset)
        {
            return preset.Length == 0 ? preset : preset.Substring(0, 1).ToUpperInvariant() + preset.Substring(1);
        }

        // At every start, before the lists are shown: a new install follows the PC (Auto) and settings taken over from
        // foxhound or set by hand stay as they are (Custom); Auto sets the lists of the preset that suits the card
        // found, so a copy moved to another PC follows that one. Frame generation, where nothing was chosen yet: DLSS
        // 3x through MFG Unlocker on RTX 20 and 30 when its file is beside victory.exe (the player's choice for this
        // fork: 10-14 rendered and 33-42 shown frames a second on the RTX 3060 in the city, 2026-12-02).
        public static void AtStart(Store s, Card card)
        {
            if (!s.Has("preset")) s.Set("preset", s.Has("resolution") ? "custom" : "auto");
            if (s.Get("preset", "custom") == "auto") ApplyPreset(s, PresetFor(card));
            if (!s.Has("framegen") && card.RtxSeries >= 20 && !card.DlssFrameGen && UnlockerThere()) s.Set("framegen", "unlocker3");
            s.Save();
        }

        public static readonly string CaptureDir = Path.Combine(Store.Dir, "captures");

        public static bool DiagThere() { return File.Exists(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "victory-diag.exe")); }

        public static bool Diag(Store s) { return s.Get("build", "release") == "diag" && DiagThere(); }

        public static string StreamlineDir(Store s)
        {
            string dir = s.Get("streamline_dir", "");
            return dir.Length > 0 && File.Exists(Path.Combine(dir, "sl.interposer.dll")) ? dir : "";
        }

        // AMD's FidelityFX DLLs FSR needs (the player's own copy of the SDK: never shipped here).
        public static readonly string[] FfxDlls = { "amd_fidelityfx_upscaler_dx12.dll", "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll" };

        // Why `dir` cannot serve FSR, or null: each DLL there and signed by AMD.
        public static string FfxProblem(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "no FidelityFX folder is set";
            foreach (string dll in FfxDlls)
            {
                string path = Path.Combine(dir, dll);
                if (!File.Exists(path)) return dll + " is not in that folder";
                if (!Trust.SignedBy(path, "Advanced Micro Devices")) return dll + " carries no valid AMD signature";
            }
            return null;
        }

        // The folder at or below `folder` (at most `depth` down) holding AMD's upscaler DLL.
        public static string FfxFolder(string folder, int depth)
        {
            try
            {
                if (File.Exists(Path.Combine(folder, FfxDlls[0]))) return folder;
                if (depth == 0) return null;
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    string found = FfxFolder(sub, depth - 1);
                    if (found != null) return found;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        // The FidelityFX folder chosen, if it still serves FSR ("": none).
        public static string FidelityFxDir(Store s)
        {
            string dir = s.Get("fidelityfx_dir", "");
            return FfxProblem(dir) == null ? dir : "";
        }

        // Where the layer keeps its caches unless told otherwise (victory-core's default).
        public static readonly string DefaultCacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "cache");

        // The cache folder chosen in the launcher, if it is still there ("": the default).
        public static string CacheDir(Store s)
        {
            string dir = s.Get("cache_dir", "");
            return dir.Length > 0 && Directory.Exists(dir) ? dir : "";
        }

        public static bool DlssUsable(Store s, Card card)
        {
            return StreamlineDir(s).Length > 0 && (card.Nvidia || card.Gb == 0);
        }

        // The title profile for the chosen game (victory.exe title-profile status): "loaded <folder>",
        // "other-version <folder>", "refused <folder>: <why>", "not-loaded", or why it could not be asked.
        // Without one loaded, the options that need it (1440p and ultrawide output, DLSS and FSR upscaling,
        // frame generation that needs them, frame rates above the title's own) are greyed and not passed.
        public static string ProfileState = "not-loaded";
        public static bool ProfileLoaded { get { return ProfileState.StartsWith("loaded "); } }
        public const string NeedsProfile = "needs the title profile";

        public static Dictionary<string, string> Environment_(Store s, Card card, bool withExtra)
        {
            Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string kv in Base) { int eq = kv.IndexOf('='); env[kv.Substring(0, eq)] = kv.Substring(eq + 1); }
            // Where the card is the limit, every part of a frame goes to it as soon as it is ready: joined eight at a
            // time (Base, for a processor that is the limit), the card waited for the next ones. RTX 3060 with a Core
            // i5-13500 in the city, VICTORY_AB 20 s phases (2026-12-01): frames 8 % shorter on average, the median
            // 10 % shorter, with one part at a time; the slowest tenth 4 % longer.
            if (card.Light) env["VICTORY_JOIN_PARTS"] = "1";
            // There the card is also busy nearly all of the frame, and the loop that keeps its clocks up (Base) only
            // takes wave slots and power: RTX 3060, VICTORY_AB 20 s phases standing (2026-12-02), frames 2-3 ms
            // longer with it once the scene had settled (medians 61.2 -> 64.3 and 62.3 -> 64.2 ms); after
            // ProjectLeonida/mandy, which measured 2.1 ms (+-0.3) on an RTX 4060 Ti busy 86-99 % of the time.
            if (card.Light) env.Remove("VICTORY_CARD_AWAKE");
            // The processor, so that no player has to write these in Further switches (which still override them).
            // A processor with two kinds of cores: the title's own placement of its threads is not applied, and
            // Windows puts its busy threads on the fast cores (an i5-13500 with an RTX 3060, 2026-12-01: the layer's
            // processor time down; the setting the test PC played with since).
            Cpu cpu = Cpu.Current;
            if (cpu.Hybrid) env["VICTORY_TITLE_AFFINITY"] = "none";
            // Every processor: the system's short priority boosts stay on (the title asks to turn them off process-wide,
            // our threads too, which a frame waits for once woken).
            env["VICTORY_PRIORITY_BOOST"] = "1";
            // Six cores or fewer with a card that is not the limit: the processor is, and the texture pass keeps to
            // 16 ms a frame (v0.8.3 gives it 24; upstream's advice for such PCs).
            if (cpu.Cores > 0 && cpu.Cores <= 6 && !card.Light) env["VICTORY_TEXTURE_STAGE_MS"] = "16";
            string res = s.Get("resolution", "1440");
            if (res == "3440" && ProfileLoaded) env["VICTORY_NATIVE_ULTRAWIDE"] = "1";
            else if (res == "1200" && ProfileLoaded) env["VICTORY_NATIVE_OUTPUT"] = "1920x1200";
            else if (res == "1440" && ProfileLoaded) env["VICTORY_NATIVE_1440P"] = "1";
            string dlss = ProfileLoaded ? s.Get("dlss", "balanced") : "off";
            // (Onyx offers no Ultra Performance: it broke the picture up on an RTX 3060. A saved one becomes Performance.)
            if (dlss == "ultraperformance") dlss = "performance";
            // Frame generation held off under 30 fps only when the player asks for it.
            if (s.Get("fg_min", "on") == "30") env["VICTORY_FRAMEGEN_MIN_FPS"] = "30";
            // FSR on the PC: the title's upscaling, when DLSS is not on (the layer takes one or the other).
            string fsr = ProfileLoaded ? s.Get("fsr", "off") : "off";
            string ffx = FidelityFxDir(s);
            if (ffx.Length > 0) env["VICTORY_FIDELITYFX_DIR"] = ffx;
            if (fsr != "off" && ffx.Length > 0 && !(dlss != "off" && DlssUsable(s, card)))
            {
                // AMD's PC upscaler in DLSS's place: the scene at the DLSS mode's scale (Quality unless set).
                env["VICTORY_FSR_UPSCALE"] = "1";
                if (fsr == "3") env["VICTORY_FSR_VERSION"] = "3";
            }
            if (dlss != "off" && DlssUsable(s, card))
            {
                env["VICTORY_DLSS"] = "1";
                env["VICTORY_DLSS_MODE"] = dlss;
                env["VICTORY_STREAMLINE_DIR"] = StreamlineDir(s);
                // The DLSS network: auto is K on RTX 20 and 30 (NVIDIA's pick, M in Performance, cost an RTX 3060
                // 2.6 ms a frame against K's 1.5), NVIDIA's pick on later cards.
                string model = s.Get("dlss_model", "auto");
                if (model == "auto") model = card.RtxSeries >= 20 && card.RtxSeries < 40 ? "k" : "default";
                if (model != "default") env["VICTORY_DLSS_PRESET"] = model;
                string fg = s.Get("framegen", "0");
                // (An RTX 20 or 30 card cannot run it: a "1" kept from another card or an older launcher is left out.)
                if ((fg == "1" || fg == "3" || fg == "4" || fg == "5" || fg == "6") && card.DlssFrameGen)
                {
                    env["VICTORY_FRAMEGEN"] = "1";
                    // 3x to 6x: Multi Frame Generation, RTX 50 only (the layer asks no more than the card can).
                    if (fg != "1" && card.Rtx50) env["VICTORY_FRAMEGEN_FRAMES"] = fg;
                }
                // RTX 20 and 30 with MFG Unlocker beside victory.exe: it lets Streamline's DLSS Frame Generation run on
                // the card (as FRAMEGEN=1 in Further switches did on the RTX 3060, 2026-11-30). Without the file the
                // choice does nothing.
                if ((fg == "unlocker" || fg == "unlocker3") && !card.DlssFrameGen && card.RtxSeries >= 20 && UnlockerThere())
                {
                    env["VICTORY_FRAMEGEN"] = "1";
                    // 3x: two frames made for each rendered one, which MFG Unlocker lets these cards run (it said up
                    // to 6x on the RTX 3060; the layer asks no more than the frame generation says it can).
                    if (fg == "unlocker3") env["VICTORY_FRAMEGEN_FRAMES"] = "3";
                }
            }
            // The texture size limit ("Texture size"; resource.rs `limit_base`).
            string textureLimit = TextureLimit(s, card);
            if (textureLimit != "full") env["VICTORY_TEXTURE_MAX_SIZE"] = textureLimit;
            double limit;
            if (double.TryParse(s.Get("vram", "auto"), out limit)) env["VICTORY_VRAM_BUDGET_MB"] = ((int)(limit * 1024)).ToString();
            string textures = s.Get("textures", "auto");
            // (auto was "on demand under 11 GB" until 2026-11-28: on a 6 GB card it left a first scene's textures and
            // models missing, ~19,600 waiting; off, as the layer's default, they load)
            if (textures == "ondemand") env["VICTORY_LEVELS_ON_DEMAND"] = "1";
            env["VICTORY_AMBIENT"] = s.Get("ambient", "0.8");
            // Software ray tracing: the program's structure builder and its traces run as translated shaders
            // (the stand-in light turns itself off while the builder runs: ambient.rs on()).
            string rt = s.Get("rt", "off");
            if (rt == "software") env["VICTORY_BVH_BUILDER"] = "1";
            // Hardware ray tracing, only while the choice is shown (a value kept from a build that showed it does
            // nothing otherwise). No budget is set here: the layer sizes the structures' memory to each card itself.
            else if (rt == "hardware" && HwRtShown) env["VICTORY_HW_RT"] = "1";
            env["VICTORY_DISPLAY"] = s.Get("display", "fullscreen");
            if (s.Get("pads", "direct") == "windows") env["VICTORY_HID_PADS"] = "0";
            if (s.Get("stats", "off") == "on") env["VICTORY_PANEL"] = "1";
            // PCs with 16 GB of RAM (Windows reports a little less): the layer's windows on title memory 1 MiB
            // apart instead of 4 MiB, with their tails trimmed. On a 16 GB laptop (a tester's measurement) the
            // windows went from 3,400 to 2,598 MB and the memory shared with the card from 6.0 to 5.2 GB. Extra
            // switches set below still override these.
            double ramGb = MemoryCheck.RamGb();
            if (ramGb > 0 && ramGb <= 16.5) { env["VICTORY_WINDOW_KB"] = "1024"; env["VICTORY_WINDOW_TAILS"] = "1"; }
            // More than 16 GB: memory pressure judged by the PC's own size (measured with 32 GB; a PC with 16 GB
            // keeps the old rule, as it was not measured there).
            if (ramGb > 16.5) env["VICTORY_PRESSURE_RELATIVE"] = "1";
            // Water without its tiled light (the two programs that leave black tiles on NVIDIA).
            if (s.Get("water", "light") == "nopatches") env["VICTORY_WATER_LEAVE_OUT"] = "1";
            // Motion blur off: the game's downsample (CS_MotionBlurDownSample*, four variants) left out, so the later
            // passes find no movement and blur nothing (ProjectLeonida/mandy play-nvidia.ps1, after voidopcode/vilocity
            // a0aa988). Leaving out a later pass instead pastes stale tiles or keeps old movement.
            if (s.Get("motion_blur", "off") != "on") AddLeaveOut(env, MotionBlurPasses);
            // Lossless Scaling (an app the player starts): DLSS Frame Generation off (the DLSS block above sets it only
            // for 1, 3 and 4), borderless full screen, and frames shown at the next refresh, so its capture of the
            // window gets whole frames.
            // AMD FSR 3 frame generation (the layer checks AMD's signatures; without the files it stays off and says so).
            if (s.Get("framegen", "0") == "fsr" && ffx.Length > 0 && ProfileLoaded)
            {
                env["VICTORY_FSR_FRAMEGEN"] = "1";
                // Generation kept inside the picture, the letterbox bars cleared (VIctory-NVIDIA 12e9a1c9).
                env["VICTORY_FG_RECT"] = "auto";
                env["VICTORY_FG_BARS_CLEAR"] = "1";
            }
            if (s.Get("framegen", "0") == "lossless")
            {
                // As in the one Lossless Scaling session that did not freeze the development PC (2026-11-30): a window
                // (the app scales it), our helper threads at normal priority, frames at the next refresh, and 2.5 GB of
                // the card left to the app when the card's memory is set to automatic.
                env["VICTORY_DISPLAY"] = "windowed";
                env["VICTORY_TEARING"] = "0";
                env["VICTORY_HELPER_PRIORITY"] = "0";
                if (!env.ContainsKey("VICTORY_VRAM_BUDGET_MB") && card.Gb > 4) env["VICTORY_VRAM_BUDGET_MB"] = ((int)((card.Gb - 2.5) * 1024)).ToString();
            }
            env["VICTORY_LAUNCHER_KEYS"] = "1";
            if (!File.Exists(ControlSet.FilePath)) new ControlSet().Save();
            env["VICTORY_CONTROLS_FILE"] = ControlSet.FilePath;
            if (CacheDir(s).Length > 0) env["VICTORY_CACHE_DIR"] = CacheDir(s);
            string fps = ProfileLoaded ? s.Get("fps", "title") : "title";
            if (fps == "40") env["VICTORY_FRAME_INTERVAL_MS"] = "25";
            else if (fps == "60") env["VICTORY_FRAME_INTERVAL_MS"] = "16.667";
            // No limit: our clock does not wait, and with the profile's frame_rate group the program gets rate 0, its own
            // "no limit" (victory_loader::frame_rate::title_rate).
            else if (fps == "none") env["VICTORY_FRAME_INTERVAL_MS"] = "0";
            // Profiles 2-4: saves and settings in a data folder of their own (issue #11).
            string profile = s.Get("profile", "1");
            if (profile == "2" || profile == "3" || profile == "4")
            {
                env["VICTORY_DATA_DIR"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data-profile" + profile);
                env["VICTORY_GAMERTAG"] = "Player " + profile;
            }
            // With frame generation the console's sample mask is not followed: the fade between levels of detail draws
            // alternate pixels of each quad, in a pattern that changes every few frames, and the frames made between
            // rendered ones blend them into flicker on distant trees and fine detail (RTX 3060 with MFG Unlocker 3x,
            // 2026-12-03: flicker with it, steady with VICTORY_SAMPLE_MASK=0). Without frame generation it stays on.
            if (env.ContainsKey("VICTORY_FRAMEGEN") || env.ContainsKey("VICTORY_FSR_FRAMEGEN") || s.Get("framegen", "0") == "lossless")
                env["VICTORY_SAMPLE_MASK"] = "0";
            env["VICTORY_LOG"] = s.Get("log", "full") == "warn" ? "warn" : "info";
            if (Diag(s)) env["VICTORY_RECORD"] = CaptureDir;
            if (!withExtra) return env;
            foreach (string raw in s.Get("extra", "").Split('\n'))
            {
                string name, value;
                if (ExtraLine(raw, out name, out value)) env[name] = value;
            }
            return env;
        }

        public static Dictionary<string, string> Environment_(Store s, Card card) { return Environment_(s, card, true); }

        // One line of Further switches as a switch: NAME=value, VICTORY_ put in front; false for blanks and # notes.
        static bool ExtraLine(string raw, out string name, out string value)
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            name = value = null;
            if (eq <= 0 || line.StartsWith("#")) return false;
            name = line.Substring(0, eq).Trim();
            if (!name.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)) name = "VICTORY_" + name;
            name = name.ToUpperInvariant();
            value = line.Substring(eq + 1).Trim();
            return true;
        }

        // Further switches without the lines that only repeat what the launcher itself sets on this PC (by its card,
        // processor and the choices above), and without a switch's earlier lines when a later one sets it again (the
        // later wins anyway). Notes and lines that change something stay as written. Whether anything was taken out
        // is returned through `removed`.
        public static string TidyExtra(Store s, Card card, out int removed)
        {
            Dictionary<string, string> auto = Environment_(s, card, false);
            string[] lines = s.Get("extra", "").Split('\n');
            Dictionary<string, int> last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < lines.Length; i++)
            {
                string name, value;
                if (ExtraLine(lines[i], out name, out value)) last[name] = i;
            }
            List<string> kept = new List<string>();
            removed = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string name, value, was;
                if (ExtraLine(lines[i], out name, out value)
                    && (last[name] != i || auto.TryGetValue(name, out was) && string.Equals(was, value, StringComparison.OrdinalIgnoreCase)))
                {
                    removed++;
                    continue;
                }
                kept.Add(lines[i].TrimEnd('\r'));
            }
            while (kept.Count > 0 && kept[kept.Count - 1].Trim().Length == 0) kept.RemoveAt(kept.Count - 1);
            return string.Join("\n", kept.ToArray());
        }

        // The title's executable in a folder (or one folder below it); null: none or several.
        public static string FindExecutable(string folder)
        {
            try
            {
                string found = OneExecutable(folder);
                if (found != null) return found;
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    found = OneExecutable(sub);
                    if (found != null) return found;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        static string OneExecutable(string folder)
        {
            string[] exes;
            try { exes = Directory.GetFiles(folder, "*.exe"); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            if (exes.Length == 1) return exes[0];
            string game = null;
            int games = 0;
            foreach (string e in exes)
                if (Path.GetFileName(e).StartsWith("game", StringComparison.OrdinalIgnoreCase)) { game = e; games++; }
            return games == 1 ? game : null;
        }
    }

    // The "Recommended settings" button: looks at the graphics card (model, memory), the monitor (pixels, refresh
    // rate), the RAM, the processor's threads and Windows' GPU scheduling, and picks the lists' values for the
    // highest frame rate that keeps the picture. Measured on one PC only (a 12 GB RTX card, 1440p, 32 GB,
    // 16 threads): what is chosen for other hardware follows the rules below, not tests, and the window says so.
    static class Recommended
    {
        // 6 GB and under: DLSS Ultra Performance once the small-card profile shows the scene's size limits such cards.
        static readonly bool SmallUltra = false;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public short LogPixels;
            public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
            public int ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DevMode dm);

        // The primary monitor's mode in real pixels (whatever Windows' scaling is) and its refresh rate; zeros: not known.
        public static void Monitor(out int width, out int height, out int hz)
        {
            width = height = hz = 0;
            try
            {
                DevMode dm = new DevMode();
                dm.Size = (short)Marshal.SizeOf(typeof(DevMode));
                if (EnumDisplaySettingsW(null, -1, ref dm)) { width = dm.PelsWidth; height = dm.PelsHeight; hz = dm.DisplayFrequency; }
            }
            catch (Exception) { }
        }

        // 20, 30, 40, 50 for a GeForce RTX card of that series; 0: another card.
        static int RtxSeries(Card card) { return card.RtxSeries; }

        // NVIDIA's management library (nvml.dll, installed with the driver in System32): the PCI Express link the card
        // can run at and what the board lets it. Read in the process, no tool started.
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll", CharSet = CharSet.Ansi)] static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMaxPcieLinkGeneration(IntPtr device, out uint generation);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetGpuMaxPcieLinkGeneration(IntPtr device, out uint generation);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMaxPcieLinkWidth(IntPtr device, out uint width);

        // A note when the NVIDIA card runs on a slower PCI Express link than it can (the board or a riser holds it back),
        // null otherwise or when it cannot be read. The layer moves some 80 to 130 MB a frame between the PC's memory and
        // the card, and the card reads what does not fit in its own memory over the same link.
        static string PcieNote(Card card)
        {
            if (!card.Nvidia) return null;
            bool started = false;
            try
            {
                if (nvmlInit_v2() != 0) return null;
                started = true;
                uint count;
                if (nvmlDeviceGetCount_v2(out count) != 0) return null;
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr device;
                    if (nvmlDeviceGetHandleByIndex_v2(i, out device) != 0) continue;
                    StringBuilder name = new StringBuilder(96);
                    if (nvmlDeviceGetName(device, name, (uint)name.Capacity) != 0) continue;
                    if (card.Name.IndexOf(name.ToString().Trim(), StringComparison.OrdinalIgnoreCase) < 0
                        && name.ToString().IndexOf(card.Name.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                    uint both, gpu, width;
                    if (nvmlDeviceGetMaxPcieLinkGeneration(device, out both) != 0) return null;
                    if (nvmlDeviceGetGpuMaxPcieLinkGeneration(device, out gpu) != 0) return null;
                    if (nvmlDeviceGetMaxPcieLinkWidth(device, out width) != 0) width = 0;
                    if (both == 0 || gpu <= both) return null;
                    return string.Format(
                        "The graphics card can use PCI Express {0}.0, but this PC lets it run at {1}.0{2} only: half the speed for what the game moves between the PC's memory and the card (80 to 130 MB a frame). " +
                        "In the BIOS, set the graphics slot's PCIe speed to Auto or Gen{0}; a riser cable or the second x16 slot can also hold it back.",
                        gpu, both, width > 0 ? " x" + width : "");
                }
                return null;
            }
            catch (Exception) { return null; }   // no nvml.dll, or one without these calls
            finally
            {
                try { if (started) nvmlShutdown(); } catch (Exception) { }
            }
        }

        // Windows' hardware-accelerated GPU scheduling, which DLSS Frame Generation needs: 1 on, 0 off, -1 not known.
        static int GpuScheduling()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
                {
                    object v = k == null ? null : k.GetValue("HwSchMode");
                    if (v == null) return -1;
                    return Convert.ToInt32(v) == 2 ? 1 : 0;
                }
            }
            catch (Exception) { return -1; }
        }

        // What was found, the values to set (list key, value) in the lists' order, and what the user should know.
        public static List<KeyValuePair<string, string>> For(Store store, Card card, out string found, List<string> notes)
        {
            int width, height, hz;
            Monitor(out width, out height, out hz);
            double ram = MemoryCheck.RamGb();
            int threads = Environment.ProcessorCount;
            found = string.Format("Graphics card: {0}\nMonitor: {1}\nRAM: {2}\nProcessor: {3} threads",
                card.Gb > 0 ? string.Format("{0}, {1:0.#} GB", card.Name, card.Gb) : "not found",
                width > 0 ? string.Format("{0} x {1}{2}", width, height, hz > 1 ? ", " + hz + " Hz" : "") : "not found",
                // (Windows reports a little less than is installed: 31.2 of 32 GB.)
                ram > 0 ? string.Format("{0:0} GB", Math.Ceiling(ram)) : "not found",
                threads);
            List<KeyValuePair<string, string>> picks = new List<KeyValuePair<string, string>>();
            // The console profile and the output: by the card's memory, then by the monitor (v0.8.2 tiers; measured on a
            // 12 GB card only, the others follow from memory use: the Series X profile takes about 11.6 GB at 1440p).
            string res = store.Get("resolution", "1440");
            // A light card (Card.Light) is the limit itself: its work is cut first (the Series S profile, DLSS
            // Performance and its lightest network), whatever its memory.
            bool light = card.Light;
            if (card.Gb <= 0) notes.Add("No graphics card was found: the resolution is left as it is.");
            else if (light)
            {
                res = "1080";
                notes.Add(string.Format("{0}: the graphics card, not the processor, sets the frame rate on a card of this class (an RTX 3060 worked 40 to 100 ms a frame in the world on the Series S profile with the game's own upscaling). " +
                    "So its work is cut first: the Series S profile (1080p output){1}. Close other programs that use the card while playing (Magpie, Lossless Scaling, video editors).",
                    card.Name, Settings.DlssUsable(store, card) ? ", DLSS Performance (scene at 960 x 540)" : ""));
            }
            else if (card.Gb < 10)
            {
                res = "1080";
                notes.Add(string.Format("{0:0} GB of card memory: the Series S profile (1080p inside), the lightest on memory. Close other programs that use the graphics card.", card.Gb));
            }
            // The PC's memory decides too: on the tested PC (32 GB, 2026-12-01) the game held 27 to 28 GB with the
            // Series X profile within two minutes, which a PC of the 16 GB class can only page (foxhound#285, #297).
            // Under 20 GB (Windows reports a little less than is installed, and 24 GB PCs are left alone): Series S,
            // whatever the card. Series S is lighter, not light: measured the same day it held 22 to 25 GB within
            // two minutes (card budgets of 6, 8 and 12 GB) and 27.5 GB after five minutes of play, so a 16 GB PC
            // pages with either profile; the note says so.
            else if (ram > 0 && ram < 20)
            {
                res = "1080";
                notes.Add(string.Format("{0:0} GB of RAM: the Series S profile (1080p inside), the lighter of the two on the PC's memory. It still holds 22 to 25 GB (the Series X profile about 28 GB), so expect paging and stutter; close other programs and keep the page file on a fast drive.", Math.Ceiling(ram)));
            }
            else if (card.Gb >= 15.5 && height >= 2160)
            {
                res = "4k";
                notes.Add("4K monitor and 16 GB or more of card memory: 4K output. Not tested on the development PC, which has a 1440p monitor.");
            }
            else
            {
                res = "1440";
                if (height > 0 && height < 1440) notes.Add(string.Format("The monitor is {0} x {1}: the 1440p picture is scaled to it.", width, height));
                else if (height >= 2160) notes.Add("4K monitor, but under 16 GB of card memory: 1440p, scaled to the monitor.");
            }
            picks.Add(new KeyValuePair<string, string>("resolution", res));
            // DLSS: the scene's size. The processor is the limit on the tested PC, so the sharper modes cost little.
            bool usable = Settings.DlssUsable(store, card);
            int series = RtxSeries(card);
            bool generate = false;
            if (usable)
            {
                // Under 10 GB: Performance (memory); 10 to 19 GB: Balanced (4K: Performance); 20 GB and more: Quality (4K: Balanced).
                // (6 GB and under, `small`: Ultra Performance once the small-card profile shows the scene's size is
                // what limits such cards; until then Performance, as for every card under 10 GB.)
                bool small = card.Gb > 0 && card.Gb < 7;
                string mode = small && SmallUltra ? "ultraperformance"
                    : card.Gb > 0 && card.Gb < 10 ? "performance"
                    : card.Gb >= 19.5 ? (res == "4k" ? "balanced" : "quality")
                    : res == "4k" ? "performance" : "balanced";
                picks.Add(new KeyValuePair<string, string>("dlss", mode));
                // Frame Generation: left off. Until v0.8.2 it held the title at 14 fps on the tested PC (the present
                // call blocked about 67 ms a frame; foxhound#153); since v0.8.3 it shows 60 frames for 30 rendered
                // there (2026-12-01, 12 GB card), and the layer leaves a sixteenth of the card's budget (256 to
                // 512 MB) free for it. Still off here: it costs card memory, and it was tested on one card only.
                // The owner's rule (2026-12-02): frame generation only where a steady 30 frames are rendered without
                // it; generated frames over fewer feel worse than they look. Under 10 GB of card memory (the Series S
                // profile, DLSS Performance) the rendered rate was not shown to hold 30, so it stays off and the note
                // says to leave it off.
                if (series >= 40 && card.Gb > 0 && card.Gb < 10)
                    notes.Add("Frame Generation stays off: it is meant for a game that already renders a steady 30 fps, which cards with under 10 GB of memory were not shown to hold. Leave it off unless the statistics panel shows 30 rendered fps in busy scenes.");
                else if (series >= 40)
                    notes.Add("Frame Generation is left off. Turn it on only if the game already renders a steady 30 fps without it (the statistics panel shows the rendered rate); it then shows 60 (tested on a 12 GB card: 30 rendered, 60 shown) and needs some card memory of its own.");
                picks.Add(new KeyValuePair<string, string>("framegen", generate ? "1" : "0"));
            }
            else if (card.Nvidia && series >= 20 && Settings.StreamlineDir(store).Length == 0)
                notes.Add("DLSS is not set up: choose the Streamline folder above, then press this button again.");
            // 60: the title's limit lifted. On the tested PC (2026-11-30, 300 s from the bench save) gameplay went from
            // 30.0 to 38.8 fps median (never under 33.5 there), busy scenes from 30.0 to 31.7, the picture the same.
            // The two stops with 60 (issue #9) were PCs short of memory for programs: 60 only with 30 GB of RAM or
            // more and 12 processor threads or more.
            // v0.8.2 (user's choice, 2026-11-30): a steady 30 is recommended for everyone; 60 raises light scenes
            // only and makes the rate swing between them and busy ones.
            picks.Add(new KeyValuePair<string, string>("fps", "title"));
            if (ram >= 30 && threads >= 12) notes.Add("Frame rate 30, steady. 60 can be chosen by hand: more frames in light scenes (about 39 fps tested), busy scenes stay near 20-30, so the rate swings.");
            else notes.Add("Frame rate 30, steady (60 also needs 30 GB of RAM and 12 processor threads or more).");
            picks.Add(new KeyValuePair<string, string>("vram", "auto"));
            picks.Add(new KeyValuePair<string, string>("textures", "auto"));
            // The texture size limit by the card's memory (Settings.TextureLimitFor; new in this test build).
            picks.Add(new KeyValuePair<string, string>("texture_limit", "auto"));
            string textureLimit = Settings.TextureLimitFor(card);
            if (textureLimit != "full")
                notes.Add(string.Format("{0:0} GB of card memory: the largest textures are put on the card at {1} (new in this test build, not tested in play yet). If something looks wrong, set Texture size to Full and tell us.",
                    card.Gb, Settings.TextureLimitText(textureLimit)));
            if (card.Name.IndexOf("Laptop", StringComparison.OrdinalIgnoreCase) >= 0)
                notes.Add("Laptop graphics: plug the charger in, set Windows' power mode to Best performance, and if the laptop has a switch for the discrete graphics alone (MUX, Advanced Optimus, \"dGPU only\" in its control app), use it: otherwise every frame is passed through the processor's graphics on its way to the screen.");
            picks.Add(new KeyValuePair<string, string>("ambient", "0.8"));
            // v0.8.2 fixed the water's dark blocks: its lighting is on again for everyone, light cards too. (The "about
            // 15 ms" of leaving it out was measured before the fix: one of its two programs never ended on NVIDIA
            // cards, 8.5 ms of an RTX 4070 SUPER; what is left is about 0.4 ms of that card, commit 85b56b9.)
            picks.Add(new KeyValuePair<string, string>("water", "light"));
            string pcie = PcieNote(card);
            if (pcie != null) notes.Add(pcie);
            if (card.Amd) notes.Add("AMD card: no DLSS; set FSR upscaling (FSR 4 where the driver offers it) and, if you like, AMD FSR 3 frame generation (smoother, some artefacts in rain and on edges). Both need AMD's FidelityFX DLLs in the fidelityfx folder.");
            if (generate) notes.Add("Frame rate 30 with Frame Generation: 60 frames a second are shown.");
            if (ram > 0 && ram < 30) notes.Add(string.Format("{0:0} GB of RAM: the tested PC has 32 GB, and the game uses about 48 GB of memory in all. The page file must cover the rest (Play warns when it cannot).", ram));
            if (ram > 0 && ram < 20) notes.Add("Under 20 GB of RAM: keep the page file managed by Windows on the SSD (it grows as needed), close the browser and other programs before Play, and expect pauses while the world streams in; the Series S profile and a texture size limit leave the most room.");
            if (threads < 12) notes.Add(string.Format("{0} processor threads (tested: 16): the processor is the limit in busy scenes, expect under 30 fps there.", threads));
            return picks;
        }

        // Shows what was found and what would change, and sets it if the user agrees. Whether anything was set.
        // `quiet`: nothing is shown when the settings are the recommended ones already (the first start's look).
        public static bool Ask(IWin32Window owner, Store store, Card card, bool quiet)
        {
            string found;
            List<string> notes = new List<string>();
            List<KeyValuePair<string, string>> picks = For(store, card, out found, notes);
            Opt[] options = Settings.Options(card);
            StringBuilder text = new StringBuilder();
            text.Append("Found on this PC\n").Append(found).Append("\n\nRecommended\n");
            int changes = 0;
            foreach (KeyValuePair<string, string> pick in picks)
            {
                Opt o = Array.Find(options, delegate(Opt x) { return x.Key == pick.Key; });
                if (o == null) continue;
                int to = Array.IndexOf(o.Values, pick.Value), from = Array.IndexOf(o.Values, store.Get(o.Key, o.Otherwise));
                if (to < 0) continue;
                text.Append(o.Label).Append(": ").Append(o.Names[to]);
                if (from != to) { changes++; text.Append("   (now: ").Append(from < 0 ? "?" : o.Names[from]).Append(")"); }
                text.Append("\n");
            }
            if (notes.Count > 0)
            {
                text.Append("\nNotes\n");
                foreach (string note in notes) text.Append("- ").Append(note).Append("\n");
            }
            text.Append("\nMeasured on one PC (a 12 GB RTX card, 1440p). For other hardware these are rules, not test results.");
            if (changes == 0)
            {
                if (quiet) return false;
                MessageBox.Show(owner, text + "\n\nThe settings are these already.", "Recommended settings", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (MessageBox.Show(owner, text + string.Format("\n\nSet {0}?", changes == 1 ? "this 1 setting" : "these " + changes + " settings"),
                    "Recommended settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;
            foreach (KeyValuePair<string, string> pick in picks) store.Set(pick.Key, pick.Value);
            // (Lists set one by one: no preset of Onyx's any more, or Auto would set its own at the next start.)
            store.Set("preset", "custom");
            store.Save();
            return true;
        }
    }

    // Display scaling (issue #38). The forms are laid out by hand in pixels of a 96-DPI screen, while their
    // fonts, given in points, grow with the display's scaling; at 150 % the text no longer fitted its places.
    // Each form's finished layout is scaled once by the display's DPI before it is shown (WinForms' own
    // automatic scaling is off, so nothing is scaled twice). FOXHOUND_TEST_DPI=<dpi> lays the windows out as
    // at that DPI on any screen (fonts made bigger to match), to check them without changing Windows.
    static class Scaling
    {
        static readonly float screen = ScreenDpi();
        public static readonly float Dpi = TestDpi() > 0 ? TestDpi() : screen;

        static float ScreenDpi()
        {
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX > 0 ? g.DpiX : 96f; }
            catch (Exception) { return 96f; }
        }

        static float TestDpi()
        {
            float v;
            string t = Environment.GetEnvironmentVariable("FOXHOUND_TEST_DPI");
            return t != null && float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 72f && v <= 480f ? v : 0f;
        }

        // A font of `points` as it looks at Dpi (the screen's own unless testing).
        public static Font Font(string name, float points)
        {
            return new Font(name, points * Dpi / screen);
        }

        public static void Fit(Form f)
        {
            float k = Dpi / 96f;
            Point at = f.Location;
            Size before = f.ClientSize;
            if (Math.Abs(k - 1f) >= 0.01f)
            {
                f.Scale(new SizeF(k, k));
                f.Location = at;
            }
            // A window taller or wider than the screen's working area (a small screen, or large scaling) is
            // cut to it, and what does not fit is reached by scrolling, so the Play row can always be reached.
            Size full = new Size((int)Math.Round(before.Width * k), (int)Math.Round(before.Height * k));
            Rectangle work = Screen.FromPoint(at).WorkingArea;
            int chromeW = f.Width - f.ClientSize.Width, chromeH = f.Height - f.ClientSize.Height;
            bool tall = full.Height + chromeH > work.Height;
            bool wide = full.Width + chromeW > work.Width;
            if (tall || wide)
            {
                // Room for the vertical scroll bar, so a window that only lacks height scrolls up and down only.
                int bar = tall ? SystemInformation.VerticalScrollBarWidth : 0;
                f.Size = new Size(Math.Min(full.Width + chromeW + bar, work.Width), Math.Min(full.Height + chromeH, work.Height));
                f.AutoScroll = true;
                f.AutoScrollMinSize = full;
                f.Location = new Point(Math.Max(work.Left, Math.Min(f.Left, work.Right - f.Width)),
                                       Math.Max(work.Top, Math.Min(f.Top, work.Bottom - f.Height)));
            }
        }
    }

    class ScaledForm : Form
    {
        bool fitted;

        protected override void OnLoad(EventArgs e)
        {
            if (!fitted) { fitted = true; Scaling.Fit(this); }
            base.OnLoad(e);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        // A black title bar (Windows 10 2004 and later; elsewhere nothing happens).
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4); }
            catch (Exception) { }
        }
    }

    static class Theme
    {
        // Onyx: ink with a soft sky-blue light behind frosted glass (the dark look of Nothi Labs' Nothi Theme).
        public static readonly Color Back = Color.FromArgb(9, 11, 14);
        public static readonly Color Glass = Color.FromArgb(118, 18, 24, 32);
        public static readonly Color GlassHi = Color.FromArgb(18, 230, 242, 255);
        public static readonly Color Panel = Color.FromArgb(13, 17, 22);     // fields: lists, text boxes
        public static readonly Color Line = Color.FromArgb(31, 37, 44);
        public static readonly Color Line2 = Color.FromArgb(44, 51, 59);
        public static readonly Color Line3 = Color.FromArgb(69, 78, 88);
        public static readonly Color Text = Color.FromArgb(232, 238, 245);
        public static readonly Color Dim = Color.FromArgb(142, 153, 167);
        public static readonly Color Dim2 = Color.FromArgb(92, 102, 115);
        public static readonly Color Accent = Color.FromArgb(168, 209, 244);
        public static readonly Color AccentHi = Color.FromArgb(194, 224, 250);
        public static readonly Color OnAccent = Color.FromArgb(8, 17, 26);
        public static readonly Color Good = Color.FromArgb(127, 212, 164);
        public static readonly Color Warn = Color.FromArgb(242, 196, 107);

        // The first of `names` installed here (Inter and Archivo are not on every PC; Bahnschrift, Segoe UI and
        // Consolas are on every Windows 10 and 11).
        static string Family(params string[] names)
        {
            foreach (string name in names)
                foreach (FontFamily f in FontFamily.Families)
                    if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return name;
            return names[names.Length - 1];
        }

        public static readonly string BodyFamily = Family("Inter", "Segoe UI");
        public static readonly string DisplayFamily = Family("Bahnschrift", "Segoe UI");
        public static readonly string MonoFamily = Family("Cascadia Mono", "Consolas");

        public static Font Make(string family, float points, FontStyle style)
        {
            return new Font(Scaling.Font(family, points).FontFamily, Scaling.Font(family, points).Size, style);
        }

        public static readonly Font Body = Make(BodyFamily, 9.5f, FontStyle.Regular);
        public static readonly Font Small = Make(BodyFamily, 8.5f, FontStyle.Regular);
        public static readonly Font Head = Make(DisplayFamily, 20f, FontStyle.Bold);
        public static readonly Font Brand = Make(DisplayFamily, 13f, FontStyle.Bold);
        public static readonly Font Strong = Make(DisplayFamily, 10.5f, FontStyle.Bold);
        public static readonly Font Cap = Make(MonoFamily, 7.5f, FontStyle.Regular);

        public static Button Button(string text, bool accent)
        {
            Button b = new BounceButton(accent);
            b.Text = accent ? text.ToUpperInvariant() : text;
            b.Font = accent ? Make(DisplayFamily, 11.5f, FontStyle.Bold) : Make(DisplayFamily, 9.5f, FontStyle.Bold);
            b.Height = 36;
            return b;
        }

        public static Label Label(string text, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text; l.Font = font; l.ForeColor = color; l.BackColor = Color.Transparent; l.AutoSize = true;
            return l;
        }

        // A small caption in spaced capitals, as the reference look labels its groups.
        public static Label Caption(string text)
        {
            return Label(text.ToUpperInvariant(), Cap, Dim);
        }

        public static System.Drawing.Drawing2D.GraphicsPath Round(RectangleF r, float radius)
        {
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // The window's backdrop: ink, two soft lights (sky blue up left, deep blue down right, a pale core) and
        // a little film grain, made once per size.
        public static Bitmap Backdrop(Size size)
        {
            Bitmap bmp = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Back);
                int w = size.Width, h = size.Height, m = Math.Max(w, h);
                Glow(g, new RectangleF(-0.42f * m, -0.5f * m, 1.05f * m, 0.85f * m), Color.FromArgb(150, 79, 143, 203));
                Glow(g, new RectangleF(w - 0.5f * m, h - 0.55f * m, 0.95f * m, 0.95f * m), Color.FromArgb(170, 26, 53, 84));
                Glow(g, new RectangleF(-0.1f * m, -0.2f * m, 0.42f * m, 0.33f * m), Color.FromArgb(70, 203, 230, 252));
                Random rnd = new Random(7);
                for (int i = 0; i < 0; i++)  // (no grain: the panes that show the window through would show it twice)
                {
                    int a = rnd.Next(3, 9);
                    bmp.SetPixel(rnd.Next(w), rnd.Next(h), Color.FromArgb(a, 255, 255, 255));
                }
            }
            return bmp;
        }

        static void Glow(Graphics g, RectangleF r, Color core)
        {
            using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
            {
                p.AddEllipse(r);
                using (System.Drawing.Drawing2D.PathGradientBrush b = new System.Drawing.Drawing2D.PathGradientBrush(p))
                {
                    b.CenterColor = core;
                    b.SurroundColors = new Color[] { Color.FromArgb(0, core) };
                    b.FocusScales = new PointF(0.1f, 0.1f);
                    g.FillPath(b, p);
                }
            }
        }
    }

    // A pane of frosted glass: what is behind it shows through, darkened, inside a rounded edge with a fine
    // line and a lighter top edge.
    class GlassPanel : Panel
    {
        public int Radius = 18;

        public GlassPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        // In the background, so that the labels and buttons on it, which show their parent through, show the
        // glass too.
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(Theme.Glass)) g.FillPath(b, p);
                using (Pen pen = new Pen(Theme.Line, 1f)) g.DrawPath(pen, p);
            }
            using (Pen hi = new Pen(Theme.GlassHi, 1f)) g.DrawLine(hi, Radius, 1.5f, Width - Radius, 1.5f);
        }
    }

    // A button that springs: it swells under the mouse, squashes when pressed and overshoots back (a damped
    // spring stepped 60 times a second while it moves). A pill drawn by hand: sky blue with ink text for the
    // main action (with a soft glow under the mouse), glass with a fine line for the others.
    class BounceButton : Button
    {
        readonly bool accent;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        float scale = 1f, speed, target = 1f, glow, glowTarget;
        bool over;
        // A card of a choice (the presets): a rounded box, outlined white when it is the chosen one.
        public bool Card, Chosen;
        public string Note = "";

        public BounceButton(bool accent)
        {
            this.accent = accent;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = accent ? Theme.OnAccent : Theme.Text;
            Cursor = Cursors.Hand;
            tick.Interval = 16;
            tick.Tick += delegate { Step(); };
        }

        void Aim(float to)
        {
            target = to;
            glowTarget = over ? 1f : 0f;
            tick.Start();
        }

        void Step()
        {
            // Stiff, lightly damped: about two visible wobbles before it rests.
            speed += (target - scale) * 0.32f;
            speed *= 0.62f;
            scale += speed;
            glow += (glowTarget - glow) * 0.2f;
            if (Math.Abs(target - scale) < 0.0015f && Math.Abs(speed) < 0.0015f && Math.Abs(glowTarget - glow) < 0.01f)
            {
                scale = target; speed = 0; glow = glowTarget;
                tick.Stop();
            }
            Invalidate();
        }

        float Swell { get { return Card ? 1.03f : 1.05f; } }
        protected override void OnMouseEnter(EventArgs e) { over = true; Aim(Swell); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Aim(1f); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Aim(Card ? 0.95f : 0.9f); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Aim(over ? Swell : 1f); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tick.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            // What is behind (the glass and the window's backdrop) first.
            InvokePaintBackground(this, e);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            // Drawn inside a margin, so that it can swell without being cut.
            float inset = 4f;
            float w = (Width - 2 * inset) * scale, h = (Height - 2 * inset) * scale;
            RectangleF r = new RectangleF((Width - w) / 2f, (Height - h) / 2f, w, h);
            float radius = Card ? 12f : h / 2f;
            bool on = Enabled;
            if (accent && on && glow > 0.01f)
                for (int i = 4; i >= 1; i--)
                {
                    RectangleF halo = RectangleF.Inflate(r, i * 1.5f, i * 1.5f);
                    using (System.Drawing.Drawing2D.GraphicsPath hp = Theme.Round(halo, halo.Height / 2f))
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb((int)(glow * 46 / i), Theme.Accent)))
                        g.FillPath(hb, hp);
                }
            using (System.Drawing.Drawing2D.GraphicsPath path = Theme.Round(r, radius))
            {
                Color fill;
                if (accent) fill = !on ? Theme.Line3 : Mix(Theme.Accent, Theme.AccentHi, glow);
                else fill = Color.FromArgb(150 + (int)(glow * 60), Mix(Theme.Panel, Theme.Line2, glow * 0.6f));
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!accent)
                {
                    Color edge = Chosen ? Theme.Text : Mix(Theme.Line2, Theme.Line3, glow);
                    using (Pen p = new Pen(edge, Chosen ? 1.6f : 1f)) g.DrawPath(p, path);
                }
            }
            Color text = !on ? Theme.Dim2 : accent ? Theme.OnAccent : Theme.Text;
            using (Font f = new Font(Font.FontFamily, Font.Size * scale, Font.Style, Font.Unit))
            {
                if (Card)
                {
                    // Title on top, a dim note under it.
                    Rectangle top = Rectangle.Round(new RectangleF(r.X + 12, r.Y + 8, r.Width - 16, r.Height / 2f - 4));
                    Rectangle under = Rectangle.Round(new RectangleF(r.X + 12, r.Y + r.Height / 2f, r.Width - 16, r.Height / 2f - 6));
                    TextRenderer.DrawText(g, Text, f, top, text, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    using (Font small = new Font(Theme.Small.FontFamily, Theme.Small.Size * scale, FontStyle.Regular, Theme.Small.Unit))
                        TextRenderer.DrawText(g, Note, small, under, Theme.Dim, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    if (Chosen)
                        using (SolidBrush dot = new SolidBrush(Theme.Accent))
                            g.FillEllipse(dot, r.Right - 16, r.Y + 11, 6, 6);
                }
                else
                    TextRenderer.DrawText(g, Text, f, Rectangle.Round(r), text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
        }

        static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    // A folder asked for by its path (typed or pasted) or through the folder picker (Browse): foxhound#94, #162.
    class FolderForm : ScaledForm
    {
        readonly TextBox box = new TextBox();

        string Chosen { get { return box.Text.Trim().Trim('"').Trim(); } }

        FolderForm(string description, string start, bool newFolder)
        {
            Text = "Onyx";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Back;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(640, 210);
            Label what = Theme.Label(description, Theme.Body, Theme.Text);
            what.AutoSize = false; what.Location = new Point(20, 14); what.Size = new Size(600, 84);
            Label how = Theme.Label("Type or paste the folder's path, or choose it with Browse.", Theme.Small, Theme.Dim);
            how.Location = new Point(20, 102);
            box.Font = Theme.Body; box.Location = new Point(20, 124); box.Width = 490;
            box.BackColor = Theme.Panel; box.ForeColor = Theme.Text; box.BorderStyle = BorderStyle.FixedSingle;
            box.Text = start ?? "";
            Button browse = Theme.Button("Browse...", false);
            browse.Location = new Point(520, 120); browse.Width = 100;
            browse.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = description;
                    d.ShowNewFolderButton = newFolder;
                    if (Directory.Exists(Chosen)) d.SelectedPath = Chosen;
                    if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
                }
            };
            Button ok = Theme.Button("OK", true);
            ok.Location = new Point(410, 162); ok.Width = 100; ok.DialogResult = DialogResult.OK;
            Button cancel = Theme.Button("Cancel", false);
            cancel.Location = new Point(520, 162); cancel.Width = 100; cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok; CancelButton = cancel;
            Controls.AddRange(new Control[] { what, how, box, browse, ok, cancel });
        }

        // The folder given, null when the dialog was left or nothing was entered.
        public static string Ask(IWin32Window owner, string description, string start, bool newFolder)
        {
            using (FolderForm f = new FolderForm(description, start, newFolder))
                return f.ShowDialog(owner) == DialogResult.OK && f.Chosen.Length > 0 ? f.Chosen : null;
        }
    }

    // The rows of options: a label, a list, and (in the F1 menu) when a change takes effect.
    class OptionsPanel : Panel
    {
        readonly Store store;
        readonly Card card;
        readonly Opt[] options;
        readonly Dictionary<string, ComboBox> boxes = new Dictionary<string, ComboBox>();
        readonly Dictionary<string, string> atStart = new Dictionary<string, string>();
        bool filling;
        public Label Hint;
        public event Action<Opt> Changed;

        public OptionsPanel(Store store, Card card, bool menu, int width) : this(store, card, menu, width, 1, false) { }

        // `columns`: the rows laid out in that many columns; `presetAside`: the preset list is not shown here
        // (the window shows it as cards), though it is still kept and set through [`Pick`].
        public OptionsPanel(Store store, Card card, bool menu, int width, int columns, bool presetAside)
        {
            this.store = store; this.card = card;
            options = Settings.Options(card);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = menu ? Theme.Back : Color.Transparent;
            Width = width;
            const int gap = 24, rowHeight = 34;
            int colWidth = (width - gap * (columns - 1)) / columns;
            int labelWidth = columns > 1 ? 132 : 130, tagWidth = menu ? 96 : 0;
            int shown = 0;
            foreach (Opt o in options) if (!(presetAside && o.Key == "preset")) shown++;
            int perColumn = (shown + columns - 1) / columns;
            int row = 0;
            foreach (Opt o in options)
            {
                bool aside = presetAside && o.Key == "preset";
                int col = aside ? 0 : row / perColumn, y = aside ? 0 : (row % perColumn) * rowHeight;
                int x0 = col * (colWidth + gap);
                Label l = Theme.Label(o.Label, Theme.Body, Theme.Dim);
                l.Location = new Point(x0, y + 6);
                ComboBox c = new ComboBox();
                c.DropDownStyle = ComboBoxStyle.DropDownList;
                c.FlatStyle = FlatStyle.Flat;
                c.BackColor = Theme.Panel; c.ForeColor = Theme.Text; c.Font = Theme.Body;
                // Drawn by hand: dark rows, the chosen one sky blue, and dark too when the list is off.
                c.DrawMode = DrawMode.OwnerDrawFixed;
                c.ItemHeight = Theme.Body.Height + 7;
                c.DrawItem += delegate(object sender, DrawItemEventArgs e)
                {
                    ComboBox box = (ComboBox)sender;
                    bool picked = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                    Color back = picked ? Theme.Accent : Theme.Panel;
                    Color fore = !box.Enabled ? Theme.Dim2 : picked ? Theme.OnAccent : Theme.Text;
                    using (SolidBrush b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
                    if (e.Index >= 0)
                        TextRenderer.DrawText(e.Graphics, box.Items[e.Index].ToString(), box.Font, new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height), fore,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                };
                c.Location = new Point(x0 + labelWidth, y);
                c.Width = colWidth - labelWidth - tagWidth - (menu ? 10 : 0);
                c.Items.AddRange(o.Names);
                // The open list is as wide as its longest line needs (the closed one ends its text with "...").
                int widest = c.Width;
                foreach (string name in o.Names) widest = Math.Max(widest, TextRenderer.MeasureText(name, Theme.Body).Width + 24);
                c.DropDownWidth = Math.Min(widest, 560);
                c.Tag = o;
                c.SelectedIndexChanged += OnPick;
                c.Enter += delegate(object sender, EventArgs e) { ShowHint((Opt)((ComboBox)sender).Tag); };
                boxes[o.Key] = c;
                if (aside) continue;
                Controls.Add(l);
                Controls.Add(c);
                if (menu)
                {
                    Label tag = Theme.Label(o.Live ? "at once" : "after restart", Theme.Small, o.Live ? Theme.Good : Theme.Accent);
                    tag.Location = new Point(x0 + colWidth - tagWidth, y + 6);
                    Controls.Add(tag);
                }
                row++;
            }
            int bottom = perColumn * rowHeight;
            Hint = new Label();
            Hint.Font = Theme.Small; Hint.ForeColor = Theme.Dim; Hint.BackColor = menu ? Theme.Back : Color.Transparent;
            Hint.Location = new Point(0, bottom + 6);
            Hint.Size = new Size(width, 64);
            Controls.Add(Hint);
            Height = bottom + 72;
            Fill();
            foreach (Opt o in options) atStart[o.Key] = store.Get(o.Key, o.Otherwise);
        }

        // Selections from the store; lists that cannot apply are greyed.
        public void Fill()
        {
            filling = true;
            foreach (Opt o in options)
            {
                ComboBox c = boxes[o.Key];
                int at = Array.IndexOf(o.Values, store.Get(o.Key, o.Otherwise));
                c.SelectedIndex = at < 0 ? Array.IndexOf(o.Values, o.Otherwise) : at;
            }
            bool profile = Settings.ProfileLoaded;
            bool dlss = Settings.DlssUsable(store, card) && profile;
            boxes["dlss"].Enabled = dlss;
            boxes["dlss_model"].Enabled = dlss && store.Get("dlss", "balanced") != "off";
            boxes["fsr"].Enabled = profile;
            boxes["fps"].Enabled = profile;
            // (Lossless Scaling needs no DLSS: the choice stays open on every card.)
            boxes["framegen"].Enabled = true;
            boxes["build"].Enabled = Settings.DiagThere();
            // FSR needs AMD's DLLs: greyed until a FidelityFX folder serves it (the hint says why).
            boxes["fsr"].Enabled = Settings.FidelityFxDir(store).Length > 0;
            filling = false;
        }

        // The options changed since this panel was made that need a restart.
        public int WaitingForRestart()
        {
            int n = 0;
            foreach (Opt o in options)
                if (!o.Live && atStart[o.Key] != store.Get(o.Key, o.Otherwise)) n++;
            return n;
        }

        void ShowHint(Opt o)
        {
            string more = "";
            if ((o.Key == "dlss" || o.Key == "dlss_model") && !Settings.DlssUsable(store, card) || o.Key == "framegen" && !Settings.DlssUsable(store, card) && store.Get("framegen", "0") != "lossless")
                more = Settings.SeriesS(store) ? " (Not with the Series S profile.)"
                    : !card.Nvidia && card.Gb > 0 ? " (No NVIDIA card found.)" : " (Set the Streamline folder in the launcher window first.)";
            string ffxWhy = Settings.FfxProblem(store.Get("fidelityfx_dir", ""));
            if (ffxWhy != null && (o.Key == "fsr" || o.Key == "framegen" && store.Get("framegen", "0") == "fsr"))
                more += " (FSR is off: " + ffxWhy + ". Set the FidelityFX folder in the launcher window.)";
            Hint.Text = o.Hint + more;
        }

        void OnPick(object sender, EventArgs e)
        {
            if (filling) return;
            ComboBox c = (ComboBox)sender;
            Opt o = (Opt)c.Tag;
            if (c.SelectedIndex < 0) return;
            Pick(o, o.Values[c.SelectedIndex]);
        }

        // Sets `key` to `value` as a pick in its list does (the window's preset cards use it).
        public void Pick(string key, string value)
        {
            Opt o = Array.Find(options, delegate(Opt x) { return x.Key == key; });
            if (o != null) Pick(o, value);
        }

        void Pick(Opt o, string value)
        {
            store.Set(o.Key, value);
            // A preset sets its lists; a list it sets, changed by hand, makes the choice Custom.
            if (o.Key == "preset") Settings.ApplyPreset(store, value == "auto" ? Settings.PresetFor(card) : value);
            else if (Array.IndexOf(Settings.PresetKeys, o.Key) >= 0) store.Set("preset", "custom");
            // Frame generation of AMD's or Lossless Scaling's with DLSS Quality froze the development PC; with Balanced not.
            // The player's DLSS choice is theirs: asked, never changed silently (owner, 2026-12-02).
            string fgNow = store.Get("framegen", "0"), dlssNow = store.Get("dlss", "balanced");
            if (o.Key == "framegen" && (fgNow == "fsr" || fgNow == "lossless") && (dlssNow == "quality" || dlssNow == "dlaa")
                && MessageBox.Show(FindForm(),
                    "AMD FSR 3 or Lossless Scaling frame generation together with DLSS " + (dlssNow == "dlaa" ? "DLAA" : "Quality") +
                    " froze the development PC; with DLSS Balanced it did not.\n\nSet DLSS to Balanced? (No keeps your choice.)",
                    "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) == DialogResult.Yes)
                store.Set("dlss", "balanced");
            // AMD FSR frame generation takes its inputs from an upscaling of ours: DLSS's or FSR's. Without
            // one the title runs its own upscaler beside it and can stop on its own check. Asked, never set
            // silently (owner, 2026-12-02); No keeps the choice, and the layer then leaves frame generation
            // off and says why.
            string fsrNow = store.Get("fsr", "off");
            bool upscalerOn = (store.Get("dlss", "balanced") != "off" && store.Get("dlss", "balanced") != "dlaa" && Settings.DlssUsable(store, card)) || fsrNow != "off";
            if ((o.Key == "framegen" && store.Get("framegen", "0") == "fsr" || (o.Key == "fsr" || o.Key == "dlss") && store.Get("framegen", "0") == "fsr") && !upscalerOn
                && MessageBox.Show(FindForm(),
                    "AMD FSR frame generation needs DLSS or FSR upscaling: without one the game can stop on its own check, and frame generation stays off.\n\nTurn FSR upscaling on" + (store.Get("dlss", "balanced") == "dlaa" ? " in place of DLSS DLAA (DLAA upscales nothing)" : "") + "? (No keeps your choice.)",
                    "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) == DialogResult.Yes)
            {
                store.Set("fsr", "auto");
                // (FSR upscaling runs only with DLSS off: the layer takes one or the other.)
                if (store.Get("dlss", "balanced") == "dlaa") store.Set("dlss", "off");
            }
            store.Save();
            Fill();
            ShowHint(o);
            if (Changed != null) Changed(o);
        }
    }

    class LoadingForm : ScaledForm
    {
        readonly Label stage, detail;
        readonly ProgressBar bar;
        readonly Button skip;
        public event Action Cancelled, Skipped;

        public LoadingForm()
        {
            Text = "Onyx";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ControlBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(560, 236);
            Label head = Theme.Label("Getting ready", Theme.Head, Theme.Text);
            head.Location = new Point(24, 18);
            stage = Theme.Label("", Theme.Body, Theme.Text);
            stage.Location = new Point(26, 66);
            bar = new ProgressBar();
            bar.Location = new Point(26, 94); bar.Size = new Size(508, 14);
            bar.Style = ProgressBarStyle.Marquee; bar.MarqueeAnimationSpeed = 25;
            detail = new Label();
            detail.Font = Theme.Small; detail.ForeColor = Theme.Dim;
            detail.Location = new Point(26, 114); detail.Size = new Size(508, 66);
            Button cancel = Theme.Button("Cancel", false);
            cancel.Location = new Point(444, 186); cancel.Width = 90;
            // Asked first, with No as the default: a stray click or key on this window ended a preparation
            // twice in one evening (2026-12-01), and what was compiled so far would have been kept either way.
            cancel.Click += delegate
            {
                if (MessageBox.Show(this, "Stop getting ready and go back to the launcher?\n\nWhat is done so far is kept; the rest is done at the next start.",
                        "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (Cancelled != null) Cancelled();
            };
            skip = Theme.Button("Skip: compile while playing", false);
            skip.Location = new Point(236, 186); skip.Width = 198;
            skip.Visible = false;
            skip.Click += delegate { skip.Enabled = false; if (Skipped != null) Skipped(); };
            Controls.AddRange(new Control[] { head, stage, bar, detail, skip, cancel });
        }

        // done < 0 or total <= 0: no known end (the bar runs to and fro).
        // The pipelines can be left to the run (it compiles what is missing while playing).
        public void CanSkip(bool can) { skip.Visible = can; skip.Enabled = can; }

        public void Show_(string stageText, string detailText, int done, int total)
        {
            stage.Text = stageText;
            detail.Text = detailText;
            if (total > 0 && done >= 0)
            {
                bar.Style = ProgressBarStyle.Continuous;
                bar.Maximum = total; bar.Value = Math.Min(done, total);
            }
            else bar.Style = ProgressBarStyle.Marquee;
        }
    }

    // The settings while playing (F1).
    // The keyboard and mouse controls: %LOCALAPPDATA%\onyx\controls.txt. The game reads it
    // (VICTORY_CONTROLS_FILE) when it starts and again within half a second of every change.
    // Lines "<function> <key> <key>" (virtual keys in hex, 0 for none), "mouse 0|1",
    // "sensitivity <x>", "invert_y 0|1", "deadzone <x>", "curve <x>", "full_at <n>". A gamepad works beside them.
    class ControlSet
    {
        public static readonly string FilePath = Path.Combine(Store.Dir, "controls.txt");
        public static readonly string[] Names = {
            "menu", "view", "a", "b", "x", "y", "up", "down", "left", "right", "lb", "rb",
            "ls", "rs", "lt", "rt", "move_up", "move_down", "move_left", "move_right",
            "look_up", "look_down", "look_left", "look_right",
        };
        public static readonly string[] Labels = {
            "Menu (Start)", "View (Back)", "A", "B", "X", "Y", "D-pad up", "D-pad down", "D-pad left", "D-pad right",
            "Left bumper (LB)", "Right bumper (RB)", "Left stick click (LS)", "Right stick click (RS)",
            "Left trigger (LT)", "Right trigger (RT)", "Move forward", "Move back", "Move left", "Move right",
            "Look up", "Look down", "Look left", "Look right",
        };
        // The same as the game's own defaults (gameinput.rs, FUNCTIONS).
        static readonly int[] Defaults = {
            0x1B, 0, 0x09, 0, 0x0D, 0x20, 0x08, 0, 0x58, 0, 0x59, 0, 0x26, 0, 0x28, 0, 0x25, 0, 0x27, 0,
            0x51, 0, 0x45, 0, 0x46, 0x10, 0x48, 0x04, 0x5A, 0x02, 0x43, 0x01,
            0x57, 0, 0x53, 0, 0x41, 0, 0x44, 0, 0x49, 0, 0x4B, 0, 0x4A, 0, 0x4C, 0,
        };
        public readonly int[] Keys = new int[48];
        public bool Mouse = true;
        public double Sensitivity = 1.0;
        public bool InvertY;
        public double Deadzone = 0.2;
        // The mouse's response: the curve's power (1: a straight line, as before) and the counts a
        // second that turn the camera at full speed (1200, as before) (gameinput.rs, mouse_stick).
        public double Curve = 1.0;
        public double FullAt = 1200;

        public ControlSet() { Reset(); }

        public void Reset()
        {
            Array.Copy(Defaults, Keys, Keys.Length);
            Mouse = true; Sensitivity = 1.0; InvertY = false; Deadzone = 0.2; Curve = 1.0; FullAt = 1200;
        }

        public static ControlSet Load()
        {
            ControlSet c = new ControlSet();
            if (!File.Exists(FilePath)) return c;
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] w = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (w.Length < 2) continue;
                    double v;
                    if (w[0] == "mouse") c.Mouse = w[1] != "0";
                    else if (w[0] == "invert_y") c.InvertY = w[1] == "1";
                    else if (w[0] == "sensitivity" && double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) c.Sensitivity = v;
                    else if (w[0] == "deadzone" && double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) c.Deadzone = v;
                    else if (w[0] == "curve" && double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) c.Curve = v;
                    else if (w[0] == "full_at" && double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) c.FullAt = v;
                    else
                    {
                        int i = Array.IndexOf(Names, w[0]);
                        if (i < 0) continue;
                        for (int k = 0; k < 2; k++)
                        {
                            int key = 0;
                            if (k + 1 < w.Length) int.TryParse(w[k + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out key);
                            c.Keys[2 * i + k] = key & 0xFF;
                        }
                    }
                }
            }
            catch (IOException) { }
            return c;
        }

        public void Save()
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < Names.Length; i++)
                b.AppendFormat(CultureInfo.InvariantCulture, "{0} {1:X2} {2:X2}\n", Names[i], Keys[2 * i], Keys[2 * i + 1]);
            b.AppendFormat(CultureInfo.InvariantCulture, "mouse {0}\nsensitivity {1:0.##}\ninvert_y {2}\ndeadzone {3:0.##}\ncurve {4:0.##}\nfull_at {5:0}\n",
                Mouse ? 1 : 0, Sensitivity, InvertY ? 1 : 0, Deadzone, Curve, FullAt);
            try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(FilePath, b.ToString()); }
            catch (IOException) { }
        }

        public static string KeyName(int vk)
        {
            switch (vk)
            {
                case 0: return "-";
                case 0x01: return "Mouse left";
                case 0x02: return "Mouse right";
                case 0x04: return "Mouse middle";
                case 0x05: return "Mouse side 1";
                case 0x06: return "Mouse side 2";
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x14: return "Caps Lock";
                case 0x1B: return "Esc";
                case 0x20: return "Space";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
            }
            if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A)) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            return ((Keys)vk).ToString();
        }
    }

    // Keys and mouse buttons for each pad function, and the mouse's camera settings. Each change
    // is saved at once (a running game takes it within half a second).
    class ControlsForm : ScaledForm
    {
        readonly ControlSet set = ControlSet.Load();
        readonly Button[] cells = new Button[48];
        readonly Label hint;
        readonly CheckBox mouse, invert;
        readonly NumericUpDown sensitivity, curve, fullAt;
        Button listening;
        bool justBound;
        bool filling;   // (setting the boxes saves nothing)

        public ControlsForm(bool overGame)
        {
            Text = "Onyx controls";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false; TopMost = overGame; KeyPreview = true;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Body;
            AutoScaleMode = AutoScaleMode.None;
            Label head = Theme.Label("Controls: keyboard and mouse", Theme.Head, Theme.Text);
            head.Location = new Point(24, 16);
            hint = Theme.Label("Click a key, then press a key or a mouse button for it. Delete clears it. A gamepad works beside these.", Theme.Small, Theme.Dim);
            hint.Location = new Point(26, 54);
            Controls.AddRange(new Control[] { head, hint });
            for (int i = 0; i < 24; i++)
            {
                int col = i / 12, row = i % 12;
                int x = 24 + col * 440, y = 84 + row * 32;
                Label l = Theme.Label(ControlSet.Labels[i], Theme.Body, Theme.Text);
                l.Location = new Point(x, y + 6);
                Controls.Add(l);
                for (int k = 0; k < 2; k++)
                {
                    Button b = Theme.Button("", false);
                    b.Height = 28; b.Width = 118;
                    b.Location = new Point(x + 170 + k * 126, y);
                    b.Tag = 2 * i + k;
                    b.Click += delegate(object sender, EventArgs e) { Clicked((Button)sender); };
                    b.MouseDown += delegate(object sender, MouseEventArgs e) { Pressed((Button)sender, e); };
                    cells[2 * i + k] = b;
                    Controls.Add(b);
                }
            }
            int my = 84 + 12 * 32 + 14;
            mouse = new CheckBox(); mouse.Text = "The mouse turns the camera (the cursor is hidden over the game)";
            mouse.AutoSize = true; mouse.ForeColor = Theme.Text; mouse.Location = new Point(26, my);
            mouse.CheckedChanged += delegate { if (filling) return; set.Mouse = mouse.Checked; set.Save(); };
            Label sl = Theme.Label("Sensitivity", Theme.Body, Theme.Text);
            sl.Location = new Point(26, my + 34);
            sensitivity = new NumericUpDown();
            sensitivity.DecimalPlaces = 1; sensitivity.Increment = 0.1m; sensitivity.Minimum = 0.1m; sensitivity.Maximum = 5m;
            sensitivity.Width = 70; sensitivity.Location = new Point(110, my + 31);
            sensitivity.ValueChanged += delegate { if (filling) return; set.Sensitivity = (double)sensitivity.Value; set.Save(); };
            invert = new CheckBox(); invert.Text = "Invert vertical"; invert.AutoSize = true; invert.ForeColor = Theme.Text;
            invert.Location = new Point(210, my + 33);
            invert.CheckedChanged += delegate { if (filling) return; set.InvertY = invert.Checked; set.Save(); };
            // The response: 1 and 1200 are the straight line as before; a curve above 1 aims finer when
            // the mouse moves slowly, a higher full-speed point spreads the curve over faster movement.
            Label cl = Theme.Label("Response curve", Theme.Body, Theme.Text);
            cl.Location = new Point(26, my + 70);
            curve = new NumericUpDown();
            curve.DecimalPlaces = 1; curve.Increment = 0.1m; curve.Minimum = 0.3m; curve.Maximum = 3m;
            curve.Width = 70; curve.Location = new Point(150, my + 67);
            curve.ValueChanged += delegate { if (filling) return; set.Curve = (double)curve.Value; set.Save(); };
            Label fl = Theme.Label("Full speed at (counts/s)", Theme.Body, Theme.Text);
            fl.Location = new Point(250, my + 70);
            fullAt = new NumericUpDown();
            fullAt.DecimalPlaces = 0; fullAt.Increment = 100m; fullAt.Minimum = 200m; fullAt.Maximum = 20000m;
            fullAt.Width = 80; fullAt.Location = new Point(430, my + 67);
            fullAt.ValueChanged += delegate { if (filling) return; set.FullAt = (double)fullAt.Value; set.Save(); };
            Controls.AddRange(new Control[] { cl, curve, fl, fullAt });
            Button defaults = Theme.Button("Defaults", false);
            defaults.Width = 120; defaults.Location = new Point(24 + 880 - 254, my + 26);
            defaults.Click += delegate { set.Reset(); set.Save(); Fill(); };
            Button done = Theme.Button("Done", true);
            done.Width = 120; done.Location = new Point(24 + 880 - 120, my + 26);
            done.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { mouse, sl, sensitivity, invert, defaults, done });
            ClientSize = new Size(24 + 880 + 24, my + 26 + 34 + 20 + 36);
            Fill();
        }

        void Fill()
        {
            filling = true;
            for (int n = 0; n < 48; n++) cells[n].Text = ControlSet.KeyName(set.Keys[n]);
            mouse.Checked = set.Mouse;
            sensitivity.Value = Math.Max(sensitivity.Minimum, Math.Min(sensitivity.Maximum, (decimal)set.Sensitivity));
            invert.Checked = set.InvertY;
            curve.Value = Math.Max(curve.Minimum, Math.Min(curve.Maximum, (decimal)set.Curve));
            fullAt.Value = Math.Max(fullAt.Minimum, Math.Min(fullAt.Maximum, (decimal)set.FullAt));
            filling = false;
        }

        void Clicked(Button b)
        {
            if (justBound) { justBound = false; return; }
            if (listening != null) listening.Text = ControlSet.KeyName(set.Keys[(int)listening.Tag]);
            listening = b;
            b.Text = "press a key...";
        }

        // While a key is being chosen, a mouse button pressed over it is the choice.
        void Pressed(Button b, MouseEventArgs e)
        {
            if (listening == null) return;
            int vk = e.Button == MouseButtons.Left ? 0x01 : e.Button == MouseButtons.Right ? 0x02 : e.Button == MouseButtons.Middle ? 0x04
                : e.Button == MouseButtons.XButton1 ? 0x05 : e.Button == MouseButtons.XButton2 ? 0x06 : 0;
            if (vk == 0) return;
            justBound = e.Button == MouseButtons.Left;
            Bind(vk);
        }

        void Bind(int vk)
        {
            int n = (int)listening.Tag;
            set.Keys[n] = vk;
            set.Save();
            listening.Text = ControlSet.KeyName(vk);
            listening = null;
            string also = "";
            for (int m = 0; m < 48; m++)
                if (vk != 0 && m != n && set.Keys[m] == vk) also += (also.Length > 0 ? ", " : "") + ControlSet.Labels[m / 2];
            hint.Text = also.Length > 0 ? ControlSet.KeyName(vk) + " is also: " + also + "." : "Saved.";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (listening != null)
            {
                Keys k = keyData & System.Windows.Forms.Keys.KeyCode;
                if (k == System.Windows.Forms.Keys.F1 || k == System.Windows.Forms.Keys.F2)
                {
                    hint.Text = "F1 and F2 belong to the launcher (settings, frame capture).";
                    return true;
                }
                Bind(k == System.Windows.Forms.Keys.Delete ? 0 : (int)k & 0xFF);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    class MenuForm : ScaledForm
    {
        readonly OptionsPanel panel;
        readonly Label waiting;
        public event Action Back, Restart, Quit;
        public event Action<Opt> Changed;

        public MenuForm(Store store, Card card)
        {
            Text = "Onyx settings";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Back;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(680, 520);
            Padding = new Padding(1);
            Label head = Theme.Label("Settings", Theme.Head, Theme.Text);
            head.Location = new Point(28, 20);
            Label note = Theme.Label("F1 or Esc: back to the game. The game keeps running behind this menu.", Theme.Small, Theme.Dim);
            note.Location = new Point(30, 58);
            panel = new OptionsPanel(store, card, true, 624);
            panel.Location = new Point(28, 88);
            panel.Changed += delegate(Opt o) { Count(); if (Changed != null) Changed(o); };
            waiting = Theme.Label("", Theme.Small, Theme.Accent);
            waiting.Location = new Point(30, 88 + panel.Height + 2);
            Label other = Theme.Label("Game folder, Streamline folder and further switches: in the launcher window, after quitting.", Theme.Small, Theme.Dim);
            other.Location = new Point(30, 88 + panel.Height + 22);
            int by = 88 + panel.Height + 52;
            Button back = Theme.Button("Back to the game", true);
            back.Location = new Point(28, by); back.Width = 160;
            Button keys = Theme.Button("Controls", false);
            keys.Location = new Point(198, by); keys.Width = 130;
            keys.Click += delegate { using (ControlsForm f = new ControlsForm(true)) f.ShowDialog(this); };
            back.Click += delegate { if (Back != null) Back(); };
            Button restart = Theme.Button("Restart the game", false);
            restart.Location = new Point(338, by); restart.Width = 150;
            restart.Click += delegate
            {
                if (Ask("Restart the game now?\n\nSettings marked \"after restart\" take effect. Progress since the last save is lost.") && Restart != null) Restart();
            };
            Button quit = Theme.Button("Quit the game", false);
            quit.Location = new Point(498, by); quit.Width = 154;
            quit.Click += delegate
            {
                if (Ask("Quit the game?\n\nProgress since the last save is lost.") && Quit != null) Quit();
            };
            Controls.AddRange(new Control[] { head, note, panel, waiting, other, back, keys, restart, quit });
            ClientSize = new Size(680, by + 34 + 26);
            KeyDown += delegate(object sender, KeyEventArgs e) { if ((e.KeyCode == Keys.Escape || e.KeyCode == Keys.F1) && Back != null) Back(); };
            Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Accent)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            };
            Count();
        }

        bool Ask(string text)
        {
            return MessageBox.Show(this, text, "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void Count()
        {
            int n = panel.WaitingForRestart();
            waiting.Text = n == 0 ? "" : n == 1 ? "1 changed setting takes effect after a restart of the game." : n + " changed settings take effect after a restart of the game.";
        }

        public void Refill() { panel.Fill(); Count(); }
    }

    class MainForm : ScaledForm
    {
        readonly Store store = Store.Load();
        readonly Card card = Card.Detect();
        readonly string here = Path.GetDirectoryName(Application.ExecutablePath);
        readonly TextBox gameBox, streamlineBox, fidelityfxBox, cacheBox, extraBox;
        TextBox profileBox;
        readonly Label status;
        readonly OptionsPanel panel;
        readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();

        LoadingForm loading;
        MenuForm menu;
        Process game;          // the running title
        Process tool;          // a preparing tool
        volatile bool cancelled;
        StreamWriter log;
        string logPath = "";
        IntPtr window = IntPtr.Zero;
        bool quitting;

        string Victory { get { return Path.Combine(here, Settings.Diag(store) ? "victory-diag.exe" : "victory.exe"); } }

        readonly bool playAtOnce;
        readonly bool prepareOnly;

        // Arguments: --game <folder or executable> sets the game folder; --play starts at once
        // with the saved settings (for a shortcut that skips this window); --prepare translates the
        // shaders and compiles the pipelines with the saved settings, then closes without starting
        // the game.
        public MainForm(string[] args)
        {
            string requestedStreamline = null;
            for (int n = 0; n < args.Length; n++)
            {
                if (args[n] == "--play") playAtOnce = true;
                else if (args[n] == "--prepare") { playAtOnce = true; prepareOnly = true; }
                else if (args[n] == "--game" && n + 1 < args.Length)
                {
                    string given = args[++n];
                    string exe = File.Exists(given) ? given : Directory.Exists(given) ? Settings.FindExecutable(given) : null;
                    if (exe != null) { store.Set("game_exe", Path.GetFullPath(exe)); store.Save(); }
                }
                else if (args[n] == "--streamline" || args[n] == "--streamline-dir")
                {
                    // The Streamline SDK's folder (or its bin\x64) without the folder picker (foxhound#162);
                    // checked after the loop (PR #293 by Yoshi-233): a missing or wrong folder keeps the saved
                    // one, says why, and with --play or --prepare ends with exit code 1.
                    requestedStreamline = n + 1 < args.Length && !args[n + 1].StartsWith("--", StringComparison.Ordinal)
                        ? args[++n] : "";
                }
            }
            bool invalidStreamline = false;
            if (requestedStreamline != null)
            {
                string found = Directory.Exists(requestedStreamline) ? InterposerFolder(Path.GetFullPath(requestedStreamline), 3) : null;
                invalidStreamline = found == null;
                if (!invalidStreamline)
                {
                    store.Set("streamline_dir", found);
                    if (store.Get("dlss", "off") == "off" && store.Get("dlss_off_no_folder", "") == "1") store.Set("dlss", "balanced");
                    store.Set("dlss_off_no_folder", "");
                    store.Save();
                }
            }
            Text = "Onyx 1.2";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            // Wide: a side pane (preset, this PC, folders, Play) and the settings beside it, under a top bar.
            const int W = 1120, H = 640, top = 56, pad = 16, sideW = 336;
            int mainX = pad + sideW + 16, mainW = W - mainX - pad, paneH = H - top - pad;

            // The top bar.
            Label brand = Theme.Label("ONYX", Theme.Head, Theme.Text);
            brand.Location = new Point(pad + 2, 12);
            Label version = Theme.Label("1.2", Theme.Brand, Theme.Dim);
            version.Location = new Point(pad + 96, 22);
            Button keys = Theme.Button("Controls", false);
            keys.Size = new Size(104, 38); keys.Location = new Point(W - pad - 104 - 84 - 156, 10);
            keys.Click += delegate { using (ControlsForm f = new ControlsForm(false)) f.ShowDialog(this); };
            Button shortcut = Theme.Button("Desktop shortcut", false);
            shortcut.Size = new Size(152, 38); shortcut.Location = new Point(W - pad - 84 - 152, 10);
            Button logs = Theme.Button("Logs", false);
            logs.Size = new Size(80, 38); logs.Location = new Point(W - pad - 80, 10);
            logs.Click += delegate { Directory.CreateDirectory(Store.LogDir); Process.Start("explorer.exe", "\"" + Store.LogDir + "\""); };

            // The side pane.
            GlassPanel side = new GlassPanel();
            side.Location = new Point(pad, top); side.Size = new Size(sideW, paneH);
            const int ip = 18;
            Label presetCap = Theme.Caption("Preset");
            presetCap.Location = new Point(ip, ip);
            side.Controls.Add(presetCap);
            string[] presetKeys = { "auto", "low", "medium", "high" };
            string[] presetTitles = { "Auto", "Low", "Medium", "High" };
            string[] presetNotes = { "by this PC: " + Settings.PresetName(Settings.PresetFor(card)), "6-8 GB, laptops", "8-12 GB, RTX 3060", "16 GB, 8+ cores" };
            int cardW = (sideW - 2 * ip - 10) / 2;
            BounceButton[] cards = new BounceButton[4];
            for (int i = 0; i < 4; i++)
            {
                BounceButton b = new BounceButton(false);
                b.Card = true; b.Text = presetTitles[i]; b.Note = presetNotes[i];
                b.Font = Theme.Strong;
                b.Size = new Size(cardW + 8, 66);
                b.Location = new Point(ip - 4 + (i % 2) * (cardW + 10), ip + 18 + (i / 2) * 68);
                string key = presetKeys[i];
                b.Click += delegate { panel.Pick("preset", key); };
                cards[i] = b;
                side.Controls.Add(b);
            }
            Label pcCap = Theme.Caption("This PC");
            pcCap.Location = new Point(ip, 186);
            Label pcText = Theme.Label(card.Gb > 0 ? string.Format("{0}  ·  {1:0.#} GB", card.Name, card.Gb) : "No graphics card found", Theme.Body, Theme.Text);
            pcText.Location = new Point(ip, 202);
            Label cpuText = Theme.Label(Cpu.Current.Text, Theme.Small, Theme.Dim);
            cpuText.Location = new Point(ip, 221);
            Label folderCap = Theme.Caption("Folders");
            folderCap.Location = new Point(ip, 240);
            side.Controls.AddRange(new Control[] { pcCap, pcText, cpuText, folderCap });
            // (Compact rows: a small name over the path, the button beside it.)
            gameBox = PathRow("Game", side, ip, 258, sideW - 2 * ip, PickGame);
            streamlineBox = PathRow("Streamline (DLSS)", side, ip, 300, sideW - 2 * ip, PickStreamline);
            fidelityfxBox = PathRow("FidelityFX (FSR)", side, ip, 342, sideW - 2 * ip, PickFidelityFx);
            cacheBox = PathRow("Cache", side, ip, 384, sideW - 2 * ip, PickCache);
            // The title profile (docs/title-profile-format.md in the source): what the engine knows of the title,
            // kept outside this repository; loaded once from a file the player has, checked against the game.
            profileBox = PathRow("Title profile", side, ip, 426, sideW - 2 * ip, LoadProfile, "Load...");
            status = new Label();
            status.Font = Theme.Small; status.ForeColor = Theme.Accent; status.BackColor = Color.Transparent;
            // (In the top bar, between the name and the buttons.)
            status.Location = new Point(pad + 150, 14); status.Size = new Size(W - pad - 104 - 84 - 156 - 108 - (pad + 150) - 16, 34);
            Button play = Theme.Button("Play", true);
            play.Location = new Point(ip - 4, paneH - ip - 56); play.Size = new Size(sideW - 2 * ip + 8, 60);
            play.Click += delegate { Play(); };
            side.Controls.Add(play);
            // Translated shaders of other builds (each build translates its own once): asked before anything goes,
            // and never this build's, the pipelines or the saves.
            Button clearOld = Theme.Button("Clear old", false);
            clearOld.Size = new Size(100, 38); clearOld.Location = new Point(W - pad - 104 - 84 - 156 - 108, 10);
            clearOld.Click += delegate { ClearOldCaches(); };
            shortcut.Click += delegate { status.Text = MakeShortcut() ? "A shortcut to this launcher is on the desktop." : "The shortcut could not be made."; };

            // (Before the defaults below: whether "resolution" was set tells a new install from an old one.)
            Settings.AtStart(store, card);
            if (!store.Has("resolution") && card.Gb > 0 && card.Gb < 11) store.Set("resolution", "1080");
            if (!invalidStreamline && !store.Has("dlss") && Settings.StreamlineDir(store).Length == 0) FindStreamline();
            if (Settings.FidelityFxDir(store).Length == 0) FindFidelityFx();
            // Ultra Performance was offered by 0.8.2.4 and broke the game's picture in play: the saved choice becomes Performance.
            if (store.Get("dlss", "") == "ultraperformance") { store.Set("dlss", "performance"); store.Save(); }

            // The settings pane.
            GlassPanel main = new GlassPanel();
            main.Location = new Point(mainX, top); main.Size = new Size(mainW, paneH);
            Label setCap = Theme.Caption("Settings");
            setCap.Location = new Point(ip, ip);
            panel = new OptionsPanel(store, card, false, mainW - 2 * ip, 2, true);
            panel.Location = new Point(ip, ip + 24);
            int y = panel.Bottom + 10;
            Label extraLabel = Theme.Caption("Further switches");
            extraLabel.Location = new Point(ip, y);
            extraBox = new TextBox();
            extraBox.Multiline = true; extraBox.ScrollBars = ScrollBars.Vertical;
            extraBox.BackColor = Theme.Panel; extraBox.ForeColor = Theme.Text; extraBox.BorderStyle = BorderStyle.FixedSingle;
            extraBox.Font = Theme.Make(Theme.MonoFamily, 9f, FontStyle.Regular);
            extraBox.Location = new Point(ip, y + 20); extraBox.Size = new Size(mainW - 2 * ip, Math.Max(60, paneH - y - 20 - ip));
            // Lines that only repeat what Onyx now sets by itself for this card and processor are taken out (after an
            // update, switches once written here by hand become the launcher's own).
            int tidied;
            string tidy = Settings.TidyExtra(store, card, out tidied);
            if (tidied > 0) { store.Set("extra", tidy); store.Save(); }
            extraBox.Text = store.Get("extra", "").Replace("\n", "\r\n");
            extraBox.Enter += delegate { panel.Hint.Text = "One NAME=value a line, for example AMBIENT=0.6 (VICTORY_ is put in front). The switches are described in the README and in the code where each is read. They override the lists above. Onyx sets what suits this card and processor by itself; lines here that only repeat it are taken out when the launcher opens." + (tidied > 0 ? " (" + tidied + " taken out this time.)" : ""); };
            extraBox.Leave += delegate { store.Set("extra", extraBox.Text.Replace("\r", "")); store.Save(); };
            main.Controls.AddRange(new Control[] { setCap, panel, extraLabel, extraBox });

            // The cards follow the preset, whichever way it changes.
            Action showPreset = delegate
            {
                string now = store.Get("preset", "custom");
                for (int i = 0; i < 4; i++) { cards[i].Chosen = presetKeys[i] == now; cards[i].Invalidate(); }
                presetCap.Text = Theme.Caption(now == "custom" ? "Preset  ·  custom" : "Preset").Text;
            };
            panel.Changed += delegate { showPreset(); };
            showPreset();

            Controls.AddRange(new Control[] { brand, version, status, clearOld, keys, shortcut, logs, side, main });
            ClientSize = new Size(W, H);
            Resize += delegate { Invalidate(); };
            AcceptButton = play;
            watch.Interval = 40;
            watch.Tick += delegate { Watch(); };
            Shown += delegate
            {
                if (!invalidStreamline) { FirstStart(); return; }
                status.Text = "--streamline needs the unpacked SDK folder or the folder containing sl.interposer.dll.";
                if (playAtOnce) { Console.Error.WriteLine(status.Text); Environment.ExitCode = 1; Close(); }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                store.Set("extra", extraBox.Text.Replace("\r", ""));
                store.Save();
                if (game != null && !quitting) { e.Cancel = true; Hide(); }
            };
            ShowPaths();
            Shown += delegate { CheckProfile(); };
            panel.Fill();
        }

        // Asks victory.exe whether a title profile is there for the chosen game, and shows it.
        // (victory.exe hashes the game's executable, 100 MB and more: asked on a thread of its own, and the row
        // says so meanwhile.)
        void CheckProfile()
        {
            string exe = store.Get("game_exe", "");
            if (exe.Length == 0 || !File.Exists(exe) || !File.Exists(Victory)) { ShowProfile("not-loaded"); return; }
            profileBox.Text = "checking...";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string answer = AskVictory("title-profile status \"" + exe + "\"");
                // The title profile that comes with Onyx (profile\ beside the launcher): installed by itself when none
                // is loaded, once a session, so that no one has to choose it by hand. One the player chose stays.
                string bundled = Path.Combine(here, "profile", "profile.toml");
                if (!answer.StartsWith("loaded ") && !bundledTried && File.Exists(bundled))
                {
                    bundledTried = true;
                    string installed = AskVictory("title-profile install \"" + bundled + "\" \"" + exe + "\"");
                    if (installed.StartsWith("loaded ")) answer = AskVictory("title-profile status \"" + exe + "\"");
                }
                try { BeginInvoke((Action)delegate { ShowProfile(answer); }); }
                catch (InvalidOperationException) { }
            });
        }

        // Whether the profile's state is known yet (set by ShowProfile).
        bool profileKnown;

        // Whether the bundled title profile was tried this session (CheckProfile).
        volatile bool bundledTried;

        void ShowProfile(string answer)
        {
            profileKnown = true;
            Settings.ProfileState = answer;
            string state = Settings.ProfileState;
            if (state.StartsWith("loaded ")) profileBox.Text = "loaded";
            else if (state.StartsWith("other-version ")) profileBox.Text = "for another version of the game: not loaded (" + Settings.NeedsProfile + ": 1440p, DLSS, FSR, 40/60 fps)";
            else if (state.StartsWith("refused ")) profileBox.Text = "not loaded: " + state.Substring(8);
            else profileBox.Text = "not loaded (" + Settings.NeedsProfile + ": 1440p and ultrawide output, DLSS, FSR, 40/60 fps)";
            if (panel != null) panel.Fill();
        }

        // Lets the player choose a profile.toml (its tables beside it); victory.exe checks it against the game
        // and copies it to %LOCALAPPDATA%\foxhound\profiles\<the game's hash>.
        void LoadProfile()
        {
            string exe = store.Get("game_exe", "");
            if (exe.Length == 0 || !File.Exists(exe)) { status.Text = "Choose the game folder first."; return; }
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Title profile (profile.toml, with its table files beside it)";
                d.Filter = "Title profile|profile.toml|TOML files|*.toml";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string answer = AskVictory("title-profile install \"" + d.FileName + "\" \"" + exe + "\"");
                if (answer.StartsWith("loaded ")) status.Text = "Title profile: loaded.";
                else if (answer.StartsWith("other-version ")) status.Text = "Title profile: for another version of the game, not loaded.";
                else status.Text = "Title profile: not loaded (" + answer + ").";
            }
            CheckProfile();
        }

        // One line from victory.exe (title-profile commands), or why there is none.
        string AskVictory(string arguments)
        {
            try
            {
                using (Process p = new Process())
                {
                    p.StartInfo = Info(Victory, arguments, here, new Dictionary<string, string>());
                    // (Its errors read as they come, so that a full pipe of them cannot hold up its output.)
                    p.ErrorDataReceived += delegate { };
                    p.Start();
                    p.BeginErrorReadLine();
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(60000)) return "victory.exe did not answer";
                    foreach (string line in output.Split('\n'))
                        if (line.Trim().Length > 0) return line.Trim();
                    return "victory.exe gave no answer";
                }
            }
            catch (Exception e) { return e.Message; }
        }

        Bitmap backdrop;

        // The ink and its soft lights behind everything (made again when the size changes).
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (backdrop == null || backdrop.Size != ClientSize)
            {
                if (backdrop != null) backdrop.Dispose();
                backdrop = Theme.Backdrop(ClientSize);
            }
            e.Graphics.DrawImageUnscaled(backdrop, 0, 0);
        }

        // A folder: its name small and dim, the path, and a button to change it.
        TextBox PathRow(string label, Control parent, int x, int y, int w, Action pick, string button = "Change")
        {
            Label l = Theme.Label(label, Theme.Small, Theme.Dim);
            l.Location = new Point(x, y);
            TextBox t = new TextBox();
            t.ReadOnly = true; t.BackColor = Theme.Panel; t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = Theme.Small;
            t.Location = new Point(x, y + 16); t.Width = w - 84;
            Button b = Theme.Button(button, false);
            b.Font = Theme.Make(Theme.DisplayFamily, 8.5f, FontStyle.Bold);
            b.Location = new Point(x + w - 78, y + 9); b.Size = new Size(80, 32);
            b.Click += delegate { pick(); };
            parent.Controls.AddRange(new Control[] { l, t, b });
            return t;
        }

        void ShowPaths()
        {
            string exe = store.Get("game_exe", "");
            gameBox.Text = exe.Length > 0 ? Path.GetDirectoryName(exe) : "(not set)";
            string sl = Settings.StreamlineDir(store);
            streamlineBox.Text = sl.Length > 0 ? sl : "(not set: no DLSS)";
            string ffx = Settings.FidelityFxDir(store);
            fidelityfxBox.Text = ffx.Length > 0 ? ffx : "(not set: no FSR)";
            string cache = Settings.CacheDir(store);
            cacheBox.Text = cache.Length > 0 ? cache : "(default: " + Settings.DefaultCacheDir + ")";
        }

        void FirstStart()
        {
            if (!File.Exists(Victory))
            {
                status.Text = "victory.exe is not beside this launcher. Keep the files of the release together.";
                return;
            }
            string exe = store.Get("game_exe", "");
            if (exe.Length == 0 || !File.Exists(exe))
            {
                MessageBox.Show(this, "Welcome.\n\nChoose the folder of the program to run (the folder with its .exe). It is asked once.", "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Information);
                PickGame();
            }
            if (store.Get("shortcut_made", "0") != "1" && File.Exists(store.Get("game_exe", "")))
            {
                if (MakeShortcut()) status.Text = "A shortcut to this launcher was put on the desktop.";
                store.Set("shortcut_made", "1");
                store.Save();
            }
            // Once, at the first start that has a game folder: this PC is looked at and settings are proposed
            // (not when a shortcut starts the game at once, nor with the preset Auto, which follows the PC already).
            // (Not asked any more: the presets take its place.)
            if (false && !playAtOnce && store.Get("recommended_asked", "0") != "1" && File.Exists(store.Get("game_exe", "")))
            {
                store.Set("recommended_asked", "1");
                store.Save();
                if (Recommended.Ask(this, store, card, true)) { panel.Fill(); status.Text = "The recommended settings are set."; }
            }
            if (playAtOnce && File.Exists(store.Get("game_exe", ""))) Play();
        }

        void PickGame()
        {
            while (true)
            {
                string now = store.Get("game_exe", "");
                string chosen = FolderForm.Ask(this, "The folder of the program to run (the folder with its .exe).", now.Length > 0 ? Path.GetDirectoryName(now) : "", false);
                if (chosen == null) return;
                // (The path of the .exe itself is taken too.)
                string exe = File.Exists(chosen) ? Path.GetFullPath(chosen) : Directory.Exists(chosen) ? Settings.FindExecutable(chosen) : null;
                if (exe != null)
                {
                    store.Set("game_exe", exe);
                    store.Save();
                    ShowPaths();
                    CheckProfile();
                    status.Text = "";
                    return;
                }
                if (MessageBox.Show(this, "No executable was found in\n" + chosen + "\n(nor one folder below). Choose another folder?", "Onyx", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return;
            }
        }

        // The folder of sl.interposer.dll: the folder given, or below it (an SDK's bin\x64).
        static string InterposerFolder(string folder, int depth)
        {
            try
            {
                if (File.Exists(Path.Combine(folder, "sl.interposer.dll"))) return folder;
                if (depth == 0) return null;
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    string name = Path.GetFileName(sub).ToLowerInvariant();
                    if (name == "development" || name == "arm64" || name == "x86") continue;   // unsigned or other builds
                    string found = InterposerFolder(sub, depth - 1);
                    if (found != null) return found;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        void FindStreamline()
        {
            foreach (string guess in new string[] { Environment.GetEnvironmentVariable("VICTORY_STREAMLINE_DIR"), Path.Combine(here, "streamline") })
            {
                if (string.IsNullOrEmpty(guess) || !Directory.Exists(guess)) continue;
                string found = InterposerFolder(guess, 3);
                if (found != null) { store.Set("streamline_dir", found); return; }
            }
            // Off because no Streamline folder is known: marked, so that giving the folder later turns DLSS on, while
            // a player's own "off" stays off.
            if (!store.Has("dlss")) { store.Set("dlss", "off"); store.Set("dlss_off_no_folder", "1"); }
        }

        // The folder of the translated shaders and pipelines (several GB): another drive when C: is full.
        static string Gb(long bytes)
        {
            return bytes >= (1L << 30) ? string.Format("{0:0.0} GB", bytes / (double)(1L << 30)) : string.Format("{0:0} MB", bytes / (double)(1L << 20));
        }

        // "Clear old": `victory caches` lists the shader translations of other builds in the cache
        // folder (by the translator's stamp, apps\victory\src\caches.rs); after the player agrees,
        // `victory caches --delete` removes them. This build's translations, the pipelines, the
        // patched images and the data folder (the saves) are never touched.
        void ClearOldCaches()
        {
            if (game != null) { status.Text = "Close the game first."; return; }
            if (!File.Exists(Victory)) { status.Text = "victory.exe is not beside this launcher. Keep the files of the release together."; return; }
            Directory.CreateDirectory(Store.LogDir);
            string log = Path.Combine(Store.LogDir, "caches.log");
            Dictionary<string, string> env = Settings.Environment_(store, card);
            long[] found = new long[2];
            long[] freed = new long[2];
            List<string> kept = new List<string>();
            Action<string> read = delegate(string line)
            {
                string[] parts = line.Split(' ');
                long a, b;
                if (parts.Length == 3 && (parts[0] == "total" || parts[0] == "deleted") && long.TryParse(parts[1], out a) && long.TryParse(parts[2], out b))
                {
                    long[] into = parts[0] == "total" ? found : freed;
                    lock (into) { into[0] = a; into[1] = b; }
                }
                else if (parts.Length >= 2 && parts[0] == "kept") lock (kept) kept.Add(parts[1]);
            };
            Cursor = Cursors.WaitCursor;
            int code;
            try { code = RunTool("caches", env, log, read); }
            finally { Cursor = Cursors.Default; }
            if (code != 0) { status.Text = "The caches could not be looked at (see caches.log under Logs)."; return; }
            if (found[1] == 0) { status.Text = "There are no translated shaders of other builds in the cache folder."; return; }
            string where = Settings.CacheDir(store).Length > 0 ? Settings.CacheDir(store) : Settings.DefaultCacheDir;
            string ask = string.Format(
                "Translated shaders of other builds take {0} in {1} ({2} folder(s)). This build does not use them.\n\n" +
                "Remove them? This build's translated shaders, the pipelines and your saves are kept. An older build started again translates its shaders again (a few minutes, once).",
                Gb(found[0]), Path.Combine(where, "shaders"), found[1]);
            if (MessageBox.Show(this, ask, "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            try { code = RunTool("caches --delete", env, log, read); }
            finally { Cursor = Cursors.Default; }
            if (code != 0) { status.Text = "The old caches could not be removed (see caches.log under Logs)."; return; }
            status.Text = "Freed " + Gb(freed[0]) + "." + (kept.Count > 0 ? " " + kept.Count + " item(s) were in use or read only and are kept (see caches.log)." : "");
        }

        void PickCache()
        {
            {
                string asked = FolderForm.Ask(this, "A folder for Onyx's caches (translated shaders, pipelines: several GB). They are made again there on the next start (once). The old folder (" + Settings.DefaultCacheDir + " unless changed before) can then be deleted by hand. Choose the default folder to go back.", store.Get("cache_dir", ""), true);
                if (asked == null) return;
                string chosen;
                try { chosen = Path.GetFullPath(asked); Directory.CreateDirectory(chosen); }
                catch (Exception) { MessageBox.Show(this, "That folder cannot be used:\n" + asked, "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                bool isDefault = string.Equals(chosen.TrimEnd(Path.DirectorySeparatorChar), Settings.DefaultCacheDir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
                store.Set("cache_dir", isDefault ? "" : chosen);
                store.Save();
                ShowPaths();
            }
        }

        // A FidelityFX folder found without asking: the one given to the layer, or "fidelityfx" beside Foxhound.
        void FindFidelityFx()
        {
            foreach (string guess in new string[] { Environment.GetEnvironmentVariable("VICTORY_FIDELITYFX_DIR"), Path.Combine(here, "fidelityfx") })
            {
                if (string.IsNullOrEmpty(guess) || !Directory.Exists(guess)) continue;
                string found = Settings.FfxFolder(guess, 4);
                if (found != null && Settings.FfxProblem(found) == null) { store.Set("fidelityfx_dir", found); store.Save(); return; }
            }
        }

        void PickFidelityFx()
        {
            string asked = FolderForm.Ask(this, "The folder of AMD's FidelityFX SDK (downloaded from AMD's GPUOpen and unpacked), or the folder holding its amd_fidelityfx_*_dx12.dll files.", store.Get("fidelityfx_dir", ""), false);
            if (asked == null) return;
            string found = Directory.Exists(asked) ? Settings.FfxFolder(asked, 4) : null;
            string why = found == null ? "no " + Settings.FfxDlls[0] + " in that folder or below it" : Settings.FfxProblem(found);
            if (why != null)
            {
                MessageBox.Show(this, "That folder cannot serve FSR: " + why + ".", "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            store.Set("fidelityfx_dir", found);
            store.Save();
            ShowPaths();
            panel.Fill();
        }

        void PickStreamline()
        {
            {
                string asked = FolderForm.Ask(this, "The folder of NVIDIA's Streamline SDK (the one you downloaded from NVIDIA and unpacked; its bin\\x64 holds sl.interposer.dll).", store.Get("streamline_dir", ""), false);
                if (asked == null) return;
                string found = Directory.Exists(asked) ? InterposerFolder(asked, 3) : null;
                if (found == null)
                {
                    MessageBox.Show(this, "No sl.interposer.dll in that folder or below it.", "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                store.Set("streamline_dir", found);
                if (store.Get("dlss", "off") == "off" && store.Get("dlss_off_no_folder", "") == "1") store.Set("dlss", "balanced");
                store.Set("dlss_off_no_folder", "");
                store.Save();
                ShowPaths();
                panel.Fill();
            }
        }

        bool MakeShortcut()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Onyx.lnk");
                IShellLinkW link = (IShellLinkW)new ShellLinkObject();
                link.SetPath(Application.ExecutablePath);
                link.SetWorkingDirectory(here);
                link.SetDescription("Onyx launcher");
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, false);
                return true;
            }
            catch (Exception) { return false; }
        }

        // ---- preparing and starting ----

        void Play()
        {
            if (game != null || loading != null) return;
            store.Set("extra", extraBox.Text.Replace("\r", ""));
            store.Save();
            if (!File.Exists(Victory)) { status.Text = "victory.exe is not beside this launcher."; return; }
            string exe = store.Get("game_exe", "");
            if (exe.Length == 0 || !File.Exists(exe)) { PickGame(); exe = store.Get("game_exe", ""); if (exe.Length == 0 || !File.Exists(exe)) return; }
            // (A start at once, from a shortcut: the profile's state before the switches are made of it.)
            if (!profileKnown) ShowProfile(AskVictory("title-profile status \"" + exe + "\""));
            string memory = MemoryCheck.Warning();
            if (memory != null && MessageBox.Show(this, memory, "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string shared = SharedCard.Warning(store, card);
            if (shared != null && MessageBox.Show(this, shared, "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1) != DialogResult.Yes) return;
            string away = D3d12Check.Away(here);
            if (away != null) { MessageBox.Show(this, away, "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Warning); status.Text = "victory.exe is not beside Onyx.exe."; return; }
            bool fetchD3d12 = D3d12Check.Missing(here);
            if (fetchD3d12 && MessageBox.Show(this, D3d12Check.Question, "Onyx", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                status.Text = "On Windows 10 the game needs Microsoft's Direct3D 12 runtime beside victory.exe.";
                return;
            }
            Dictionary<string, string> env = Settings.Environment_(store, card);
            env["VICTORY_GAME_DIR"] = Path.GetDirectoryName(exe);
            string console = Settings.SeriesS(store) ? "series-s" : "series-x";
            cancelled = false;
            loading = new LoadingForm();
            loading.Skipped += delegate { EndProcess(tool); };
            loading.Cancelled += delegate { cancelled = true; EndProcess(tool); EndProcess(game); };
            loading.Show();
            Hide();
            Thread t = new Thread(delegate() { Prepare(exe, console, env, fetchD3d12); });
            t.IsBackground = true;
            t.Start();
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        void Stage(string stage, string detail, int done, int total)
        {
            Ui(delegate { if (loading != null) loading.Show_(stage, detail, done, total); });
        }

        // An unattended preparation has no launcher window to return to on failure.
        void PrepareFailed(string message, int code)
        {
            Ui(delegate
            {
                if (prepareOnly) { Environment.ExitCode = code; Application.Exit(); }
                else BackToLauncher(message);
            });
        }

        // (Worker thread.) Shaders, pipelines, then the title.
        void Prepare(string exe, string console, Dictionary<string, string> env, bool fetchD3d12)
        {
            try
            {
                Directory.CreateDirectory(Store.LogDir);
                if (fetchD3d12)
                {
                    Stage("Fetching Microsoft's Direct3D 12 runtime", "Windows 10 needs it: about 20 MB from nuget.org, once.", -1, 0);
                    int got = RunTool("get-d3d12", env, Path.Combine(Store.LogDir, "get-d3d12.log"), delegate(string line) { });
                    if (cancelled) { PrepareFailed("Cancelled.", 1); return; }
                    if (got != 0 || D3d12Check.Missing(here)) { PrepareFailed("Microsoft's Direct3D 12 runtime could not be fetched (see get-d3d12.log under Logs).", got == 0 ? 1 : got); return; }
                }
                Dictionary<string, string> toolEnv = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase);
                // The tools cannot ask the card as a run does: NVIDIA and Intel cards run waves of
                // 32 lanes, AMD cards the console's 64.
                if (!card.Amd) toolEnv["VICTORY_HOST_WAVE"] = "32";
                // The shader tools load the same title profile as the run, from this executable.
                toolEnv["VICTORY_TITLE_EXE"] = exe;
                FileInfo layer = new FileInfo(Victory);
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, string> p in toolEnv)
                    if (Array.IndexOf(Settings.NotOfShaders, p.Key.ToUpperInvariant()) < 0) parts.Add(p.Key + "=" + p.Value);
                parts.Sort(StringComparer.Ordinal);
                // The title profile decides translations too (its key is in the shader cache's): loading one
                // or another makes the shaders translate ahead again.
                string profileFile = Settings.ProfileLoaded ? Path.Combine(Settings.ProfileState.Substring(7), "profile.toml") : "";
                string profileStamp = profileFile.Length > 0 && File.Exists(profileFile) ? Settings.ProfileState + " " + File.GetLastWriteTimeUtc(profileFile).Ticks : "no-profile";
                string stamp = layer.Length + " " + layer.LastWriteTimeUtc.Ticks + " " + Path.GetDirectoryName(exe) + " " + profileStamp + " " + string.Join(" ", parts.ToArray());
                string stampFile = Path.Combine(Store.Dir, "prepared.txt");
                string before = File.Exists(stampFile) ? File.ReadAllText(stampFile) : "";
                string prepLog = Path.Combine(Store.LogDir, "prepare.log");
                File.WriteAllText(prepLog, "");
                DateTime began = DateTime.Now;
                if (before != stamp)
                {
                    int total = 0;
                    int.TryParse(store.Get("shader_total", "0"), out total);
                    // The supported build has 25,758 (before a first pass has counted them here).
                    if (total == 0) total = 25758;
                    int last = 0;
                    Stage("Translating the title's shaders", "Once per version of Onyx and set of switches: a few minutes.", -1, 0);
                    int code = RunTool("shaders \"" + Path.GetDirectoryName(exe) + "\"", toolEnv, prepLog, delegate(string line)
                    {
                        Match m = Regex.Match(line, @"^(\d+) shaders in the cache");
                        if (!m.Success) return;
                        last = int.Parse(m.Groups[1].Value);
                        Stage("Translating the title's shaders", string.Format("{0:N0} shaders done, {1:0} s. Once per version of Onyx and set of switches.", last, (DateTime.Now - began).TotalSeconds), last, total);
                    });
                    if (cancelled) { PrepareFailed("Cancelled.", 1); return; }
                    if (code != 0) { PrepareFailed("The shaders could not be translated (see prepare.log under Logs). Is the game folder right?", code); return; }
                    File.WriteAllText(stampFile, stamp);
                    if (last > 0) { int t = last; Ui(delegate { store.Set("shader_total", t.ToString()); store.Save(); }); }
                }
                began = DateTime.Now;
                Stage("Compiling pipelines", "Those earlier runs asked for. Seconds; much longer after an update of Onyx or of the graphics driver.", -1, 0);
                int known = -1;
                Ui(delegate { if (loading != null) loading.CanSkip(true); });
                int warmCode = RunTool("warm", toolEnv, prepLog, delegate(string line)
                {
                    Match k = Regex.Match(line, @"^(\d+) pipelines known");
                    if (k.Success) known = int.Parse(k.Groups[1].Value);
                    Match m = Regex.Match(line, @"^(\d+) of (\d+), ");
                    if (!m.Success) return;
                    int done = int.Parse(m.Groups[1].Value), all = int.Parse(m.Groups[2].Value);
                    double spent = (DateTime.Now - began).TotalSeconds;
                    double left = done > 0 ? spent * (all - done) / done : 0;
                    string rest = left >= 90 ? string.Format("about {0:0} minutes left", left / 60) : string.Format("about {0:0} s left", left);
                    string slow = left >= 600 ? " The graphics driver is compiling them anew (after an update, or the first time from this folder). Skip starts the game now; they are then compiled as scenes need them, with a slow picture at first." : "";
                    Stage("Compiling pipelines", string.Format("{0:N0} of {1:N0}, {2}.", done, all, rest) + slow, done, all);
                });
                Ui(delegate { if (loading != null) loading.CanSkip(false); });
                if (cancelled) { PrepareFailed("Cancelled.", 1); return; }
                if (prepareOnly)
                {
                    if (warmCode != 0) { PrepareFailed("Pipeline preparation did not finish (see prepare.log under Logs).", warmCode); return; }
                    Ui(delegate { if (loading != null) { loading.Close(); loading = null; } Application.Exit(); });
                    return;
                }
                Stage("Starting the program", known == 0
                    ? "First run on this PC: every scene compiles its pipelines the first time it is shown. The first scene keeps the loading picture while they are made (up to two minutes); later ones can be slow and miss objects for about a minute. This is remembered; the next start compiles them here, ahead. F1 while playing: settings."
                    : "The window appears in about half a minute. F1 while playing: settings, restart, quit.", -1, 0);
                Ui(delegate { Start(exe, console, env); });
            }
            catch (Exception e)
            {
                string text = e.Message;
                PrepareFailed("Could not prepare: " + text, 1);
            }
        }

        static ProcessStartInfo Info(string exe, string arguments, string folder, Dictionary<string, string> env)
        {
            ProcessStartInfo i = new ProcessStartInfo(exe, arguments);
            i.UseShellExecute = false; i.CreateNoWindow = true;
            i.RedirectStandardOutput = true; i.RedirectStandardError = true;
            i.StandardOutputEncoding = Encoding.UTF8; i.StandardErrorEncoding = Encoding.UTF8;
            i.WorkingDirectory = folder;
            // Switches left over in this session do not reach the run.
            List<string> old = new List<string>();
            foreach (System.Collections.DictionaryEntry e in i.EnvironmentVariables)
                if (e.Key.ToString().StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)) old.Add(e.Key.ToString());
            foreach (string k in old) i.EnvironmentVariables.Remove(k);
            foreach (KeyValuePair<string, string> p in env) i.EnvironmentVariables[p.Key] = p.Value;
            return i;
        }

        int RunTool(string arguments, Dictionary<string, string> env, string logFile, Action<string> line)
        {
            object gate = new object();
            using (StreamWriter w = new StreamWriter(logFile, true, new UTF8Encoding(false)))
            using (Process p = new Process())
            {
                w.AutoFlush = true;
                p.StartInfo = Info(Victory, arguments, here, env);
                DataReceivedEventHandler on = delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (gate) { w.WriteLine(e.Data); }
                    line(e.Data);
                };
                p.OutputDataReceived += on;
                p.ErrorDataReceived += on;
                lock (gate) { w.WriteLine("> victory.exe " + arguments); }
                p.Start();
                tool = p;
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.WaitForExit();
                tool = null;
                int code = p.ExitCode;
                if (code != 0) w.WriteLine("victory.exe exited with code " + code);
                return code;
            }
        }

        // Ends a tool or the game. The processes `victory warm` starts end by themselves at their
        // next line once the one that started them is gone.
        static void EndProcess(Process p)
        {
            if (p == null) return;
            try
            {
                if (p.HasExited) return;
                p.Kill();
                p.WaitForExit(5000);
            }
            catch (Exception) { }
        }

        void Start(string exe, string console, Dictionary<string, string> env)
        {
            if (cancelled) { BackToLauncher("Cancelled."); return; }
            try
            {
                // The last 8 logs are kept.
                string[] old = Directory.GetFiles(Store.LogDir, "onyx-*.log");
                Array.Sort(old, StringComparer.Ordinal);
                for (int n = 0; n < old.Length - 7; n++) { try { File.Delete(old[n]); } catch (IOException) { } }
                // A capture trigger left by an earlier run (the layer watches the file and does not remove it) would
                // capture this run's first frame, and a run takes one capture: F2 then did nothing (2026-11-29).
                try { File.Delete(Path.Combine(Settings.CaptureDir, "go")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                logPath = Path.Combine(Store.LogDir, "onyx-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                log = new StreamWriter(logPath, false, new UTF8Encoding(false));
                log.AutoFlush = true;
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, string> p in env) if (p.Key != "VICTORY_GAME_DIR") parts.Add(p.Key + "=" + p.Value);
                parts.Sort(StringComparer.Ordinal);
                log.WriteLine("# launcher " + Application.ProductVersion + "; card: " + card.Name + string.Format(" {0:0.#} GB", card.Gb) + "; console=" + console + "; display=" + store.Get("display", "fullscreen") + "; switches: " + string.Join(" ", parts.ToArray()));
                Process p2 = new Process();
                p2.StartInfo = Info(Victory, "run \"" + exe + "\" --console " + console + " --execute", here, env);
                StreamWriter w = log;
                DataReceivedEventHandler on = delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    if (e.Data.StartsWith("victory-key ", StringComparison.Ordinal))
                    {
                        string key = e.Data.Substring(12).Trim();
                        Ui(delegate { GameKey(key); });
                    }
                    lock (w) { try { w.WriteLine(e.Data); } catch (ObjectDisposedException) { } }
                };
                p2.OutputDataReceived += on;
                p2.ErrorDataReceived += on;
                p2.Start();
                p2.BeginOutputReadLine(); p2.BeginErrorReadLine();
                game = p2;
                SetPriority();
                window = IntPtr.Zero;
                watch.Start();
            }
            catch (Exception e)
            {
                BackToLauncher("The program could not be started: " + e.Message);
            }
        }

        void BackToLauncher(string text)
        {
            watch.Stop();
            if (loading != null) { loading.Close(); loading = null; }
            if (menu != null) { menu.Close(); menu = null; }
            if (game != null) { try { game.Dispose(); } catch (Exception) { } game = null; }
            if (log != null) { lock (log) { log.Dispose(); } log = null; }
            window = IntPtr.Zero;
            status.Text = text;
            panel.Fill();
            Show();
            Activate();
        }

        // The last "Error: ..." line the game wrote, with a space in front; "" if none.
        string LastError()
        {
            try
            {
                // The game's output is read to its end first.
                if (game != null) game.WaitForExit();
                string found = "";
                using (FileStream f = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader r = new StreamReader(f))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                        if (line.StartsWith("Error: ", StringComparison.Ordinal)) found = line.Substring(7);
                }
                return found.Length > 0 ? "\n\n" + found + "\n\n" : "";
            }
            catch (Exception) { return ""; }
        }

        // ---- while the title runs (every 40 ms) ----

        void Watch()
        {
            if (game == null) return;
            if (game.HasExited)
            {
                int code = 0;
                try { code = game.ExitCode; } catch (InvalidOperationException) { }
                if (quitting) { Application.Exit(); return; }
                BackToLauncher(window == IntPtr.Zero
                    ? "The program ended before its window appeared (code " + code + ")." + LastError() + " The rest is at the end of the newest log (Logs)."
                    : "The program ended (code " + code + "). Log: " + Path.GetFileName(logPath));
                return;
            }
            if (window == IntPtr.Zero)
            {
                game.Refresh();
                IntPtr h = game.MainWindowHandle;
                if (h == IntPtr.Zero) return;
                window = h;
                if (loading != null) { loading.Close(); loading = null; }
            }
        }

        // A key the game's window was given (its line "victory-key F1" on standard output).
        void GameKey(string key)
        {
            if (game == null) return;
            if (key == "F1")
            {
                if (menu != null && menu.Visible) CloseMenu();
                else OpenMenu();
            }
            // F2 (diagnostics build): the frame being drawn is saved.
            else if (key == "F2" && Settings.Diag(store))
            {
                try
                {
                    Directory.CreateDirectory(Settings.CaptureDir);
                    File.WriteAllText(Path.Combine(Settings.CaptureDir, "go"), "go");
                    File.AppendAllText(Path.Combine(Settings.CaptureDir, "notes.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " F2, log " + Path.GetFileName(logPath) + "\r\n");
                }
                catch (IOException) { }
            }
        }

        void SetPriority()
        {
            if (game == null) return;
            try
            {
                string p = store.Get("priority", "normal");
                game.PriorityClass = p == "high" ? ProcessPriorityClass.High : p == "above" ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal;
            }
            catch (Exception) { }
        }

        void OpenMenu()
        {
            if (menu == null)
            {
                menu = new MenuForm(store, card);
                menu.Back += CloseMenu;
                menu.Changed += delegate(Opt o)
                {
                    if (o.Key == "priority") SetPriority();
                };
                menu.Restart += delegate { RestartGame(); };
                menu.Quit += delegate { quitting = true; EndGame(); };
            }
            menu.Refill();
            PlaceMenu();
            menu.Show();
            menu.Activate();
        }

        void PlaceMenu()
        {
            Rectangle m = window != IntPtr.Zero ? Screen.FromHandle(window).Bounds : Screen.PrimaryScreen.Bounds;
            menu.Location = new Point(m.Left + (m.Width - menu.Width) / 2, m.Top + (m.Height - menu.Height) / 2);
        }

        void CloseMenu()
        {
            if (menu != null) menu.Hide();
            if (window != IntPtr.Zero) Native.SetForegroundWindow(window);
        }

        // Asks the window to close, then ends the process (the title has no way out of its own).
        void EndGame()
        {
            if (menu != null) menu.Hide();
            Process p = game;
            if (p == null) return;
            try
            {
                if (!p.HasExited) { p.CloseMainWindow(); if (!p.WaitForExit(2500)) EndProcess(p); p.WaitForExit(5000); }
            }
            catch (Exception) { }
        }

        void RestartGame()
        {
            EndGame();
            BackToLauncher("");
            Play();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (Mutex one = new Mutex(true, "OnyxLauncher-3b9a", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Onyx is running already (press F1 in the game for its settings).", "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                // FSR upscaling did not start in the last game (the game leaves this note): the
                // advice once, then the note goes.
                string fsrNote = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "fsr-could-not-start.txt");
                if (File.Exists(fsrNote))
                {
                    try { File.Delete(fsrNote); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    MessageBox.Show("FSR could not start on this driver in the last game; the picture was stretched from the lower internal size instead, so it looked softer.\n\nTurn FSR off here, or update the graphics driver.", "Onyx", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                Application.Run(new MainForm(args));
            }
        }
    }
}

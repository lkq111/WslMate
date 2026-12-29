using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace WslTray
{
    internal static class Native
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool DestroyIcon(IntPtr handle);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);

        /// <summary>
        /// 返回文件在磁盘上真正占用的字节数。对稀疏文件（开了 sparseVhd 的 ext4.vhdx 就是）
        /// 这个值明显小于 FileInfo.Length 的逻辑长度。失败返回 -1。
        /// </summary>
        public static long GetAllocatedSize(string path)
        {
            try
            {
                uint high;
                uint low = GetCompressedFileSizeW(path, out high);
                if (low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return -1;
                return ((long)high << 32) | low;
            }
            catch { return -1; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        public static double GetTotalPhysicalMemoryGb()
        {
            try
            {
                var mem = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(mem))
                    return mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            }
            catch { }
            return -1;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        public static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized);
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        public static void SetCueBanner(IntPtr hwnd, string text)
        {
            try { SendMessage(hwnd, 0x1501, (IntPtr)1, text); } catch { }
        }

        public static void ApplyWin11Chrome(IntPtr hwnd, bool dark)
        {
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            }
            catch { }
            try
            {
                int useDark = dark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)); // DWMWA_USE_IMMUTABLE_DARK_MODE
            }
            catch { }
        }
    }

    internal static class Theme
    {
        private static bool _cachedLight;
        private static bool _initialized;

        static Theme()
        {
            RefreshCache();
            SystemEvents.UserPreferenceChanged += (s, e) => RefreshCache();
        }

        public static void RefreshCache()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        var val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                        {
                            _cachedLight = ((int)val) != 0;
                            _initialized = true;
                            return;
                        }
                    }
                }
            }
            catch { }
            _cachedLight = false;
            _initialized = true;
        }

        public static bool IsLight()
        {
            if (!_initialized) RefreshCache();
            return _cachedLight;
        }

        public static bool IsDark { get { return !IsLight(); } }

        // Refined Win11 Fluent palette
        public static Color WindowBg { get { return IsLight() ? Color.FromArgb(245, 246, 248) : Color.FromArgb(24, 24, 27); } }
        public static Color Surface { get { return IsLight() ? Color.FromArgb(255, 255, 255) : Color.FromArgb(34, 34, 39); } }
        public static Color SurfaceAlt { get { return IsLight() ? Color.FromArgb(248, 249, 251) : Color.FromArgb(40, 40, 46); } }
        public static Color SurfaceHover { get { return IsLight() ? Color.FromArgb(236, 239, 245) : Color.FromArgb(52, 52, 60); } }
        public static Color RowSelected { get { return IsLight() ? Color.FromArgb(224, 235, 255) : Color.FromArgb(37, 56, 88); } }
        public static Color Border { get { return IsLight() ? Color.FromArgb(226, 229, 235) : Color.FromArgb(55, 55, 64); } }
        public static Color Hairline { get { return IsLight() ? Color.FromArgb(236, 238, 242) : Color.FromArgb(46, 46, 54); } }

        public static Color TextPrimary { get { return IsLight() ? Color.FromArgb(24, 24, 27) : Color.FromArgb(244, 244, 245); } }
        public static Color TextSecondary { get { return IsLight() ? Color.FromArgb(82, 82, 91) : Color.FromArgb(182, 182, 192); } }
        public static Color TextMuted { get { return IsLight() ? Color.FromArgb(128, 128, 138) : Color.FromArgb(132, 132, 144); } }

        public static Color Accent { get { return Color.FromArgb(59, 130, 246); } }
        public static Color AccentHover { get { return Color.FromArgb(37, 99, 235); } }
        public static Color Green { get { return Color.FromArgb(34, 197, 94); } }
        public static Color GreenSoft { get { return IsLight() ? Color.FromArgb(220, 252, 231) : Color.FromArgb(22, 56, 38); } }
        public static Color Amber { get { return Color.FromArgb(245, 158, 11); } }
        public static Color AmberSoft { get { return IsLight() ? Color.FromArgb(254, 243, 199) : Color.FromArgb(64, 46, 18); } }
        public static Color Red { get { return Color.FromArgb(239, 68, 68); } }
        public static Color RedHover { get { return Color.FromArgb(220, 38, 38); } }
        public static Color RedSoft { get { return IsLight() ? Color.FromArgb(254, 226, 226) : Color.FromArgb(68, 26, 30); } }
        public static Color Gray { get { return Color.FromArgb(113, 113, 122); } }
        public static Color GraySoft { get { return IsLight() ? Color.FromArgb(238, 240, 244) : Color.FromArgb(46, 46, 54); } }

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();

        public static Font FontUi(float size, FontStyle style = FontStyle.Regular)
        {
            string key = size.ToString("F1", CultureInfo.InvariantCulture) + "|" + (int)style;
            Font f;
            if (!FontCache.TryGetValue(key, out f))
            {
                f = new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
                FontCache[key] = f;
            }
            return f;
        }
    }

    internal class ScriptResult
    {
        public int ExitCode = -1;
        public string StdOut = "";
        public string StdErr = "";
        public bool TimedOut;
        public bool Ok { get { return !TimedOut && ExitCode == 0; } }

        public string SummaryError()
        {
            if (TimedOut) return "执行超时";
            string err = (StdErr ?? "").Trim();
            if (!string.IsNullOrEmpty(err)) return err.Length > 240 ? err.Substring(0, 240) + "..." : err;
            return "退出码 " + ExitCode;
        }
    }

    internal class WslSnapshot
    {
        public bool Running;
        public long MemBytes;
        public double LimitGb;
        public double DiskGb;
    }

    internal class WslProcessInfo
    {
        public int Pid;
        public double Cpu;
        public long RssKb;
        public string Comm;
        public string Args;
        public bool IsAiTool;
        public bool IsProtected;
    }

    internal class WslDiskItem
    {
        public string Label;
        public string Path;
        public long SizeKb;
        public bool SafeToClean;
        public string Category; // safe | keep | info
        public string CleanHint;
    }

    internal class DiskScanResult
    {
        public long UsedBytes;
        public long TotalBytes;
        public double VhdxGb;
        public string Error = "";
        public List<WslDiskItem> Items = new List<WslDiskItem>();
    }

    internal class TopLargeScanResult
    {
        public string Error = "";
        public string Warning = "";
        public List<WslDiskItem> Items = new List<WslDiskItem>();
    }

    internal static class WslService
    {
        public const string AppName = "WslMate";
        private const string LegacyAppName = "WslTray";
        private const string RunRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string LxssRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Lxss";
        private const string HistoryFileName = "recent_wsl_paths.txt";

        public static readonly string Distro;
        public static readonly string BaseDir;
        public static readonly string VhdxPath;
        public static readonly string VsCodePath;

        private static string _cachedHomePath;

        public static string DefaultPath
        {
            get
            {
                if (!string.IsNullOrEmpty(_cachedHomePath)) return _cachedHomePath;
                if (GetVmmemBytes() >= 0)
                {
                    string h = RunScript("printf '%s' \"$HOME\"", false, 3000).Trim();
                    if (!string.IsNullOrEmpty(h) && h.StartsWith("/"))
                    {
                        _cachedHomePath = h;
                        return h;
                    }
                }
                // Try inferring /home/<user> from VS Code history without booting WSL
                foreach (var p in LoadRecentPaths())
                {
                    var m = Regex.Match(p, @"^(/home/[^/]+)(?:/|$)");
                    if (m.Success)
                    {
                        _cachedHomePath = m.Groups[1].Value;
                        return _cachedHomePath;
                    }
                }
                return "";
            }
        }

        public static string HomeUnc
        {
            get
            {
                string dp = DefaultPath;
                string sub = string.IsNullOrEmpty(dp) ? "" : dp.Replace('/', '\\');
                return @"\\wsl.localhost\" + Distro + sub;
            }
        }

        static WslService()
        {
            string distro, baseDir;
            DetectDefaultDistro(out distro, out baseDir);
            Distro = distro;
            BaseDir = baseDir;
            VhdxPath = string.IsNullOrEmpty(baseDir) ? "" : Path.Combine(baseDir, "ext4.vhdx");
            VsCodePath = DetectVsCodeExe();
        }

        private static void DetectDefaultDistro(out string distro, out string baseDir)
        {
            distro = "";
            baseDir = "";
            try
            {
                using (var lxss = Registry.CurrentUser.OpenSubKey(LxssRegPath, false))
                {
                    if (lxss != null)
                    {
                        string defId = lxss.GetValue("DefaultDistribution") as string;
                        string chosenId = null;

                        if (!string.IsNullOrEmpty(defId))
                        {
                            using (var sub = lxss.OpenSubKey(defId, false))
                            {
                                if (sub != null) chosenId = defId;
                            }
                        }

                        if (chosenId == null)
                        {
                            foreach (var id in lxss.GetSubKeyNames())
                            {
                                using (var sub = lxss.OpenSubKey(id, false))
                                {
                                    if (sub == null) continue;
                                    var verObj = sub.GetValue("Version");
                                    if (verObj is int && (int)verObj == 2)
                                    {
                                        chosenId = id;
                                        break;
                                    }
                                    if (chosenId == null) chosenId = id;
                                }
                            }
                        }

                        if (chosenId != null)
                        {
                            using (var sub = lxss.OpenSubKey(chosenId, false))
                            {
                                if (sub != null)
                                {
                                    distro = (sub.GetValue("DistributionName") as string) ?? "";
                                    string bp = (sub.GetValue("BasePath") as string) ?? "";
                                    if (bp.StartsWith(@"\\?\")) bp = bp.Substring(4);
                                    baseDir = bp;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(distro)) distro = "Ubuntu";
        }

        private static string DetectVsCodeExe()
        {
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var rawDir in pathEnv.Split(';'))
                {
                    string dir = rawDir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(dir)) continue;
                    string direct = Path.Combine(dir, "Code.exe");
                    if (File.Exists(direct)) return direct;
                    if (File.Exists(Path.Combine(dir, "code.cmd")))
                    {
                        var parent = Directory.GetParent(dir);
                        if (parent != null)
                        {
                            string candidate = Path.Combine(parent.FullName, "Code.exe");
                            if (File.Exists(candidate)) return candidate;
                        }
                    }
                }

                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string[] fallbacks =
                {
                    Path.Combine(localApp, @"Programs\Microsoft VS Code\Code.exe"),
                    Path.Combine(progFiles, @"Microsoft VS Code\Code.exe")
                };
                foreach (var f in fallbacks)
                {
                    if (File.Exists(f)) return f;
                }
            }
            catch { }
            return "";
        }

        // /tmp 下只按白名单清理。整目录 rm -rf 会误删放在 /tmp 里的项目目录。
        public const string TmpJunkPath = "/tmp#junk";

        private const string TmpJunkPatterns =
            "node-compile-cache|npm-*|pip-*|pip-build-*|uv-*|pytest-of-*|fontconfig|" +
            "yarn-*|pnpm-*|bun-*|cargo-*|rustup-*|go-build*|jna-*|hsperfdata_*|" +
            "tmp.??????????|*.tmp|*.log";

        private static readonly HashSet<string> ProtectedComms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "systemd", "init", "systemd-journal", "systemd-logind", "systemd-udevd", "dbus-daemon"
        };

        private static readonly string[] AiKeywords = { "opencode", "codex", "claude", "gemini", "ollama", "aider" };

        private static string HistoryPath
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string root = string.IsNullOrEmpty(local) ? AppDomain.CurrentDomain.BaseDirectory : Path.Combine(local, AppName);
                return Path.Combine(root, HistoryFileName);
            }
        }

        private static string LegacyHistoryPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, HistoryFileName); }
        }

        public static double ReadMemoryLimitGb()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");
                if (File.Exists(path))
                {
                    string text = File.ReadAllText(path);
                    var m = Regex.Match(text, @"^\s*memory\s*=\s*(\d+(?:\.\d+)?)\s*(GB|MB|G|M)?",
                        RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    if (m.Success)
                    {
                        double val = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        string unit = m.Groups[2].Value.ToUpperInvariant();
                        return unit.StartsWith("M") ? val / 1024.0 : val;
                    }
                }
            }
            catch { }
            // Per Microsoft docs, WSL2 defaults to 50% of host physical RAM when unconfigured.
            double hostGb = Native.GetTotalPhysicalMemoryGb();
            if (hostGb > 0) return Math.Max(1.0, Math.Round(hostGb * 0.5, 1));
            return 8.0;
        }

        private static double _cachedDiskGb = -1;
        private static DateTime _cachedDiskAtUtc = DateTime.MinValue;

        public static double ReadDiskSizeGb(bool force = false)
        {
            if (string.IsNullOrEmpty(VhdxPath)) return -1;
            if (!force && _cachedDiskGb >= 0 && (DateTime.UtcNow - _cachedDiskAtUtc).TotalSeconds < 30)
                return _cachedDiskGb;
            try
            {
                // ext4.vhdx 开启 sparseVhd 后是稀疏文件，FileInfo.Length 拿到的是逻辑长度，
                // 内部清理完也不会变小，会让人误以为清理没生效。这里优先取磁盘上的实际占用。
                long allocated = Native.GetAllocatedSize(VhdxPath);
                double val = allocated >= 0 ? allocated / (1024.0 * 1024.0 * 1024.0) : -1;
                if (val < 0)
                {
                    var fi = new FileInfo(VhdxPath);
                    if (fi.Exists) val = fi.Length / (1024.0 * 1024.0 * 1024.0);
                }
                _cachedDiskGb = val;
                _cachedDiskAtUtc = DateTime.UtcNow;
                return val;
            }
            catch { }
            return -1;
        }

        public static long GetVmmemBytes()
        {
            long total = 0;
            bool found = false;
            foreach (var name in new[] { "vmmemWSL", "vmmem" })
            {
                var procs = Process.GetProcessesByName(name);
                foreach (var p in procs)
                {
                    try { total += p.WorkingSet64; found = true; }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            return found ? total : -1;
        }

        public static WslSnapshot GetSnapshot(double memLimitGb, bool forceDisk = false)
        {
            long mem = GetVmmemBytes();
            return new WslSnapshot
            {
                Running = mem >= 0,
                MemBytes = mem,
                LimitGb = memLimitGb,
                DiskGb = ReadDiskSizeGb(forceDisk)
            };
        }

        public static string FormatShortName(string linuxPath)
        {
            if (string.IsNullOrEmpty(linuxPath)) return linuxPath;
            string clean = linuxPath.TrimEnd('/');
            if (string.IsNullOrEmpty(clean)) return "/";
            if (Regex.IsMatch(clean, @"^/home/[^/]+$"))
                return clean.Substring(clean.LastIndexOf('/') + 1) + " (主目录)";
            string name = clean.Substring(clean.LastIndexOf('/') + 1);
            var mDrive = Regex.Match(clean, @"^/mnt/([a-zA-Z])/");
            if (mDrive.Success)
                return name + " (" + mDrive.Groups[1].Value.ToUpperInvariant() + "盘)";
            return name;
        }

        public static string FormatKb(long kb)
        {
            if (kb >= 1024 * 1024) return string.Format("{0:F2} GB", kb / (1024.0 * 1024.0));
            if (kb >= 1024) return string.Format("{0:F1} MB", kb / 1024.0);
            return string.Format("{0} KB", kb);
        }

        private static List<string> _cachedRecentPaths;
        private static DateTime _cachedHistoryMtime = DateTime.MinValue;
        private static DateTime _cachedLegacyHistoryMtime = DateTime.MinValue;
        private static DateTime _cachedStorageMtime = DateTime.MinValue;

        public static List<string> LoadRecentPaths()
        {
            string storagePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Code\User\globalStorage\storage.json");

            DateTime histMtime = DateTime.MinValue;
            DateTime legacyMtime = DateTime.MinValue;
            DateTime storMtime = DateTime.MinValue;
            try { if (File.Exists(HistoryPath)) histMtime = File.GetLastWriteTimeUtc(HistoryPath); } catch { }
            try { if (File.Exists(LegacyHistoryPath)) legacyMtime = File.GetLastWriteTimeUtc(LegacyHistoryPath); } catch { }
            try { if (File.Exists(storagePath)) storMtime = File.GetLastWriteTimeUtc(storagePath); } catch { }

            if (_cachedRecentPaths != null && histMtime == _cachedHistoryMtime &&
                legacyMtime == _cachedLegacyHistoryMtime && storMtime == _cachedStorageMtime)
                return _cachedRecentPaths;

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string historyFile in new[] { HistoryPath, LegacyHistoryPath })
            {
                try
                {
                    if (!File.Exists(historyFile)) continue;
                    foreach (var line in File.ReadAllLines(historyFile))
                    {
                        var p = line.Trim();
                        if (!string.IsNullOrEmpty(p) && seen.Add(p)) result.Add(p);
                    }
                }
                catch { }
            }

            try
            {
                if (File.Exists(storagePath))
                {
                    string raw = File.ReadAllText(storagePath);
                    var matches = Regex.Matches(raw, @"vscode-remote://wsl(?:%2B|\+)[^""'\s]+", RegexOptions.IgnoreCase);
                    foreach (Match m in matches)
                    {
                        string decoded = Uri.UnescapeDataString(m.Value);
                        int schemeEnd = decoded.IndexOf("://", StringComparison.Ordinal);
                        if (schemeEnd < 0) continue;
                        string rest = decoded.Substring(schemeEnd + 3);
                        int slashIdx = rest.IndexOf('/');
                        if (slashIdx < 0) continue;
                        string authority = rest.Substring(0, slashIdx);
                        if (!authority.StartsWith("wsl+", StringComparison.OrdinalIgnoreCase)) continue;
                        string sourceDistro = Uri.UnescapeDataString(authority.Substring(4));
                        if (!string.Equals(sourceDistro, Distro, StringComparison.OrdinalIgnoreCase)) continue;
                        string linuxPath = rest.Substring(slashIdx).TrimEnd('\\', '"', ',');
                        if (!string.IsNullOrEmpty(linuxPath) && seen.Add(linuxPath)) result.Add(linuxPath);
                    }
                }
            }
            catch { }

            if (result.Count > 15) result.RemoveRange(15, result.Count - 15);
            _cachedRecentPaths = result;
            _cachedHistoryMtime = histMtime;
            _cachedLegacyHistoryMtime = legacyMtime;
            _cachedStorageMtime = storMtime;
            return result;
        }

        public static void SaveRecentPath(string linuxPath)
        {
            try
            {
                var list = new List<string> { linuxPath };
                if (File.Exists(HistoryPath))
                {
                    foreach (var line in File.ReadAllLines(HistoryPath))
                    {
                        var p = line.Trim();
                        if (!string.IsNullOrEmpty(p) && !string.Equals(p, linuxPath, StringComparison.OrdinalIgnoreCase))
                            list.Add(p);
                    }
                }
                if (list.Count > 12) list.RemoveRange(12, list.Count - 12);
                string dir = Path.GetDirectoryName(HistoryPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllLines(HistoryPath, list.ToArray());
                _cachedRecentPaths = null;
            }
            catch { }
        }

        public static void OpenInVsCode(string linuxPath)
        {
            string args;
            if (string.IsNullOrEmpty(linuxPath))
            {
                args = "--remote " + QuoteArg("wsl+" + Distro);
            }
            else
            {
                linuxPath = linuxPath.Replace("\r", "").Replace("\n", "").Replace("\"", "");
                if (!linuxPath.StartsWith("/")) linuxPath = "/" + linuxPath;
                SaveRecentPath(linuxPath);
                string uri = string.Format("vscode-remote://wsl+{0}{1}", Uri.EscapeDataString(Distro), linuxPath);
                args = "--folder-uri \"" + uri + "\"";
            }

            if (!string.IsNullOrEmpty(VsCodePath) && File.Exists(VsCodePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = VsCodePath,
                    Arguments = args,
                    UseShellExecute = false
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "code",
                    Arguments = args,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
        }

        public static string ConvertWindowsPathToWsl(string winPath)
        {
            string p = winPath.Trim();
            var mUnc = Regex.Match(p, @"^\\\\(?:wsl\.localhost|wsl\$)\\([^\\]+)(.*)$", RegexOptions.IgnoreCase);
            if (mUnc.Success)
            {
                string sourceDistro = Uri.UnescapeDataString(mUnc.Groups[1].Value);
                if (!string.Equals(sourceDistro, Distro, StringComparison.OrdinalIgnoreCase)) return null;
                string sub = mUnc.Groups[2].Value.Replace('\\', '/');
                return string.IsNullOrEmpty(sub) ? "/" : sub;
            }
            var mDrive = Regex.Match(p, @"^([a-zA-Z]):\\(.*)$");
            if (mDrive.Success)
            {
                string drive = mDrive.Groups[1].Value.ToLowerInvariant();
                string sub = mDrive.Groups[2].Value.Replace('\\', '/');
                return string.IsNullOrEmpty(sub) ? "/mnt/" + drive : "/mnt/" + drive + "/" + sub;
            }
            return null;
        }

        private static string QuoteArg(string value)
        {
            if (value == null) value = "";
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static bool IsDefaultDistroUnchanged(out string error)
        {
            string currentDistro, currentBaseDir;
            DetectDefaultDistro(out currentDistro, out currentBaseDir);
            if (string.Equals(currentDistro, Distro, StringComparison.OrdinalIgnoreCase))
            {
                error = "";
                return true;
            }
            error = "WSL 默认发行版已从「" + Distro + "」更改为「" + currentDistro + "」。请重新启动 WslMate 后再操作。";
            return false;
        }

        public static ScriptResult RunScriptResult(string bashScript, bool asRoot, int timeoutMs)
        {
            var res = new ScriptResult();
            string distroError;
            if (!IsDefaultDistroUnchanged(out distroError))
            {
                res.ExitCode = 1;
                res.StdErr = distroError;
                return res;
            }
            try
            {
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(bashScript.Replace("\r\n", "\n")));
                string userArg = asRoot ? "-u root " : "";
                var psi = new ProcessStartInfo
                {
                    FileName = "wsl.exe",
                    Arguments = string.Format("{0}-- bash -c \"echo {1} | base64 -d | bash\"", userArg, b64),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    // 同时异步读取 stdout 与 stderr，防止任一缓冲区写满导致死锁
                    var stdoutTask = p.StandardOutput.ReadToEndAsync();
                    var stderrTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        res.TimedOut = true;
                        try { p.Kill(); } catch { }
                        return res;
                    }
                    // 确保异步读取全部排空
                    System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { stdoutTask, stderrTask }, 2000);
                    res.ExitCode = p.ExitCode;
                    res.StdOut = stdoutTask.IsCompleted && !stdoutTask.IsFaulted ? stdoutTask.Result : "";
                    res.StdErr = stderrTask.IsCompleted && !stderrTask.IsFaulted ? stderrTask.Result : "";
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.StdErr = ex.Message;
                return res;
            }
        }

        public static string RunScript(string bashScript, bool asRoot, int timeoutMs)
        {
            return RunScriptResult(bashScript, asRoot, timeoutMs).StdOut;
        }

        public static ScriptResult RunHiddenResult(string fileName, string args, int timeoutMs)
        {
            var res = new ScriptResult();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = args,
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        res.StdErr = "无法启动进程";
                        return res;
                    }
                    if (!p.WaitForExit(timeoutMs))
                    {
                        res.TimedOut = true;
                        try { p.Kill(); } catch { }
                        return res;
                    }
                    res.ExitCode = p.ExitCode;
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.StdErr = ex.Message;
                return res;
            }
        }

        private static bool IsAiProcess(string comm, string args)
        {
            string combined = (comm + " " + args).ToLowerInvariant();
            foreach (var k in AiKeywords)
            {
                if (combined.Contains(k)) return true;
            }
            return false;
        }

        public static ScriptResult CheckActiveWorkProcesses()
        {
            if (GetVmmemBytes() < 0) return new ScriptResult { ExitCode = 0 };

            // Shutdown/restart terminates every process in the distro. Check more than the two
            // tools shown in the compact popup, including long-lived AI services and tmux sessions.
            string script =
                "command -v pgrep >/dev/null 2>&1 || { echo 'pgrep is unavailable' >&2; exit 127; }\n" +
                "for entry in 'OpenCode:opencode' 'Codex:codex' 'Claude:claude' 'Gemini:gemini' 'Ollama:ollama' 'Aider:aider' 'tmux:tmux'; do\n" +
                "  label=${entry%%:*}; name=${entry#*:}\n" +
                "  if pgrep -x \"$name\" >/dev/null 2>&1 || pgrep -f \"/$name( |$)\" >/dev/null 2>&1; then\n" +
                "    printf '%s\\n' \"$label\"\n" +
                "  fi\n" +
                "done\n" +
                "exit 0\n";
            return RunScriptResult(script, false, 3500);
        }

        // 单次 wsl.exe 调用同时拿到「工具状态 + Top 1 高内存进程」，减少弹窗一半开销
        public static Tuple<bool, bool, bool, WslProcessInfo> ProbePopupSummary()
        {
            bool oc = false, cx = false, tm = false;
            WslProcessInfo top = null;
            if (GetVmmemBytes() < 0)
                return new Tuple<bool, bool, bool, WslProcessInfo>(false, false, false, null);

            string script =
                "((pgrep -x opencode >/dev/null 2>&1 || pgrep -f '/opencode( |$)' >/dev/null 2>&1) && echo OC=1 || echo OC=0)\n" +
                "((pgrep -x codex >/dev/null 2>&1 || pgrep -f '/codex( |$)' >/dev/null 2>&1) && echo CX=1 || echo CX=0)\n" +
                "(pgrep -x tmux >/dev/null 2>&1 && echo TM=1 || echo TM=0)\n" +
                "echo \"TOP|$(ps -eo pid,rss,comm --sort=-rss --no-headers | head -n 1)\"\n";

            string res = RunScript(script, false, 3500);
            if (!string.IsNullOrEmpty(res))
            {
                foreach (var raw in res.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line == "OC=1") oc = true;
                    else if (line == "CX=1") cx = true;
                    else if (line == "TM=1") tm = true;
                    else if (line.StartsWith("TOP|"))
                    {
                        var parts = line.Substring(4).Trim().Split(new[] { ' ', '\t' }, 3, StringSplitOptions.RemoveEmptyEntries);
                        int pid;
                        long rss;
                        if (parts.Length >= 3 && int.TryParse(parts[0], out pid) && long.TryParse(parts[1], out rss))
                            top = new WslProcessInfo { Pid = pid, RssKb = rss, Comm = parts[2] };
                    }
                }
            }
            return new Tuple<bool, bool, bool, WslProcessInfo>(oc, cx, tm, top);
        }

        // 单次 wsl.exe 调用同时拿到「Top 60 进程列表 + 活跃工具徽章」，避免自动刷新双倍进程开销
        public static Tuple<List<WslProcessInfo>, bool, bool, bool> FetchProcessesAndTools()
        {
            var list = new List<WslProcessInfo>();
            bool oc = false, cx = false, tm = false;
            if (GetVmmemBytes() < 0)
                return new Tuple<List<WslProcessInfo>, bool, bool, bool>(list, false, false, false);

            string script =
                "((pgrep -x opencode >/dev/null 2>&1 || pgrep -f '/opencode( |$)' >/dev/null 2>&1) && echo OC=1 || echo OC=0)\n" +
                "((pgrep -x codex >/dev/null 2>&1 || pgrep -f '/codex( |$)' >/dev/null 2>&1) && echo CX=1 || echo CX=0)\n" +
                "(pgrep -x tmux >/dev/null 2>&1 && echo TM=1 || echo TM=0)\n" +
                "echo \"---PS---\"\n" +
                "ps -eo pid,pcpu,rss,comm,args --sort=-rss --no-headers | head -n 60\n";

            string output = RunScript(script, false, 8000);
            if (!string.IsNullOrEmpty(output))
            {
                bool inPs = false;
                foreach (var rawLine in output.Split('\n'))
                {
                    var line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line)) continue;
                    if (!inPs)
                    {
                        if (line == "---PS---") { inPs = true; continue; }
                        if (line == "OC=1") oc = true;
                        else if (line == "CX=1") cx = true;
                        else if (line == "TM=1") tm = true;
                        continue;
                    }
                    var parts = line.Split(new[] { ' ', '\t' }, 5, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 4) continue;
                    int pid;
                    double cpu;
                    long rss;
                    if (!int.TryParse(parts[0], out pid)) continue;
                    double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out cpu);
                    long.TryParse(parts[2], out rss);
                    string comm = parts[3];
                    string args = parts.Length >= 5 ? parts[4] : comm;
                    list.Add(new WslProcessInfo
                    {
                        Pid = pid,
                        Cpu = cpu,
                        RssKb = rss,
                        Comm = comm,
                        Args = args,
                        IsAiTool = IsAiProcess(comm, args),
                        IsProtected = pid <= 1 || ProtectedComms.Contains(comm)
                    });
                }
            }
            return new Tuple<List<WslProcessInfo>, bool, bool, bool>(list, oc, cx, tm);
        }

        // 遍历 /tmp 一级条目，只对命中白名单的非软链接条目执行 branchBody。
        // 扫描统计与实际清理共用同一份白名单，保证「显示的可清理大小」与「真正删掉的内容」一致。
        private static string TmpJunkLoop(string branchBody)
        {
            return
                "for e in /tmp/* /tmp/.[!.]*; do\n" +
                "  [ -e \"$e\" ] && [ ! -L \"$e\" ] || continue\n" +
                "  case \"$(basename -- \"$e\")\" in\n" +
                "    " + TmpJunkPatterns + ")\n" +
                branchBody +
                "      ;;\n" +
                "  esac\n" +
                "done\n";
        }

        private static string TmpJunkSizeScript()
        {
            return "jk=0\n" +
                   TmpJunkLoop(
                       "      s=$(du -sk \"$e\" 2>/dev/null | cut -f1)\n" +
                       "      [ -n \"$s\" ] && jk=$((jk + s))\n") +
                   "echo \"JUNK|$jk\"\n";
        }

        private static string TmpJunkCleanScript()
        {
            return "fail=0\n" +
                   TmpJunkLoop("      rm -rf -- \"$e\" || fail=1\n") +
                   "exit \"$fail\"\n";
        }

        public static DiskScanResult ScanCleanableItems()
        {
            var res = new DiskScanResult { VhdxGb = ReadDiskSizeGb(true) };
            if (GetVmmemBytes() < 0) return res;

            string script =
                "echo \"DF|$(df -B1 / | tail -n 1)\"\n" +
                "for d in \"$HOME/.cache\" \"$HOME/.npm\" /var/cache/apt; do\n" +
                "  if [ -e \"$d\" ]; then\n" +
                "    sz=$(du -sk \"$d\" 2>/dev/null | cut -f1)\n" +
                "    [ -n \"$sz\" ] && echo \"DU|$sz|$d\"\n" +
                "  fi\n" +
                "done\n" +
                TmpJunkSizeScript();

            var scan = RunScriptResult(script, false, 60000);
            if (!scan.Ok)
            {
                res.Error = scan.SummaryError();
                return res;
            }
            string outText = scan.StdOut ?? "";
            if (string.IsNullOrEmpty(outText.Trim()))
            {
                res.Error = "未读取到磁盘信息";
                return res;
            }

            foreach (var raw in outText.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("DF|"))
                {
                    var cols = line.Substring(3).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (cols.Length >= 4)
                    {
                        long.TryParse(cols[1], out res.TotalBytes);
                        long.TryParse(cols[2], out res.UsedBytes);
                    }
                }
                else if (line.StartsWith("DU|"))
                {
                    var cols = line.Split(new[] { '|' }, 3);
                    if (cols.Length == 3)
                    {
                        long kb;
                        if (long.TryParse(cols[1], out kb) && kb > 0)
                            res.Items.Add(BuildDiskItem(cols[2], kb));
                    }
                }
                else if (line.StartsWith("JUNK|"))
                {
                    long kb;
                    if (long.TryParse(line.Substring(5).Trim(), out kb) && kb > 0)
                        res.Items.Add(BuildDiskItem(TmpJunkPath, kb));
                }
            }

            res.Items.Sort((a, b) => b.SizeKb.CompareTo(a.SizeKb));
            return res;
        }

        public static TopLargeScanResult ScanTopLargeItems()
        {
            var result = new TopLargeScanResult();
            if (GetVmmemBytes() < 0) return result;

            // 注意：du 的 -s（summarize）与 --max-depth 互斥，混用会直接报错退出且没有任何输出，
            // 所以这里必须用 -k 而不是 -sk。记录 du 的退出码，避免 sort/head 把部分扫描失败伪装成完整成功。
            string script =
                "du -kx --max-depth=3 /home /var /tmp /opt 2>/dev/null | sort -rn | head -n 80\n" +
                "du_status=${PIPESTATUS[0]}\n" +
                "if [ \"$du_status\" -ne 0 ]; then echo 'SCAN_WARNING|部分目录无法读取，结果仅包含可访问目录'; fi\n" +
                "exit 0\n";
            var scan = RunScriptResult(script, false, 60000);
            if (!scan.Ok)
            {
                result.Error = scan.SummaryError();
                return result;
            }

            string outText = scan.StdOut ?? "";
            var entries = new List<KeyValuePair<string, long>>();
            foreach (var raw in outText.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("SCAN_WARNING|"))
                {
                    result.Warning = line.Substring("SCAN_WARNING|".Length).Trim();
                    continue;
                }
                if (string.IsNullOrEmpty(line)) continue;
                var parts = line.Split(new[] { '\t', ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                long kb;
                if (!long.TryParse(parts[0], out kb)) continue;
                string p = parts[1].Trim().TrimEnd('/');
                if (string.IsNullOrEmpty(p) || p == "/") continue;
                if (p == "/home" || p == "/var" || p == "/tmp" || p == "/opt") continue;
                entries.Add(new KeyValuePair<string, long>(p, kb));
            }

            if (entries.Count == 0)
            {
                result.Error = result.Warning.Length > 0 ? result.Warning : "未读取到目录数据";
                result.Warning = "";
                return result;
            }

            // 丢掉「祖先目录」：父目录的体积已经包含它的子目录，同时展示既重复又无法操作。
            // 扫描结果已按体积降序排列，祖先一定排在后代之前，顺序不会被打乱。
            foreach (var e in entries)
            {
                bool isAncestor = false;
                foreach (var o in entries)
                {
                    if (o.Key.Length > e.Key.Length &&
                        o.Key.StartsWith(e.Key + "/", StringComparison.Ordinal))
                    {
                        isAncestor = true;
                        break;
                    }
                }
                if (isAncestor) continue;

                var item = BuildDiskItem(e.Key, e.Value);
                if (item.Label == e.Key) item.Label = Path.GetFileName(e.Key);
                result.Items.Add(item);
                if (result.Items.Count >= 12) break;
            }
            return result;
        }

        private static WslDiskItem BuildDiskItem(string path, long kb)
        {
            string lower = path.ToLowerInvariant();
            if (path == TmpJunkPath)
                return new WslDiskItem { Label = "临时垃圾 (/tmp 白名单)", Path = path, SizeKb = kb, SafeToClean = true, Category = "safe", CleanHint = "可安全清理" };
            if (path == "/tmp")
                return new WslDiskItem { Label = "临时目录 (/tmp 全部)", Path = path, SizeKb = kb, SafeToClean = false, Category = "info", CleanHint = "含项目，仅查看" };
            if (lower.EndsWith("/.cache"))
                return new WslDiskItem { Label = "用户缓存 (~/.cache)", Path = path, SizeKb = kb, SafeToClean = true, Category = "safe", CleanHint = "可安全清理" };
            if (path == "/var/cache/apt")
                return new WslDiskItem { Label = "APT 安装包缓存", Path = path, SizeKb = kb, SafeToClean = true, Category = "safe", CleanHint = "可安全清理" };
            if (lower.EndsWith("/.npm"))
                return new WslDiskItem { Label = "npm 缓存 (~/.npm)", Path = path, SizeKb = kb, SafeToClean = true, Category = "safe", CleanHint = "可安全清理" };
            if (lower.EndsWith("/projects"))
                return new WslDiskItem { Label = "代码项目 (~/projects)", Path = path, SizeKb = kb, SafeToClean = false, Category = "keep", CleanHint = "项目代码" };
            if (lower.EndsWith("/.opencode"))
                return new WslDiskItem { Label = "OpenCode 本体", Path = path, SizeKb = kb, SafeToClean = false, Category = "keep", CleanHint = "程序文件" };
            if (lower.EndsWith("/.codex"))
                return new WslDiskItem { Label = "Codex 数据", Path = path, SizeKb = kb, SafeToClean = false, Category = "keep", CleanHint = "程序/会话" };
            if (path == "/var/log")
                return new WslDiskItem { Label = "系统日志 (/var/log)", Path = path, SizeKb = kb, SafeToClean = false, Category = "info", CleanHint = "仅查看" };
            if (lower.EndsWith("/.local/share"))
                return new WslDiskItem { Label = "应用数据 (~/.local/share)", Path = path, SizeKb = kb, SafeToClean = false, Category = "info", CleanHint = "仅查看" };
            return new WslDiskItem { Label = path, Path = path, SizeKb = kb, SafeToClean = false, Category = "info", CleanHint = "仅查看" };
        }

        public static string GetCleanCommand(string path)
        {
            if (path == TmpJunkPath)
                return TmpJunkCleanScript();
            if (path == "/tmp")
                return null; // /tmp 可能存放项目目录，只允许走白名单清理
            if (path.EndsWith("/.cache"))
                return "find \"$HOME/.cache\" -mindepth 1 -maxdepth 1 -exec rm -rf -- {} +";
            if (path.EndsWith("/.npm"))
                return "rm -rf -- \"$HOME/.npm/_cacache\" \"$HOME/.npm/_logs\"";
            if (path == "/var/cache/apt")
                return "apt-get clean";
            return null;
        }

        public static ScriptResult KillProcess(WslProcessInfo target, bool force)
        {
            if (target == null || target.Pid <= 1)
                return new ScriptResult { ExitCode = 1, StdErr = "无效或受保护的进程 PID" };

            string sig = force ? "-9" : "-15";
            string comm64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(target.Comm ?? ""));
            string args64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(target.Args ?? ""));
            string pid = target.Pid.ToString(CultureInfo.InvariantCulture);
            string script =
                "pid=" + pid + "\n" +
                "expected_comm=$(printf '%s' '" + comm64 + "' | base64 -d)\n" +
                "expected_args=$(printf '%s' '" + args64 + "' | base64 -d)\n" +
                "if [ ! -r \"/proc/$pid/comm\" ]; then echo '进程已退出或不可访问' >&2; exit 3; fi\n" +
                "actual_comm=$(cat \"/proc/$pid/comm\" 2>/dev/null)\n" +
                "actual_args=$(tr '\\0' ' ' < \"/proc/$pid/cmdline\" 2>/dev/null); actual_args=${actual_args% }\n" +
                "if [ \"$actual_comm\" != \"$expected_comm\" ] || [ \"$actual_args\" != \"$expected_args\" ]; then echo '进程信息已变化，请刷新后重试' >&2; exit 4; fi\n" +
                "if ! (kill " + sig + " \"$pid\" 2>/dev/null || sudo -n kill " + sig + " \"$pid\"); then echo '发送结束信号失败（可能需要 sudo 权限）' >&2; exit 5; fi\n" +
                "for i in $(seq 1 20); do\n" +
                "  [ -r \"/proc/$pid/comm\" ] || { echo '进程已结束'; exit 0; }\n" +
                "  current_comm=$(cat \"/proc/$pid/comm\" 2>/dev/null)\n" +
                "  current_args=$(tr '\\0' ' ' < \"/proc/$pid/cmdline\" 2>/dev/null); current_args=${current_args% }\n" +
                "  if [ \"$current_comm\" != \"$expected_comm\" ] || [ \"$current_args\" != \"$expected_args\" ]; then echo '原进程已结束'; exit 0; fi\n" +
                "  sleep 0.1\n" +
                "done\n" +
                "echo '结束信号已发送，但进程仍在运行' >&2; exit 6\n";
            return RunScriptResult(script, false, 8000);
        }

        public static ScriptResult DropCaches(out double freedMb)
        {
            freedMb = 0;
            long before = GetVmmemBytes();
            if (before < 0) return new ScriptResult { ExitCode = 0 };
            var res = RunScriptResult("sync && echo 3 > /proc/sys/vm/drop_caches", true, 10000);
            if (res.Ok)
            {
                Thread.Sleep(450);
                long after = GetVmmemBytes();
                if (before > after && after >= 0) freedMb = (before - after) / (1024.0 * 1024.0);
            }
            return res;
        }

        public static ScriptResult ShutdownWsl()
        {
            var res = RunHiddenResult("wsl.exe", "--shutdown", 15000);
            if (!res.Ok) return res;
            for (int i = 0; i < 30; i++)
            {
                if (GetVmmemBytes() < 0) return res;
                Thread.Sleep(300);
            }
            return new ScriptResult { ExitCode = 1, StdErr = "WSL 仍在运行，关闭可能未完成" };
        }

        public static ScriptResult RestartWsl()
        {
            var res = ShutdownWsl();
            if (!res.Ok) return res;
            var start = RunScriptResult("true", false, 20000);
            if (!start.Ok) return start;
            for (int i = 0; i < 20; i++)
            {
                if (GetVmmemBytes() >= 0) return start;
                Thread.Sleep(250);
            }
            return new ScriptResult { ExitCode = 1, StdErr = "WSL 启动后未检测到运行进程" };
        }

        public static bool IsAutoStartEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunRegPath, false))
            {
                return key != null && (key.GetValue(AppName) != null || key.GetValue(LegacyAppName) != null);
            }
        }

        public static void SetAutoStart(bool enable, string exePath)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunRegPath, true))
            {
                if (key == null) return;
                key.DeleteValue(LegacyAppName, false);
                if (enable) key.SetValue(AppName, "\"" + exePath + "\"");
                else key.DeleteValue(AppName, false);
            }
        }
    }
}

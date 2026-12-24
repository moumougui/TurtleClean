using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GeekPlus
{
    public static class SafetyHelper
    {
        private const int FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCTW
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW FileOp);

        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TurtleClean");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static string RegBackupDir
        {
            get
            {
                string dir = Path.Combine(DataDir, "RegBackups");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static bool SendToRecycleBin(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (!File.Exists(path) && !Directory.Exists(path)) return true;
            try
            {
                var op = new SHFILEOPSTRUCTW
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_DELETE,
                    pFrom = path + "\0\0",
                    pTo = null,
                    fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI)
                };
                int res = SHFileOperationW(ref op);
                return res == 0 && !op.fAnyOperationsAborted;
            }
            catch { return false; }
        }

        public static string BackupRegistryKey(string hiveName, string subKey, bool is64Bit)
        {
            if (string.IsNullOrWhiteSpace(hiveName) || string.IsNullOrWhiteSpace(subKey)) return "";
            try
            {
                string fullKey = hiveName + "\\" + subKey;
                string safeName = subKey.Replace("\\", "_").Replace("/", "_").Replace(":", "_");
                if (safeName.Length > 48) safeName = safeName.Substring(safeName.Length - 48);
                string fileName = string.Format("{0}_{1}_{2}.reg", DateTime.Now.ToString("yyyyMMdd_HHmmss"), hiveName, safeName);
                string outFile = Path.Combine(RegBackupDir, fileName);

                var psi = new ProcessStartInfo
                {
                    FileName = "reg.exe",
                    Arguments = string.Format("export \"{0}\" \"{1}\" /y {2}", fullKey, outFile, is64Bit ? "/reg:64" : "/reg:32"),
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(4000);
                }
                return File.Exists(outFile) ? outFile : "";
            }
            catch { return ""; }
        }
    }

    public static class TurtleStats
    {
        private static readonly object _lock = new object();
        private static bool _loaded = false;
        private static long _totalFreedBytes = 0;
        private static int _totalCleanedApps = 0;
        private static int _totalPets = 0;

        private static string StatsFile
        {
            get { return Path.Combine(SafetyHelper.DataDir, "turtle_stats.txt"); }
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                try
                {
                    if (File.Exists(StatsFile))
                    {
                        foreach (string line in File.ReadAllLines(StatsFile, Encoding.UTF8))
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0) continue;
                            string k = line.Substring(0, eq).Trim();
                            string v = line.Substring(eq + 1).Trim();
                            long lv;
                            int iv;
                            if (k == "FreedBytes" && long.TryParse(v, out lv)) _totalFreedBytes = lv;
                            else if (k == "CleanedApps" && int.TryParse(v, out iv)) _totalCleanedApps = iv;
                            else if (k == "Pets" && int.TryParse(v, out iv)) _totalPets = iv;
                        }
                    }
                }
                catch { }
                _loaded = true;
            }
        }

        private static void Save()
        {
            try
            {
                string[] lines =
                {
                    "FreedBytes=" + _totalFreedBytes,
                    "CleanedApps=" + _totalCleanedApps,
                    "Pets=" + _totalPets
                };
                File.WriteAllLines(StatsFile, lines, Encoding.UTF8);
            }
            catch { }
        }

        public static long TotalFreedBytes { get { EnsureLoaded(); return _totalFreedBytes; } }
        public static int TotalCleanedApps { get { EnsureLoaded(); return _totalCleanedApps; } }
        public static int TotalPets { get { EnsureLoaded(); return _totalPets; } }

        public static void RecordFreed(long bytes, int appsCleaned)
        {
            EnsureLoaded();
            lock (_lock)
            {
                if (bytes > 0) _totalFreedBytes += bytes;
                if (appsCleaned > 0) _totalCleanedApps += appsCleaned;
                Save();
            }
        }

        public static int IncrementPets()
        {
            EnsureLoaded();
            lock (_lock)
            {
                _totalPets++;
                Save();
                return _totalPets;
            }
        }

        public static string GetTitleRank()
        {
            EnsureLoaded();
            long gb = 1024L * 1024L * 1024L;
            if (_totalFreedBytes >= 50L * gb) return "星海清理大师 ✦";
            if (_totalFreedBytes >= 10L * gb) return "全家桶克星";
            if (_totalFreedBytes >= 1L * gb) return "空间净化龟";
            if (_totalFreedBytes >= 100L * 1024L * 1024L) return "硬盘守护龟";
            return "萌新小龟";
        }
    }
}

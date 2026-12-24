using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace GeekPlus
{
    public class LargeFileEntry
    {
        public string FullPath { get; set; }
        public string FileName { get; set; }
        public string Extension { get; set; }
        public long SizeBytes { get; set; }
        public DateTime LastModified { get; set; }
    }

    public enum StartupItemKind
    {
        RegistryRun,
        StartupFolderFile
    }

    public class StartupEntry
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Command { get; set; }
        public string SourceLabel { get; set; }
        public StartupItemKind Kind { get; set; }
        public bool Enabled { get; set; }

        // Registry metadata
        public string HiveName { get; set; }
        public bool Is64Bit { get; set; }
        public string SubKey { get; set; }
        public string ValueName { get; set; }

        // Startup folder file path
        public string FilePath { get; set; }
    }

    public class LockedProcessInfo
    {
        public int Pid { get; set; }
        public string ProcessName { get; set; }
        public string AppDescription { get; set; }
        public string ExePath { get; set; }
        public string Reason { get; set; }
    }

    public class DevCacheEntry
    {
        public string Id { get; set; }
        public string ToolName { get; set; }
        public string Description { get; set; }
        public List<string> Paths { get; set; }
        public long SizeBytes { get; set; }
        public int FileCount { get; set; }
        public bool CheckedByDefault { get; set; }

        public DevCacheEntry()
        {
            Paths = new List<string>();
        }
    }

    public static class PowerToolsEngine
    {
        // ============================================================
        // 1. LARGE FILE RADAR (Win32 FindFirstFileExW fast walk)
        // ============================================================
        private const int FILE_ATTRIBUTE_DIRECTORY = 0x10;
        private const int FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
        private const int FIND_FIRST_EX_LARGE_FETCH = 2;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        private enum FINDEX_INFO_LEVELS { FindExInfoBasic = 1 }
        private enum FINDEX_SEARCH_OPS { FindExSearchNameMatch = 0 }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileExW(string lpFileName, FINDEX_INFO_LEVELS fInfoLevelId, out WIN32_FIND_DATAW lpFindFileData, FINDEX_SEARCH_OPS fSearchOp, IntPtr lpSearchFilter, int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FindClose(IntPtr hFindFile);

        private static readonly HashSet<string> ProtectedRootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pagefile.sys", "hiberfil.sys", "swapfile.sys", "dumpstack.log.tmp"
        };

        private static readonly HashSet<string> SkipRadarDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$recycle.bin", "system volume information", "windows", "recovery", "winsxs", "boot"
        };

        public static List<LargeFileEntry> ScanLargeFiles(string rootDir, long minBytes, int maxResults, Action<string> progress, CancellationToken token)
        {
            var found = new List<LargeFileEntry>();
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir)) return found;

            var stack = new Stack<string>();
            stack.Push(rootDir.TrimEnd('\\'));
            int dirsScanned = 0;

            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested) break;
                string cur = stack.Pop();
                dirsScanned++;
                if (dirsScanned % 250 == 0 && progress != null)
                    progress(string.Format("已扫描 {0:N0} 个目录，发现 {1} 个大文件...", dirsScanned, found.Count));

                string winPath = cur.Length == 2 && cur[1] == ':' ? cur + "\\" : cur;
                string search = @"\\?\" + (winPath.EndsWith("\\") ? winPath + "*" : winPath + "\\*");

                WIN32_FIND_DATAW fd;
                IntPtr h = FindFirstFileExW(search, FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, FIND_FIRST_EX_LARGE_FETCH);
                if (h == INVALID_HANDLE_VALUE) continue;

                try
                {
                    do
                    {
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;
                        if ((fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;

                        string full = winPath.EndsWith("\\") ? winPath + name : winPath + "\\" + name;

                        if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if (SkipRadarDirs.Contains(name)) continue;
                            stack.Push(full);
                        }
                        else
                        {
                            if (ProtectedRootFiles.Contains(name)) continue;
                            long size = ((long)fd.nFileSizeHigh << 32) | (uint)fd.nFileSizeLow;
                            if (size >= minBytes)
                            {
                                long ft = ((long)fd.ftLastWriteTime.dwHighDateTime << 32) | (uint)fd.ftLastWriteTime.dwLowDateTime;
                                DateTime mod = DateTime.MinValue;
                                try { mod = DateTime.FromFileTime(ft); } catch { }
                                found.Add(new LargeFileEntry
                                {
                                    FullPath = full,
                                    FileName = name,
                                    Extension = (Path.GetExtension(name) ?? "").ToUpperInvariant(),
                                    SizeBytes = size,
                                    LastModified = mod
                                });
                            }
                        }
                    }
                    while (FindNextFileW(h, out fd));
                }
                finally
                {
                    FindClose(h);
                }
            }

            return found.OrderByDescending(f => f.SizeBytes).Take(maxResults).ToList();
        }

        // ============================================================
        // 2. REVERSIBLE STARTUP MANAGER
        // ============================================================
        private const string DisabledStoreSubKey = @"Software\TurtleClean\DisabledStartup";

        public static List<StartupEntry> LoadStartupEntries()
        {
            var list = new List<StartupEntry>();

            // Active Registry Run keys
            ReadRegRun(list, "HKCU", true, @"Software\Microsoft\Windows\CurrentVersion\Run", "当前用户 (HKCU)");
            ReadRegRun(list, "HKLM", true, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "系统全局 (64位)");
            ReadRegRun(list, "HKLM", false, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "系统全局 (32位)");

            // Disabled Registry Run entries stored safely in HKCU\Software\TurtleClean\DisabledStartup
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(DisabledStoreSubKey))
                {
                    if (rk != null)
                    {
                        foreach (string id in rk.GetValueNames())
                        {
                            string packed = rk.GetValue(id) as string;
                            if (string.IsNullOrEmpty(packed)) continue;
                            string[] p = packed.Split(new[] { "|||" }, StringSplitOptions.None);
                            if (p.Length < 5) continue;
                            list.Add(new StartupEntry
                            {
                                Id = id,
                                Kind = StartupItemKind.RegistryRun,
                                Enabled = false,
                                HiveName = p[0],
                                Is64Bit = p[1] == "64",
                                SubKey = p[2],
                                ValueName = p[3],
                                Name = p[3],
                                Command = p[4],
                                SourceLabel = (p[0] == "HKCU" ? "当前用户" : (p[1] == "64" ? "系统全局(64位)" : "系统全局(32位)")) + " [已禁用]"
                            });
                        }
                    }
                }
            }
            catch { }

            // Startup Folders (both active and .disabled)
            ReadStartupFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "用户启动文件夹");
            ReadStartupFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "公共启动文件夹");

            return list.OrderByDescending(x => x.Enabled ? 1 : 0).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static void ReadRegRun(List<StartupEntry> list, string hiveName, bool is64, string subKey, string label)
        {
            try
            {
                RegistryHive hive = hiveName == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = is64 ? RegistryView.Registry64 : RegistryView.Registry32;
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey rk = baseKey.OpenSubKey(subKey))
                {
                    if (rk == null) return;
                    foreach (string valName in rk.GetValueNames())
                    {
                        object v = rk.GetValue(valName);
                        string cmd = v != null ? v.ToString() : "";
                        list.Add(new StartupEntry
                        {
                            Id = hiveName + "_" + (is64 ? "64" : "32") + "_" + valName,
                            Kind = StartupItemKind.RegistryRun,
                            Enabled = true,
                            HiveName = hiveName,
                            Is64Bit = is64,
                            SubKey = subKey,
                            ValueName = valName,
                            Name = valName,
                            Command = cmd,
                            SourceLabel = label
                        });
                    }
                }
            }
            catch { }
        }

        private static void ReadStartupFolder(List<StartupEntry> list, string dir, string label)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                foreach (string file in Directory.GetFiles(dir))
                {
                    string fn = Path.GetFileName(file) ?? "";
                    if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    bool isDisabled = fn.EndsWith(".tc_disabled", StringComparison.OrdinalIgnoreCase);
                    string display = isDisabled ? fn.Substring(0, fn.Length - ".tc_disabled".Length) : fn;
                    list.Add(new StartupEntry
                    {
                        Id = "FILE_" + file.GetHashCode(),
                        Kind = StartupItemKind.StartupFolderFile,
                        Enabled = !isDisabled,
                        Name = Path.GetFileNameWithoutExtension(display),
                        Command = file,
                        FilePath = file,
                        SourceLabel = label + (isDisabled ? " [已禁用]" : "")
                    });
                }
            }
            catch { }
        }

        public static bool ToggleStartupEntry(StartupEntry entry, out string error)
        {
            error = "";
            if (entry == null) return false;
            try
            {
                if (entry.Kind == StartupItemKind.StartupFolderFile)
                {
                    if (entry.Enabled)
                    {
                        string target = entry.FilePath + ".tc_disabled";
                        File.Move(entry.FilePath, target);
                        entry.FilePath = target;
                        entry.Command = target;
                        entry.Enabled = false;
                    }
                    else
                    {
                        string target = entry.FilePath.EndsWith(".tc_disabled", StringComparison.OrdinalIgnoreCase)
                            ? entry.FilePath.Substring(0, entry.FilePath.Length - ".tc_disabled".Length)
                            : entry.FilePath;
                        File.Move(entry.FilePath, target);
                        entry.FilePath = target;
                        entry.Command = target;
                        entry.Enabled = true;
                    }
                    return true;
                }

                // Registry Run toggle (reversible backup in HKCU\Software\TurtleClean\DisabledStartup)
                RegistryHive hive = entry.HiveName == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = entry.Is64Bit ? RegistryView.Registry64 : RegistryView.Registry32;

                if (entry.Enabled)
                {
                    string packed = string.Join("|||", new[] { entry.HiveName, entry.Is64Bit ? "64" : "32", entry.SubKey, entry.ValueName, entry.Command ?? "" });
                    using (RegistryKey store = Registry.CurrentUser.CreateSubKey(DisabledStoreSubKey))
                    {
                        if (store != null) store.SetValue(entry.Id, packed, RegistryValueKind.String);
                    }
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey rk = baseKey.OpenSubKey(entry.SubKey, true))
                    {
                        if (rk != null) rk.DeleteValue(entry.ValueName, false);
                    }
                    entry.Enabled = false;
                    return true;
                }
                else
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey rk = baseKey.CreateSubKey(entry.SubKey))
                    {
                        if (rk != null) rk.SetValue(entry.ValueName, entry.Command ?? "", RegistryValueKind.String);
                    }
                    using (RegistryKey store = Registry.CurrentUser.OpenSubKey(DisabledStoreSubKey, true))
                    {
                        if (store != null) store.DeleteValue(entry.Id, false);
                    }
                    entry.Enabled = true;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool DeleteStartupEntry(StartupEntry entry, out string error)
        {
            error = "";
            if (entry == null) return false;
            try
            {
                if (entry.Kind == StartupItemKind.StartupFolderFile)
                {
                    return SafetyHelper.SendToRecycleBin(entry.FilePath);
                }

                if (entry.Enabled)
                {
                    SafetyHelper.BackupRegistryKey(entry.HiveName, entry.SubKey, entry.Is64Bit);
                    return UninstallAndLeftoverEngine.DeleteRegistryValue(entry.HiveName, entry.SubKey, entry.ValueName, entry.Is64Bit);
                }
                else
                {
                    using (RegistryKey store = Registry.CurrentUser.OpenSubKey(DisabledStoreSubKey, true))
                    {
                        if (store != null) store.DeleteValue(entry.Id, false);
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // ============================================================
        // 3. FILE LOCK INSPECTOR (Windows Restart Manager rstrtmgr.dll)
        // ============================================================
        private const int CCH_RM_MAX_APP_NAME = 255;
        private const int CCH_RM_MAX_SVC_NAME = 63;
        private const int ERROR_MORE_DATA = 234;

        [StructLayout(LayoutKind.Sequential)]
        private struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
            public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
            public string strServiceShortName;
            public int ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bRestartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint pSessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames, uint nApplications, IntPtr rgApplications, uint nServices, string[] rgsServiceNames);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RM_PROCESS_INFO[] rgAffectedApps, ref uint lpdwRebootReasons);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static List<LockedProcessInfo> FindLockingProcesses(string path)
        {
            var result = new List<LockedProcessInfo>();
            if (string.IsNullOrWhiteSpace(path)) return result;

            var filesToCheck = new List<string>();
            if (File.Exists(path))
            {
                filesToCheck.Add(path);
            }
            else if (Directory.Exists(path))
            {
                // 1. Check running executables directly inside the folder
                var dummyApp = new InstalledApp();
                dummyApp.RelatedPaths.Add(new PathSizeEntry { Path = path, Exists = true });
                foreach (RunningAppProcess rp in UninstallAndLeftoverEngine.FindRunningProcessesForApp(dummyApp))
                {
                    result.Add(new LockedProcessInfo
                    {
                        Pid = rp.Pid,
                        ProcessName = rp.Name + ".exe",
                        AppDescription = "正在此目录内运行",
                        ExePath = rp.ExePath,
                        Reason = "进程主程序位于目录内"
                    });
                }

                // 2. Also probe up to 80 files inside directory via Restart Manager
                try
                {
                    foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories).Take(80))
                        filesToCheck.Add(f);
                }
                catch { }
            }

            if (filesToCheck.Count > 0)
            {
                QueryRestartManager(filesToCheck.ToArray(), result);
            }

            return result.GroupBy(x => x.Pid).Select(g => g.First()).ToList();
        }

        private static void QueryRestartManager(string[] files, List<LockedProcessInfo> output)
        {
            uint handle;
            string key = Guid.NewGuid().ToString("N");
            if (RmStartSession(out handle, 0, key) != 0) return;
            try
            {
                if (RmRegisterResources(handle, (uint)files.Length, files, 0, IntPtr.Zero, 0, null) != 0) return;

                uint needed = 0;
                uint count = 0;
                uint rebootReasons = 0;
                int res = RmGetList(handle, out needed, ref count, null, ref rebootReasons);
                if (res == ERROR_MORE_DATA && needed > 0)
                {
                    RM_PROCESS_INFO[] infos = new RM_PROCESS_INFO[needed];
                    count = needed;
                    if (RmGetList(handle, out needed, ref count, infos, ref rebootReasons) == 0)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            int pid = infos[i].Process.dwProcessId;
                            string exe = GetExePathSafe(pid);
                            string pname = !string.IsNullOrEmpty(exe) ? Path.GetFileName(exe) : infos[i].strAppName;
                            output.Add(new LockedProcessInfo
                            {
                                Pid = pid,
                                ProcessName = pname ?? ("PID:" + pid),
                                AppDescription = infos[i].strAppName ?? "",
                                ExePath = exe,
                                Reason = "文件句柄占用 (Restart Manager)"
                            });
                        }
                    }
                }
            }
            finally
            {
                RmEndSession(handle);
            }
        }

        private static string GetExePathSafe(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref len) ? sb.ToString(0, len) : "";
            }
            finally { CloseHandle(h); }
        }

        // ============================================================
        // 4. DEVELOPER CACHE CLEANER
        // ============================================================
        public static List<DevCacheEntry> ScanDevCaches(Action<string> progress, CancellationToken token)
        {
            var results = new List<DevCacheEntry>();
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var specs = new[]
            {
                new { Id="DEV_NPM", Name="npm 缓存", Desc="Node.js npm 包下载缓存（安全可清，下次安装按需重下）", Checked=true,
                      Dirs=new[]{ Path.Combine(local, "npm-cache"), Path.Combine(roaming, "npm-cache") } },
                new { Id="DEV_PNPM", Name="pnpm Store 缓存", Desc="pnpm 全局内容寻址包缓存", Checked=false,
                      Dirs=new[]{ Path.Combine(local, "pnpm", "store") } },
                new { Id="DEV_YARN", Name="Yarn 缓存", Desc="Yarn 包下载缓存", Checked=true,
                      Dirs=new[]{ Path.Combine(local, "Yarn", "Cache") } },
                new { Id="DEV_PIP", Name="Python pip 缓存", Desc="pip wheel/http 下载缓存（清理后不影响已安装的包）", Checked=true,
                      Dirs=new[]{ Path.Combine(local, "pip", "cache") } },
                new { Id="DEV_UV", Name="Python uv 缓存", Desc="uv 包管理器缓存目录", Checked=true,
                      Dirs=new[]{ Path.Combine(local, "uv", "cache") } },
                new { Id="DEV_NUGET", Name=".NET NuGet 缓存", Desc="NuGet 全局包缓存（.nuget\\packages 与 v3-cache）", Checked=false,
                      Dirs=new[]{ Path.Combine(local, "NuGet", "v3-cache"), Path.Combine(user, ".nuget", "packages") } },
                new { Id="DEV_GRADLE", Name="Gradle 缓存", Desc="Java/Android Gradle 依赖与构建缓存", Checked=false,
                      Dirs=new[]{ Path.Combine(user, ".gradle", "caches") } },
                new { Id="DEV_MAVEN", Name="Maven 本地仓库 (.m2)", Desc="Java Maven 下载的依赖缓存", Checked=false,
                      Dirs=new[]{ Path.Combine(user, ".m2", "repository") } },
                new { Id="DEV_CARGO", Name="Rust Cargo 缓存", Desc="Cargo crate 下载归档缓存 (.cargo\\registry\\cache)", Checked=true,
                      Dirs=new[]{ Path.Combine(user, ".cargo", "registry", "cache") } },
                new { Id="DEV_GO", Name="Go 构建缓存 (go-build)", Desc="Go 编译器增量构建缓存（安全可清）", Checked=true,
                      Dirs=new[]{ Path.Combine(local, "go-build") } },
                new { Id="DEV_VSCODE", Name="VS Code / 编辑器缓存", Desc="Code 的 Cache / CachedData / GPUCache（不动配置与插件）", Checked=true,
                      Dirs=new[]{ Path.Combine(roaming, "Code", "Cache"), Path.Combine(roaming, "Code", "CachedData"), Path.Combine(roaming, "Code", "GPUCache") } }
            };

            foreach (var sp in specs)
            {
                if (token.IsCancellationRequested) break;
                if (progress != null) progress("正在扫描 " + sp.Name + "...");

                var existingDirs = new List<string>();
                long totalSize = 0;
                int totalFiles = 0;
                foreach (string d in sp.Dirs)
                {
                    if (!Directory.Exists(d)) continue;
                    int fc;
                    long sz = DiskSizeCalculator.ComputeDirectorySizeFast(d, token, out fc);
                    if (sz > 0 || fc > 0)
                    {
                        existingDirs.Add(d);
                        totalSize += sz;
                        totalFiles += fc;
                    }
                }

                if (existingDirs.Count > 0 && totalSize > 0)
                {
                    results.Add(new DevCacheEntry
                    {
                        Id = sp.Id,
                        ToolName = sp.Name,
                        Description = sp.Desc,
                        Paths = existingDirs,
                        SizeBytes = totalSize,
                        FileCount = totalFiles,
                        CheckedByDefault = sp.Checked
                    });
                }
            }

            return results.OrderByDescending(r => r.SizeBytes).ToList();
        }
    }
}

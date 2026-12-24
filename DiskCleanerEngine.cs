using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace GeekPlus
{
    public class DriveStatusInfo
    {
        public string RootPath { get; set; }
        public string DriveLetter { get; set; }
        public string VolumeLabel { get; set; }
        public long TotalBytes { get; set; }
        public long FreeBytes { get; set; }
        public long UsedBytes { get { return Math.Max(0, TotalBytes - FreeBytes); } }
        public double UsedPercent { get { return TotalBytes > 0 ? (double)UsedBytes / (double)TotalBytes : 0.0; } }
        public bool Selected { get; set; }
    }

    public enum JunkItemKind
    {
        RecycleBin,
        FolderContents,
        FileList
    }

    public class DiskJunkCategory
    {
        public string Id { get; set; }
        public string DriveLetter { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public JunkItemKind Kind { get; set; }
        public bool CheckedByDefault { get; set; }
        public List<string> TargetFolders { get; set; }
        public List<string> TargetFiles { get; set; }
        public long TotalBytes { get; set; }
        public int FileCount { get; set; }

        public DiskJunkCategory()
        {
            TargetFolders = new List<string>();
            TargetFiles = new List<string>();
        }
    }

    public class DiskCleanResult
    {
        public long FreedBytes { get; set; }
        public int DeletedFiles { get; set; }
        public int SkippedInUse { get; set; }
    }

    public static class DiskCleanerEngine
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string pszRootPath, uint dwFlags);

        private const uint SHERB_NOCONFIRMATION = 0x00000001;
        private const uint SHERB_NOPROGRESSUI = 0x00000002;
        private const uint SHERB_NOSOUND = 0x00000004;

        private static readonly HashSet<string> JunkExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".tmp", ".temp", ".dmp", ".mdmp", ".hdmp", ".chk"
        };

        private static readonly HashSet<string> JunkFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "thumbs.db", ".ds_store"
        };

        // Only pure web/crash/GPU UI caches; intentionally excludes "shadercache" so game/emulator shader caches (e.g. Cemu, Steam) are never auto-deleted!
        private static readonly HashSet<string> CacheDirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gpucache", "code cache", "crashpad", "crashdumps", "webcache", "cache_data"
        };

        public static List<DriveStatusInfo> GetFixedDrives()
        {
            var list = new List<DriveStatusInfo>();
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string root = d.RootDirectory.FullName;
                    string letter = root.Length >= 2 ? root.Substring(0, 2).ToUpperInvariant() : root;
                    list.Add(new DriveStatusInfo
                    {
                        RootPath = root,
                        DriveLetter = letter,
                        VolumeLabel = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "本地磁盘" : d.VolumeLabel,
                        TotalBytes = d.TotalSize,
                        FreeBytes = d.AvailableFreeSpace,
                        Selected = true
                    });
                }
            }
            catch { }
            return list;
        }

        public static List<DiskJunkCategory> ScanJunk(List<string> selectedDrives, Action<string> progress, CancellationToken token)
        {
            var results = new List<DiskJunkCategory>();
            var driveSet = new HashSet<string>(
                (selectedDrives ?? new List<string>()).Select(d => d.Substring(0, 2).ToUpperInvariant()),
                StringComparer.OrdinalIgnoreCase);

            string sysDrive = (Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\").Substring(0, 2).ToUpperInvariant();

            // 1. Per-drive Recycle Bin (instant Win32 query!)
            foreach (string drv in driveSet.OrderBy(x => x))
            {
                if (token.IsCancellationRequested) return results;
                Report(progress, "正在查询 " + drv + " 回收站...");
                SHQUERYRBINFO rb = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
                if (SHQueryRecycleBinW(drv + "\\", ref rb) == 0 && (rb.i64Size > 0 || rb.i64NumItems > 0))
                {
                    results.Add(new DiskJunkCategory
                    {
                        Id = "RB_" + drv,
                        DriveLetter = drv,
                        Name = drv + " 回收站",
                        Description = string.Format("回收站内共 {0:N0} 个已删除项目", rb.i64NumItems),
                        Kind = JunkItemKind.RecycleBin,
                        CheckedByDefault = true,
                        TotalBytes = rb.i64Size,
                        FileCount = (int)Math.Min(int.MaxValue, rb.i64NumItems)
                    });
                }
            }

            // 2. System Drive Safe Junk Locations
            if (driveSet.Contains(sysDrive))
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

                AddFolderCategory(results, token, progress, "SYS_USER_TEMP", sysDrive, "用户临时文件 (%TEMP%)",
                    "[安全推荐] 软件安装与解压遗留的临时文件（活跃占用文件自动跳过，零影响）", true,
                    new[] { Path.GetTempPath() });

                AddFolderCategory(results, token, progress, "SYS_WIN_TEMP", sysDrive, "Windows 系统临时文件",
                    "[安全推荐] Windows\\Temp 系统临时缓存（活跃文件自动跳过，零影响）", true,
                    new[] { Path.Combine(winDir, "Temp") });

                AddFolderCategory(results, token, progress, "SYS_WU_CACHE", sysDrive, "Windows 更新下载缓存",
                    "[安全推荐] SoftwareDistribution\\Download 中已完成更新的历史安装包", true,
                    new[] { Path.Combine(winDir, "SoftwareDistribution", "Download") });

                AddFolderCategory(results, token, progress, "SYS_WER_CRASH", sysDrive, "系统错误报告与崩溃转储",
                    "[安全推荐] 历史崩溃日志与错误报告 (WER / CrashDumps / Minidump)，零影响", true,
                    new[]
                    {
                        Path.Combine(progData, "Microsoft", "Windows", "WER", "ReportArchive"),
                        Path.Combine(progData, "Microsoft", "Windows", "WER", "ReportQueue"),
                        Path.Combine(localApp, "Microsoft", "Windows", "WER", "ReportArchive"),
                        Path.Combine(localApp, "Microsoft", "Windows", "WER", "ReportQueue"),
                        Path.Combine(localApp, "CrashDumps"),
                        Path.Combine(winDir, "Minidump")
                    });

                AddFolderCategory(results, token, progress, "SYS_NV_DL", sysDrive, "NVIDIA 历史驱动安装包",
                    "[安全推荐] 已安装过的旧版显卡驱动下载缓存，删除对驱动运行零影响", true,
                    new[] { Path.Combine(progData, "NVIDIA Corporation", "Downloader") });

                // Browser disk caches ONLY (never touches cookies, passwords, bookmarks, or history!)
                var browserCaches = new List<string>();
                CollectBrowserCacheDirs(Path.Combine(localApp, "Google", "Chrome", "User Data"), browserCaches);
                CollectBrowserCacheDirs(Path.Combine(localApp, "Microsoft", "Edge", "User Data"), browserCaches);
                CollectBrowserCacheDirs(Path.Combine(localApp, "BraveSoftware", "Brave-Browser", "User Data"), browserCaches);
                AddFolderCategory(results, token, progress, "SYS_BROWSER_CACHE", sysDrive, "浏览器网页与 GPU 缓存",
                    "[安全推荐] 仅清理 Chrome / Edge / Brave 网页缓存，绝不动密码、书签和登录状态", true,
                    browserCaches.ToArray());

                AddFolderCategory(results, token, progress, "SYS_GPU_CACHE", sysDrive, "DirectX / 显卡着色器缓存",
                    "[按需可选] 不伤系统，但清理后3D游戏首次加载会重新编译着色器（可能短暂掉帧）", false,
                    new[]
                    {
                        Path.Combine(localApp, "D3DSCache"),
                        Path.Combine(localApp, "NVIDIA", "DXCache"),
                        Path.Combine(localApp, "NVIDIA", "GLCache"),
                        Path.Combine(localApp, "AMD", "DxCache")
                    });

                AddFolderCategory(results, token, progress, "SYS_THUMB_CACHE", sysDrive, "Windows 缩略图缓存",
                    "[按需可选] 清理后文件夹图片预览图会重新生成，对系统无影响", false,
                    new[] { Path.Combine(localApp, "Microsoft", "Windows", "Explorer") },
                    "thumbcache_*.db");
            }

            // 3. Per-Drive Redundant Cache / Temp / Dump / Thumbs.db Scan
            foreach (string drv in driveSet.OrderBy(x => x))
            {
                if (token.IsCancellationRequested) return results;
                Report(progress, "正在扫描 " + drv + " 盘无用缓存、临时与转储文件...");
                ScanDriveRedundantFiles(results, drv, drv.Equals(sysDrive, StringComparison.OrdinalIgnoreCase), token);
            }

            return results.OrderByDescending(r => r.TotalBytes).ToList();
        }

        public static DiskCleanResult CleanCategories(List<DiskJunkCategory> selected, Action<string> progress, CancellationToken token)
        {
            var res = new DiskCleanResult();
            DateTime cutoff = DateTime.Now.AddMinutes(-5);

            foreach (DiskJunkCategory cat in selected)
            {
                if (token.IsCancellationRequested) break;
                Report(progress, "正在清理：" + cat.Name + "...");

                if (cat.Kind == JunkItemKind.RecycleBin)
                {
                    int hr = SHEmptyRecycleBinW(IntPtr.Zero, cat.DriveLetter + "\\",
                        SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                    if (hr == 0)
                    {
                        res.FreedBytes += cat.TotalBytes;
                        res.DeletedFiles += Math.Max(1, cat.FileCount);
                    }
                    continue;
                }

                if (cat.Kind == JunkItemKind.FileList)
                {
                    foreach (string file in cat.TargetFiles)
                    {
                        if (token.IsCancellationRequested) break;
                        TryDeleteSingleFile(file, cutoff, res);
                    }
                    continue;
                }

                if (cat.Kind == JunkItemKind.FolderContents)
                {
                    foreach (string folder in cat.TargetFolders)
                    {
                        if (token.IsCancellationRequested) break;
                        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
                        CleanFolderContentsSafe(folder, cutoff, res, token);
                    }
                }
            }
            return res;
        }

        private static void AddFolderCategory(
            List<DiskJunkCategory> results,
            CancellationToken token,
            Action<string> progress,
            string id,
            string drive,
            string name,
            string desc,
            bool defaultChecked,
            string[] dirs,
            string filePattern = null)
        {
            if (token.IsCancellationRequested) return;
            Report(progress, "正在扫描 " + name + "...");

            var validDirs = new List<string>();
            var matchedFiles = new List<string>();
            long totalBytes = 0;
            int totalFiles = 0;

            foreach (string d in dirs)
            {
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                if (!string.IsNullOrEmpty(filePattern))
                {
                    try
                    {
                        foreach (string f in Directory.GetFiles(d, filePattern, SearchOption.TopDirectoryOnly))
                        {
                            try
                            {
                                long len = new FileInfo(f).Length;
                                matchedFiles.Add(f);
                                totalBytes += len;
                                totalFiles++;
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
                else
                {
                    int fc;
                    long sz = DiskSizeCalculator.ComputeDirectorySizeFast(d, token, out fc);
                    if (sz > 0 || fc > 0)
                    {
                        validDirs.Add(d);
                        totalBytes += sz;
                        totalFiles += fc;
                    }
                }
            }

            if (totalBytes <= 0 && totalFiles <= 0) return;

            var cat = new DiskJunkCategory
            {
                Id = id,
                DriveLetter = drive,
                Name = name,
                Description = desc,
                Kind = !string.IsNullOrEmpty(filePattern) ? JunkItemKind.FileList : JunkItemKind.FolderContents,
                CheckedByDefault = defaultChecked,
                TargetFolders = validDirs,
                TargetFiles = matchedFiles,
                TotalBytes = totalBytes,
                FileCount = totalFiles
            };
            results.Add(cat);
        }

        private static void CollectBrowserCacheDirs(string userDataRoot, List<string> target)
        {
            if (!Directory.Exists(userDataRoot)) return;
            string[] subCaches = { @"Cache\Cache_Data", "Cache", "Code Cache", "GPUCache", "Service Worker\\CacheStorage" };
            try
            {
                foreach (string profile in Directory.GetDirectories(userDataRoot))
                {
                    string name = Path.GetFileName(profile) ?? "";
                    if (!name.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                        !name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (string sc in subCaches)
                    {
                        string p = Path.Combine(profile, sc);
                        if (Directory.Exists(p)) target.Add(p);
                    }
                }
            }
            catch { }
        }

        private static void ScanDriveRedundantFiles(List<DiskJunkCategory> results, string drv, bool isSystemDrive, CancellationToken token)
        {
            var foundCacheDirs = new List<string>();
            var foundJunkFiles = new List<string>();
            long junkFilesBytes = 0;
            long cacheDirsBytes = 0;
            int cacheDirsFiles = 0;

            DateTime safeAgeCutoff = DateTime.Now.AddMinutes(-10);
            string root = drv + "\\";

            var skipTopDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "$recycle.bin", "system volume information", "windows", "recovery", "perflogs", "msocache", "boot", "config.msi"
            };

            // Stack of (path, depth) — bounded depth=4 keeps scan blazing fast & safe across huge drives
            var stack = new Stack<KeyValuePair<string, int>>();
            try
            {
                foreach (string top in Directory.GetDirectories(root))
                {
                    string leaf = Path.GetFileName(top) ?? "";
                    if (skipTopDirs.Contains(leaf)) continue;
                    // On C:\ skip Users (already covered by targeted system/browser scanners above) to avoid scanning user personal files
                    if (isSystemDrive && leaf.Equals("Users", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsReparsePoint(top)) continue;
                    stack.Push(new KeyValuePair<string, int>(top, 1));
                }
            }
            catch { }

            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested) return;
                KeyValuePair<string, int> cur = stack.Pop();
                string dir = cur.Key;
                int depth = cur.Value;

                string dirLeaf = Path.GetFileName(dir) ?? "";
                if (dirLeaf.StartsWith(".") || dirLeaf.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Match known safe app cache subdirectories (GPUCache, Code Cache, Crashpad, ShaderCache, etc.)
                if (depth >= 2 && CacheDirNames.Contains(dirLeaf))
                {
                    int fc;
                    long sz = DiskSizeCalculator.ComputeDirectorySizeFast(dir, token, out fc);
                    if (sz > 1024L * 1024L) // Only surface caches > 1 MB to keep list clean
                    {
                        foundCacheDirs.Add(dir);
                        cacheDirsBytes += sz;
                        cacheDirsFiles += fc;
                    }
                    continue; // Don't recurse inside already-captured cache dir
                }

                // Scan loose junk files in this directory
                try
                {
                    foreach (string file in Directory.GetFiles(dir))
                    {
                        if (token.IsCancellationRequested) return;
                        string fn = Path.GetFileName(file) ?? "";
                        string ext = Path.GetExtension(fn) ?? "";
                        if (JunkExtensions.Contains(ext) || JunkFileNames.Contains(fn))
                        {
                            try
                            {
                                var fi = new FileInfo(file);
                                if (fi.LastWriteTime < safeAgeCutoff && fi.Length > 0)
                                {
                                    foundJunkFiles.Add(file);
                                    junkFilesBytes += fi.Length;
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }

                if (depth < 4)
                {
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(dir))
                        {
                            if (IsReparsePoint(sub)) continue;
                            stack.Push(new KeyValuePair<string, int>(sub, depth + 1));
                        }
                    }
                    catch { }
                }
            }

            if (foundCacheDirs.Count > 0 && cacheDirsBytes > 0)
            {
                results.Add(new DiskJunkCategory
                {
                    Id = "DRV_CACHE_" + drv,
                    DriveLetter = drv,
                    Name = drv + " 盘网页与崩溃缓存目录 (" + foundCacheDirs.Count + " 处)",
                    Description = "[安全推荐] 仅含 webcache / GPUCache / Code Cache / Crashpad（已排除游戏着色器缓存）",
                    Kind = JunkItemKind.FolderContents,
                    CheckedByDefault = true,
                    TargetFolders = foundCacheDirs,
                    TotalBytes = cacheDirsBytes,
                    FileCount = cacheDirsFiles
                });
            }

            if (foundJunkFiles.Count > 0 && junkFilesBytes > 0)
            {
                results.Add(new DiskJunkCategory
                {
                    Id = "DRV_JUNK_" + drv,
                    DriveLetter = drv,
                    Name = drv + " 盘临时与崩溃转储文件",
                    Description = "[安全推荐] 散落的 .tmp / .dmp / .mdmp / Thumbs.db（已跳过近10分钟活跃文件）",
                    Kind = JunkItemKind.FileList,
                    CheckedByDefault = true,
                    TargetFiles = foundJunkFiles,
                    TotalBytes = junkFilesBytes,
                    FileCount = foundJunkFiles.Count
                });
            }
        }

        private static bool IsReparsePoint(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch { return true; }
        }

        private static void TryDeleteSingleFile(string file, DateTime cutoff, DiskCleanResult res)
        {
            try
            {
                if (!File.Exists(file)) return;
                var fi = new FileInfo(file);
                if (fi.LastWriteTime > cutoff) { res.SkippedInUse++; return; }
                long len = fi.Length;
                fi.Attributes = FileAttributes.Normal;
                fi.Delete();
                res.FreedBytes += len;
                res.DeletedFiles++;
            }
            catch
            {
                res.SkippedInUse++;
            }
        }

        private static void CleanFolderContentsSafe(string folder, DateTime cutoff, DiskCleanResult res, CancellationToken token)
        {
            try
            {
                foreach (string file in Directory.GetFiles(folder))
                {
                    if (token.IsCancellationRequested) return;
                    TryDeleteSingleFile(file, cutoff, res);
                }
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    if (token.IsCancellationRequested) return;
                    if (IsReparsePoint(sub)) continue;
                    CleanFolderContentsSafe(sub, cutoff, res, token);
                    try
                    {
                        if (Directory.GetFileSystemEntries(sub).Length == 0)
                            Directory.Delete(sub, false);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void Report(Action<string> cb, string msg)
        {
            if (cb != null) cb(msg);
        }
    }
}

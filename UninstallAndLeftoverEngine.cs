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
    public class RemovalResult
    {
        public int DeletedCount { get; set; }
        public int ScheduledRebootCount { get; set; }
        public int FailedCount { get; set; }
        public List<string> Errors { get; set; }

        public RemovalResult()
        {
            Errors = new List<string>();
        }
    }

    public static class UninstallAndLeftoverEngine
    {
        private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;
        private const uint TH32CS_SNAPPROCESS = 0x00000002;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, int dwFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public static List<RunningAppProcess> FindRunningProcessesForApp(InstalledApp app)
        {
            var matches = new List<RunningAppProcess>();
            if (app == null || app.RelatedPaths.Count == 0) return matches;

            string winDir = SafePathHelper.NormalizeDir(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            int selfPid = Process.GetCurrentProcess().Id;

            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == selfPid || p.Id <= 4) continue;
                    string exePath = TryGetProcessPath(p.Id);
                    if (string.IsNullOrEmpty(exePath)) continue;
                    string normExe = SafePathHelper.NormalizeDir(exePath);
                    if (!string.IsNullOrEmpty(winDir) && normExe.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (PathSizeEntry rp in app.RelatedPaths)
                    {
                        if (!string.IsNullOrEmpty(rp.Path) && SafePathHelper.IsSubPathOf(normExe, rp.Path))
                        {
                            matches.Add(new RunningAppProcess
                            {
                                Pid = p.Id,
                                Name = p.ProcessName,
                                ExePath = normExe
                            });
                            break;
                        }
                    }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            return matches;
        }

        public static int TerminateProcesses(List<RunningAppProcess> procs)
        {
            int killed = 0;
            if (procs == null) return 0;
            foreach (RunningAppProcess rp in procs)
            {
                try
                {
                    using (Process p = Process.GetProcessById(rp.Pid))
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                        killed++;
                    }
                }
                catch { }
            }
            return killed;
        }

        private static string TryGetProcessPath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                if (QueryFullProcessImageNameW(h, 0, sb, ref len))
                    return sb.ToString(0, len);
                return "";
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static bool RunUninstallerAndWait(InstalledApp app, out string errorMsg)
        {
            return RunUninstallerAndWait(app, false, out errorMsg);
        }

        public static bool RunUninstallerAndWait(InstalledApp app, bool preferQuiet, out string errorMsg)
        {
            errorMsg = "";
            if (app == null) { errorMsg = "未选择程序"; return false; }

            if (app.SourceType == AppSourceType.MicrosoftStore && !string.IsNullOrEmpty(app.PackageFullName))
            {
                try
                {
                    var psi = new ProcessStartInfo();
                    psi.FileName = "powershell.exe";
                    psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"Remove-AppxPackage '" + app.PackageFullName + "'\"";
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit();
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    errorMsg = ex.Message;
                    return false;
                }
            }

            string cmd;
            if (preferQuiet && !string.IsNullOrWhiteSpace(app.QuietUninstallString))
                cmd = app.QuietUninstallString;
            else
                cmd = !string.IsNullOrEmpty(app.UninstallString) ? app.UninstallString : app.QuietUninstallString;

            if (string.IsNullOrWhiteSpace(cmd))
            {
                errorMsg = "该程序没有原厂卸载命令，请使用“强制清理”功能。";
                return false;
            }

            try
            {
                string fileName, arguments;
                SplitCommandLine(cmd, out fileName, out arguments);

                var psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = true;

                using (Process proc = Process.Start(psi))
                {
                    if (proc != null)
                    {
                        WaitForProcessTree(proc);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
                return false;
            }
        }

        public static List<LeftoverItem> ScanLeftoversBatch(List<InstalledApp> apps)
        {
            var merged = new List<LeftoverItem>();
            if (apps == null || apps.Count == 0) return merged;
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (InstalledApp app in apps)
            {
                List<LeftoverItem> items = ScanLeftovers(app);
                foreach (LeftoverItem item in items)
                {
                    string key = item.Kind + "|" + item.Path;
                    if (seenKeys.Add(key))
                    {
                        if (apps.Count > 1)
                            item.Category = "[" + app.DisplayName + "] " + item.Category;
                        merged.Add(item);
                    }
                }
            }
            return merged;
        }

        public static List<RunningAppProcess> FindRunningProcessesForApps(List<InstalledApp> apps)
        {
            var all = new List<RunningAppProcess>();
            if (apps == null) return all;
            var seenPids = new HashSet<int>();
            foreach (InstalledApp app in apps)
            {
                foreach (RunningAppProcess rp in FindRunningProcessesForApp(app))
                {
                    if (seenPids.Add(rp.Pid))
                        all.Add(rp);
                }
            }
            return all;
        }

        private static void WaitForProcessTree(Process root)
        {
            int rootPid = root.Id;
            try { root.WaitForExit(); } catch { }

            // Wait briefly for any spawned child uninstaller processes (like NSIS/Inno/MSI child stubs)
            for (int round = 0; round < 60; round++)
            {
                List<int> children = GetChildPids(rootPid);
                if (children.Count == 0) break;
                foreach (int pid in children)
                {
                    try
                    {
                        using (Process cp = Process.GetProcessById(pid))
                        {
                            cp.WaitForExit(3000);
                        }
                    }
                    catch { }
                }
                Thread.Sleep(300);
            }
        }

        private static List<int> GetChildPids(int parentPid)
        {
            var result = new List<int>();
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return result;
            try
            {
                PROCESSENTRY32W entry = new PROCESSENTRY32W();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (Process32FirstW(snap, ref entry))
                {
                    do
                    {
                        if ((int)entry.th32ParentProcessID == parentPid)
                            result.Add((int)entry.th32ProcessID);
                    }
                    while (Process32NextW(snap, ref entry));
                }
            }
            finally
            {
                CloseHandle(snap);
            }
            return result;
        }

        public static List<LeftoverItem> ScanLeftovers(InstalledApp app)
        {
            var items = new List<LeftoverItem>();
            if (app == null) return items;

            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. All associated install / game / component directories still existing
            foreach (PathSizeEntry rp in app.RelatedPaths)
            {
                string norm = SafePathHelper.NormalizeDir(rp.Path);
                if (!string.IsNullOrEmpty(norm) && SafePathHelper.IsSafeAppDirectory(norm) && Directory.Exists(norm))
                {
                    if (seenDirs.Add(norm))
                    {
                        int fc;
                        long sz = DiskSizeCalculator.ComputeDirectorySizeFast(norm, CancellationToken.None, out fc);
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverKind.Directory,
                            Path = norm,
                            Category = rp.Label,
                            SizeBytes = sz,
                            CheckedByDefault = true
                        });
                    }
                }
            }

            // 2. AppData / ProgramData folders (direct match + 2-level Publisher\App match)
            List<string> searchTokens = BuildMatchTokens(app.DisplayName);
            List<string> vendorTokens = BuildVendorTokens(app.Publisher);
            string[] dataRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
            };

            foreach (string root in dataRoots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        string leaf = Path.GetFileName(dir);
                        if (string.IsNullOrEmpty(leaf) || leaf.Length < 3) continue;
                        if (IsExactTokenMatch(leaf, searchTokens))
                        {
                            string norm = SafePathHelper.NormalizeDir(dir);
                            if (SafePathHelper.IsSafeAppDirectory(norm) && seenDirs.Add(norm))
                            {
                                int fc;
                                long sz = DiskSizeCalculator.ComputeDirectorySizeFast(norm, CancellationToken.None, out fc);
                                items.Add(new LeftoverItem
                                {
                                    Kind = LeftoverKind.Directory,
                                    Path = norm,
                                    Category = "用户/程序数据残留",
                                    SizeBytes = sz,
                                    CheckedByDefault = false
                                });
                            }
                        }
                        else if (IsExactTokenMatch(leaf, vendorTokens))
                        {
                            // Safe 2-level scan: only match specific app subfolder inside Vendor folder
                            try
                            {
                                foreach (string sub in Directory.GetDirectories(dir))
                                {
                                    string subLeaf = Path.GetFileName(sub);
                                    if (!string.IsNullOrEmpty(subLeaf) && IsExactTokenMatch(subLeaf, searchTokens))
                                    {
                                        string norm = SafePathHelper.NormalizeDir(sub);
                                        if (SafePathHelper.IsSafeAppDirectory(norm) && seenDirs.Add(norm))
                                        {
                                            int fc;
                                            long sz = DiskSizeCalculator.ComputeDirectorySizeFast(norm, CancellationToken.None, out fc);
                                            items.Add(new LeftoverItem
                                            {
                                                Kind = LeftoverKind.Directory,
                                                Path = norm,
                                                Category = "厂商子目录数据残留",
                                                SizeBytes = sz,
                                                CheckedByDefault = false
                                            });
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // 3. Desktop & Start Menu shortcuts matching app name
            string[] shortcutRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            };

            foreach (string sRoot in shortcutRoots)
            {
                if (string.IsNullOrEmpty(sRoot) || !Directory.Exists(sRoot)) continue;
                try
                {
                    foreach (string lnk in Directory.GetFiles(sRoot, "*.lnk", SearchOption.AllDirectories))
                    {
                        string fn = Path.GetFileNameWithoutExtension(lnk);
                        if (!string.IsNullOrEmpty(fn) && IsExactTokenMatch(fn, searchTokens))
                        {
                            long sz = 0;
                            try { sz = new FileInfo(lnk).Length; } catch { }
                            items.Add(new LeftoverItem
                            {
                                Kind = LeftoverKind.Shortcut,
                                Path = lnk,
                                Category = "快捷方式残留",
                                SizeBytes = sz,
                                CheckedByDefault = true
                            });
                        }
                    }
                }
                catch { }
            }

            // 4. Uninstall Registry Key (if still present)
            var seenReg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(app.RegistryHive) && !string.IsNullOrEmpty(app.RegistryKeyPath))
            {
                if (RegistryKeyExists(app.RegistryHive, app.RegistryKeyPath, app.RegistryIs64Bit))
                {
                    string full = app.RegistryHive + "\\" + app.RegistryKeyPath;
                    seenReg.Add(full);
                    items.Add(new LeftoverItem
                    {
                        Kind = LeftoverKind.RegistryKey,
                        Path = full,
                        Category = "卸载注册表项",
                        SizeBytes = 0,
                        CheckedByDefault = true,
                        RegistryHive = app.RegistryHive,
                        RegistrySubKey = app.RegistryKeyPath,
                        RegistryIs64Bit = app.RegistryIs64Bit
                    });
                }
            }

            // 5. Software\<App> and Software\<Publisher>\<App> across HKCU & HKLM (64/32)
            ScanSoftwareRegKeys(items, seenReg, "HKCU", true, searchTokens, vendorTokens);
            ScanSoftwareRegKeys(items, seenReg, "HKLM", true, searchTokens, vendorTokens);
            ScanSoftwareRegKeys(items, seenReg, "HKLM", false, searchTokens, vendorTokens);

            // 6. Startup entries (Run / RunOnce) pointing to app directory or matching app name
            ScanStartupRegistryValues(items, app, searchTokens);

            // 7. Scheduled Tasks pointing to app directory or matching app name
            ScanScheduledTasks(items, app, searchTokens);

            return items;
        }

        private static void ScanSoftwareRegKeys(
            List<LeftoverItem> items,
            HashSet<string> seenReg,
            string hiveName,
            bool is64,
            List<string> appTokens,
            List<string> vendorTokens)
        {
            foreach (string tok in appTokens)
            {
                if (tok.Length < 4) continue;
                string sub = @"Software\" + tok;
                string full = hiveName + (is64 ? "" : "(32)") + "\\" + sub;
                if (seenReg.Contains(full)) continue;
                if (RegistryKeyExists(hiveName, sub, is64))
                {
                    seenReg.Add(full);
                    items.Add(new LeftoverItem
                    {
                        Kind = LeftoverKind.RegistryKey,
                        Path = full,
                        Category = "软件注册表配置",
                        SizeBytes = 0,
                        CheckedByDefault = false,
                        RegistryHive = hiveName,
                        RegistrySubKey = sub,
                        RegistryIs64Bit = is64
                    });
                }
            }

            foreach (string vendor in vendorTokens)
            {
                if (vendor.Length < 3) continue;
                foreach (string tok in appTokens)
                {
                    if (tok.Length < 3) continue;
                    string sub = @"Software\" + vendor + "\\" + tok;
                    string full = hiveName + (is64 ? "" : "(32)") + "\\" + sub;
                    if (seenReg.Contains(full)) continue;
                    if (RegistryKeyExists(hiveName, sub, is64))
                    {
                        seenReg.Add(full);
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverKind.RegistryKey,
                            Path = full,
                            Category = "厂商子项注册表",
                            SizeBytes = 0,
                            CheckedByDefault = false,
                            RegistryHive = hiveName,
                            RegistrySubKey = sub,
                            RegistryIs64Bit = is64
                        });
                    }
                }
            }
        }

        private static void ScanStartupRegistryValues(List<LeftoverItem> items, InstalledApp app, List<string> searchTokens)
        {
            string[] runSubKeys =
            {
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                @"Software\Microsoft\Windows\CurrentVersion\RunOnce"
            };

            var scopes = new[]
            {
                new { Hive = "HKCU", Is64 = true },
                new { Hive = "HKLM", Is64 = true },
                new { Hive = "HKLM", Is64 = false }
            };

            foreach (var sc in scopes)
            {
                foreach (string sub in runSubKeys)
                {
                    try
                    {
                        RegistryHive hive = sc.Hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                        RegistryView view = sc.Is64 ? RegistryView.Registry64 : RegistryView.Registry32;
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                        using (RegistryKey rk = baseKey.OpenSubKey(sub))
                        {
                            if (rk == null) continue;
                            foreach (string valName in rk.GetValueNames())
                            {
                                object valObj = rk.GetValue(valName);
                                string valStr = valObj != null ? valObj.ToString() : "";
                                bool matched = false;

                                if (IsExactTokenMatch(valName, searchTokens))
                                    matched = true;
                                else if (!string.IsNullOrEmpty(valStr))
                                {
                                    string exe = SafePathHelper.ExtractExePath(valStr);
                                    if (!string.IsNullOrEmpty(exe))
                                    {
                                        foreach (PathSizeEntry rp in app.RelatedPaths)
                                        {
                                            if (!string.IsNullOrEmpty(rp.Path) && SafePathHelper.IsSubPathOf(exe, rp.Path))
                                            {
                                                matched = true;
                                                break;
                                            }
                                        }
                                    }
                                }

                                if (matched)
                                {
                                    items.Add(new LeftoverItem
                                    {
                                        Kind = LeftoverKind.RegistryValue,
                                        Path = string.Format("{0}\\{1} -> [{2}] = {3}", sc.Hive, sub, valName, valStr),
                                        Category = "开机自启动项",
                                        SizeBytes = 0,
                                        CheckedByDefault = true,
                                        RegistryHive = sc.Hive,
                                        RegistrySubKey = sub,
                                        RegistryValueName = valName,
                                        RegistryIs64Bit = sc.Is64
                                    });
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        private static void ScanScheduledTasks(List<LeftoverItem> items, InstalledApp app, List<string> searchTokens)
        {
            string tasksRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks");
            if (!Directory.Exists(tasksRoot)) return;

            try
            {
                ScanTasksDir(tasksRoot, tasksRoot, items, app, searchTokens);
            }
            catch { }
        }

        private static void ScanTasksDir(string root, string current, List<LeftoverItem> items, InstalledApp app, List<string> searchTokens)
        {
            try
            {
                foreach (string file in Directory.GetFiles(current))
                {
                    string rel = file.Substring(root.Length);
                    if (!rel.StartsWith("\\")) rel = "\\" + rel;
                    // Never touch built-in Microsoft Windows OS tasks
                    if (rel.StartsWith("\\Microsoft\\Windows\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string fn = Path.GetFileName(file);
                    bool matched = IsExactTokenMatch(fn, searchTokens);

                    if (!matched && app.RelatedPaths.Count > 0)
                    {
                        try
                        {
                            string xml = File.ReadAllText(file);
                            foreach (PathSizeEntry rp in app.RelatedPaths)
                            {
                                if (!string.IsNullOrEmpty(rp.Path) && xml.IndexOf(rp.Path, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    matched = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }

                    if (matched)
                    {
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverKind.ScheduledTask,
                            Path = rel,
                            Category = "Windows 计划任务",
                            SizeBytes = 0,
                            CheckedByDefault = true,
                            TaskName = rel
                        });
                    }
                }

                foreach (string sub in Directory.GetDirectories(current))
                {
                    string relDir = sub.Substring(root.Length);
                    if (relDir.StartsWith("\\Microsoft\\Windows", StringComparison.OrdinalIgnoreCase))
                        continue;
                    ScanTasksDir(root, sub, items, app, searchTokens);
                }
            }
            catch { }
        }

        public static RemovalResult DeleteLeftovers(List<LeftoverItem> items)
        {
            return DeleteLeftovers(items, false, true);
        }

        public static RemovalResult DeleteLeftovers(List<LeftoverItem> items, bool useRecycleBin, bool backupRegistry)
        {
            var res = new RemovalResult();
            foreach (LeftoverItem item in items)
            {
                try
                {
                    if (item.Kind == LeftoverKind.RegistryKey)
                    {
                        if (backupRegistry)
                            SafetyHelper.BackupRegistryKey(item.RegistryHive, item.RegistrySubKey, item.RegistryIs64Bit);
                        if (DeleteRegistryKeyTree(item.RegistryHive, item.RegistrySubKey, item.RegistryIs64Bit))
                            res.DeletedCount++;
                        else
                        {
                            res.FailedCount++;
                            res.Errors.Add("无法删除注册表项 (可能需要管理员权限): " + item.Path);
                        }
                    }
                    else if (item.Kind == LeftoverKind.RegistryValue)
                    {
                        if (backupRegistry)
                            SafetyHelper.BackupRegistryKey(item.RegistryHive, item.RegistrySubKey, item.RegistryIs64Bit);
                        if (DeleteRegistryValue(item.RegistryHive, item.RegistrySubKey, item.RegistryValueName, item.RegistryIs64Bit))
                            res.DeletedCount++;
                        else
                        {
                            res.FailedCount++;
                            res.Errors.Add("无法删除自启动项 (可能需要管理员权限): " + item.Path);
                        }
                    }
                    else if (item.Kind == LeftoverKind.ScheduledTask)
                    {
                        if (DeleteScheduledTask(item.TaskName))
                            res.DeletedCount++;
                        else
                        {
                            res.FailedCount++;
                            res.Errors.Add("无法删除计划任务 (可能需要管理员权限): " + item.TaskName);
                        }
                    }
                    else if (item.Kind == LeftoverKind.File || item.Kind == LeftoverKind.Shortcut)
                    {
                        if (!File.Exists(item.Path)) { res.DeletedCount++; continue; }
                        if (useRecycleBin && SafetyHelper.SendToRecycleBin(item.Path))
                        {
                            res.DeletedCount++;
                            continue;
                        }
                        try
                        {
                            File.SetAttributes(item.Path, FileAttributes.Normal);
                            File.Delete(item.Path);
                            res.DeletedCount++;
                        }
                        catch
                        {
                            if (MoveFileExW(item.Path, null, MOVEFILE_DELAY_UNTIL_REBOOT))
                                res.ScheduledRebootCount++;
                            else
                            {
                                res.FailedCount++;
                                res.Errors.Add("无法删除文件: " + item.Path);
                            }
                        }
                    }
                    else if (item.Kind == LeftoverKind.Directory)
                    {
                        if (!SafePathHelper.IsSafeAppDirectory(item.Path))
                        {
                            res.FailedCount++;
                            res.Errors.Add("安全保护已阻止删除受保护目录: " + item.Path);
                            continue;
                        }
                        if (!Directory.Exists(item.Path)) { res.DeletedCount++; continue; }
                        if (useRecycleBin && SafetyHelper.SendToRecycleBin(item.Path))
                        {
                            res.DeletedCount++;
                            continue;
                        }
                        try
                        {
                            DeleteDirectoryForce(item.Path);
                            res.DeletedCount++;
                        }
                        catch
                        {
                            if (MoveFileExW(item.Path, null, MOVEFILE_DELAY_UNTIL_REBOOT))
                                res.ScheduledRebootCount++;
                            else
                            {
                                res.FailedCount++;
                                res.Errors.Add("目录被占用或权限不足，已尝试标记重启删除失败: " + item.Path);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    res.FailedCount++;
                    res.Errors.Add(item.Path + " -> " + ex.Message);
                }
            }
            return res;
        }

        public static bool DeleteRegistryKeyTree(string hiveName, string subKey, bool is64Bit)
        {
            try
            {
                RegistryHive hive = hiveName == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = is64Bit ? RegistryView.Registry64 : RegistryView.Registry32;
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                {
                    baseKey.DeleteSubKeyTree(subKey, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool DeleteRegistryValue(string hiveName, string subKey, string valueName, bool is64Bit)
        {
            try
            {
                RegistryHive hive = hiveName == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = is64Bit ? RegistryView.Registry64 : RegistryView.Registry32;
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey rk = baseKey.OpenSubKey(subKey, true))
                {
                    if (rk == null) return true;
                    rk.DeleteValue(valueName, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool DeleteScheduledTask(string taskName)
        {
            if (string.IsNullOrWhiteSpace(taskName)) return false;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = "/Delete /TN \"" + taskName + "\" /F",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(8000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static List<string> BuildVendorTokens(string publisher)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(publisher)) return tokens;
            string clean = publisher.Trim();
            tokens.Add(clean);
            string[] suffixes = { ", Inc.", " Inc.", ", Ltd.", " Ltd.", " Co., Ltd.", " Corporation", " Corp.", " LLC", " GmbH" };
            foreach (string s in suffixes)
            {
                if (clean.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                {
                    string trimmed = clean.Substring(0, clean.Length - s.Length).Trim();
                    if (trimmed.Length >= 3) tokens.Add(trimmed);
                }
            }
            if (clean.IndexOf("Tencent", StringComparison.OrdinalIgnoreCase) >= 0 || clean.Contains("腾讯"))
                tokens.Add("Tencent");
            if (clean.IndexOf("Riot", StringComparison.OrdinalIgnoreCase) >= 0)
                tokens.Add("Riot Games");
            return tokens.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void JumpToRegistry(InstalledApp app)
        {
            if (app == null || string.IsNullOrEmpty(app.RegistryKeyPath)) return;
            string rootName = app.RegistryHive == "HKCU" ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE";
            string fullPath = rootName + "\\" + app.RegistryKeyPath;
            if (!app.RegistryIs64Bit && app.RegistryHive == "HKLM" &&
                fullPath.IndexOf("WOW6432Node", StringComparison.OrdinalIgnoreCase) < 0)
            {
                fullPath = fullPath.Replace(@"HKEY_LOCAL_MACHINE\SOFTWARE\", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\");
            }

            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                {
                    if (k != null) k.SetValue("LastKey", "计算机\\" + fullPath, RegistryValueKind.String);
                }
                Process.Start(new ProcessStartInfo("regedit.exe") { UseShellExecute = true });
            }
            catch { }
        }

        public static void ExportHtmlReport(List<InstalledApp> apps, string outputPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>TurtleClean · 小龟卸载 报告</title>");
            sb.AppendLine("<style>body{font-family:'Segoe UI','Microsoft YaHei',sans-serif;margin:24px;background:#f8fafc;color:#0f172a;}");
            sb.AppendLine("table{border-collapse:collapse;width:100%;background:#fff;box-shadow:0 1px 3px rgba(0,0,0,.1);}th,td{padding:8px 12px;border-bottom:1px solid #e2e8f0;text-align:left;font-size:13px;}");
            sb.AppendLine("th{background:#1e293b;color:#fff;} .mismatch{color:#dc2626;font-weight:bold;}</style></head><body>");
            sb.AppendFormat("<h2>TurtleClean · 小龟卸载 报告 ({0} 个程序，生成于 {1})</h2>", apps.Count, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("<table><tr><th>程序名称</th><th>来源</th><th>实际磁盘大小</th><th>注册表记录大小</th><th>版本</th><th>安装路径</th></tr>");
            foreach (InstalledApp a in apps)
            {
                string cls = a.HasSizeMismatch ? " class=\"mismatch\"" : "";
                sb.AppendFormat("<tr><td>{0}</td><td>{1}</td><td{2}>{3}</td><td>{4}</td><td>{5}</td><td>{6}</td></tr>\r\n",
                    HtmlEsc(a.DisplayName),
                    HtmlEsc(a.GetSourceCategoryName()),
                    cls,
                    HtmlEsc(a.SizeCalculated ? FormatHelper.FormatBytes(a.ActualDiskBytes) : "未计算"),
                    HtmlEsc(a.RegistryEstimatedBytes > 0 ? FormatHelper.FormatBytes(a.RegistryEstimatedBytes) : "-"),
                    HtmlEsc(a.Version),
                    HtmlEsc(a.InstallLocation));
            }
            sb.AppendLine("</table></body></html>");
            File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
        }

        private static string HtmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private static void DeleteDirectoryForce(string path)
        {
            var di = new DirectoryInfo(path);
            foreach (FileInfo fi in di.GetFiles("*", SearchOption.AllDirectories))
            {
                try { fi.Attributes = FileAttributes.Normal; } catch { }
            }
            Directory.Delete(path, true);
        }

        private static bool RegistryKeyExists(string hiveName, string subKey, bool is64Bit)
        {
            try
            {
                RegistryHive hive = hiveName == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = is64Bit ? RegistryView.Registry64 : RegistryView.Registry32;
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey k = baseKey.OpenSubKey(subKey))
                {
                    return k != null;
                }
            }
            catch { return false; }
        }

        private static List<string> BuildMatchTokens(string displayName)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(displayName)) return tokens;
            string clean = displayName.Trim();
            tokens.Add(clean);
            int paren = clean.IndexOf('(');
            if (paren > 3) tokens.Add(clean.Substring(0, paren).Trim());
            if (clean.IndexOf("VALORANT", StringComparison.OrdinalIgnoreCase) >= 0 || clean.Contains("无畏契约"))
                tokens.Add("VALORANT");
            return tokens.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool IsExactTokenMatch(string candidate, List<string> tokens)
        {
            foreach (string t in tokens)
            {
                if (t.Length < 4) continue;
                if (candidate.Equals(t, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static void SplitCommandLine(string cmd, out string fileName, out string arguments)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                if (end > 1)
                {
                    fileName = cmd.Substring(1, end - 1);
                    arguments = cmd.Substring(end + 1).Trim();
                    return;
                }
            }
            string lower = cmd.ToLowerInvariant();
            int exeIdx = lower.IndexOf(".exe", StringComparison.Ordinal);
            if (exeIdx > 0)
            {
                fileName = cmd.Substring(0, exeIdx + 4).Trim('"');
                arguments = cmd.Substring(exeIdx + 4).Trim();
                return;
            }
            int sp = cmd.IndexOf(' ');
            if (sp > 0)
            {
                fileName = cmd.Substring(0, sp);
                arguments = cmd.Substring(sp + 1).Trim();
            }
            else
            {
                fileName = cmd;
                arguments = "";
            }
        }
    }
}

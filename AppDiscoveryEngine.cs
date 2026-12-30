using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GeekPlus
{
    public class DiscoveryOptions
    {
        public bool IncludeSystemComponents { get; set; }
        public bool IncludeStoreApps { get; set; }
        public List<string> CustomPortableRoots { get; set; }

        public DiscoveryOptions()
        {
            CustomPortableRoots = new List<string>();
            IncludeStoreApps = true;
        }
    }

    public class AppDiscoveryEngine
    {
        public List<InstalledApp> DiscoverAll(DiscoveryOptions options, Action<string> progressCallback)
        {
            var results = new List<InstalledApp>();

            Report(progressCallback, "正在扫描 64/32 位注册表卸载项...");
            ScanRegistryUninstall(results, RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM", "64位", options);
            ScanRegistryUninstall(results, RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM", "32位", options);
            ScanRegistryUninstall(results, RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU", "当前用户", options);
            ScanRegistryUninstall(results, RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU", "当前用户(32位)", options);

            Report(progressCallback, "正在扫描 Riot / 无畏契约 真实目录...");
            ScanRiotGames(results);

            Report(progressCallback, "正在扫描 WeGame / 腾讯游戏...");
            ScanWeGameApps(results);

            Report(progressCallback, "正在扫描 Steam 游戏库...");
            ScanSteamGames(results);

            Report(progressCallback, "正在扫描 Epic Games 清单...");
            ScanEpicGames(results);

            if (options != null && options.CustomPortableRoots != null && options.CustomPortableRoots.Count > 0)
            {
                Report(progressCallback, "正在扫描自定义绿色软件目录...");
                ScanPortableRoots(results, options.CustomPortableRoots);
            }

            if (options != null && options.IncludeStoreApps)
            {
                Report(progressCallback, "正在扫描 Microsoft Store (UWP) 应用...");
                ScanMicrosoftStoreApps(results);
            }

            Report(progressCallback, "正在关联真实安装目录并去重...");
            EnrichAndResolvePaths(results);
            DeduplicateSameInstallLocation(results);

            return results.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private void Report(Action<string> cb, string msg)
        {
            if (cb != null) cb(msg);
        }

        private void ScanRegistryUninstall(
            List<InstalledApp> list,
            RegistryHive hive,
            RegistryView view,
            string hiveName,
            string archLabel,
            DiscoveryOptions options)
        {
            const string uninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey uninstallKey = baseKey.OpenSubKey(uninstallPath))
                {
                    if (uninstallKey == null) return;
                    string[] subNames = uninstallKey.GetSubKeyNames();
                    foreach (string sub in subNames)
                    {
                        try
                        {
                            using (RegistryKey sk = uninstallKey.OpenSubKey(sub))
                            {
                                if (sk == null) continue;
                                string displayName = GetRegString(sk, "DisplayName");
                                if (string.IsNullOrWhiteSpace(displayName)) continue;

                                int sysComp = GetRegInt(sk, "SystemComponent");
                                string parentKey = GetRegString(sk, "ParentKeyName");
                                string releaseType = GetRegString(sk, "ReleaseType");
                                bool isSys = (sysComp == 1) ||
                                             !string.IsNullOrEmpty(parentKey) ||
                                             string.Equals(releaseType, "Update", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(releaseType, "Security Update", StringComparison.OrdinalIgnoreCase);

                                if (isSys && (options == null || !options.IncludeSystemComponents))
                                    continue;

                                string uninstallStr = GetRegString(sk, "UninstallString");
                                string quietUninstallStr = GetRegString(sk, "QuietUninstallString");
                                if (string.IsNullOrWhiteSpace(uninstallStr) && string.IsNullOrWhiteSpace(quietUninstallStr) && isSys)
                                    continue;

                                var app = new InstalledApp();
                                app.Id = hiveName + "_" + (view == RegistryView.Registry64 ? "64_" : "32_") + sub;
                                app.DisplayName = displayName.Trim();
                                app.Publisher = GetRegString(sk, "Publisher").Trim();
                                app.Version = GetRegString(sk, "DisplayVersion").Trim();
                                app.InstallDate = FormatHelper.NormalizeDate(GetRegString(sk, "InstallDate"));
                                app.SourceType = AppSourceType.RegistryDesktop;
                                app.SourceLabel = hiveName + " (" + archLabel + ")";
                                app.Architecture = archLabel;
                                app.IsSystemComponent = isSys;
                                app.IsWindowsInstaller = GetRegInt(sk, "WindowsInstaller") == 1;
                                app.RegistryHive = hiveName;
                                app.RegistryKeyPath = uninstallPath + "\\" + sub;
                                app.RegistryIs64Bit = (view == RegistryView.Registry64);
                                app.InstallLocation = SafePathHelper.NormalizeDir(GetRegString(sk, "InstallLocation"));
                                app.UninstallString = uninstallStr;
                                app.QuietUninstallString = quietUninstallStr;
                                app.ModifyPath = GetRegString(sk, "ModifyPath");
                                app.DisplayIcon = GetRegString(sk, "DisplayIcon");
                                app.HelpLink = GetRegString(sk, "URLInfoAbout");
                                if (string.IsNullOrEmpty(app.HelpLink))
                                    app.HelpLink = GetRegString(sk, "HelpLink");

                                long estKb = GetRegLong(sk, "EstimatedSize");
                                if (estKb > 0) app.RegistryEstimatedBytes = estKb * 1024L;

                                // Detect if this registry entry already exists (dedup identical key in WOW64/HKCU)
                                InstalledApp existing = FindByNameOrKey(list, app.DisplayName, app.InstallLocation);
                                if (existing != null)
                                {
                                    MergeAppInfo(existing, app);
                                }
                                else
                                {
                                    list.Add(app);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private void ScanRiotGames(List<InstalledApp> list)
        {
            var foundProducts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 1. Parse ProgramData\Riot Games\Metadata\*\*.product_settings.yaml
            string riotMetaRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "Metadata");
            if (Directory.Exists(riotMetaRoot))
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(riotMetaRoot))
                    {
                        foreach (string yaml in Directory.GetFiles(dir, "*.yaml"))
                        {
                            try
                            {
                                string text = File.ReadAllText(yaml, Encoding.UTF8);
                                Match m = Regex.Match(text, @"product_install_full_path\s*:\s*""?([^""\r\n]+)""?", RegexOptions.IgnoreCase);
                                if (m.Success)
                                {
                                    string p = SafePathHelper.NormalizeDir(m.Groups[1].Value.Replace("\\\\", "\\").Replace("/", "\\"));
                                    if (Directory.Exists(p))
                                    {
                                        string folderName = Path.GetFileName(dir);
                                        string gameName = MapRiotProductName(folderName, p);
                                        foundProducts[gameName] = p;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // 2. Parse RiotClientInstalls.json for Riot Client path
            string riotClientPath = "";
            string riotJson = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "RiotClientInstalls.json");
            if (File.Exists(riotJson))
            {
                try
                {
                    string json = File.ReadAllText(riotJson, Encoding.UTF8);
                    Match m = Regex.Match(json, @"""rc_live""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
                    if (!m.Success) m = Regex.Match(json, @"""rc_default""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        string exe = m.Groups[1].Value.Replace("\\\\", "\\").Replace("/", "\\");
                        if (File.Exists(exe)) riotClientPath = Path.GetDirectoryName(exe);
                    }
                }
                catch { }
            }

            // 3. Fallback scan: <Drive>:\Riot Games\VALORANT etc.
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string riotDir = Path.Combine(d.RootDirectory.FullName, "Riot Games");
                    if (Directory.Exists(riotDir))
                    {
                        foreach (string sub in Directory.GetDirectories(riotDir))
                        {
                            string name = Path.GetFileName(sub);
                            if (string.IsNullOrEmpty(name)) continue;
                            if (name.Equals("Riot Client", StringComparison.OrdinalIgnoreCase))
                            {
                                if (string.IsNullOrEmpty(riotClientPath)) riotClientPath = sub;
                                continue;
                            }
                            string gameName = MapRiotProductName(name, sub);
                            if (!foundProducts.ContainsKey(gameName))
                                foundProducts[gameName] = sub;
                        }
                    }
                }
            }
            catch { }

            string vanguardPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Riot Vanguard");

            foreach (KeyValuePair<string, string> kv in foundProducts)
            {
                string gameName = kv.Key;
                string gameDir = kv.Value;

                // Match existing registry entry (e.g. "VALORANT" or "无畏契约")
                InstalledApp match = list.FirstOrDefault(a =>
                    IsValorantMatch(a.DisplayName) && IsValorantMatch(gameName) ||
                    a.DisplayName.Equals(gameName, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    match.SourceType = AppSourceType.GameRiot;
                    match.SourceLabel = "Riot + 注册表 (已修正真实路径)";
                    match.InstallLocation = gameDir;
                    SafePathHelper.AddUniquePath(match.RelatedPaths, "游戏本体目录", gameDir);
                    if (IsValorantMatch(gameName))
                    {
                        if (Directory.Exists(vanguardPath))
                            SafePathHelper.AddUniquePath(match.RelatedPaths, "Riot Vanguard 反作弊", vanguardPath);
                        string valLocal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT");
                        if (Directory.Exists(valLocal))
                            SafePathHelper.AddUniquePath(match.RelatedPaths, "本地配置与缓存 (AppData)", valLocal);
                    }
                }
                else
                {
                    var app = new InstalledApp();
                    app.Id = "RIOT_" + gameName;
                    app.DisplayName = gameName;
                    app.Publisher = "Riot Games";
                    app.SourceType = AppSourceType.GameRiot;
                    app.SourceLabel = "Riot Games 清单";
                    app.Architecture = "64位";
                    app.InstallLocation = gameDir;
                    SafePathHelper.AddUniquePath(app.RelatedPaths, "游戏本体目录", gameDir);
                    if (IsValorantMatch(gameName) && Directory.Exists(vanguardPath))
                        SafePathHelper.AddUniquePath(app.RelatedPaths, "Riot Vanguard 反作弊", vanguardPath);
                    if (!string.IsNullOrEmpty(riotClientPath))
                    {
                        string rcExe = Path.Combine(riotClientPath, "RiotClientServices.exe");
                        if (File.Exists(rcExe))
                        {
                            app.DisplayIcon = rcExe;
                            app.UninstallString = string.Format("\"{0}\" --uninstall-product=valorant --uninstall-patchline=live", rcExe);
                        }
                    }
                    list.Add(app);
                }
            }
        }

        private void ScanWeGameApps(List<InstalledApp> list)
        {
            var railRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Check drives for WeGameApps\rail_apps
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string[] candidates =
                    {
                        Path.Combine(d.RootDirectory.FullName, "WeGameApps", "rail_apps"),
                        Path.Combine(d.RootDirectory.FullName, "Program Files", "WeGameApps", "rail_apps"),
                        Path.Combine(d.RootDirectory.FullName, "Games", "WeGameApps", "rail_apps")
                    };
                    foreach (string c in candidates)
                    {
                        if (Directory.Exists(c)) railRoots.Add(SafePathHelper.NormalizeDir(c));
                    }
                }
            }
            catch { }

            // Also check Tencent / WeGame registry across HKCU, HKLM 64-bit, and HKLM 32-bit (WOW6432Node)
            // e.g. HKCU\Software\Tencent\valorant.live -> InstallLocation = D:\Games\Tencent Games\VALORANT\live
            ScanTencentRegistryTree(list, RegistryHive.CurrentUser, RegistryView.Registry64);
            ScanTencentRegistryTree(list, RegistryHive.LocalMachine, RegistryView.Registry64);
            ScanTencentRegistryTree(list, RegistryHive.LocalMachine, RegistryView.Registry32);

            foreach (string railRoot in railRoots)
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(railRoot))
                    {
                        string folderName = Path.GetFileName(dir);
                        if (string.IsNullOrEmpty(folderName)) continue;
                        // Strip trailing rail app id like "无畏契约(2001918)"
                        string cleanName = Regex.Replace(folderName, @"\(\d+\)$", "").Trim();
                        if (string.IsNullOrEmpty(cleanName)) cleanName = folderName;
                        AttachOrAddWeGameApp(list, cleanName, dir);
                    }
                }
                catch { }
            }
        }

        private void ScanTencentRegistryTree(List<InstalledApp> list, RegistryHive hive, RegistryView view)
        {
            string[] valueNames = { "InstallLocation", "InstallPath", "InstallDir", "InstallRootDir", "Install" };
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey tKey = baseKey.OpenSubKey(@"SOFTWARE\Tencent"))
                {
                    if (tKey == null) return;
                    foreach (string sub in tKey.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey sk = tKey.OpenSubKey(sub))
                            {
                                if (sk == null) continue;
                                string foundPath = "";
                                foreach (string vn in valueNames)
                                {
                                    string val = GetRegString(sk, vn);
                                    if (!string.IsNullOrEmpty(val) && Directory.Exists(val) && SafePathHelper.IsSafeAppDirectory(val))
                                    {
                                        foundPath = SafePathHelper.NormalizeDir(val);
                                        break;
                                    }
                                }
                                if (string.IsNullOrEmpty(foundPath)) continue;

                                // Map known Tencent subkey names to human-readable / registry names
                                string mappedName = sub;
                                if (sub.IndexOf("valorant", StringComparison.OrdinalIgnoreCase) >= 0)
                                    mappedName = "无畏契约";
                                else if (sub.Equals("QQNT", StringComparison.OrdinalIgnoreCase))
                                    mappedName = "QQ";
                                else if (sub.Equals("Weixin", StringComparison.OrdinalIgnoreCase))
                                    mappedName = "微信";
                                else if (sub.Equals("WeMeet", StringComparison.OrdinalIgnoreCase))
                                    mappedName = "腾讯会议";

                                AttachOrAddWeGameApp(list, mappedName, foundPath);

                                // Special: if ACLOS highlight cache exists, attach to 无畏契约
                                if (sub.Equals("ACLOS", StringComparison.OrdinalIgnoreCase))
                                {
                                    string hl = GetRegString(sk, "HightLightCache");
                                    if (!string.IsNullOrEmpty(hl) && Directory.Exists(hl))
                                    {
                                        InstalledApp valApp = list.FirstOrDefault(a => IsValorantMatch(a.DisplayName));
                                        if (valApp != null)
                                            SafePathHelper.AddUniquePath(valApp.RelatedPaths, "高光缓存 (ACLOS)", hl);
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

        private void AttachOrAddWeGameApp(List<InstalledApp> list, string name, string dir)
        {
            string normDir = SafePathHelper.NormalizeDir(dir);
            if (string.IsNullOrEmpty(normDir) || !Directory.Exists(normDir)) return;

            InstalledApp match = list.FirstOrDefault(a =>
                (IsValorantMatch(a.DisplayName) && IsValorantMatch(name)) ||
                a.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                (name.Length >= 3 && a.DisplayName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (a.DisplayName.Length >= 3 && name.IndexOf(a.DisplayName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (!string.IsNullOrEmpty(a.InstallLocation) && SafePathHelper.IsSubPathOf(normDir, a.InstallLocation)));

            if (match != null)
            {
                bool isGame = IsValorantMatch(match.DisplayName) || normDir.IndexOf("rail_apps", StringComparison.OrdinalIgnoreCase) >= 0 || normDir.IndexOf("Tencent Games", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isGame)
                {
                    match.SourceType = AppSourceType.GameWeGame;
                    match.SourceLabel = "Tencent / WeGame (已修正真实路径)";
                    match.InstallLocation = normDir;
                    SafePathHelper.AddUniquePath(match.RelatedPaths, "游戏本体目录", normDir);
                }
                else
                {
                    if (string.IsNullOrEmpty(match.InstallLocation) || !Directory.Exists(match.InstallLocation))
                        match.InstallLocation = normDir;
                    SafePathHelper.AddUniquePath(match.RelatedPaths, "腾讯注册表真实目录", normDir);
                }
            }
            else
            {
                var app = new InstalledApp();
                app.Id = "WEGAME_" + normDir.GetHashCode();
                app.DisplayName = name;
                app.Publisher = "Tencent / WeGame";
                app.SourceType = AppSourceType.GameWeGame;
                app.SourceLabel = "WeGame / 腾讯目录";
                app.Architecture = "64位";
                app.InstallLocation = normDir;
                SafePathHelper.AddUniquePath(app.RelatedPaths, "游戏/程序本体目录", normDir);
                string exe = FindMainExeInDir(normDir);
                if (!string.IsNullOrEmpty(exe)) app.DisplayIcon = exe;
                list.Add(app);
            }
        }

        private void ScanSteamGames(List<InstalledApp> list)
        {
            string steamPath = "";
            try
            {
                using (RegistryKey hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                using (RegistryKey k = hkcu.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (k != null) steamPath = GetRegString(k, "SteamPath");
                }
            }
            catch { }

            if (string.IsNullOrEmpty(steamPath) || !Directory.Exists(steamPath)) return;
            steamPath = SafePathHelper.NormalizeDir(steamPath.Replace("/", "\\"));

            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            libraries.Add(steamPath);

            string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdfPath))
            {
                try
                {
                    string vdf = File.ReadAllText(vdfPath, Encoding.UTF8);
                    foreach (Match m in Regex.Matches(vdf, @"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase))
                    {
                        string lib = SafePathHelper.NormalizeDir(m.Groups[1].Value.Replace("\\\\", "\\"));
                        if (Directory.Exists(lib)) libraries.Add(lib);
                    }
                }
                catch { }
            }

            foreach (string lib in libraries)
            {
                string steamAppsDir = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(steamAppsDir)) continue;
                try
                {
                    foreach (string acf in Directory.GetFiles(steamAppsDir, "appmanifest_*.acf"))
                    {
                        try
                        {
                            string txt = File.ReadAllText(acf, Encoding.UTF8);
                            string appId = ExtractVdfValue(txt, "appid");
                            string name = ExtractVdfValue(txt, "name");
                            string installDir = ExtractVdfValue(txt, "installdir");
                            string sizeOnDiskStr = ExtractVdfValue(txt, "SizeOnDisk");
                            string lastUpdatedStr = ExtractVdfValue(txt, "LastUpdated");
                            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(installDir)) continue;

                            string fullGameDir = SafePathHelper.NormalizeDir(Path.Combine(steamAppsDir, "common", installDir));
                            if (!Directory.Exists(fullGameDir)) continue;

                            long sizeOnDisk = 0;
                            long.TryParse(sizeOnDiskStr, out sizeOnDisk);
                            string steamDate = ParseUnixTimestamp(lastUpdatedStr);

                            InstalledApp match = list.FirstOrDefault(a =>
                                a.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                                (!string.IsNullOrEmpty(a.RegistryKeyPath) && a.RegistryKeyPath.EndsWith("Steam App " + appId, StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(a.InstallLocation) && SafePathHelper.NormalizeDir(a.InstallLocation).Equals(fullGameDir, StringComparison.OrdinalIgnoreCase)));

                            if (match != null)
                            {
                                // Prefer clean Steam game name if existing registry name has garbled '??' characters
                                if (match.DisplayName.Contains("??") && !name.Contains("??"))
                                    match.DisplayName = name;
                                match.SourceType = AppSourceType.GameSteam;
                                match.SourceLabel = "Steam (已关联游戏目录)";
                                match.InstallLocation = fullGameDir;
                                if (string.IsNullOrEmpty(match.InstallDate) && !string.IsNullOrEmpty(steamDate))
                                    match.InstallDate = steamDate;
                                if (match.RegistryEstimatedBytes <= 0 && sizeOnDisk > 0)
                                    match.RegistryEstimatedBytes = sizeOnDisk;
                                SafePathHelper.AddUniquePath(match.RelatedPaths, "Steam 游戏目录", fullGameDir);
                            }
                            else
                            {
                                var app = new InstalledApp();
                                app.Id = "STEAM_" + appId;
                                app.DisplayName = name;
                                app.Publisher = "Steam";
                                app.SourceType = AppSourceType.GameSteam;
                                app.SourceLabel = "Steam 游戏库";
                                app.Architecture = "64位";
                                app.InstallLocation = fullGameDir;
                                app.InstallDate = steamDate;
                                app.RegistryEstimatedBytes = sizeOnDisk;
                                app.UninstallString = string.Format("\"{0}\" steam://uninstall/{1}", Path.Combine(steamPath, "steam.exe"), appId);
                                SafePathHelper.AddUniquePath(app.RelatedPaths, "Steam 游戏目录", fullGameDir);
                                string exe = FindMainExeInDir(fullGameDir);
                                if (!string.IsNullOrEmpty(exe)) app.DisplayIcon = exe;
                                list.Add(app);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        private void ScanEpicGames(List<InstalledApp> list)
        {
            string manifestDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(manifestDir)) return;

            try
            {
                foreach (string file in Directory.GetFiles(manifestDir, "*.item"))
                {
                    try
                    {
                        string json = File.ReadAllText(file, Encoding.UTF8);
                        string name = ExtractJsonString(json, "DisplayName");
                        string loc = ExtractJsonString(json, "InstallLocation");
                        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(loc)) continue;
                        loc = SafePathHelper.NormalizeDir(loc.Replace("\\\\", "\\").Replace("/", "\\"));
                        if (!Directory.Exists(loc)) continue;

                        InstalledApp match = list.FirstOrDefault(a => a.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (match != null)
                        {
                            match.SourceType = AppSourceType.GameEpic;
                            match.SourceLabel = "Epic Games (已关联目录)";
                            match.InstallLocation = loc;
                            SafePathHelper.AddUniquePath(match.RelatedPaths, "Epic 游戏目录", loc);
                        }
                        else
                        {
                            var app = new InstalledApp();
                            app.Id = "EPIC_" + Path.GetFileNameWithoutExtension(file);
                            app.DisplayName = name;
                            app.Publisher = "Epic Games";
                            app.SourceType = AppSourceType.GameEpic;
                            app.SourceLabel = "Epic Games 清单";
                            app.Architecture = "64位";
                            app.InstallLocation = loc;
                            SafePathHelper.AddUniquePath(app.RelatedPaths, "Epic 游戏目录", loc);
                            string exe = FindMainExeInDir(loc);
                            if (!string.IsNullOrEmpty(exe)) app.DisplayIcon = exe;
                            list.Add(app);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private void ScanPortableRoots(List<InstalledApp> list, List<string> roots)
        {
            foreach (string root in roots)
            {
                string normRoot = SafePathHelper.NormalizeDir(root);
                if (string.IsNullOrEmpty(normRoot) || !Directory.Exists(normRoot)) continue;

                try
                {
                    foreach (string sub in Directory.GetDirectories(normRoot))
                    {
                        string normSub = SafePathHelper.NormalizeDir(sub);
                        if (!SafePathHelper.IsSafeAppDirectory(normSub)) continue;

                        // Skip if already covered by an existing app
                        bool alreadyTracked = list.Any(a =>
                            (!string.IsNullOrEmpty(a.InstallLocation) && SafePathHelper.IsSubPathOf(normSub, a.InstallLocation)) ||
                            a.RelatedPaths.Any(rp => SafePathHelper.IsSubPathOf(normSub, rp.Path)));
                        if (alreadyTracked) continue;

                        string mainExe = FindMainExeInDir(normSub);
                        if (string.IsNullOrEmpty(mainExe)) continue;

                        string name = Path.GetFileName(normSub);
                        string version = "";
                        string publisher = "绿色/便携软件";
                        try
                        {
                            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(mainExe);
                            if (!string.IsNullOrWhiteSpace(fvi.ProductName)) name = fvi.ProductName.Trim();
                            if (!string.IsNullOrWhiteSpace(fvi.FileVersion)) version = fvi.FileVersion.Trim();
                            if (!string.IsNullOrWhiteSpace(fvi.CompanyName)) publisher = fvi.CompanyName.Trim();
                        }
                        catch { }

                        var app = new InstalledApp();
                        app.Id = "PORTABLE_" + normSub.GetHashCode();
                        app.DisplayName = name;
                        app.Publisher = publisher;
                        app.Version = version;
                        app.SourceType = AppSourceType.PortableCustom;
                        app.SourceLabel = "绿色目录 (" + Path.GetFileName(normRoot) + ")";
                        app.Architecture = "便携";
                        app.InstallLocation = normSub;
                        app.DisplayIcon = mainExe;
                        try { app.InstallDate = Directory.GetCreationTime(normSub).ToString("yyyy-MM-dd"); } catch { }
                        SafePathHelper.AddUniquePath(app.RelatedPaths, "绿色软件目录", normSub);
                        list.Add(app);
                    }
                }
                catch { }
            }
        }

        private void ScanMicrosoftStoreApps(List<InstalledApp> list)
        {
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; Get-AppxPackage | Where-Object { -not $_.IsFramework -and $_.SignatureKind -eq 'Store' } | ForEach-Object { ($_.Name + '|' + $_.Publisher + '|' + $_.Version + '|' + $_.InstallLocation + '|' + $_.PackageFullName) }\"";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null) return;
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(12000);

                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string line in lines)
                    {
                        string[] parts = line.Split('|');
                        if (parts.Length < 5) continue;
                        string name = parts[0].Trim();
                        string pub = parts[1].Trim();
                        string ver = parts[2].Trim();
                        string loc = SafePathHelper.NormalizeDir(parts[3]);
                        string fullName = parts[4].Trim();

                        if (string.IsNullOrEmpty(name)) continue;

                        var app = new InstalledApp();
                        app.Id = "UWP_" + fullName;
                        app.DisplayName = CleanStoreName(name);
                        app.Publisher = CleanCertPublisher(pub);
                        app.Version = ver;
                        app.SourceType = AppSourceType.MicrosoftStore;
                        app.SourceLabel = "Microsoft Store";
                        app.Architecture = "UWP";
                        app.InstallLocation = loc;
                        app.PackageFullName = fullName;
                        app.UninstallString = "powershell.exe -NoProfile -Command \"Remove-AppxPackage '" + fullName + "'\"";
                        if (Directory.Exists(loc))
                            SafePathHelper.AddUniquePath(app.RelatedPaths, "WindowsApps 包目录", loc);
                        list.Add(app);
                    }
                }
            }
            catch { }
        }

        private void EnrichAndResolvePaths(List<InstalledApp> list)
        {
            foreach (InstalledApp app in list)
            {
                // 1. Primary InstallLocation
                if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation))
                {
                    SafePathHelper.AddUniquePath(app.RelatedPaths, "安装目录", app.InstallLocation);
                }

                // 2. Fallback: infer from UninstallString if no path yet
                if (app.RelatedPaths.Count == 0 && !string.IsNullOrEmpty(app.UninstallString))
                {
                    string exe = SafePathHelper.ExtractExePath(app.UninstallString);
                    string dir = SafePathHelper.InferDirFromExe(exe);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        app.InstallLocation = dir;
                        SafePathHelper.AddUniquePath(app.RelatedPaths, "推断安装目录 (卸载命令)", dir);
                    }
                }

                // 3. Fallback: infer from DisplayIcon
                if (app.RelatedPaths.Count == 0 && !string.IsNullOrEmpty(app.DisplayIcon))
                {
                    string exe = SafePathHelper.ExtractExePath(app.DisplayIcon);
                    string dir = SafePathHelper.InferDirFromExe(exe);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        app.InstallLocation = dir;
                        SafePathHelper.AddUniquePath(app.RelatedPaths, "推断安装目录 (图标路径)", dir);
                    }
                }

                // 4. Special fix: Valorant / Riot Client cross-check if registry entry still has wrong/tiny path
                if (IsValorantMatch(app.DisplayName))
                {
                    string vanguardPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Riot Vanguard");
                    if (Directory.Exists(vanguardPath))
                        SafePathHelper.AddUniquePath(app.RelatedPaths, "Riot Vanguard 反作弊", vanguardPath);
                }

                // 5. Fallback install/download date from directory creation time
                if (string.IsNullOrEmpty(app.InstallDate))
                {
                    string dateDir = app.InstallLocation;
                    if (string.IsNullOrEmpty(dateDir) && app.RelatedPaths.Count > 0)
                        dateDir = app.RelatedPaths[0].Path;
                    if (!string.IsNullOrEmpty(dateDir) && Directory.Exists(dateDir))
                    {
                        try
                        {
                            app.InstallDate = Directory.GetCreationTime(dateDir).ToString("yyyy-MM-dd HH:mm");
                        }
                        catch { }
                    }
                }
            }
        }

        private static void DeduplicateSameInstallLocation(List<InstalledApp> list)
        {
            if (list == null || list.Count < 2) return;
            var byDir = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
            var toRemove = new HashSet<InstalledApp>();

            foreach (InstalledApp app in list)
            {
                string normDir = SafePathHelper.NormalizeDir(app.InstallLocation);
                if (string.IsNullOrEmpty(normDir) || !SafePathHelper.IsSafeAppDirectory(normDir))
                    continue;

                InstalledApp existing;
                if (!byDir.TryGetValue(normDir, out existing))
                {
                    byDir[normDir] = app;
                    continue;
                }

                // Merge when at least one entry is a game platform (e.g. Steam + EA App / Ubisoft / Rockstar)
                // or when one name has garbled '??' characters pointing to the exact same folder
                bool isGameDup = IsGameSource(app.SourceType) || IsGameSource(existing.SourceType);
                bool hasGarbled = app.DisplayName.Contains("??") || existing.DisplayName.Contains("??");
                if (!isGameDup && !hasGarbled)
                    continue;

                // Pick the cleaner / richer primary entry
                int scoreExisting = ScoreEntryQuality(existing);
                int scoreIncoming = ScoreEntryQuality(app);

                InstalledApp winner = scoreIncoming > scoreExisting ? app : existing;
                InstalledApp loser = (winner == app) ? existing : app;

                MergeAppInfo(winner, loser);
                foreach (PathSizeEntry rp in loser.RelatedPaths)
                    SafePathHelper.AddUniquePath(winner.RelatedPaths, rp.Label, rp.Path);

                byDir[normDir] = winner;
                toRemove.Add(loser);
            }

            if (toRemove.Count > 0)
                list.RemoveAll(a => toRemove.Contains(a));
        }

        private static bool IsGameSource(AppSourceType st)
        {
            return st == AppSourceType.GameSteam || st == AppSourceType.GameRiot ||
                   st == AppSourceType.GameWeGame || st == AppSourceType.GameEpic;
        }

        private static int ScoreEntryQuality(InstalledApp app)
        {
            int score = 0;
            if (IsGameSource(app.SourceType)) score += 30;
            if (!string.IsNullOrEmpty(app.DisplayName) && !app.DisplayName.Contains("??")) score += 20;
            if (app.RegistryEstimatedBytes > 0) score += 5;
            if (!string.IsNullOrEmpty(app.UninstallString)) score += 5;
            if (!string.IsNullOrEmpty(app.RegistryKeyPath)) score += 3;
            return score;
        }

        private static bool IsValorantMatch(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("VALORANT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("无畏契约", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string MapRiotProductName(string rawName, string fullPath)
        {
            if (rawName.IndexOf("valorant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fullPath.IndexOf("valorant", StringComparison.OrdinalIgnoreCase) >= 0)
                return "VALORANT (无畏契约)";
            if (rawName.IndexOf("league_of_legends", StringComparison.OrdinalIgnoreCase) >= 0)
                return "League of Legends (英雄联盟)";
            return rawName;
        }

        private static InstalledApp FindByNameOrKey(List<InstalledApp> list, string name, string installLoc)
        {
            foreach (InstalledApp a in list)
            {
                if (a.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(installLoc) || string.IsNullOrEmpty(a.InstallLocation) ||
                        a.InstallLocation.Equals(installLoc, StringComparison.OrdinalIgnoreCase))
                        return a;
                }
            }
            return null;
        }

        private static void MergeAppInfo(InstalledApp target, InstalledApp incoming)
        {
            if (string.IsNullOrEmpty(target.InstallLocation) && !string.IsNullOrEmpty(incoming.InstallLocation))
                target.InstallLocation = incoming.InstallLocation;
            if (string.IsNullOrEmpty(target.UninstallString) && !string.IsNullOrEmpty(incoming.UninstallString))
                target.UninstallString = incoming.UninstallString;
            if (string.IsNullOrEmpty(target.DisplayIcon) && !string.IsNullOrEmpty(incoming.DisplayIcon))
                target.DisplayIcon = incoming.DisplayIcon;
            if (string.IsNullOrEmpty(target.Publisher) && !string.IsNullOrEmpty(incoming.Publisher))
                target.Publisher = incoming.Publisher;
            if (string.IsNullOrEmpty(target.Version) && !string.IsNullOrEmpty(incoming.Version))
                target.Version = incoming.Version;
            if (target.RegistryEstimatedBytes <= 0 && incoming.RegistryEstimatedBytes > 0)
                target.RegistryEstimatedBytes = incoming.RegistryEstimatedBytes;
        }

        private static string FindMainExeInDir(string dir)
        {
            try
            {
                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
                if (exes.Length == 0) return "";
                string folderName = Path.GetFileName(dir) ?? "";
                foreach (string exe in exes)
                {
                    string fn = Path.GetFileNameWithoutExtension(exe) ?? "";
                    if (fn.Equals(folderName, StringComparison.OrdinalIgnoreCase)) return exe;
                }
                foreach (string exe in exes)
                {
                    string fn = (Path.GetFileName(exe) ?? "").ToLowerInvariant();
                    if (!fn.Contains("unins") && !fn.Contains("crash") && !fn.Contains("update"))
                        return exe;
                }
                return exes[0];
            }
            catch
            {
                return "";
            }
        }

        private static string ExtractVdfValue(string content, string key)
        {
            Match m = Regex.Match(content, "\"" + Regex.Escape(key) + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static string ParseUnixTimestamp(string raw)
        {
            long sec;
            if (!long.TryParse(raw, out sec) || sec <= 0) return "";
            try
            {
                DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                return epoch.AddSeconds(sec).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            }
            catch { return ""; }
        }

        private static string ExtractJsonString(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static string CleanStoreName(string raw)
        {
            string s = raw;
            if (s.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("Microsoft.".Length);
            return s;
        }

        private static string CleanCertPublisher(string pub)
        {
            Match m = Regex.Match(pub, @"CN=([^,]+)");
            return m.Success ? m.Groups[1].Value.Trim() : pub;
        }

        private static string GetRegString(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            return val != null ? val.ToString() : "";
        }

        private static int GetRegInt(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            if (val == null) return 0;
            int r;
            return int.TryParse(val.ToString(), out r) ? r : 0;
        }

        private static long GetRegLong(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            if (val == null) return 0;
            long r;
            return long.TryParse(val.ToString(), out r) ? r : 0;
        }
    }
}

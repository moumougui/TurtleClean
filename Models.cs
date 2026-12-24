using System;
using System.Collections.Generic;
using System.Drawing;

namespace GeekPlus
{
    public enum AppSourceType
    {
        RegistryDesktop,
        GameRiot,
        GameWeGame,
        GameSteam,
        GameEpic,
        MicrosoftStore,
        PortableCustom
    }

    public class PathSizeEntry
    {
        public string Label { get; set; }
        public string Path { get; set; }
        public long SizeBytes { get; set; }
        public int FileCount { get; set; }
        public bool Exists { get; set; }
    }

    public class InstalledApp
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string InstallDate { get; set; }
        public AppSourceType SourceType { get; set; }
        public string SourceLabel { get; set; }
        public string Architecture { get; set; }
        public bool IsSystemComponent { get; set; }
        public bool IsWindowsInstaller { get; set; }

        public string RegistryHive { get; set; }
        public string RegistryKeyPath { get; set; }
        public bool RegistryIs64Bit { get; set; }

        public string InstallLocation { get; set; }
        public List<PathSizeEntry> RelatedPaths { get; set; }
        public string UninstallString { get; set; }
        public string QuietUninstallString { get; set; }
        public string ModifyPath { get; set; }
        public string DisplayIcon { get; set; }
        public string HelpLink { get; set; }
        public string PackageFullName { get; set; }

        public long RegistryEstimatedBytes { get; set; }
        public long ActualDiskBytes { get; set; }
        public bool SizeCalculated { get; set; }
        public bool SizeCalculating { get; set; }
        public int TotalFileCount { get; set; }

        public string IconKey { get; set; }

        public InstalledApp()
        {
            RelatedPaths = new List<PathSizeEntry>();
            DisplayName = "";
            Publisher = "";
            Version = "";
            InstallDate = "";
            SourceLabel = "";
            Architecture = "";
            RegistryHive = "";
            RegistryKeyPath = "";
            InstallLocation = "";
            UninstallString = "";
            QuietUninstallString = "";
            ModifyPath = "";
            DisplayIcon = "";
            HelpLink = "";
            PackageFullName = "";
        }

        public long EffectiveBytes
        {
            get
            {
                if (SizeCalculated && ActualDiskBytes > 0) return ActualDiskBytes;
                return RegistryEstimatedBytes;
            }
        }

        public bool HasSizeMismatch
        {
            get
            {
                if (!SizeCalculated || ActualDiskBytes <= 0 || RegistryEstimatedBytes <= 0)
                    return false;
                double ratio = (double)ActualDiskBytes / (double)RegistryEstimatedBytes;
                long diff = Math.Abs(ActualDiskBytes - RegistryEstimatedBytes);
                return diff > 100L * 1024L * 1024L && (ratio > 1.35 || ratio < 0.65);
            }
        }

        public string GetSourceCategoryName()
        {
            switch (SourceType)
            {
                case AppSourceType.RegistryDesktop: return "桌面应用";
                case AppSourceType.GameRiot: return "Riot / 无畏契约";
                case AppSourceType.GameWeGame: return "WeGame / 腾讯游戏";
                case AppSourceType.GameSteam: return "Steam 游戏";
                case AppSourceType.GameEpic: return "Epic 游戏";
                case AppSourceType.MicrosoftStore: return "Microsoft Store";
                case AppSourceType.PortableCustom: return "绿色/便携软件";
                default: return "其他";
            }
        }
    }

    public enum LeftoverKind
    {
        Directory,
        File,
        Shortcut,
        RegistryKey,
        RegistryValue,
        ScheduledTask
    }

    public class LeftoverItem
    {
        public LeftoverKind Kind { get; set; }
        public string Path { get; set; }
        public string Category { get; set; }
        public long SizeBytes { get; set; }
        public bool CheckedByDefault { get; set; }
        public string RegistryHive { get; set; }
        public string RegistrySubKey { get; set; }
        public string RegistryValueName { get; set; }
        public bool RegistryIs64Bit { get; set; }
        public string TaskName { get; set; }
    }

    public class RunningAppProcess
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public string ExePath { get; set; }
    }

    public static class FormatHelper
    {
        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "未知";
            if (bytes == 0) return "0 B";
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double val = bytes;
            int idx = 0;
            while (val >= 1024.0 && idx < units.Length - 1)
            {
                val /= 1024.0;
                idx++;
            }
            if (idx == 0) return string.Format("{0} B", bytes);
            if (idx == 1) return string.Format("{0:0.#} KB", val);
            return string.Format("{0:0.##} {1}", val, units[idx]);
        }

        public static string NormalizeDate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            raw = raw.Trim();
            if (raw.Length == 8)
            {
                int y, m, d;
                if (int.TryParse(raw.Substring(0, 4), out y) &&
                    int.TryParse(raw.Substring(4, 2), out m) &&
                    int.TryParse(raw.Substring(6, 2), out d) &&
                    y >= 1995 && y <= 2100 && m >= 1 && m <= 12 && d >= 1 && d <= 31)
                {
                    return string.Format("{0:0000}-{1:00}-{2:00}", y, m, d);
                }
            }
            DateTime dt;
            if (DateTime.TryParse(raw, out dt) && dt.Year >= 1995)
                return dt.ToString("yyyy-MM-dd");
            return raw;
        }
    }
}

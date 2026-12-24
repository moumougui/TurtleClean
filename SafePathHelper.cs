using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GeekPlus
{
    public static class SafePathHelper
    {
        private static readonly HashSet<string> ProtectedPaths = BuildProtectedPaths();

        private static HashSet<string> BuildProtectedPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string p)
            {
                if (!string.IsNullOrWhiteSpace(p))
                {
                    try
                    {
                        string full = NormalizeDir(p);
                        if (!string.IsNullOrEmpty(full)) set.Add(full);
                    }
                    catch { }
                }
            };

            add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            add(Environment.GetFolderPath(Environment.SpecialFolder.System));
            add(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
            add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            add(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles));
            add(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86));
            add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            add(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            add(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(win))
            {
                add(Path.Combine(win, "Installer"));
                add(Path.Combine(win, "Temp"));
            }

            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType == DriveType.Fixed)
                    {
                        string root = NormalizeDir(d.RootDirectory.FullName);
                        add(root);
                        add(Path.Combine(root, "Users"));
                        add(Path.Combine(root, "Program Files"));
                        add(Path.Combine(root, "Program Files (x86)"));
                        add(Path.Combine(root, "ProgramData"));
                        add(Path.Combine(root, "Games"));
                        add(Path.Combine(root, "WeGameApps"));
                        add(Path.Combine(root, "WeGameApps\\rail_apps"));
                        add(Path.Combine(root, "SteamLibrary"));
                        add(Path.Combine(root, "SteamLibrary\\steamapps"));
                        add(Path.Combine(root, "SteamLibrary\\steamapps\\common"));
                        add(Path.Combine(root, "Riot Games"));
                    }
                }
            }
            catch { }

            return set;
        }

        public static string NormalizeDir(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Trim().Trim('"', '\'');
            p = Environment.ExpandEnvironmentVariables(p);
            if (p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "";
            try
            {
                p = Path.GetFullPath(p);
            }
            catch
            {
                return "";
            }
            if (p.Length > 3)
                p = p.TrimEnd('\\', '/');
            return p;
        }

        public static bool IsSafeAppDirectory(string path)
        {
            string norm = NormalizeDir(path);
            if (string.IsNullOrEmpty(norm)) return false;
            if (norm.Length <= 3) return false; // Drive root like C:\
            if (ProtectedPaths.Contains(norm)) return false;

            // Reject direct Windows system subdirs
            string winDir = NormalizeDir(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (!string.IsNullOrEmpty(winDir) &&
                norm.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }

        public static string ExtractExePath(string commandLine)
        {
            if (string.IsNullOrWhiteSpace(commandLine)) return "";
            string s = Environment.ExpandEnvironmentVariables(commandLine.Trim());
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1)
                {
                    string candidate = s.Substring(1, end - 1).Trim();
                    int comma = candidate.LastIndexOf(',');
                    if (comma > 0 && !File.Exists(candidate))
                        candidate = candidate.Substring(0, comma).Trim();
                    return candidate;
                }
            }

            // Strip icon index like C:\foo\bar.exe,0
            int commaIdx = s.LastIndexOf(',');
            if (commaIdx > 2)
            {
                string beforeComma = s.Substring(0, commaIdx).Trim().Trim('"');
                if (File.Exists(beforeComma)) return beforeComma;
            }

            // Look for .exe / .msi / .ico / .dll
            string lower = s.ToLowerInvariant();
            string[] exts = { ".exe", ".msi", ".bat", ".cmd", ".ico" };
            foreach (string ext in exts)
            {
                int idx = lower.IndexOf(ext, StringComparison.Ordinal);
                if (idx > 0)
                {
                    string candidate = s.Substring(0, idx + ext.Length).Trim().Trim('"');
                    if (File.Exists(candidate)) return candidate;
                }
            }

            int space = s.IndexOf(' ');
            string firstToken = space > 0 ? s.Substring(0, space) : s;
            firstToken = firstToken.Trim('"');
            return firstToken;
        }

        public static string InferDirFromExe(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return "";
            string lower = exePath.ToLowerInvariant();
            if (lower.Contains("msiexec.exe") || lower.Contains("rundll32.exe") ||
                lower.Contains("cmd.exe") || lower.Contains("powershell.exe") ||
                lower.Contains("wscript.exe") || lower.Contains("cscript.exe"))
            {
                return "";
            }
            try
            {
                if (!File.Exists(exePath)) return "";
                string dir = Path.GetDirectoryName(exePath);
                if (string.IsNullOrEmpty(dir)) return "";
                string leaf = Path.GetFileName(dir);
                if (leaf != null && (
                    leaf.Equals("uninstall", StringComparison.OrdinalIgnoreCase) ||
                    leaf.Equals("uninstaller", StringComparison.OrdinalIgnoreCase) ||
                    leaf.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    leaf.Equals("bin64", StringComparison.OrdinalIgnoreCase) ||
                    leaf.Equals("binaries", StringComparison.OrdinalIgnoreCase)))
                {
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent) && IsSafeAppDirectory(parent))
                        dir = parent;
                }
                return IsSafeAppDirectory(dir) ? NormalizeDir(dir) : "";
            }
            catch
            {
                return "";
            }
        }

        public static bool IsSubPathOf(string child, string parent)
        {
            string c = NormalizeDir(child);
            string p = NormalizeDir(parent);
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(p)) return false;
            if (c.Equals(p, StringComparison.OrdinalIgnoreCase)) return true;
            return c.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public static void AddUniquePath(List<PathSizeEntry> list, string label, string path)
        {
            string norm = NormalizeDir(path);
            if (string.IsNullOrEmpty(norm) || !IsSafeAppDirectory(norm)) return;
            if (!Directory.Exists(norm)) return;

            for (int i = 0; i < list.Count; i++)
            {
                string existing = NormalizeDir(list[i].Path);
                if (existing.Equals(norm, StringComparison.OrdinalIgnoreCase))
                    return;
                // If new path is already inside an existing path, skip to avoid double-counting
                if (IsSubPathOf(norm, existing))
                    return;
                // If an existing path is inside the new parent path, replace the child with the parent
                if (IsSubPathOf(existing, norm))
                {
                    list[i].Path = norm;
                    list[i].Label = label;
                    list[i].Exists = true;
                    return;
                }
            }

            list.Add(new PathSizeEntry
            {
                Label = label,
                Path = norm,
                Exists = true,
                SizeBytes = 0,
                FileCount = 0
            });
        }
    }
}

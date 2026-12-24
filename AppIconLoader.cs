using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GeekPlus
{
    public static class AppIconLoader
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFOW
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFOW psfi, uint cbSizeFileInfo, uint uFlags);

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;
        private const uint SHGFI_SMALLICON = 0x000000001;

        public static Bitmap CreateAppBrandIcon(int size)
        {
            try
            {
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app_logo.png"))
                {
                    if (s != null)
                    {
                        using (Image img = Image.FromStream(s))
                            return ResizeBitmap(img, size);
                    }
                }
            }
            catch { }

            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                int pad = Math.Max(1, size / 12);
                var rect = new Rectangle(pad, pad, size - pad * 2, size - pad * 2);
                using (GraphicsPath path = RoundedRect(rect, size / 4))
                using (var brush = new LinearGradientBrush(rect, Color.FromArgb(59, 130, 246), Color.FromArgb(37, 99, 235), 45f))
                {
                    g.FillPath(brush, path);
                }

                using (var font = new Font("Segoe UI", size * 0.44f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var fg = new SolidBrush(Color.White))
                {
                    g.DrawString("G+", font, fg, new RectangleF(0, 1, size, size), sf);
                }
            }
            return bmp;
        }

        public static Icon CreateAppWindowIcon()
        {
            try
            {
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                {
                    if (s != null) return new Icon(s);
                }
            }
            catch { }

            using (Bitmap bmp = CreateAppBrandIcon(32))
            {
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static Bitmap CreateDefaultProgramBitmap(int size, AppSourceType sourceType)
        {
            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color c1 = Color.FromArgb(71, 85, 105);
                Color c2 = Color.FromArgb(51, 65, 85);
                string glyph = "A";
                if (sourceType == AppSourceType.GameRiot || sourceType == AppSourceType.GameWeGame ||
                    sourceType == AppSourceType.GameSteam || sourceType == AppSourceType.GameEpic)
                {
                    c1 = Color.FromArgb(59, 130, 246);
                    c2 = Color.FromArgb(29, 78, 216);
                    glyph = "G";
                }
                else if (sourceType == AppSourceType.MicrosoftStore)
                {
                    c1 = Color.FromArgb(139, 92, 246);
                    c2 = Color.FromArgb(109, 40, 217);
                    glyph = "S";
                }
                else if (sourceType == AppSourceType.PortableCustom)
                {
                    c1 = Color.FromArgb(20, 184, 166);
                    c2 = Color.FromArgb(15, 118, 110);
                    glyph = "P";
                }

                var rect = new Rectangle(1, 1, size - 2, size - 2);
                using (GraphicsPath path = RoundedRect(rect, Math.Max(4, size / 4)))
                using (var brush = new LinearGradientBrush(rect, c1, c2, 45f))
                {
                    g.FillPath(brush, path);
                }
                using (var font = new Font("Segoe UI", size * 0.48f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var fg = new SolidBrush(Color.White))
                {
                    g.DrawString(glyph, font, fg, new RectangleF(0, 0, size, size), sf);
                }
            }
            return bmp;
        }

        public static Bitmap LoadAppIconBitmap(InstalledApp app, int targetSize)
        {
            if (app == null) return null;

            // 1. Try DisplayIcon (supports "path,index" or .ico / .exe / .dll)
            if (!string.IsNullOrWhiteSpace(app.DisplayIcon))
            {
                Bitmap bmp = TryLoadFromIconSpec(app.DisplayIcon, targetSize);
                if (bmp != null) return bmp;
            }

            // 2. Try UWP AppxManifest logo
            if (app.SourceType == AppSourceType.MicrosoftStore && !string.IsNullOrEmpty(app.InstallLocation))
            {
                Bitmap bmp = TryLoadUwpLogo(app.InstallLocation, targetSize);
                if (bmp != null) return bmp;
            }

            // 3. Try main executable inside InstallLocation or RelatedPaths
            string searchDir = app.InstallLocation;
            if (string.IsNullOrEmpty(searchDir) && app.RelatedPaths.Count > 0)
                searchDir = app.RelatedPaths[0].Path;

            if (!string.IsNullOrEmpty(searchDir) && Directory.Exists(searchDir))
            {
                string exe = FindBestExeForIcon(searchDir, app.DisplayName);
                if (!string.IsNullOrEmpty(exe))
                {
                    Bitmap bmp = TryLoadFromFile(exe, 0, targetSize);
                    if (bmp != null) return bmp;
                }
            }

            // 4. Try UninstallString executable (skip msiexec/powershell/cmd)
            if (!string.IsNullOrWhiteSpace(app.UninstallString))
            {
                string exe = SafePathHelper.ExtractExePath(app.UninstallString);
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    string lower = exe.ToLowerInvariant();
                    if (!lower.Contains("msiexec.exe") && !lower.Contains("powershell.exe") &&
                        !lower.Contains("cmd.exe") && !lower.Contains("rundll32.exe"))
                    {
                        Bitmap bmp = TryLoadFromFile(exe, 0, targetSize);
                        if (bmp != null) return bmp;
                    }
                }
            }

            return null;
        }

        private static Bitmap TryLoadFromIconSpec(string spec, int targetSize)
        {
            try
            {
                string s = Environment.ExpandEnvironmentVariables(spec.Trim());
                int iconIndex = 0;
                string filePath = s;

                if (s.StartsWith("\""))
                {
                    int endQ = s.IndexOf('"', 1);
                    if (endQ > 1)
                    {
                        filePath = s.Substring(1, endQ - 1).Trim();
                        string rest = s.Substring(endQ + 1).Trim();
                        if (rest.StartsWith(","))
                            int.TryParse(rest.Substring(1).Trim(), out iconIndex);
                    }
                }
                else
                {
                    int comma = s.LastIndexOf(',');
                    if (comma > 2 && !File.Exists(s))
                    {
                        string maybePath = s.Substring(0, comma).Trim().Trim('"');
                        string maybeIdx = s.Substring(comma + 1).Trim();
                        if (File.Exists(maybePath))
                        {
                            filePath = maybePath;
                            int.TryParse(maybeIdx, out iconIndex);
                        }
                    }
                }

                filePath = filePath.Trim('"');
                if (!File.Exists(filePath)) return null;

                return TryLoadFromFile(filePath, iconIndex, targetSize);
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap TryLoadFromFile(string filePath, int iconIndex, int targetSize)
        {
            try
            {
                string ext = (Path.GetExtension(filePath) ?? "").ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".bmp")
                {
                    using (Image img = Image.FromFile(filePath))
                    {
                        return ResizeBitmap(img, targetSize);
                    }
                }
                if (ext == ".ico")
                {
                    using (var ico = new Icon(filePath, targetSize, targetSize))
                    using (Bitmap raw = ico.ToBitmap())
                    {
                        return ResizeBitmap(raw, targetSize);
                    }
                }

                // Extract via ExtractIconExW
                IntPtr[] large = new IntPtr[1];
                IntPtr[] small = new IntPtr[1];
                uint count = ExtractIconExW(filePath, iconIndex, large, small, 1);
                IntPtr chosen = targetSize <= 20 && small[0] != IntPtr.Zero ? small[0] : (large[0] != IntPtr.Zero ? large[0] : small[0]);

                try
                {
                    if (count > 0 && chosen != IntPtr.Zero)
                    {
                        using (Icon ico = Icon.FromHandle(chosen))
                        using (Bitmap raw = ico.ToBitmap())
                        {
                            return ResizeBitmap(raw, targetSize);
                        }
                    }
                }
                finally
                {
                    if (large[0] != IntPtr.Zero) DestroyIcon(large[0]);
                    if (small[0] != IntPtr.Zero) DestroyIcon(small[0]);
                }

                // Fallback: SHGetFileInfoW
                SHFILEINFOW shfi = new SHFILEINFOW();
                uint flags = SHGFI_ICON | (targetSize <= 20 ? SHGFI_SMALLICON : SHGFI_LARGEICON);
                if (SHGetFileInfoW(filePath, 0, ref shfi, (uint)Marshal.SizeOf(shfi), flags) != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        using (Icon ico = Icon.FromHandle(shfi.hIcon))
                        using (Bitmap raw = ico.ToBitmap())
                        {
                            return ResizeBitmap(raw, targetSize);
                        }
                    }
                    finally
                    {
                        DestroyIcon(shfi.hIcon);
                    }
                }
            }
            catch { }
            return null;
        }

        private static Bitmap TryLoadUwpLogo(string installDir, int targetSize)
        {
            try
            {
                string manifest = Path.Combine(installDir, "AppxManifest.xml");
                if (!File.Exists(manifest)) return null;
                string xml = File.ReadAllText(manifest);
                string[] attrs = { "Square44x44Logo", "Square150x150Logo", "SmallLogo", "Logo" };
                foreach (string attr in attrs)
                {
                    Match m = Regex.Match(xml, attr + "\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string rel = m.Groups[1].Value.Replace("/", "\\");
                    string direct = Path.Combine(installDir, rel);
                    if (File.Exists(direct))
                    {
                        using (Image img = Image.FromFile(direct))
                            return ResizeBitmap(img, targetSize);
                    }
                    // Try scaled variant like Assets\Square44x44Logo.scale-100.png
                    string dir = Path.GetDirectoryName(direct);
                    string stem = Path.GetFileNameWithoutExtension(direct);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        string[] matches = Directory.GetFiles(dir, stem + "*.png");
                        if (matches.Length > 0)
                        {
                            using (Image img = Image.FromFile(matches[0]))
                                return ResizeBitmap(img, targetSize);
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string FindBestExeForIcon(string dir, string displayName)
        {
            try
            {
                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
                if (exes.Length == 0)
                {
                    // Check one level deeper (e.g. VALORANT\live\VALORANT.exe or Binaries\Win64)
                    foreach (string sub in Directory.GetDirectories(dir))
                    {
                        string[] subExes = Directory.GetFiles(sub, "*.exe", SearchOption.TopDirectoryOnly);
                        if (subExes.Length > 0) { exes = subExes; break; }
                    }
                }
                if (exes.Length == 0) return "";

                foreach (string exe in exes)
                {
                    string fn = (Path.GetFileNameWithoutExtension(exe) ?? "").ToLowerInvariant();
                    if (!fn.Contains("unins") && !fn.Contains("crash") && !fn.Contains("redist") && !fn.Contains("setup"))
                        return exe;
                }
                return exes[0];
            }
            catch { return ""; }
        }

        private static Bitmap ResizeBitmap(Image src, int targetSize)
        {
            var dest = new Bitmap(targetSize, targetSize);
            using (Graphics g = Graphics.FromImage(dest))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(src, 0, 0, targetSize, targetSize);
            }
            return dest;
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}

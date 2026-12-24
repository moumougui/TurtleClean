using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GeekPlusSetup
{
    static class SetupProgram
    {
        public const string AppName = "TurtleClean";
        public const string AppDisplayTitle = "TurtleClean · 小龟卸载";
        public const string AppVersion = "1.2.0";
        public const string Publisher = "TurtleClean";
        public const string RegKeyName = "TurtleClean";

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Length > 0 && args[0].Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                RunUninstall();
                return;
            }

            try
            {
                Application.Run(new SetupForm());
            }
            catch (Exception ex)
            {
                MessageBox.Show("安装程序启动失败：\n" + ex.Message, AppName + " 安装程序", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void RunUninstall()
        {
            DialogResult dr = MessageBox.Show(
                "确定要卸载 " + AppName + " 吗？",
                "卸载 " + AppName,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            try
            {
                foreach (Process p in Process.GetProcessesByName("TurtleClean"))
                {
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                }

                // Remove shortcuts
                TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), AppName + ".lnk"));
                TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"));
                string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName);
                TryDeleteDir(startDir);

                // Remove Uninstall registry key
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    hklm.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + RegKeyName, false);
                }

                string installDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                TryDeleteFile(Path.Combine(installDir, "TurtleClean.exe"));
                TryDeleteFile(Path.Combine(installDir, "app.ico"));
                TryDeleteFile(Path.Combine(installDir, "turtleclean_portable_dirs.txt"));

                // Self-delete Uninstall.exe & install directory after exit
                string cmd = string.Format("/C timeout /T 1 /NOBREAK > NUL & rmdir /S /Q \"{0}\"", installDir);
                Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false });

                MessageBox.Show(AppName + " 已成功卸载。", "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("卸载过程中出现错误：\n" + ex.Message, "卸载失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void TryDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }
    }

    public class SetupForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        private TextBox _txtDir;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkLaunchAfter;
        private ProgressBar _progress;
        private Label _lblStatus;
        private Button _btnInstall;
        private Button _btnBrowse;
        private Button _btnClose;

        private readonly Color _cBg = Color.FromArgb(15, 18, 24);
        private readonly Color _cCard = Color.FromArgb(26, 31, 41);
        private readonly Color _cBorder = Color.FromArgb(46, 55, 72);
        private readonly Color _cText = Color.FromArgb(241, 245, 249);
        private readonly Color _cMuted = Color.FromArgb(148, 163, 184);

        public SetupForm()
        {
            InitUI();
        }

        private void InitUI()
        {
            this.Text = SetupProgram.AppDisplayTitle + " v" + SetupProgram.AppVersion + " 安装程序";
            this.Size = new Size(560, 430);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Microsoft YaHei UI", 9.5f);
            this.BackColor = _cBg;
            this.ForeColor = _cText;

            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                {
                    if (s != null) this.Icon = new Icon(s);
                }
            }
            catch { }

            this.HandleCreated += delegate
            {
                try
                {
                    int val = 1;
                    DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref val, sizeof(int));
                }
                catch { }
            };

            // Header Banner
            var header = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = _cCard, Padding = new Padding(22, 18, 22, 14) };
            var picLogo = new PictureBox
            {
                Left = 22,
                Top = 20,
                Width = 54,
                Height = 54,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = CreateBrandBitmap(54)
            };
            var lblTitle = new Label
            {
                Left = 90,
                Top = 20,
                Width = 420,
                Height = 30,
                Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
                ForeColor = _cText,
                Text = "安装 TurtleClean · 小龟卸载"
            };
            var lblSub = new Label
            {
                Left = 90,
                Top = 52,
                Width = 420,
                Height = 24,
                Font = new Font("Microsoft YaHei UI", 8.8f),
                ForeColor = _cMuted,
                Text = "v1.2.0 x64 · 卸载、全家桶清理、全盘垃圾与百宝箱"
            };
            header.Controls.AddRange(new Control[] { picLogo, lblTitle, lblSub });

            // Main Body
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 12), BackColor = _cBg };

            var lblDir = new Label
            {
                Left = 24,
                Top = 18,
                Width = 480,
                Height = 22,
                ForeColor = _cMuted,
                Text = "安装目标文件夹："
            };

            string defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), SetupProgram.AppName);
            _txtDir = new TextBox
            {
                Left = 24,
                Top = 44,
                Width = 416,
                Height = 30,
                BackColor = _cCard,
                ForeColor = _cText,
                BorderStyle = BorderStyle.FixedSingle,
                Text = defaultDir
            };

            _btnBrowse = new Button
            {
                Text = "浏览...",
                Left = 448,
                Top = 43,
                Width = 74,
                Height = 29,
                BackColor = _cCard,
                ForeColor = _cText,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _btnBrowse.FlatAppearance.BorderColor = _cBorder;
            _btnBrowse.Click += OnBrowseClick;

            _chkDesktop = new CheckBox
            {
                Text = "创建桌面快捷方式",
                Left = 24,
                Top = 92,
                Width = 220,
                Checked = true,
                ForeColor = _cText
            };

            _chkStartMenu = new CheckBox
            {
                Text = "创建开始菜单快捷方式",
                Left = 250,
                Top = 92,
                Width = 240,
                Checked = true,
                ForeColor = _cText
            };

            _chkLaunchAfter = new CheckBox
            {
                Text = "安装完成后立即启动 TurtleClean · 小龟卸载",
                Left = 24,
                Top = 126,
                Width = 420,
                Checked = true,
                ForeColor = _cText
            };

            _progress = new ProgressBar
            {
                Left = 24,
                Top = 172,
                Width = 498,
                Height = 14,
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };

            _lblStatus = new Label
            {
                Left = 24,
                Top = 194,
                Width = 498,
                Height = 24,
                ForeColor = _cMuted,
                Text = "准备就绪，点击“立即安装”开始。"
            };

            body.Controls.AddRange(new Control[] { lblDir, _txtDir, _btnBrowse, _chkDesktop, _chkStartMenu, _chkLaunchAfter, _progress, _lblStatus });

            // Bottom Footer
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = _cCard, Padding = new Padding(24, 14, 24, 14) };

            _btnClose = new Button
            {
                Text = "取消",
                Left = 310,
                Top = 14,
                Width = 92,
                Height = 36,
                BackColor = _cBg,
                ForeColor = _cText,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _btnClose.FlatAppearance.BorderColor = _cBorder;
            _btnClose.Click += delegate { this.Close(); };

            _btnInstall = new Button
            {
                Text = "立即安装",
                Left = 412,
                Top = 14,
                Width = 112,
                Height = 36,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += OnInstallClick;

            footer.Controls.AddRange(new Control[] { _btnClose, _btnInstall });

            this.Controls.Add(body);
            this.Controls.Add(header);
            this.Controls.Add(footer);
        }

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择 TurtleClean · 小龟卸载 的安装目录";
                fbd.SelectedPath = _txtDir.Text;
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    string chosen = fbd.SelectedPath;
                    if (!chosen.EndsWith("TurtleClean", StringComparison.OrdinalIgnoreCase))
                        chosen = Path.Combine(chosen, SetupProgram.AppName);
                    _txtDir.Text = chosen;
                }
            }
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            string targetDir = (_txtDir.Text ?? "").Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("请选择有效的安装目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _btnInstall.Enabled = false;
            _btnBrowse.Enabled = false;
            _txtDir.Enabled = false;

            try
            {
                // 1. Close running TurtleClean instances
                SetStep(15, "正在检查运行中的旧进程...");
                foreach (Process p in Process.GetProcessesByName("TurtleClean"))
                {
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                }

                // 2. Create directory & extract embedded TurtleClean.exe and app.ico
                SetStep(35, "正在释放程序文件...");
                Directory.CreateDirectory(targetDir);

                string exePath = Path.Combine(targetDir, "TurtleClean.exe");
                string icoPath = Path.Combine(targetDir, "app.ico");
                string uninstPath = Path.Combine(targetDir, "Uninstall.exe");

                ExtractResource("TurtleClean.exe", exePath);
                ExtractResource("app.ico", icoPath);

                // Copy self as Uninstall.exe
                SetStep(55, "正在生成卸载程序...");
                string selfPath = Application.ExecutablePath;
                if (!string.Equals(selfPath, uninstPath, StringComparison.OrdinalIgnoreCase))
                    File.Copy(selfPath, uninstPath, true);

                // 3. Create shortcuts
                SetStep(75, "正在创建快捷方式...");
                if (_chkDesktop.Checked)
                {
                    string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), SetupProgram.AppName + ".lnk");
                    CreateShortcut(desktopLnk, exePath, targetDir, icoPath, "TurtleClean · 小龟卸载 - 真实磁盘占用与深度残留清理工具");
                }
                if (_chkStartMenu.Checked)
                {
                    string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), SetupProgram.AppName);
                    Directory.CreateDirectory(startDir);
                    CreateShortcut(Path.Combine(startDir, SetupProgram.AppName + ".lnk"), exePath, targetDir, icoPath, "TurtleClean · 小龟卸载 - 真实磁盘占用与深度残留清理工具");
                    CreateShortcut(Path.Combine(startDir, "卸载 " + SetupProgram.AppName + ".lnk"), uninstPath, targetDir, icoPath, "卸载 TurtleClean · 小龟卸载", "--uninstall");
                }

                // 4. Write Windows Uninstall registry entry
                SetStep(90, "正在注册 Windows 卸载信息...");
                long totalBytes = new FileInfo(exePath).Length + new FileInfo(uninstPath).Length;
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = hklm.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + SetupProgram.RegKeyName))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", SetupProgram.AppDisplayTitle, RegistryValueKind.String);
                        key.SetValue("DisplayVersion", SetupProgram.AppVersion, RegistryValueKind.String);
                        key.SetValue("Publisher", SetupProgram.Publisher, RegistryValueKind.String);
                        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                        key.SetValue("DisplayIcon", exePath + ",0", RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + uninstPath + "\" --uninstall", RegistryValueKind.String);
                        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
                        key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }

                SetStep(100, "安装完成！");

                if (_chkLaunchAfter.Checked)
                {
                    Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true, WorkingDirectory = targetDir });
                }
                else
                {
                    MessageBox.Show(SetupProgram.AppName + " 已安装到：\n" + targetDir, "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

                this.Close();
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "安装失败：" + ex.Message;
                MessageBox.Show("安装过程中发生错误：\n" + ex.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _btnInstall.Enabled = true;
                _btnBrowse.Enabled = true;
                _txtDir.Enabled = true;
            }
        }

        private void SetStep(int percent, string status)
        {
            _progress.Value = percent;
            _lblStatus.Text = status;
            Application.DoEvents();
        }

        private static void ExtractResource(string resName, string destPath)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName))
            {
                if (s == null) throw new Exception("安装包资源缺失：" + resName);
                using (FileStream fs = File.Create(destPath))
                {
                    s.CopyTo(fs);
                }
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir, string iconPath, string desc, string args = "")
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = sc.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
                if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { iconPath + ",0" });
                if (!string.IsNullOrEmpty(args))
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }

        private static Bitmap CreateBrandBitmap(int size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app_logo.png"))
                {
                    if (s != null)
                    {
                        using (Image img = Image.FromStream(s))
                        {
                            var dest = new Bitmap(size, size);
                            using (Graphics g = Graphics.FromImage(dest))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.Clear(Color.Transparent);
                                g.DrawImage(img, 0, 0, size, size);
                            }
                            return dest;
                        }
                    }
                }
            }
            catch { }

            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                var rect = new RectangleF(2, 2, size - 4, size - 4);
                float r = size / 4f;
                float d = r * 2f;
                using (var path = new GraphicsPath())
                {
                    path.AddArc(rect.X, rect.Y, d, d, 180, 90);
                    path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
                    path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                    path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    using (var lg = new LinearGradientBrush(rect, Color.FromArgb(59, 130, 246), Color.FromArgb(37, 99, 235), 45f))
                        g.FillPath(lg, path);
                }
                using (var font = new Font("Segoe UI", size * 0.44f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var fg = new SolidBrush(Color.White))
                    g.DrawString("G+", font, fg, new RectangleF(0, 1, size, size), sf);
            }
            return bmp;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GeekPlus
{
    public class ToolboxDialog : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        private readonly bool _darkMode;
        private Color _cBg, _cSurface, _cCard, _cElevated, _cBorder, _cText, _cMuted, _cAccent;
        private CancellationTokenSource _cts;

        private int _activeTab = 0;
        private readonly List<FluentButton> _tabButtons = new List<FluentButton>();
        private readonly List<Panel> _tabPanels = new List<Panel>();

        // Tab 1: Large File Radar
        private ComboBox _cmbRadarDrive;
        private ComboBox _cmbRadarMin;
        private FluentButton _btnRadarScan;
        private FluentButton _btnRadarBrowse;
        private ListView _lvLarge;
        private Label _lblRadarStatus;
        private string _customRadarDir = "";

        // Tab 2: Startup Manager
        private ListView _lvStartup;
        private Label _lblStartupStatus;

        // Tab 3: File Unlocker
        private TextBox _txtLockPath;
        private ListView _lvLocks;
        private Label _lblLockStatus;

        // Tab 4: Dev Cache Cleaner
        private ListView _lvDevCache;
        private Label _lblDevStatus;
        private FluentButton _btnDevClean;
        private bool _devPopulating = false;
        private bool _devScanned = false;

        public long TotalFreedBytes { get; private set; }

        public ToolboxDialog(bool darkMode, int initialTab = 0)
        {
            _darkMode = darkMode;
            _activeTab = Math.Max(0, Math.Min(3, initialTab));
            InitColors();
            InitUI();
            this.Load += delegate
            {
                SwitchTab(_activeTab);
                LoadStartupTab();
            };
            this.FormClosing += delegate
            {
                if (_cts != null) { try { _cts.Cancel(); } catch { } }
            };
        }

        private void InitColors()
        {
            if (_darkMode)
            {
                _cBg = Color.FromArgb(15, 18, 24);
                _cSurface = Color.FromArgb(22, 26, 34);
                _cCard = Color.FromArgb(27, 32, 42);
                _cElevated = Color.FromArgb(34, 40, 53);
                _cBorder = Color.FromArgb(46, 55, 72);
                _cText = Color.FromArgb(241, 245, 249);
                _cMuted = Color.FromArgb(148, 163, 184);
                _cAccent = Color.FromArgb(59, 130, 246);
            }
            else
            {
                _cBg = Color.FromArgb(241, 245, 249);
                _cSurface = Color.White;
                _cCard = Color.White;
                _cElevated = Color.White;
                _cBorder = Color.FromArgb(226, 232, 240);
                _cText = Color.FromArgb(15, 23, 42);
                _cMuted = Color.FromArgb(100, 116, 139);
                _cAccent = Color.FromArgb(37, 99, 235);
            }
        }

        private void InitUI()
        {
            this.Text = "TurtleClean · 小龟百宝箱";
            this.Icon = AppIconLoader.CreateAppWindowIcon();
            this.Size = new Size(1020, 660);
            this.MinimumSize = new Size(840, 540);
            this.StartPosition = FormStartPosition.CenterParent;
            this.Font = new Font("Microsoft YaHei UI", 9.2f);
            this.BackColor = _cBg;
            this.ForeColor = _cText;

            // Top Tab Bar
            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 58,
                BackColor = _cCard,
                Padding = new Padding(16, 11, 16, 10),
                WrapContents = false
            };

            string[] tabNames = { "大文件透视雷达", "开机自启总管", "文件占用解锁器", "开发缓存清理" };
            for (int i = 0; i < tabNames.Length; i++)
            {
                int idx = i;
                var btn = new FluentButton
                {
                    Text = tabNames[i],
                    Height = 34,
                    CornerRadius = 17,
                    Margin = new Padding(0, 0, 10, 0),
                    Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold)
                };
                btn.Width = TextRenderer.MeasureText(btn.Text, btn.Font).Width + 34;
                btn.Click += delegate { SwitchTab(idx); };
                _tabButtons.Add(btn);
                topBar.Controls.Add(btn);
            }

            var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = _cBg, Padding = new Padding(16, 12, 16, 14) };

            Panel p1 = BuildLargeFileTab();
            Panel p2 = BuildStartupTab();
            Panel p3 = BuildUnlockerTab();
            Panel p4 = BuildDevCacheTab();
            _tabPanels.AddRange(new[] { p1, p2, p3, p4 });
            foreach (Panel p in _tabPanels)
            {
                p.Dock = DockStyle.Fill;
                p.Visible = false;
                contentHost.Controls.Add(p);
            }

            this.Controls.Add(contentHost);
            this.Controls.Add(topBar);

            this.HandleCreated += delegate
            {
                try
                {
                    int val = _darkMode ? 1 : 0;
                    DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref val, sizeof(int));
                    string theme = _darkMode ? "DarkMode_Explorer" : "Explorer";
                    if (_lvLarge != null) SetWindowTheme(_lvLarge.Handle, theme, null);
                    if (_lvStartup != null) SetWindowTheme(_lvStartup.Handle, theme, null);
                    if (_lvLocks != null) SetWindowTheme(_lvLocks.Handle, theme, null);
                    if (_lvDevCache != null) SetWindowTheme(_lvDevCache.Handle, theme, null);
                }
                catch { }
            };
        }

        private void SwitchTab(int idx)
        {
            _activeTab = idx;
            for (int i = 0; i < _tabButtons.Count; i++)
            {
                FluentButton b = _tabButtons[i];
                if (i == idx)
                {
                    b.UseGradient = true;
                    b.NormalColor = Color.FromArgb(59, 130, 246);
                    b.NormalColor2 = Color.FromArgb(37, 99, 235);
                    b.ForeColor = Color.White;
                    b.BorderColor = Color.Transparent;
                }
                else
                {
                    b.UseGradient = false;
                    b.NormalColor = _cElevated;
                    b.HoverColor = _darkMode ? Color.FromArgb(46, 54, 72) : Color.FromArgb(241, 245, 249);
                    b.PressColor = _cBg;
                    b.BorderColor = _cBorder;
                    b.ForeColor = _cMuted;
                }
                b.Invalidate();
                _tabPanels[i].Visible = (i == idx);
            }

            if (idx == 3 && !_devScanned)
            {
                _devScanned = true;
                StartDevCacheScan();
            }
        }

        // ==================== TAB 1: LARGE FILE RADAR ====================
        private Panel BuildLargeFileTab()
        {
            var panel = new Panel { BackColor = _cBg };

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, BackColor = _cBg, WrapContents = false };
            _cmbRadarDrive = new ComboBox { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = _cElevated, ForeColor = _cText, Margin = new Padding(0, 6, 8, 0) };
            foreach (DriveStatusInfo d in DiskCleanerEngine.GetFixedDrives())
                _cmbRadarDrive.Items.Add(d.DriveLetter + "\\ (" + d.VolumeLabel + ")");
            if (_cmbRadarDrive.Items.Count > 0) _cmbRadarDrive.SelectedIndex = 0;

            _cmbRadarMin = new ComboBox { Width = 116, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = _cElevated, ForeColor = _cText, Margin = new Padding(0, 6, 8, 0) };
            _cmbRadarMin.Items.AddRange(new object[] { "大于 100 MB", "大于 200 MB", "大于 500 MB", "大于 1 GB" });
            _cmbRadarMin.SelectedIndex = 0;

            _btnRadarBrowse = MakeSecBtn("指定目录...");
            _btnRadarBrowse.Click += delegate
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                    {
                        _customRadarDir = fbd.SelectedPath;
                        StartLargeFileScan(_customRadarDir);
                    }
                }
            };

            _btnRadarScan = MakePrimaryBtn("开始透视扫描");
            _btnRadarScan.Click += delegate
            {
                string sel = _cmbRadarDrive.SelectedItem != null ? _cmbRadarDrive.SelectedItem.ToString() : "C:\\";
                string drv = sel.Length >= 3 ? sel.Substring(0, 3) : "C:\\";
                StartLargeFileScan(drv);
            };

            bar.Controls.AddRange(new Control[] { _cmbRadarDrive, _cmbRadarMin, _btnRadarScan, _btnRadarBrowse });

            var card = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvLarge = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText
            };
            _lvLarge.Columns.Add("文件名", 230);
            _lvLarge.Columns.Add("文件大小", 104, HorizontalAlignment.Right);
            _lvLarge.Columns.Add("类型", 72);
            _lvLarge.Columns.Add("修改日期", 104);
            _lvLarge.Columns.Add("完整路径（双击定位）", 440);
            _lvLarge.DoubleClick += delegate { LocateSelectedLargeFile(); };
            card.Controls.Add(_lvLarge);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = _cBg, Padding = new Padding(0, 10, 0, 0) };
            var rightFlow1 = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cBg, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            var btnPerm = MakeDangerBtn("永久删除");
            btnPerm.Margin = new Padding(8, 2, 0, 0);
            btnPerm.Click += delegate { DeleteSelectedLargeFile(false); };

            var btnRecycle = MakePrimaryBtn("移入回收站");
            btnRecycle.Margin = new Padding(8, 2, 0, 0);
            btnRecycle.Click += delegate { DeleteSelectedLargeFile(true); };

            var btnOpen = MakeSecBtn("定位文件");
            btnOpen.Margin = new Padding(0, 2, 0, 0);
            btnOpen.Click += delegate { LocateSelectedLargeFile(); };

            rightFlow1.Controls.AddRange(new Control[] { btnPerm, btnRecycle, btnOpen });

            _lblRadarStatus = new Label { Dock = DockStyle.Fill, ForeColor = _cMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "选择磁盘分区并点击“开始透视扫描”，快速揪出占用最大的前 100 个大文件。" };
            bottom.Controls.Add(_lblRadarStatus);
            bottom.Controls.Add(rightFlow1);

            panel.Controls.Add(card);
            panel.Controls.Add(bar);
            panel.Controls.Add(bottom);
            return panel;
        }

        private void StartLargeFileScan(string rootDir)
        {
            long[] mins = { 100L * 1024 * 1024, 200L * 1024 * 1024, 500L * 1024 * 1024, 1024L * 1024 * 1024 };
            long minBytes = mins[Math.Max(0, _cmbRadarMin.SelectedIndex)];

            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            _btnRadarScan.Enabled = false;
            _lblRadarStatus.Text = "正在高速扫描 " + rootDir + " 中的大文件...";
            this.Cursor = Cursors.WaitCursor;

            Task.Factory.StartNew(delegate
            {
                List<LargeFileEntry> files = PowerToolsEngine.ScanLargeFiles(rootDir, minBytes, 100, delegate(string msg)
                {
                    SafeUi(delegate { _lblRadarStatus.Text = msg; });
                }, token);

                SafeUi(delegate
                {
                    this.Cursor = Cursors.Default;
                    _btnRadarScan.Enabled = true;
                    if (token.IsCancellationRequested) return;

                    _lvLarge.BeginUpdate();
                    _lvLarge.Items.Clear();
                    foreach (LargeFileEntry f in files)
                    {
                        var lvi = new ListViewItem(f.FileName);
                        lvi.SubItems.Add(FormatHelper.FormatBytes(f.SizeBytes));
                        lvi.SubItems.Add(string.IsNullOrEmpty(f.Extension) ? "-" : f.Extension);
                        lvi.SubItems.Add(f.LastModified == DateTime.MinValue ? "-" : f.LastModified.ToString("yyyy-MM-dd"));
                        lvi.SubItems.Add(f.FullPath);
                        lvi.Tag = f;
                        _lvLarge.Items.Add(lvi);
                    }
                    _lvLarge.EndUpdate();
                    long sum = files.Sum(x => x.SizeBytes);
                    _lblRadarStatus.Text = string.Format("扫描完成：在 {0} 中找到 {1} 个大文件（Top {1} 合计占用 {2}）", rootDir, files.Count, FormatHelper.FormatBytes(sum));
                });
            });
        }

        private void LocateSelectedLargeFile()
        {
            if (_lvLarge.SelectedItems.Count == 0) return;
            LargeFileEntry f = _lvLarge.SelectedItems[0].Tag as LargeFileEntry;
            if (f != null && File.Exists(f.FullPath))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + f.FullPath + "\"") { UseShellExecute = true }); } catch { }
            }
        }

        private void DeleteSelectedLargeFile(bool toRecycleBin)
        {
            if (_lvLarge.SelectedItems.Count == 0) return;
            LargeFileEntry f = _lvLarge.SelectedItems[0].Tag as LargeFileEntry;
            if (f == null) return;

            string verb = toRecycleBin ? "移入回收站" : "永久删除（无法恢复）";
            if (MessageBox.Show(string.Format("确定将以下大文件【{0}】吗？\n\n{1}\n大小：{2}", verb, f.FullPath, FormatHelper.FormatBytes(f.SizeBytes)),
                "确认删除大文件", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            bool ok = false;
            if (toRecycleBin)
            {
                ok = SafetyHelper.SendToRecycleBin(f.FullPath);
            }
            else
            {
                try { File.SetAttributes(f.FullPath, FileAttributes.Normal); File.Delete(f.FullPath); ok = true; }
                catch (Exception ex) { MessageBox.Show("删除失败：" + ex.Message + "\n\n可尝试切换到“文件占用解锁器”查看占用进程。", "删除失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }

            if (ok)
            {
                TotalFreedBytes += f.SizeBytes;
                TurtleStats.RecordFreed(f.SizeBytes, 0);
                _lvLarge.SelectedItems[0].Remove();
                _lblRadarStatus.Text = "已成功释放 " + FormatHelper.FormatBytes(f.SizeBytes) + "：" + f.FileName;
            }
        }

        // ==================== TAB 2: REVERSIBLE STARTUP MANAGER ====================
        private Panel BuildStartupTab()
        {
            var panel = new Panel { BackColor = _cBg };

            var card = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvStartup = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText
            };
            _lvStartup.Columns.Add("状态", 78);
            _lvStartup.Columns.Add("启动项名称", 190);
            _lvStartup.Columns.Add("来源位置", 165);
            _lvStartup.Columns.Add("启动命令 / 目标路径", 510);
            _lvStartup.DoubleClick += delegate { ToggleSelectedStartup(); };
            card.Controls.Add(_lvStartup);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = _cBg, Padding = new Padding(0, 10, 0, 0) };
            var rightFlow2 = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cBg, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            var btnDel = MakeDangerBtn("彻底删除");
            btnDel.Margin = new Padding(8, 2, 0, 0);
            btnDel.Click += delegate { DeleteSelectedStartup(); };

            var btnToggle = MakePrimaryBtn("禁用 / 恢复");
            btnToggle.Margin = new Padding(8, 2, 0, 0);
            btnToggle.Click += delegate { ToggleSelectedStartup(); };

            var btnLocate = MakeSecBtn("定位文件");
            btnLocate.Margin = new Padding(8, 2, 0, 0);
            btnLocate.Click += delegate { LocateSelectedStartup(); };

            var btnRefresh = MakeSecBtn("↻ 刷新");
            btnRefresh.Margin = new Padding(0, 2, 0, 0);
            btnRefresh.Click += delegate { LoadStartupTab(); };

            rightFlow2.Controls.AddRange(new Control[] { btnDel, btnToggle, btnLocate, btnRefresh });

            _lblStartupStatus = new Label { Dock = DockStyle.Fill, ForeColor = _cMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "双击或点击按钮可安全禁用/恢复开机自启动（随时可一键还原）。" };
            bottom.Controls.Add(_lblStartupStatus);
            bottom.Controls.Add(rightFlow2);

            panel.Controls.Add(card);
            panel.Controls.Add(bottom);
            return panel;
        }

        private void LoadStartupTab()
        {
            List<StartupEntry> entries = PowerToolsEngine.LoadStartupEntries();
            _lvStartup.BeginUpdate();
            _lvStartup.Items.Clear();
            foreach (StartupEntry e in entries)
            {
                var lvi = new ListViewItem(e.Enabled ? "● 已启用" : "○ 已禁用");
                lvi.SubItems.Add(e.Name);
                lvi.SubItems.Add(e.SourceLabel);
                lvi.SubItems.Add(e.Command);
                lvi.ForeColor = e.Enabled ? (_darkMode ? Color.FromArgb(110, 231, 183) : Color.FromArgb(4, 120, 87)) : _cMuted;
                lvi.Tag = e;
                _lvStartup.Items.Add(lvi);
            }
            _lvStartup.EndUpdate();
            int enabledCount = entries.Count(x => x.Enabled);
            _lblStartupStatus.Text = string.Format("共发现 {0} 个开机自启动项（{1} 个已启用，{2} 个已禁用）· 禁用后随时可一键恢复",
                entries.Count, enabledCount, entries.Count - enabledCount);
        }

        private void ToggleSelectedStartup()
        {
            if (_lvStartup.SelectedItems.Count == 0) return;
            StartupEntry entry = _lvStartup.SelectedItems[0].Tag as StartupEntry;
            if (entry == null) return;
            string err;
            if (PowerToolsEngine.ToggleStartupEntry(entry, out err))
                LoadStartupTab();
            else
                MessageBox.Show("切换状态失败：" + err, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void LocateSelectedStartup()
        {
            if (_lvStartup.SelectedItems.Count == 0) return;
            StartupEntry entry = _lvStartup.SelectedItems[0].Tag as StartupEntry;
            if (entry == null) return;
            string path = entry.Kind == StartupItemKind.StartupFolderFile ? entry.FilePath : SafePathHelper.ExtractExePath(entry.Command);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); } catch { }
            }
        }

        private void DeleteSelectedStartup()
        {
            if (_lvStartup.SelectedItems.Count == 0) return;
            StartupEntry entry = _lvStartup.SelectedItems[0].Tag as StartupEntry;
            if (entry == null) return;
            if (MessageBox.Show("确定删除开机自启动项“" + entry.Name + "”吗？（注册表项删除前将自动导出备份）",
                "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            string err;
            if (PowerToolsEngine.DeleteStartupEntry(entry, out err))
                LoadStartupTab();
            else
                MessageBox.Show("删除失败：" + err, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // ==================== TAB 3: FILE UNLOCKER ====================
        private Panel BuildUnlockerTab()
        {
            var panel = new Panel { BackColor = _cBg, AllowDrop = true };
            panel.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            panel.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    _txtLockPath.Text = files[0];
                    InspectLockPath(files[0]);
                }
            };

            var topCard = new RoundedCard { Dock = DockStyle.Top, Height = 64, CornerRadius = 12, CardBackColor = _cCard, BorderColor = _cBorder, Padding = new Padding(12, 13, 12, 12) };
            var lockBtnFlow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cCard, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            var btnCheck = MakePrimaryBtn("检测占用");
            btnCheck.Margin = new Padding(8, 0, 0, 0);
            btnCheck.Click += delegate { InspectLockPath(_txtLockPath.Text); };

            var btnPickDir = MakeSecBtn("选文件夹...");
            btnPickDir.Margin = new Padding(8, 0, 0, 0);
            btnPickDir.Click += delegate
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtLockPath.Text = fbd.SelectedPath;
                        InspectLockPath(fbd.SelectedPath);
                    }
                }
            };

            var btnPickFile = MakeSecBtn("选文件...");
            btnPickFile.Margin = new Padding(8, 0, 0, 0);
            btnPickFile.Click += delegate
            {
                using (var ofd = new OpenFileDialog())
                {
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtLockPath.Text = ofd.FileName;
                        InspectLockPath(ofd.FileName);
                    }
                }
            };

            lockBtnFlow.Controls.AddRange(new Control[] { btnCheck, btnPickDir, btnPickFile });

            var txtWrap = new Panel { Dock = DockStyle.Fill, BackColor = _cCard, Padding = new Padding(0, 4, 8, 0) };
            _txtLockPath = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = _cElevated,
                ForeColor = _cText,
                BorderStyle = BorderStyle.FixedSingle,
                Text = "把删不掉的文件或文件夹直接拖进此窗口，或点击右侧按钮选择..."
            };
            txtWrap.Controls.Add(_txtLockPath);

            topCard.Controls.Add(txtWrap);
            topCard.Controls.Add(lockBtnFlow);

            var listWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = _cBg };
            var card = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvLocks = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText
            };
            _lvLocks.Columns.Add("占用进程名", 160);
            _lvLocks.Columns.Add("PID", 76, HorizontalAlignment.Right);
            _lvLocks.Columns.Add("程序描述", 180);
            _lvLocks.Columns.Add("占用方式", 180);
            _lvLocks.Columns.Add("进程路径", 340);
            card.Controls.Add(_lvLocks);
            listWrap.Controls.Add(card);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = _cBg, Padding = new Padding(0, 10, 0, 0) };
            var rightFlow3 = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cBg, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            var btnUnlockDel = MakePrimaryBtn("全部解锁并移入回收站");
            btnUnlockDel.Margin = new Padding(8, 2, 0, 0);
            btnUnlockDel.Click += delegate { UnlockAndDeleteTarget(); };

            var btnKillOne = MakeDangerBtn("结束选中进程");
            btnKillOne.Margin = new Padding(0, 2, 0, 0);
            btnKillOne.Click += delegate { KillSelectedLockProcess(); };

            rightFlow3.Controls.AddRange(new Control[] { btnUnlockDel, btnKillOne });

            _lblLockStatus = new Label { Dock = DockStyle.Fill, ForeColor = _cMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "基于 Windows Restart Manager API，支持拖拽检测被锁定的文件或目录。" };
            bottom.Controls.Add(_lblLockStatus);
            bottom.Controls.Add(rightFlow3);

            panel.Controls.Add(listWrap);
            panel.Controls.Add(topCard);
            panel.Controls.Add(bottom);
            return panel;
        }

        private void InspectLockPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
            {
                _lblLockStatus.Text = "请输入或拖入一个真实存在的文件或文件夹路径。";
                return;
            }

            this.Cursor = Cursors.WaitCursor;
            List<LockedProcessInfo> locks = PowerToolsEngine.FindLockingProcesses(path);
            this.Cursor = Cursors.Default;

            _lvLocks.BeginUpdate();
            _lvLocks.Items.Clear();
            foreach (LockedProcessInfo lp in locks)
            {
                var lvi = new ListViewItem(lp.ProcessName);
                lvi.SubItems.Add(lp.Pid.ToString());
                lvi.SubItems.Add(lp.AppDescription);
                lvi.SubItems.Add(lp.Reason);
                lvi.SubItems.Add(lp.ExePath);
                lvi.Tag = lp;
                _lvLocks.Items.Add(lvi);
            }
            _lvLocks.EndUpdate();

            _lblLockStatus.Text = locks.Count == 0
                ? "未检测到任何进程占用此路径！你可以直接安全删除它。"
                : string.Format("共检测到 {0} 个进程正在占用此路径，可点击右侧按钮一键结束解锁。", locks.Count);
        }

        private void KillSelectedLockProcess()
        {
            if (_lvLocks.SelectedItems.Count == 0) return;
            LockedProcessInfo lp = _lvLocks.SelectedItems[0].Tag as LockedProcessInfo;
            if (lp == null) return;
            if (MessageBox.Show(string.Format("确定强制结束进程 {0} (PID: {1}) 吗？", lp.ProcessName, lp.Pid),
                "确认结束进程", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                using (Process p = Process.GetProcessById(lp.Pid))
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
                InspectLockPath(_txtLockPath.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show("结束进程失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void UnlockAndDeleteTarget()
        {
            string target = (_txtLockPath.Text ?? "").Trim();
            if (!File.Exists(target) && !Directory.Exists(target)) return;
            if (Directory.Exists(target) && !SafePathHelper.IsSafeAppDirectory(target))
            {
                MessageBox.Show("安全保护已阻止删除受保护的系统根目录：" + target, "安全拦截", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show("将先结束列表中所有占用进程，然后把以下路径移入回收站：\n\n" + target + "\n\n是否继续？",
                "确认解锁并删除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            foreach (ListViewItem lvi in _lvLocks.Items)
            {
                LockedProcessInfo lp = lvi.Tag as LockedProcessInfo;
                if (lp == null) continue;
                try
                {
                    using (Process p = Process.GetProcessById(lp.Pid)) { p.Kill(); p.WaitForExit(2000); }
                }
                catch { }
            }
            Thread.Sleep(350);

            if (SafetyHelper.SendToRecycleBin(target))
            {
                _lvLocks.Items.Clear();
                _lblLockStatus.Text = "解锁并移入回收站成功！";
                MessageBox.Show("已成功解锁并移入回收站！", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("部分句柄仍未释放，请重新点击“检测占用”查看。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                InspectLockPath(target);
            }
        }

        // ==================== TAB 4: DEV CACHE CLEANER ====================
        private Panel BuildDevCacheTab()
        {
            var panel = new Panel { BackColor = _cBg };

            var card = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvDevCache = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText
            };
            _lvDevCache.Columns.Add("开发工具缓存（双击打开目录）", 220);
            _lvDevCache.Columns.Add("占用大小", 110, HorizontalAlignment.Right);
            _lvDevCache.Columns.Add("文件数", 86, HorizontalAlignment.Right);
            _lvDevCache.Columns.Add("说明", 510);
            _lvDevCache.ItemChecked += delegate { UpdateDevSummary(); };
            _lvDevCache.DoubleClick += delegate
            {
                if (_lvDevCache.SelectedItems.Count == 0) return;
                DevCacheEntry d = _lvDevCache.SelectedItems[0].Tag as DevCacheEntry;
                if (d != null && d.Paths.Count > 0 && Directory.Exists(d.Paths[0]))
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + d.Paths[0] + "\"") { UseShellExecute = true }); } catch { }
                }
            };
            card.Controls.Add(_lvDevCache);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = _cBg, Padding = new Padding(0, 10, 0, 0) };
            var rightFlow4 = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cBg, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            _btnDevClean = new FluentButton
            {
                Text = "一键清理选中开发缓存",
                Height = 36,
                CornerRadius = 9,
                UseGradient = true,
                NormalColor = Color.FromArgb(16, 185, 129),
                NormalColor2 = Color.FromArgb(5, 150, 105),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                Margin = new Padding(8, 2, 0, 0)
            };
            _btnDevClean.Width = Math.Max(160, TextRenderer.MeasureText(_btnDevClean.Text, _btnDevClean.Font).Width + 32);
            _btnDevClean.Click += delegate { CleanSelectedDevCaches(); };

            var btnRescan = MakeSecBtn("↻ 重新扫描");
            btnRescan.Margin = new Padding(0, 2, 0, 0);
            btnRescan.Click += delegate { StartDevCacheScan(); };

            rightFlow4.Controls.AddRange(new Control[] { _btnDevClean, btnRescan });

            _lblDevStatus = new Label { Dock = DockStyle.Fill, ForeColor = _cMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "扫描 npm / pnpm / pip / uv / NuGet / Gradle / Maven / Cargo / Go / VS Code 缓存..." };
            bottom.Controls.Add(_lblDevStatus);
            bottom.Controls.Add(rightFlow4);

            panel.Controls.Add(card);
            panel.Controls.Add(bottom);
            return panel;
        }

        private void StartDevCacheScan()
        {
            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            _lblDevStatus.Text = "正在扫描本机开发工具缓存...";
            Task.Factory.StartNew(delegate
            {
                List<DevCacheEntry> list = PowerToolsEngine.ScanDevCaches(delegate(string m)
                {
                    SafeUi(delegate { _lblDevStatus.Text = m; });
                }, token);

                SafeUi(delegate
                {
                    if (token.IsCancellationRequested) return;
                    _devPopulating = true;
                    _lvDevCache.BeginUpdate();
                    _lvDevCache.Items.Clear();
                    foreach (DevCacheEntry d in list)
                    {
                        var lvi = new ListViewItem(d.ToolName);
                        lvi.SubItems.Add(FormatHelper.FormatBytes(d.SizeBytes));
                        lvi.SubItems.Add(string.Format("{0:N0}", d.FileCount));
                        lvi.SubItems.Add(d.Description);
                        lvi.Checked = d.CheckedByDefault;
                        lvi.Tag = d;
                        _lvDevCache.Items.Add(lvi);
                    }
                    _lvDevCache.EndUpdate();
                    _devPopulating = false;
                    UpdateDevSummary();
                });
            });
        }

        private void UpdateDevSummary()
        {
            if (_devPopulating || _lvDevCache == null || !_lvDevCache.IsHandleCreated) return;
            long total = 0, sel = 0;
            int selCount = 0;
            for (int i = 0; i < _lvDevCache.Items.Count; i++)
            {
                ListViewItem lvi = _lvDevCache.Items[i];
                if (lvi == null) continue;
                DevCacheEntry d = lvi.Tag as DevCacheEntry;
                if (d == null) continue;
                total += d.SizeBytes;
                if (lvi.Checked) { sel += d.SizeBytes; selCount++; }
            }
            _btnDevClean.Enabled = selCount > 0;
            _btnDevClean.Invalidate();
            _lblDevStatus.Text = _lvDevCache.Items.Count == 0
                ? "未检测到常见开发工具缓存，很清爽！"
                : string.Format("共发现 {0} 项开发缓存（合计 {1}） | 已勾选 {2} 项（预计释放 {3}）",
                    _lvDevCache.Items.Count, FormatHelper.FormatBytes(total), selCount, FormatHelper.FormatBytes(sel));
        }

        private void CleanSelectedDevCaches()
        {
            var chosen = new List<DiskJunkCategory>();
            long est = 0;
            for (int i = 0; i < _lvDevCache.Items.Count; i++)
            {
                ListViewItem lvi = _lvDevCache.Items[i];
                if (lvi != null && lvi.Checked && lvi.Tag is DevCacheEntry)
                {
                    DevCacheEntry d = (DevCacheEntry)lvi.Tag;
                    est += d.SizeBytes;
                    chosen.Add(new DiskJunkCategory
                    {
                        Name = d.ToolName,
                        Kind = JunkItemKind.FolderContents,
                        TargetFolders = new List<string>(d.Paths),
                        TotalBytes = d.SizeBytes,
                        FileCount = d.FileCount
                    });
                }
            }
            if (chosen.Count == 0) return;

            if (MessageBox.Show(string.Format("确定清理勾选的 {0} 项开发缓存吗？（预计释放 {1}）\n不会影响已安装的运行环境与代码项目。",
                chosen.Count, FormatHelper.FormatBytes(est)), "确认清理开发缓存", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            this.Cursor = Cursors.WaitCursor;
            _btnDevClean.Enabled = false;
            Task.Factory.StartNew(delegate
            {
                DiskCleanResult res = DiskCleanerEngine.CleanCategories(chosen, delegate(string m)
                {
                    SafeUi(delegate { _lblDevStatus.Text = m; });
                }, CancellationToken.None);

                SafeUi(delegate
                {
                    this.Cursor = Cursors.Default;
                    TotalFreedBytes += res.FreedBytes;
                    TurtleStats.RecordFreed(res.FreedBytes, 0);
                    MessageBox.Show(string.Format("开发缓存清理完成！\n\n- 实际释放：{0}\n- 删除文件：{1:N0} 个\n- 跳过占用：{2:N0} 个",
                        FormatHelper.FormatBytes(res.FreedBytes), res.DeletedFiles, res.SkippedInUse),
                        "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    StartDevCacheScan();
                });
            });
        }

        // ==================== HELPERS ====================
        private FluentButton MakePrimaryBtn(string text)
        {
            var b = new FluentButton
            {
                Text = text,
                Height = 36,
                CornerRadius = 9,
                Margin = new Padding(0, 3, 8, 0),
                UseGradient = true,
                NormalColor = Color.FromArgb(59, 130, 246),
                NormalColor2 = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold)
            };
            b.Width = Math.Max(86, TextRenderer.MeasureText(b.Text, b.Font).Width + 30);
            return b;
        }

        private FluentButton MakeSecBtn(string text)
        {
            var b = new FluentButton
            {
                Text = text,
                Height = 36,
                CornerRadius = 9,
                Margin = new Padding(0, 3, 8, 0),
                NormalColor = _cElevated,
                HoverColor = _darkMode ? Color.FromArgb(46, 54, 72) : Color.FromArgb(241, 245, 249),
                PressColor = _cBg,
                BorderColor = _cBorder,
                ForeColor = _cText,
                Font = new Font("Microsoft YaHei UI", 8.8f)
            };
            b.Width = Math.Max(78, TextRenderer.MeasureText(b.Text, b.Font).Width + 28);
            return b;
        }

        private FluentButton MakeDangerBtn(string text)
        {
            var b = new FluentButton
            {
                Text = text,
                Height = 36,
                CornerRadius = 9,
                NormalColor = _darkMode ? Color.FromArgb(62, 27, 34) : Color.FromArgb(254, 242, 242),
                HoverColor = _darkMode ? Color.FromArgb(88, 34, 42) : Color.FromArgb(254, 226, 226),
                PressColor = _darkMode ? Color.FromArgb(127, 29, 29) : Color.FromArgb(252, 165, 165),
                BorderColor = _darkMode ? Color.FromArgb(153, 47, 58) : Color.FromArgb(248, 113, 113),
                ForeColor = _darkMode ? Color.FromArgb(252, 165, 165) : Color.FromArgb(185, 28, 28),
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold)
            };
            b.Width = Math.Max(82, TextRenderer.MeasureText(b.Text, b.Font).Width + 28);
            return b;
        }

        private void SafeUi(Action action)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try
            {
                if (this.InvokeRequired) this.BeginInvoke(action);
                else action();
            }
            catch { }
        }
    }
}

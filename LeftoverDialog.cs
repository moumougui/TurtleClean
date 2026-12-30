using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GeekPlus
{
    public class LeftoverDialog : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        private readonly List<InstalledApp> _apps;
        private readonly string _titleLabel;
        private readonly List<LeftoverItem> _items;
        private readonly bool _darkMode;

        private Color _cBg, _cSurface, _cCard, _cElevated, _cBorder, _cText, _cMuted;

        private DoubleBufferedListView _listView;
        private Label _lblSummary;
        private CheckBox _chkRecycleBin;
        private CheckBox _chkBackupReg;
        private FluentButton _btnDelete;
        private FluentButton _btnCancel;
        private bool _isPopulating = false;

        public bool CleanedAny { get; private set; }
        public long FreedBytes { get; private set; }

        public LeftoverDialog(InstalledApp app, List<LeftoverItem> items, bool darkMode)
            : this(new List<InstalledApp> { app }, app != null ? app.DisplayName : "", items, darkMode)
        {
        }

        public LeftoverDialog(List<InstalledApp> apps, string titleLabel, List<LeftoverItem> items, bool darkMode)
        {
            _apps = apps ?? new List<InstalledApp>();
            _titleLabel = string.IsNullOrEmpty(titleLabel) ? "批量清理" : titleLabel;
            _items = items ?? new List<LeftoverItem>();
            _darkMode = darkMode;
            InitColors();
            InitUI();
            this.Load += delegate { Populate(); };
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
            }
        }

        private void InitUI()
        {
            this.Text = "残留扫描与清理 - " + _titleLabel;
            this.Icon = AppIconLoader.CreateAppWindowIcon();
            this.Size = new Size(920, 560);
            this.MinimumSize = new Size(740, 440);
            this.StartPosition = FormStartPosition.CenterParent;
            this.Font = new Font("Microsoft YaHei UI", 9.2f);
            this.BackColor = _cBg;
            this.ForeColor = _cText;

            this.HandleCreated += delegate
            {
                try
                {
                    int val = _darkMode ? 1 : 0;
                    DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref val, sizeof(int));
                    string theme = _darkMode ? "DarkMode_Explorer" : "Explorer";
                    if (_listView != null) SetWindowTheme(_listView.Handle, theme, null);
                }
                catch { }
            };

            // Top summary header
            var topPanel = new Panel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(16, 10, 16, 8), BackColor = _cCard };
            _lblSummary = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                ForeColor = _cText,
                BackColor = _cCard,
                TextAlign = ContentAlignment.MiddleLeft
            };
            topPanel.Controls.Add(_lblSummary);

            // Middle list inside rounded card
            var listWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 10), BackColor = _cBg };
            var listCard = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _listView = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = !_darkMode,
                BackColor = _cSurface,
                ForeColor = _cText,
                BorderStyle = BorderStyle.None
            };
            _listView.Columns.Add("类型", 160);
            _listView.Columns.Add("路径 / 注册表键", 560);
            _listView.Columns.Add("占用大小", 120, HorizontalAlignment.Right);
            _listView.ItemChecked += delegate { UpdateSummary(); };
            _listView.DoubleClick += delegate { OpenSelectedPath(); };
            listCard.Controls.Add(_listView);
            listWrap.Controls.Add(listCard);

            // Bottom footer (2 clean DPI-safe auto-flowing rows — ZERO off-screen clipping!)
            var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 100, Padding = new Padding(16, 10, 16, 12), BackColor = _cCard };

            // Row 1: Safety checkboxes + Backup folder button
            var optFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = _cCard,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };

            _chkRecycleBin = new CheckBox
            {
                Text = "优先移入回收站（可随时还原）",
                AutoSize = true,
                Checked = true,
                ForeColor = _cText,
                BackColor = _cCard,
                Margin = new Padding(0, 5, 16, 0)
            };

            _chkBackupReg = new CheckBox
            {
                Text = "删注册表前自动导出 .reg 备份",
                AutoSize = true,
                Checked = true,
                ForeColor = _cText,
                BackColor = _cCard,
                Margin = new Padding(0, 5, 16, 0)
            };

            var btnOpenBackup = MakeSecBtn("查看备份目录");
            btnOpenBackup.Height = 28;
            btnOpenBackup.Margin = new Padding(0, 1, 0, 0);
            btnOpenBackup.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + SafetyHelper.RegBackupDir + "\"") { UseShellExecute = true }); } catch { }
            };

            optFlow.Controls.AddRange(new Control[] { _chkRecycleBin, _chkBackupReg, btnOpenBackup });

            // Row 2: Left utility buttons + Right primary action buttons
            var btnRow = new Panel { Dock = DockStyle.Fill, BackColor = _cCard, Padding = new Padding(0, 8, 0, 0) };

            var leftFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                BackColor = _cCard,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };
            var btnSelectAll = MakeSecBtn("全选");
            btnSelectAll.Click += delegate { SetAllChecked(true); };

            var btnSelectNone = MakeSecBtn("全不选");
            btnSelectNone.Click += delegate { SetAllChecked(false); };

            var btnBrowse = MakeSecBtn("打开位置");
            btnBrowse.Click += delegate { OpenSelectedPath(); };

            leftFlow.Controls.AddRange(new Control[] { btnSelectAll, btnSelectNone, btnBrowse });

            var rightFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                BackColor = _cCard,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft
            };

            _btnDelete = new FluentButton
            {
                Text = "一键清理选中项",
                Height = 36,
                CornerRadius = 9,
                UseGradient = true,
                NormalColor = Color.FromArgb(239, 68, 68),
                NormalColor2 = Color.FromArgb(185, 28, 28),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                Margin = new Padding(10, 0, 0, 0)
            };
            SizeButton(_btnDelete, 36);
            _btnDelete.Click += OnDeleteClick;

            _btnCancel = MakeSecBtn("关闭");
            _btnCancel.Margin = new Padding(0, 0, 0, 0);
            _btnCancel.Click += delegate { this.Close(); };

            // RightToLeft flow: first added appears rightmost
            rightFlow.Controls.Add(_btnDelete);
            rightFlow.Controls.Add(_btnCancel);

            btnRow.Controls.Add(leftFlow);
            btnRow.Controls.Add(rightFlow);

            bottomPanel.Controls.Add(btnRow);
            bottomPanel.Controls.Add(optFlow);

            this.Controls.Add(listWrap);
            this.Controls.Add(topPanel);
            this.Controls.Add(bottomPanel);
        }

        private FluentButton MakeSecBtn(string text)
        {
            var b = new FluentButton
            {
                Text = text,
                Height = 36,
                CornerRadius = 9,
                NormalColor = _cElevated,
                HoverColor = _darkMode ? Color.FromArgb(46, 54, 72) : Color.FromArgb(241, 245, 249),
                PressColor = _cBg,
                BorderColor = _cBorder,
                ForeColor = _cText,
                Font = new Font("Microsoft YaHei UI", 8.8f),
                Margin = new Padding(0, 0, 8, 0)
            };
            SizeButton(b, 28);
            return b;
        }

        private static void SizeButton(FluentButton b, int extra)
        {
            Size sz = TextRenderer.MeasureText(b.Text ?? "", b.Font);
            b.Width = Math.Max(76, sz.Width + extra);
        }

        private void Populate()
        {
            _isPopulating = true;
            _listView.BeginUpdate();
            _listView.Items.Clear();
            foreach (LeftoverItem item in _items)
            {
                var lvi = new ListViewItem(item.Category);
                lvi.SubItems.Add(item.Path);
                bool hasSize = (item.Kind == LeftoverKind.Directory || item.Kind == LeftoverKind.File || item.Kind == LeftoverKind.Shortcut);
                lvi.SubItems.Add(hasSize ? FormatHelper.FormatBytes(item.SizeBytes) : "-");
                lvi.Checked = item.CheckedByDefault;
                lvi.Tag = item;
                _listView.Items.Add(lvi);
            }
            _listView.EndUpdate();
            _isPopulating = false;
            UpdateSummary();
        }

        private void SetAllChecked(bool check)
        {
            _isPopulating = true;
            foreach (ListViewItem lvi in _listView.Items)
            {
                if (lvi != null) lvi.Checked = check;
            }
            _isPopulating = false;
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            if (_isPopulating || _listView == null || !_listView.IsHandleCreated) return;
            if (_items.Count == 0)
            {
                _lblSummary.Text = "未发现任何残留文件或注册表项。";
                _btnDelete.Enabled = false;
                _btnDelete.Invalidate();
                return;
            }
            int checkedCount = 0;
            long checkedBytes = 0;
            for (int i = 0; i < _listView.Items.Count; i++)
            {
                ListViewItem lvi = _listView.Items[i];
                if (lvi != null && lvi.Checked)
                {
                    checkedCount++;
                    LeftoverItem li = lvi.Tag as LeftoverItem;
                    if (li != null) checkedBytes += li.SizeBytes;
                }
            }
            _lblSummary.Text = string.Format("共发现 {0} 项残留 | 已勾选 {1} 项 (预计释放 {2})。点击右下角红色按钮即可一键清理。",
                _items.Count, checkedCount, FormatHelper.FormatBytes(checkedBytes));
            _btnDelete.Enabled = checkedCount > 0;
            _btnDelete.Invalidate();
        }

        private void OpenSelectedPath()
        {
            if (_listView.SelectedItems.Count == 0) return;
            LeftoverItem li = _listView.SelectedItems[0].Tag as LeftoverItem;
            if (li == null || li.Kind == LeftoverKind.RegistryKey || li.Kind == LeftoverKind.RegistryValue || li.Kind == LeftoverKind.ScheduledTask) return;
            try
            {
                if (Directory.Exists(li.Path))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + li.Path + "\"") { UseShellExecute = true });
                else if (File.Exists(li.Path))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + li.Path + "\"") { UseShellExecute = true });
            }
            catch { }
        }

        private void OnDeleteClick(object sender, EventArgs e)
        {
            var selected = new List<LeftoverItem>();
            foreach (ListViewItem lvi in _listView.Items)
            {
                if (lvi != null && lvi.Checked && lvi.Tag is LeftoverItem)
                    selected.Add((LeftoverItem)lvi.Tag);
            }
            if (selected.Count == 0) return;

            bool useRecycle = _chkRecycleBin != null && _chkRecycleBin.Checked;
            bool backupReg = _chkBackupReg != null && _chkBackupReg.Checked;
            string modeDesc = useRecycle ? "移入回收站" : "永久删除";
            DialogResult dr = MessageBox.Show(
                string.Format("确定将勾选的 {0} 项残留【{1}】吗？{2}",
                    selected.Count, modeDesc, backupReg ? "\n（注册表项删除前将自动导出 .reg 备份）" : ""),
                "确认清理",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (dr != DialogResult.Yes) return;

            List<RunningAppProcess> running = UninstallAndLeftoverEngine.FindRunningProcessesForApps(_apps);
            if (running.Count > 0)
            {
                var lines = new List<string>();
                for (int i = 0; i < Math.Min(8, running.Count); i++)
                    lines.Add(string.Format("- {0}.exe (PID: {1})", running[i].Name, running[i].Pid));
                if (running.Count > 8)
                    lines.Add(string.Format("... 等共 {0} 个进程", running.Count));

                DialogResult killDr = MessageBox.Show(
                    "检测到以下属于该软件的进程正在运行，可能会占用文件导致无法删除：\n\n" +
                    string.Join("\n", lines.ToArray()) +
                    "\n\n是否先结束这些进程再继续清理？",
                    "检测到占用进程",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);
                if (killDr == DialogResult.Cancel) return;
                if (killDr == DialogResult.Yes)
                {
                    UninstallAndLeftoverEngine.TerminateProcesses(running);
                    System.Threading.Thread.Sleep(400);
                }
            }

            _btnDelete.Enabled = false;
            this.Cursor = Cursors.WaitCursor;
            long estFreed = 0;
            foreach (LeftoverItem li in selected) estFreed += li.SizeBytes;
            RemovalResult res = UninstallAndLeftoverEngine.DeleteLeftovers(selected, useRecycle, backupReg);
            this.Cursor = Cursors.Default;

            if (res.DeletedCount > 0 || res.ScheduledRebootCount > 0)
            {
                CleanedAny = true;
                FreedBytes = estFreed;
                TurtleStats.RecordFreed(estFreed, _apps.Count);
            }

            string msg = string.Format("清理完成：\n- 已清理：{0} 项\n- 已标记重启后删除：{1} 项\n- 失败：{2} 项",
                res.DeletedCount, res.ScheduledRebootCount, res.FailedCount);
            if (res.Errors.Count > 0)
                msg += "\n\n部分错误：\n" + string.Join("\n", res.Errors.GetRange(0, Math.Min(5, res.Errors.Count)));

            MessageBox.Show(msg, "清理结果", MessageBoxButtons.OK,
                res.FailedCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            this.Close();
        }
    }
}

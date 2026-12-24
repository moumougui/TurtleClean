using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace GeekPlus
{
    public class LeftoverDialog : Form
    {
        private readonly List<InstalledApp> _apps;
        private readonly string _titleLabel;
        private readonly List<LeftoverItem> _items;
        private ListView _listView;
        private Label _lblSummary;
        private CheckBox _chkRecycleBin;
        private CheckBox _chkBackupReg;
        private Button _btnDelete;
        private Button _btnCancel;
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
            InitUI(darkMode);
            this.Load += delegate { Populate(); };
        }

        private void InitUI(bool darkMode)
        {
            this.Text = "残留扫描与清理 - " + _titleLabel;
            this.Size = new Size(820, 520);
            this.MinimumSize = new Size(640, 400);
            this.StartPosition = FormStartPosition.CenterParent;
            this.Font = new Font("Microsoft YaHei UI", 9.5f);

            Color bg = darkMode ? Color.FromArgb(24, 24, 28) : Color.FromArgb(248, 250, 252);
            Color panelBg = darkMode ? Color.FromArgb(32, 32, 38) : Color.White;
            Color fg = darkMode ? Color.FromArgb(235, 238, 245) : Color.FromArgb(15, 23, 42);
            this.BackColor = bg;
            this.ForeColor = fg;

            var topPanel = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(14, 10, 14, 6), BackColor = bg };
            _lblSummary = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = fg, TextAlign = ContentAlignment.MiddleLeft };
            topPanel.Controls.Add(_lblSummary);

            _listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = !darkMode,
                BackColor = panelBg,
                ForeColor = fg,
                BorderStyle = BorderStyle.FixedSingle
            };
            _listView.Columns.Add("类型", 130);
            _listView.Columns.Add("路径 / 注册表键", 520);
            _listView.Columns.Add("占用大小", 110, HorizontalAlignment.Right);
            _listView.ItemChecked += delegate { UpdateSummary(); };
            _listView.DoubleClick += delegate { OpenSelectedPath(); };

            var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 82, Padding = new Padding(14, 8, 14, 10), BackColor = bg };

            _chkRecycleBin = new CheckBox
            {
                Text = "优先移入回收站（可随时后悔还原）",
                Left = 14,
                Top = 6,
                Width = 260,
                Checked = true,
                ForeColor = fg
            };

            _chkBackupReg = new CheckBox
            {
                Text = "删注册表前自动导出 .reg 备份",
                Left = 284,
                Top = 6,
                Width = 230,
                Checked = true,
                ForeColor = fg
            };

            var btnOpenBackup = new Button { Text = "查看备份目录", Width = 104, Height = 24, Left = 524, Top = 5, FlatStyle = FlatStyle.Flat, ForeColor = fg };
            btnOpenBackup.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + SafetyHelper.RegBackupDir + "\"") { UseShellExecute = true }); } catch { }
            };

            var btnSelectAll = new Button { Text = "全选", Width = 76, Height = 32, Left = 14, Top = 40, FlatStyle = FlatStyle.Flat, ForeColor = fg };
            btnSelectAll.Click += delegate { SetAllChecked(true); };

            var btnSelectNone = new Button { Text = "全不选", Width = 76, Height = 32, Left = 98, Top = 40, FlatStyle = FlatStyle.Flat, ForeColor = fg };
            btnSelectNone.Click += delegate { SetAllChecked(false); };

            var btnBrowse = new Button { Text = "打开位置", Width = 88, Height = 32, Left = 182, Top = 40, FlatStyle = FlatStyle.Flat, ForeColor = fg };
            btnBrowse.Click += delegate { OpenSelectedPath(); };

            _btnCancel = new Button { Text = "关闭", Width = 88, Height = 32, Anchor = AnchorStyles.Right | AnchorStyles.Top, Left = 610, Top = 40, FlatStyle = FlatStyle.Flat, ForeColor = fg };
            _btnCancel.Click += delegate { this.Close(); };

            _btnDelete = new Button
            {
                Text = "清理选中项",
                Width = 112,
                Height = 32,
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Left = 706,
                Top = 40,
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnDelete.FlatAppearance.BorderSize = 0;
            _btnDelete.Click += OnDeleteClick;

            bottomPanel.Controls.AddRange(new Control[] { _chkRecycleBin, _chkBackupReg, btnOpenBackup, btnSelectAll, btnSelectNone, btnBrowse, _btnCancel, _btnDelete });

            this.Controls.Add(_listView);
            this.Controls.Add(topPanel);
            this.Controls.Add(bottomPanel);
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
            _lblSummary.Text = string.Format("共发现 {0} 项残留 | 已勾选 {1} 项 (预计释放 {2})。双击任意项可打开所在目录确认。",
                _items.Count, checkedCount, FormatHelper.FormatBytes(checkedBytes));
            _btnDelete.Enabled = checkedCount > 0;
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
                if (lvi.Checked && lvi.Tag is LeftoverItem)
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

            // Check for running processes inside these apps' directories before deleting files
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

            string msg = string.Format("清理完成：\n- 已删除：{0} 项\n- 已标记重启后删除：{1} 项\n- 失败：{2} 项",
                res.DeletedCount, res.ScheduledRebootCount, res.FailedCount);
            if (res.Errors.Count > 0)
                msg += "\n\n部分错误：\n" + string.Join("\n", res.Errors.GetRange(0, Math.Min(5, res.Errors.Count)));

            MessageBox.Show(msg, "清理结果", MessageBoxButtons.OK,
                res.FailedCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            this.Close();
        }
    }
}

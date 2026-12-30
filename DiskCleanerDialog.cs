using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GeekPlus
{
    internal class DriveCardWidget : Control
    {
        public DriveStatusInfo Info { get; set; }
        public bool DarkMode { get; set; }
        public event EventHandler SelectionToggled;

        private bool _hovered = false;

        public DriveCardWidget(DriveStatusInfo info, bool darkMode)
        {
            Info = info;
            DarkMode = darkMode;
            this.Size = new Size(216, 78);
            this.Margin = new Padding(0, 0, 10, 6);
            this.Cursor = Cursors.Hand;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; this.Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; this.Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Info != null)
            {
                Info.Selected = !Info.Selected;
                this.Invalidate();
                if (SelectionToggled != null) SelectionToggled(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = this.Parent != null ? this.Parent.BackColor : (DarkMode ? Color.FromArgb(15, 18, 24) : Color.FromArgb(241, 245, 249));
            g.Clear(parentBg);

            Color cardBg = DarkMode ? Color.FromArgb(27, 32, 42) : Color.White;
            if (_hovered) cardBg = DarkMode ? Color.FromArgb(35, 42, 56) : Color.FromArgb(248, 250, 252);
            Color border = Info.Selected
                ? Color.FromArgb(59, 130, 246)
                : (DarkMode ? Color.FromArgb(46, 55, 72) : Color.FromArgb(203, 213, 225));
            Color fg = DarkMode ? Color.FromArgb(241, 245, 249) : Color.FromArgb(15, 23, 42);
            Color muted = DarkMode ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139);

            var rect = new RectangleF(1f, 1f, this.Width - 2.5f, this.Height - 2.5f);
            using (GraphicsPath path = GfxHelper.RoundedRect(rect, 11f))
            {
                using (var b = new SolidBrush(cardBg)) g.FillPath(b, path);
                using (var p = new Pen(border, Info.Selected ? 1.6f : 1f)) g.DrawPath(p, path);
            }

            // Checkbox indicator top-right
            var cbRect = new RectangleF(this.Width - 28, 10, 16, 16);
            using (GraphicsPath cbp = GfxHelper.RoundedRect(cbRect, 4f))
            {
                if (Info.Selected)
                {
                    using (var b = new SolidBrush(Color.FromArgb(59, 130, 246))) g.FillPath(b, cbp);
                    using (var f = new Font("Segoe UI Symbol", 9.5f, FontStyle.Bold))
                        TextRenderer.DrawText(g, "✓", f, Rectangle.Round(cbRect), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                else
                {
                    using (var p = new Pen(muted, 1.2f)) g.DrawPath(p, cbp);
                }
            }

            // Title: C: 本地磁盘
            string title = Info.DriveLetter + "  " + Info.VolumeLabel;
            using (var tf = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold))
                TextRenderer.DrawText(g, title, tf, new Rectangle(12, 8, this.Width - 46, 22), fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            // Usage Bar
            double pct = Math.Max(0.0, Math.Min(1.0, Info.UsedPercent));
            Color barTrack = DarkMode ? Color.FromArgb(44, 52, 68) : Color.FromArgb(226, 232, 240);
            Color barFill = pct >= 0.90 ? Color.FromArgb(239, 68, 68)
                : (pct >= 0.78 ? Color.FromArgb(245, 158, 11) : Color.FromArgb(59, 130, 246));

            var trackRect = new RectangleF(12, 36, this.Width - 24, 8);
            using (GraphicsPath tp = GfxHelper.RoundedRect(trackRect, 4f))
            using (var tb = new SolidBrush(barTrack))
                g.FillPath(tb, tp);

            float fw = Math.Max(6f, (float)(trackRect.Width * pct));
            var fillRect = new RectangleF(12, 36, fw, 8);
            using (GraphicsPath fp = GfxHelper.RoundedRect(fillRect, 4f))
            using (var fb = new SolidBrush(barFill))
                g.FillPath(fb, fp);

            // Space text
            string spaceStr = string.Format("可用 {0} / {1} ({2:0}%)",
                FormatHelper.FormatBytes(Info.FreeBytes),
                FormatHelper.FormatBytes(Info.TotalBytes),
                pct * 100.0);
            using (var sf = new Font("Microsoft YaHei UI", 7.8f))
                TextRenderer.DrawText(g, spaceStr, sf, new Rectangle(12, 50, this.Width - 24, 20), muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    public class DiskCleanerDialog : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        private readonly bool _darkMode;
        private List<DriveStatusInfo> _drives = new List<DriveStatusInfo>();
        private List<DiskJunkCategory> _categories = new List<DiskJunkCategory>();
        private CancellationTokenSource _cts;
        private bool _isBusy = false;
        private bool _isPopulating = false;

        private Color _cBg, _cSurface, _cCard, _cElevated, _cBorder, _cText, _cMuted;

        private FlowLayoutPanel _drivesFlow;
        private ListView _lvJunk;
        private ProgressBar _progress;
        private Label _lblStatus;
        private FluentButton _btnSelectAll;
        private FluentButton _btnSelectNone;
        private FluentButton _btnRescan;
        private FluentButton _btnClean;
        private FluentButton _btnClose;

        public long TotalFreedBytes { get; private set; }
        public int TotalDeletedFiles { get; private set; }

        public DiskCleanerDialog(bool darkMode)
        {
            _darkMode = darkMode;
            InitColors();
            InitUI();
            this.Load += delegate
            {
                RefreshDriveCards();
                StartScan();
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
            this.Text = "全盘垃圾与无用文件清理 - TurtleClean";
            this.Icon = AppIconLoader.CreateAppWindowIcon();
            this.Size = new Size(980, 640);
            this.MinimumSize = new Size(780, 520);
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
                    if (_lvJunk != null) SetWindowTheme(_lvJunk.Handle, theme, null);
                }
                catch { }
            };

            // Header Banner
            var topBanner = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = _cCard, Padding = new Padding(18, 12, 18, 10) };
            var lblTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
                ForeColor = _cText,
                Text = "多磁盘安全垃圾清理"
            };
            var lblSub = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.4f),
                ForeColor = _cMuted,
                Text = "点击下方磁盘卡片可选择要扫描的分区。仅清理回收站、临时文件、更新缓存、显卡/浏览器缓存与转储文件，绝不碰个人文档和登录密码。"
            };
            topBanner.Controls.Add(lblSub);
            topBanner.Controls.Add(lblTitle);

            // Drive Cards Strip
            var drivesWrap = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = _cBg, Padding = new Padding(16, 12, 16, 4) };
            _drivesFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = _cBg,
                AutoScroll = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };
            drivesWrap.Controls.Add(_drivesFlow);

            // Middle Checklist Card
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 10), BackColor = _cBg };
            var listCard = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvJunk = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText
            };
            _lvJunk.Columns.Add("可清理项目（双击预览目录/文件）", 260);
            _lvJunk.Columns.Add("盘符", 64, HorizontalAlignment.Center);
            _lvJunk.Columns.Add("可释放空间", 110, HorizontalAlignment.Right);
            _lvJunk.Columns.Add("文件数", 86, HorizontalAlignment.Right);
            _lvJunk.Columns.Add("说明", 380);
            _lvJunk.ItemChecked += delegate { UpdateSummary(); };
            _lvJunk.DoubleClick += OnPreviewItemClick;
            listCard.Controls.Add(_lvJunk);
            body.Controls.Add(listCard);

            // Footer (DPI-safe Left/Right FlowLayoutPanels — zero off-screen clipping!)
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = _cCard, Padding = new Padding(16, 10, 16, 12) };

            _progress = new ProgressBar
            {
                Dock = DockStyle.Top,
                Height = 6,
                Visible = false
            };

            _lblStatus = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = _cMuted,
                BackColor = _cCard,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "正在初始化扫描..."
            };

            var btnRow = new Panel { Dock = DockStyle.Fill, BackColor = _cCard, Padding = new Padding(0, 6, 0, 0) };
            var leftFlow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, BackColor = _cCard, WrapContents = false };
            var rightFlow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cCard, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            _btnSelectAll = MakeSecondaryBtn("全选");
            _btnSelectAll.Click += delegate { SetAllChecked(true); };

            _btnSelectNone = MakeSecondaryBtn("全不选");
            _btnSelectNone.Click += delegate { SetAllChecked(false); };

            _btnRescan = MakeSecondaryBtn("↻ 重新扫描选中盘");
            _btnRescan.Click += delegate { StartScan(); };

            leftFlow.Controls.AddRange(new Control[] { _btnSelectAll, _btnSelectNone, _btnRescan });

            _btnClean = new FluentButton
            {
                Text = "一键清理选中项",
                Height = 36,
                CornerRadius = 9,
                UseGradient = true,
                NormalColor = Color.FromArgb(16, 185, 129),
                NormalColor2 = Color.FromArgb(5, 150, 105),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                Margin = new Padding(10, 0, 0, 0)
            };
            _btnClean.Width = Math.Max(140, TextRenderer.MeasureText(_btnClean.Text, _btnClean.Font).Width + 36);
            _btnClean.Click += OnCleanClick;

            _btnClose = MakeSecondaryBtn("关闭");
            _btnClose.Margin = new Padding(0);
            _btnClose.Click += delegate { this.Close(); };

            rightFlow.Controls.Add(_btnClean);
            rightFlow.Controls.Add(_btnClose);

            btnRow.Controls.Add(leftFlow);
            btnRow.Controls.Add(rightFlow);

            footer.Controls.Add(btnRow);
            footer.Controls.Add(_lblStatus);
            footer.Controls.Add(_progress);

            this.Controls.Add(body);
            this.Controls.Add(drivesWrap);
            this.Controls.Add(topBanner);
            this.Controls.Add(footer);
        }

        private FluentButton MakeSecondaryBtn(string text)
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
            b.Width = Math.Max(72, TextRenderer.MeasureText(b.Text, b.Font).Width + 28);
            return b;
        }

        private void RefreshDriveCards()
        {
            var prevSel = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (DriveStatusInfo d in _drives) prevSel[d.DriveLetter] = d.Selected;

            _drives = DiskCleanerEngine.GetFixedDrives();
            foreach (DriveStatusInfo d in _drives)
            {
                bool s;
                if (prevSel.TryGetValue(d.DriveLetter, out s)) d.Selected = s;
            }

            _drivesFlow.SuspendLayout();
            _drivesFlow.Controls.Clear();
            foreach (DriveStatusInfo d in _drives)
            {
                var card = new DriveCardWidget(d, _darkMode);
                _drivesFlow.Controls.Add(card);
            }
            _drivesFlow.ResumeLayout();
        }

        private void StartScan()
        {
            List<string> selectedDrives = _drives.Where(d => d.Selected).Select(d => d.DriveLetter).ToList();
            if (selectedDrives.Count == 0)
            {
                MessageBox.Show("请至少点击选中一个磁盘分区再扫描。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            SetBusy(true);
            _progress.Visible = true;
            _progress.Style = ProgressBarStyle.Marquee;
            _lblStatus.Text = "正在扫描选中磁盘的无用文件与缓存...";

            Task.Factory.StartNew(delegate
            {
                List<DiskJunkCategory> found = DiskCleanerEngine.ScanJunk(selectedDrives, delegate(string msg)
                {
                    SafeUi(delegate { _lblStatus.Text = msg; });
                }, token);

                SafeUi(delegate
                {
                    if (token.IsCancellationRequested) return;
                    _categories = found;
                    PopulateList();
                    _progress.Visible = false;
                    SetBusy(false);
                    UpdateSummary();
                });
            });
        }

        private void PopulateList()
        {
            _isPopulating = true;
            _lvJunk.BeginUpdate();
            _lvJunk.Items.Clear();
            foreach (DiskJunkCategory cat in _categories)
            {
                var lvi = new ListViewItem(cat.Name);
                lvi.SubItems.Add(cat.DriveLetter);
                lvi.SubItems.Add(FormatHelper.FormatBytes(cat.TotalBytes));
                lvi.SubItems.Add(string.Format("{0:N0}", cat.FileCount));
                lvi.SubItems.Add(cat.Description);
                lvi.Checked = cat.CheckedByDefault;
                lvi.Tag = cat;
                _lvJunk.Items.Add(lvi);
            }
            _lvJunk.EndUpdate();
            _isPopulating = false;
        }

        private void SetAllChecked(bool check)
        {
            _isPopulating = true;
            for (int i = 0; i < _lvJunk.Items.Count; i++)
            {
                if (_lvJunk.Items[i] != null) _lvJunk.Items[i].Checked = check;
            }
            _isPopulating = false;
            UpdateSummary();
        }

        private List<DiskJunkCategory> GetCheckedCategories()
        {
            var list = new List<DiskJunkCategory>();
            if (_lvJunk == null || !_lvJunk.IsHandleCreated) return list;
            for (int i = 0; i < _lvJunk.Items.Count; i++)
            {
                ListViewItem lvi = _lvJunk.Items[i];
                if (lvi != null && lvi.Checked && lvi.Tag is DiskJunkCategory)
                    list.Add((DiskJunkCategory)lvi.Tag);
            }
            return list;
        }

        private void UpdateSummary()
        {
            if (_isPopulating || _isBusy || _lvJunk == null || !_lvJunk.IsHandleCreated) return;
            long totalAll = _categories.Sum(c => c.TotalBytes);
            List<DiskJunkCategory> sel = GetCheckedCategories();
            long selBytes = sel.Sum(c => c.TotalBytes);
            int selFiles = sel.Sum(c => c.FileCount);

            _btnClean.Enabled = sel.Count > 0;
            _btnClean.Invalidate();

            if (_categories.Count == 0)
                _lblStatus.Text = "所选磁盘非常干净，未发现明显垃圾文件！";
            else
                _lblStatus.Text = string.Format("共发现 {0} 项（累计 {1}） | 已勾选 {2} 项（预计释放 {3}，共 {4:N0} 个文件）",
                    _categories.Count, FormatHelper.FormatBytes(totalAll), sel.Count, FormatHelper.FormatBytes(selBytes), selFiles);
        }

        private void OnPreviewItemClick(object sender, EventArgs e)
        {
            if (_lvJunk.SelectedItems.Count == 0) return;
            DiskJunkCategory cat = _lvJunk.SelectedItems[0].Tag as DiskJunkCategory;
            if (cat == null) return;

            if (cat.Kind == JunkItemKind.FolderContents && cat.TargetFolders.Count == 1 && Directory.Exists(cat.TargetFolders[0]))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + cat.TargetFolders[0] + "\"") { UseShellExecute = true }); } catch { }
                return;
            }

            var preview = new List<string>();
            if (cat.TargetFolders.Count > 0)
            {
                preview.Add("包含以下目录（最多显示前 12 个）：");
                foreach (string d in cat.TargetFolders.Take(12)) preview.Add("  • " + d);
                if (cat.TargetFolders.Count > 12) preview.Add("  ... 等共 " + cat.TargetFolders.Count + " 个目录");
            }
            else if (cat.TargetFiles.Count > 0)
            {
                preview.Add("包含以下文件（最多显示前 15 个）：");
                foreach (string f in cat.TargetFiles.Take(15)) preview.Add("  • " + f);
                if (cat.TargetFiles.Count > 15) preview.Add("  ... 等共 " + cat.TargetFiles.Count + " 个文件");
            }
            else
            {
                preview.Add(cat.Description);
            }

            MessageBox.Show(string.Join("\n", preview.ToArray()), "清理范围预览 - " + cat.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnCleanClick(object sender, EventArgs e)
        {
            List<DiskJunkCategory> sel = GetCheckedCategories();
            if (sel.Count == 0) return;
            long estBytes = sel.Sum(c => c.TotalBytes);

            DialogResult dr = MessageBox.Show(
                string.Format("确定安全清理勾选的 {0} 项无用文件吗？（预计释放 {1}）\n\n注：正在被系统或程序占用的活跃文件会自动跳过。",
                    sel.Count, FormatHelper.FormatBytes(estBytes)),
                "确认磁盘清理",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            SetBusy(true);
            _progress.Visible = true;
            _progress.Style = ProgressBarStyle.Marquee;

            Task.Factory.StartNew(delegate
            {
                DiskCleanResult res = DiskCleanerEngine.CleanCategories(sel, delegate(string msg)
                {
                    SafeUi(delegate { _lblStatus.Text = msg; });
                }, token);

                SafeUi(delegate
                {
                    TotalFreedBytes += res.FreedBytes;
                    TotalDeletedFiles += res.DeletedFiles;
                    if (res.FreedBytes > 0) TurtleStats.RecordFreed(res.FreedBytes, 0);
                    _progress.Visible = false;
                    SetBusy(false);
                    RefreshDriveCards();

                    string summary = string.Format("清理完成！\n\n- 实际释放空间：{0}\n- 成功删除文件：{1:N0} 个\n- 自动跳过占用中文件：{2:N0} 个",
                        FormatHelper.FormatBytes(res.FreedBytes), res.DeletedFiles, res.SkippedInUse);
                    MessageBox.Show(summary, "磁盘清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    StartScan();
                });
            });
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            _btnSelectAll.Enabled = !busy;
            _btnSelectNone.Enabled = !busy;
            _btnRescan.Enabled = !busy;
            _btnClean.Enabled = !busy;
            this.Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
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

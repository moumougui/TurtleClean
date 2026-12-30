using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GeekPlus
{
    public class SuiteUninstallDialog : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        private readonly List<AppSuiteGroup> _suites;
        private readonly bool _darkMode;
        private AppSuiteGroup _currentSuite;
        private bool _isBusy = false;
        private bool _isPopulating = false;

        private Color _cBg, _cSurface, _cCard, _cElevated, _cBorder, _cText, _cMuted, _cRowAlt, _cRowSel;

        private ListView _lvSuites;
        private Label _lblSuiteTitle;
        private Label _lblSuiteDesc;
        private ListView _lvApps;
        private CheckBox _chkPreferQuiet;
        private ProgressBar _progress;
        private Label _lblStatus;
        private FluentButton _btnSelectAll;
        private FluentButton _btnSelectNone;
        private FluentButton _btnBatchUninstall;
        private FluentButton _btnBatchForce;
        private FluentButton _btnClose;

        public bool AnyChanged { get; private set; }
        public int ProcessedCount { get; private set; }

        public SuiteUninstallDialog(List<AppSuiteGroup> suites, bool darkMode)
        {
            _suites = suites ?? new List<AppSuiteGroup>();
            _darkMode = darkMode;
            InitColors();
            InitUI();
            this.Load += delegate { PopulateSuites(); };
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
                _cRowAlt = Color.FromArgb(25, 30, 39);
                _cRowSel = Color.FromArgb(32, 54, 92);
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
                _cRowAlt = Color.FromArgb(249, 250, 252);
                _cRowSel = Color.FromArgb(219, 234, 254);
            }
        }

        private void InitUI()
        {
            this.Text = "全家桶 / 捆绑软件批量清理 - TurtleClean";
            this.Icon = AppIconLoader.CreateAppWindowIcon();
            this.Size = new Size(1020, 640);
            this.MinimumSize = new Size(820, 520);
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
                    if (_lvSuites != null) SetWindowTheme(_lvSuites.Handle, theme, null);
                    if (_lvApps != null) SetWindowTheme(_lvApps.Handle, theme, null);
                }
                catch { }
            };

            this.FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (_isBusy)
                {
                    MessageBox.Show("批量卸载正在执行中，请等待当前步骤完成。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    e.Cancel = true;
                }
            };

            // Top Banner
            var topBanner = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = _cCard, Padding = new Padding(18, 12, 18, 10) };
            var lblBannerTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
                ForeColor = _cText,
                Text = "全家桶与同厂商捆绑软件一键清理"
            };
            var lblBannerSub = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = _cMuted,
                Text = "已按常见全家桶规则、共享父目录、同厂商和同期安装自动分组。请勾选需要删除的软件，安全软件主程序会自动排在最后卸载。"
            };
            topBanner.Controls.Add(lblBannerSub);
            topBanner.Controls.Add(lblBannerTitle);

            // Middle Split Area
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 10), BackColor = _cBg };
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 10,
                BackColor = _cBg,
                Size = new Size(980, 440)
            };

            // Left: Detected Suites Card
            var leftCard = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvSuites = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText,
                OwnerDraw = true
            };
            _lvSuites.Columns.Add("检测到的软件家族", 185);
            _lvSuites.Columns.Add("数量", 54, HorizontalAlignment.Right);
            _lvSuites.Columns.Add("总占用", 82, HorizontalAlignment.Right);
            _lvSuites.DrawColumnHeader += OnDrawHeader;
            _lvSuites.DrawItem += delegate { };
            _lvSuites.DrawSubItem += OnDrawSuiteSubItem;
            _lvSuites.SelectedIndexChanged += OnSuiteSelected;
            leftCard.Controls.Add(_lvSuites);
            split.Panel1.Controls.Add(leftCard);

            // Right: Suite Details + Checkable Apps List
            var rightPanel = new Panel { Dock = DockStyle.Fill, BackColor = _cBg };

            var suiteHeader = new RoundedCard
            {
                Dock = DockStyle.Top,
                Height = 68,
                CornerRadius = 12,
                CardBackColor = _cCard,
                BorderColor = _cBorder,
                Padding = new Padding(14, 10, 14, 8)
            };
            _lblSuiteTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                ForeColor = _cText,
                BackColor = _cCard,
                Text = "请在左侧选择一个软件家族"
            };
            _lblSuiteDesc = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.4f),
                ForeColor = _cMuted,
                BackColor = _cCard,
                Text = ""
            };
            suiteHeader.Controls.Add(_lblSuiteDesc);
            suiteHeader.Controls.Add(_lblSuiteTitle);

            var appsCardWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = _cBg };
            var appsCard = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, CardBackColor = _cSurface, BorderColor = _cBorder, Padding = new Padding(2) };
            _lvApps = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = _cSurface,
                ForeColor = _cText
            };
            _lvApps.Columns.Add("勾选要卸载的软件（按卸载顺序排列）", 260);
            _lvApps.Columns.Add("实际大小", 94, HorizontalAlignment.Right);
            _lvApps.Columns.Add("安装时间", 112);
            _lvApps.Columns.Add("卸载方式 / 提示", 145);
            _lvApps.ItemChecked += delegate { UpdateSelectionSummary(); };
            appsCard.Controls.Add(_lvApps);
            appsCardWrap.Controls.Add(appsCard);

            rightPanel.Controls.Add(appsCardWrap);
            rightPanel.Controls.Add(suiteHeader);
            split.Panel2.Controls.Add(rightPanel);
            body.Controls.Add(split);

            // Bottom Footer Bar (DPI-safe Docked FlowLayoutPanels — zero off-screen clipping!)
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 104, BackColor = _cCard, Padding = new Padding(16, 10, 16, 12) };

            _progress = new ProgressBar { Dock = DockStyle.Top, Height = 6, Visible = false };

            var topStatusRow = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = _cCard };
            _lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = _cMuted,
                BackColor = _cCard,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "勾选左侧家族中的软件后，点击右下角开始一键批量卸载。"
            };
            _chkPreferQuiet = new CheckBox
            {
                Text = "优先静默卸载（少点弹窗）",
                Dock = DockStyle.Right,
                AutoSize = true,
                Checked = true,
                ForeColor = _cText,
                BackColor = _cCard,
                Padding = new Padding(8, 2, 0, 0)
            };
            topStatusRow.Controls.Add(_lblStatus);
            topStatusRow.Controls.Add(_chkPreferQuiet);

            var btnRow = new Panel { Dock = DockStyle.Fill, BackColor = _cCard, Padding = new Padding(0, 8, 0, 0) };
            var leftFlow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, BackColor = _cCard, WrapContents = false };
            var rightFlow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = _cCard, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };

            _btnSelectAll = MakeSecondaryBtn("全选");
            _btnSelectAll.Click += delegate { SetAllChecked(true); };

            _btnSelectNone = MakeSecondaryBtn("全不选");
            _btnSelectNone.Click += delegate { SetAllChecked(false); };

            leftFlow.Controls.AddRange(new Control[] { _btnSelectAll, _btnSelectNone });

            _btnBatchUninstall = new FluentButton
            {
                Text = "一口气卸载 + 合并扫残留",
                Height = 36,
                CornerRadius = 9,
                UseGradient = true,
                NormalColor = Color.FromArgb(59, 130, 246),
                NormalColor2 = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                Margin = new Padding(10, 0, 0, 0)
            };
            _btnBatchUninstall.Width = Math.Max(180, TextRenderer.MeasureText(_btnBatchUninstall.Text, _btnBatchUninstall.Font).Width + 34);
            _btnBatchUninstall.Click += delegate { ExecuteBatch(false); };

            _btnBatchForce = new FluentButton
            {
                Text = "批量强制清理",
                Height = 36,
                CornerRadius = 9,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                NormalColor = _darkMode ? Color.FromArgb(62, 27, 34) : Color.FromArgb(254, 242, 242),
                HoverColor = _darkMode ? Color.FromArgb(88, 34, 42) : Color.FromArgb(254, 226, 226),
                PressColor = _darkMode ? Color.FromArgb(127, 29, 29) : Color.FromArgb(252, 165, 165),
                BorderColor = _darkMode ? Color.FromArgb(153, 47, 58) : Color.FromArgb(248, 113, 113),
                ForeColor = _darkMode ? Color.FromArgb(252, 165, 165) : Color.FromArgb(185, 28, 28),
                Margin = new Padding(10, 0, 0, 0)
            };
            _btnBatchForce.Width = Math.Max(110, TextRenderer.MeasureText(_btnBatchForce.Text, _btnBatchForce.Font).Width + 30);
            _btnBatchForce.Click += delegate { ExecuteBatch(true); };

            _btnClose = MakeSecondaryBtn("关闭");
            _btnClose.Margin = new Padding(0);
            _btnClose.Click += delegate { this.Close(); };

            rightFlow.Controls.Add(_btnBatchUninstall);
            rightFlow.Controls.Add(_btnBatchForce);
            rightFlow.Controls.Add(_btnClose);

            btnRow.Controls.Add(leftFlow);
            btnRow.Controls.Add(rightFlow);

            footer.Controls.Add(btnRow);
            footer.Controls.Add(topStatusRow);
            footer.Controls.Add(_progress);

            this.Controls.Add(body);
            this.Controls.Add(topBanner);
            this.Controls.Add(footer);

            this.Shown += delegate
            {
                try
                {
                    if (split.Width > 500)
                    {
                        split.Panel1MinSize = 260;
                        split.Panel2MinSize = 360;
                        split.SplitterDistance = 336;
                    }
                }
                catch { }
            };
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

        private void OnDrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var bg = new SolidBrush(_cCard))
            using (var border = new Pen(_cBorder))
            using (var font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
                e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
                flags |= (e.Header.TextAlign == HorizontalAlignment.Right) ? TextFormatFlags.Right : TextFormatFlags.Left;
                var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, font, rect, _cMuted, flags);
            }
        }

        private void OnDrawSuiteSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            AppSuiteGroup grp = e.Item.Tag as AppSuiteGroup;
            Color bg = e.Item.Selected ? _cRowSel : (e.ItemIndex % 2 == 1 ? _cRowAlt : _cSurface);
            Rectangle fill = e.Bounds;
            if (e.ColumnIndex == _lvSuites.Columns.Count - 1 && fill.Right < _lvSuites.ClientSize.Width)
                fill = new Rectangle(fill.X, fill.Y, _lvSuites.ClientSize.Width - fill.X, fill.Height);

            using (var b = new SolidBrush(bg))
                e.Graphics.FillRectangle(b, fill);

            Color fg = _cText;
            if (e.ColumnIndex == 0 && grp != null && (grp.Id == "SUITE_360" || grp.Id == "SUITE_2345" || grp.Id.StartsWith("SAMEDAY_")))
                fg = _darkMode ? Color.FromArgb(251, 146, 60) : Color.FromArgb(194, 65, 12);
            else if (e.ColumnIndex > 0)
                fg = _cMuted;

            var align = (e.Header.TextAlign == HorizontalAlignment.Right) ? TextFormatFlags.Right : TextFormatFlags.Left;
            var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 14), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, this.Font, rect, fg,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        private void PopulateSuites()
        {
            _lvSuites.BeginUpdate();
            _lvSuites.Items.Clear();
            foreach (AppSuiteGroup grp in _suites)
            {
                var lvi = new ListViewItem(grp.Name);
                lvi.SubItems.Add(grp.Apps.Count + " 个");
                lvi.SubItems.Add(FormatHelper.FormatBytes(grp.TotalBytes));
                lvi.Tag = grp;
                _lvSuites.Items.Add(lvi);
            }
            _lvSuites.EndUpdate();

            if (_lvSuites.Items.Count > 0)
            {
                _lvSuites.Items[0].Selected = true;
            }
            else
            {
                _lblSuiteTitle.Text = "未检测到明显的全家桶或同厂商多软件分组";
                _lblSuiteDesc.Text = "你的电脑很干净！你也可以在主界面右键任意软件，按同日安装排查捆绑项。";
                _btnBatchUninstall.Enabled = false;
                _btnBatchForce.Enabled = false;
            }
        }

        private void OnSuiteSelected(object sender, EventArgs e)
        {
            if (_lvSuites.SelectedItems.Count == 0) return;
            _currentSuite = _lvSuites.SelectedItems[0].Tag as AppSuiteGroup;
            if (_currentSuite == null) return;

            _lblSuiteTitle.Text = string.Format("{0}  [{1} · 共 {2} 个]", _currentSuite.Name, _currentSuite.Tag, _currentSuite.Apps.Count);
            _lblSuiteDesc.Text = _currentSuite.Description;

            bool defaultCheckAll = (_currentSuite.Id == "SUITE_360" || _currentSuite.Id == "SUITE_2345");

            _isPopulating = true;
            _lvApps.BeginUpdate();
            _lvApps.Items.Clear();
            foreach (InstalledApp app in _currentSuite.Apps)
            {
                var lvi = new ListViewItem(app.DisplayName);
                lvi.SubItems.Add(app.EffectiveBytes > 0 ? FormatHelper.FormatBytes(app.EffectiveBytes) : "-");
                lvi.SubItems.Add(string.IsNullOrEmpty(app.InstallDate) ? "-" : app.InstallDate);

                string mode = !string.IsNullOrWhiteSpace(app.QuietUninstallString) ? "支持静默卸载"
                    : (!string.IsNullOrWhiteSpace(app.UninstallString) ? "原厂卸载程序" : "仅支持强制清理");
                if (_currentSuite.SameDayBundledIds.Contains(app.Id))
                    mode += " · 同期安装";
                lvi.SubItems.Add(mode);
                lvi.Checked = defaultCheckAll;
                lvi.Tag = app;
                _lvApps.Items.Add(lvi);
            }
            _lvApps.EndUpdate();
            _isPopulating = false;
            UpdateSelectionSummary();
        }

        private void SetAllChecked(bool check)
        {
            _isPopulating = true;
            foreach (ListViewItem lvi in _lvApps.Items)
            {
                if (lvi != null) lvi.Checked = check;
            }
            _isPopulating = false;
            UpdateSelectionSummary();
        }

        private List<InstalledApp> GetCheckedApps()
        {
            var list = new List<InstalledApp>();
            if (_lvApps == null || !_lvApps.IsHandleCreated) return list;
            for (int i = 0; i < _lvApps.Items.Count; i++)
            {
                ListViewItem lvi = _lvApps.Items[i];
                if (lvi != null && lvi.Checked && lvi.Tag is InstalledApp)
                    list.Add((InstalledApp)lvi.Tag);
            }
            return list;
        }

        private void UpdateSelectionSummary()
        {
            if (_isPopulating || _lvApps == null || !_lvApps.IsHandleCreated) return;
            List<InstalledApp> sel = GetCheckedApps();
            long bytes = sel.Sum(a => a.EffectiveBytes);
            _btnBatchUninstall.Enabled = !_isBusy && sel.Count > 0;
            _btnBatchForce.Enabled = !_isBusy && sel.Count > 0;
            _btnBatchUninstall.Invalidate();
            _btnBatchForce.Invalidate();

            if (!_isBusy)
            {
                _lblStatus.Text = sel.Count > 0
                    ? string.Format("已勾选 {0} 个软件（预计涉及 {1}），卸载完毕后将合并扫描全部残留。", sel.Count, FormatHelper.FormatBytes(bytes))
                    : "请勾选右侧要批量卸载的软件（可取消勾选你想保留的程序）。";
            }
        }

        private void ExecuteBatch(bool forceOnly)
        {
            List<InstalledApp> selected = GetCheckedApps();
            if (selected.Count == 0) return;

            string actionName = forceOnly ? "批量强制清理（跳过原厂卸载程序，直接扫描删除目录与残留）" : "按顺序一口气卸载并合并扫描残留";
            string preview = string.Join("\n", selected.Take(10).Select(a => "  • " + a.DisplayName).ToArray());
            if (selected.Count > 10) preview += string.Format("\n  ... 等共 {0} 个软件", selected.Count);

            DialogResult dr = MessageBox.Show(
                string.Format("确定要对以下 {0} 个软件执行【{1}】吗？\n\n{2}", selected.Count, actionName, preview),
                "确认批量操作",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (dr != DialogResult.Yes) return;

            bool preferQuiet = _chkPreferQuiet.Checked;
            SetBusy(true);
            _progress.Visible = true;
            _progress.Maximum = Math.Max(1, selected.Count + 1);
            _progress.Value = 0;

            Task.Factory.StartNew(delegate
            {
                int failedStarts = 0;
                if (!forceOnly)
                {
                    for (int i = 0; i < selected.Count; i++)
                    {
                        InstalledApp app = selected[i];
                        int step = i + 1;
                        SafeUi(delegate
                        {
                            _lblStatus.Text = string.Format("正在卸载 ({0}/{1})：{2}（等待卸载进程结束）...", step, selected.Count, app.DisplayName);
                            _progress.Value = Math.Min(_progress.Maximum, step - 1);
                        });

                        string err;
                        if (!UninstallAndLeftoverEngine.RunUninstallerAndWait(app, preferQuiet, out err))
                            failedStarts++;
                        ProcessedCount++;
                    }
                }

                SafeUi(delegate
                {
                    _lblStatus.Text = string.Format("正在合并扫描 {0} 个软件的残留目录、自启动项、计划任务与注册表...", selected.Count);
                    _progress.Value = _progress.Maximum;
                });

                List<LeftoverItem> mergedLeftovers = UninstallAndLeftoverEngine.ScanLeftoversBatch(selected);

                SafeUi(delegate
                {
                    SetBusy(false);
                    _progress.Visible = false;
                    AnyChanged = true;

                    if (mergedLeftovers.Count == 0 && !forceOnly)
                    {
                        MessageBox.Show(
                            string.Format("已完成 {0} 个软件的批量卸载，未检测到残留文件或注册表项！", selected.Count),
                            "批量卸载完成",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        this.Close();
                        return;
                    }

                    string batchTitle = (_currentSuite != null ? _currentSuite.Name : "全家桶") + string.Format(" ({0} 个软件合并扫描)", selected.Count);
                    using (var dlg = new LeftoverDialog(selected, batchTitle, mergedLeftovers, _darkMode))
                    {
                        dlg.ShowDialog(this);
                    }
                    this.Close();
                });
            });
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            _lvSuites.Enabled = !busy;
            _lvApps.Enabled = !busy;
            _btnSelectAll.Enabled = !busy;
            _btnSelectNone.Enabled = !busy;
            _btnBatchUninstall.Enabled = !busy;
            _btnBatchForce.Enabled = !busy;
            _btnClose.Enabled = !busy;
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

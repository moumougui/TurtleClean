using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GeekPlus
{
    public class DoubleBufferedListView : ListView
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1036;
        private const int LVS_EX_DOUBLEBUFFER = 0x00010000;

        public DoubleBufferedListView()
        {
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SendMessage(this.Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)LVS_EX_DOUBLEBUFFER, (IntPtr)LVS_EX_DOUBLEBUFFER);
        }
    }

    internal class FlatStripRenderer : ToolStripSystemRenderer
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    }

    public class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int EM_SETCUEBANNER = 0x1501;

        private readonly AppDiscoveryEngine _discovery = new AppDiscoveryEngine();
        private List<InstalledApp> _allApps = new List<InstalledApp>();
        private List<InstalledApp> _filteredApps = new List<InstalledApp>();
        private List<string> _customPortableRoots = new List<string>();
        private CancellationTokenSource _bgCts;

        private readonly Dictionary<string, Bitmap> _iconCache24 = new Dictionary<string, Bitmap>();
        private readonly Dictionary<string, Bitmap> _iconCache48 = new Dictionary<string, Bitmap>();
        private readonly object _iconLock = new object();
        private ImageList _rowImageList;

        private bool _darkMode = true;
        private bool _showSystemComponents = false;
        private int _selectedCategory = 0;
        private int _sortColumn = 2; // Default sort by Actual Disk Size descending
        private bool _sortAscending = false;
        private long _maxAppBytes = 1L;

        // Smooth list hover & click flash state
        private int _hoverRow = -1;
        private int _flashRow = -1;
        private float _flashAlpha = 0f;
        private System.Windows.Forms.Timer _flashTimer;

        // Theme colors
        private Color _cBg, _cSurface, _cCard, _cElevated, _cBorder, _cText, _cMuted, _cHeaderBg, _cRowAlt, _cRowHover, _cRowSel, _cAccent;

        // Header & Category Bar
        private Panel _topBar;
        private PictureBox _picBrand;
        private Label _lblBrandTitle;
        private Label _lblBrandSub;
        private RoundedCard _searchCard;
        private Label _lblSearchGlyph;
        private TextBox _txtSearch;
        private FlowLayoutPanel _toolbarFlow;
        private FluentButton _btnRefresh;
        private FluentButton _btnSuites;
        private FluentButton _btnDiskClean;
        private FluentButton _btnToolbox;
        private FluentButton _btnAddPortable;
        private FluentButton _btnExport;
        private FluentButton _btnTheme;
        private FluentButton _btnAdmin;

        private FlowLayoutPanel _catBar;
        private readonly List<FluentButton> _catPills = new List<FluentButton>();
        private FluentButton _btnSysCompToggle;

        private SplitContainer _split;
        private RoundedCard _listCard;
        private DoubleBufferedListView _listView;
        private ContextMenuStrip _contextMenu;

        // Detail pane controls
        private Panel _detailPanel;
        private RoundedCard _detHeaderCard;
        private RoundedCard _iconWell;
        private PictureBox _picDetIcon;
        private Label _lblDetName;
        private Label _lblDetSub;
        private Label _lblDetSource;
        private Label _lblDetDate;

        private TableLayoutPanel _metricGrid;
        private RoundedCard _cardActual;
        private Label _lblActualTitle;
        private Label _lblActualVal;
        private Label _lblActualSub;
        private RoundedCard _cardReg;
        private Label _lblRegTitle;
        private Label _lblRegVal;
        private Label _lblRegSub;

        private TableLayoutPanel _actionGrid;
        private TableLayoutPanel _actionRow1;
        private TableLayoutPanel _actionRow2;
        private FluentButton _btnUninstall;
        private FluentButton _btnForceRemove;
        private FluentButton _btnOpenFolder;
        private FluentButton _btnJumpReg;
        private FluentButton _btnRecalc;

        private Label _lblPathsHeader;
        private RoundedCard _pathsCard;
        private DoubleBufferedListView _lvPaths;
        private Panel _turtleWrap;
        private TurtleMascot _turtle;

        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _lblStatus;
        private ToolStripProgressBar _progressBar;

        private string SettingsPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "turtleclean_portable_dirs.txt"); }
        }

        public MainForm()
        {
            LoadSettings();
            InitImageList();
            InitUI();
            ApplyTheme();
            this.Load += delegate { StartFullScan(); };
            this.FormClosing += delegate { CancelBackgroundTasks(); };
        }

        private void InitImageList()
        {
            _rowImageList = new ImageList();
            _rowImageList.ImageSize = new Size(28, 28); // Gives crisp 34px comfortable row height
            _rowImageList.ColorDepth = ColorDepth.Depth32Bit;
            _rowImageList.Images.Add("def_desktop", AppIconLoader.CreateDefaultProgramBitmap(24, AppSourceType.RegistryDesktop));
            _rowImageList.Images.Add("def_game", AppIconLoader.CreateDefaultProgramBitmap(24, AppSourceType.GameRiot));
            _rowImageList.Images.Add("def_store", AppIconLoader.CreateDefaultProgramBitmap(24, AppSourceType.MicrosoftStore));
            _rowImageList.Images.Add("def_portable", AppIconLoader.CreateDefaultProgramBitmap(24, AppSourceType.PortableCustom));
        }

        private void InitUI()
        {
            bool isAdmin = IsAdministrator();
            this.Text = "TurtleClean · 小龟卸载" + (isAdmin ? " [管理员]" : "");
            this.Icon = AppIconLoader.CreateAppWindowIcon();
            this.Size = new Size(1320, 800);
            this.MinimumSize = new Size(1020, 620);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Microsoft YaHei UI", 9.5f);
            this.KeyPreview = true;
            this.KeyDown += OnFormKeyDown;

            _flashTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _flashTimer.Tick += delegate
            {
                _flashAlpha -= 0.08f;
                if (_flashAlpha <= 0f)
                {
                    _flashAlpha = 0f;
                    _flashRow = -1;
                    _flashTimer.Stop();
                }
                _listView.Invalidate();
            };

            // --- Prominent Top Brand & Action Header (74px, DPI-adaptive, zero truncation) ---
            _topBar = new Panel { Dock = DockStyle.Top, Height = 74, Padding = new Padding(16, 10, 16, 10) };

            _picBrand = new PictureBox
            {
                Left = 16,
                Top = 11,
                Width = 52,
                Height = 52,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = AppIconLoader.CreateAppBrandIcon(64),
                Cursor = Cursors.Hand
            };
            _picBrand.Click += delegate
            {
                if (_turtle != null) _turtle.Say("嗨！我是 TurtleClean 小龟卸载，随时帮你把电脑清干净 ✦", true);
            };

            Font brandFont = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            Font brandSubFont = new Font("Microsoft YaHei UI", 8.2f);
            int brandTextW = Math.Max(
                TextRenderer.MeasureText("TurtleClean", brandFont).Width,
                TextRenderer.MeasureText("小龟卸载 · 真实占用", brandSubFont).Width) + 8;

            _lblBrandTitle = new Label
            {
                Left = 78,
                Top = 13,
                Width = brandTextW,
                Height = 28,
                Font = brandFont,
                Text = "TurtleClean",
                AutoSize = false
            };

            _lblBrandSub = new Label
            {
                Left = 79,
                Top = 43,
                Width = brandTextW,
                Height = 18,
                Font = brandSubFont,
                Text = "小龟卸载 · 真实占用",
                AutoSize = false
            };

            int searchLeft = 78 + brandTextW + 14;
            _searchCard = new RoundedCard
            {
                Left = searchLeft,
                Top = 18,
                Width = 260,
                Height = 38,
                CornerRadius = 10,
                Padding = new Padding(10, 8, 10, 6)
            };
            _lblSearchGlyph = new Label
            {
                Dock = DockStyle.Left,
                Width = 24,
                Text = "⌕",
                Font = new Font("Segoe UI Symbol", 12f),
                TextAlign = ContentAlignment.MiddleCenter
            };
            _txtSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            _txtSearch.TextChanged += delegate { ApplyFilterAndRender(); };
            _searchCard.Controls.Add(_txtSearch);
            _searchCard.Controls.Add(_lblSearchGlyph);

            // Auto-sized toolbar FlowLayoutPanel so no button text is ever clipped at any DPI!
            _toolbarFlow = new FlowLayoutPanel
            {
                Left = searchLeft + _searchCard.Width + 12,
                Top = 18,
                Width = 760,
                Height = 42,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0),
                Margin = new Padding(0)
            };

            _btnRefresh = MakeAutoToolbarButton("↻ 刷新", false);
            _btnRefresh.Click += delegate { StartFullScan(); };

            _btnSuites = MakeAutoToolbarButton("全家桶清理", true);
            _btnSuites.Click += delegate { OpenSuiteUninstallDialog(null); };

            _btnDiskClean = MakeAutoToolbarButton("磁盘清理", true);
            _btnDiskClean.Click += delegate { OpenDiskCleanerDialog(); };

            _btnToolbox = MakeAutoToolbarButton("百宝箱", true);
            _btnToolbox.Click += delegate { OpenToolboxDialog(0); };

            _btnAddPortable = MakeAutoToolbarButton("+ 绿色目录", false);
            _btnAddPortable.Click += OnAddPortableDirClick;

            _btnExport = MakeAutoToolbarButton("导出报告", false);
            _btnExport.Click += OnExportHtmlClick;

            _btnTheme = MakeAutoToolbarButton("☀ 浅色", false);
            _btnTheme.Click += delegate
            {
                _darkMode = !_darkMode;
                _btnTheme.Text = _darkMode ? "☀ 浅色" : "☾ 深色";
                ResizeButtonToFit(_btnTheme, 24);
                ApplyTheme();
            };

            _btnAdmin = MakeAutoToolbarButton(isAdmin ? "✓ 管理员" : "管理员重启", false);
            _btnAdmin.Enabled = !isAdmin;
            _btnAdmin.Click += OnRestartAsAdminClick;

            _toolbarFlow.Controls.AddRange(new Control[]
            {
                _btnRefresh, _btnSuites, _btnDiskClean, _btnToolbox, _btnAddPortable, _btnExport, _btnTheme, _btnAdmin
            });

            _topBar.Controls.AddRange(new Control[]
            {
                _picBrand, _lblBrandTitle, _lblBrandSub, _searchCard, _toolbarFlow
            });

            // --- Sleek DPI-Adaptive Category Pill Bar (44px, zero truncation!) ---
            _catBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 44,
                Padding = new Padding(16, 4, 16, 4),
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };
            string[] catNames = { "全部应用", "桌面应用", "游戏平台", "Microsoft Store", "绿色便携", "⚠ 体积异常" };
            Font pillFont = new Font("Microsoft YaHei UI", 8.8f);
            for (int i = 0; i < catNames.Length; i++)
            {
                int idx = i;
                var pill = new FluentButton
                {
                    Text = catNames[i],
                    Height = 32,
                    CornerRadius = 16,
                    Font = pillFont,
                    Margin = new Padding(0, 2, 8, 2)
                };
                ResizeButtonToFit(pill, 28);
                pill.Click += delegate
                {
                    _selectedCategory = idx;
                    UpdateCategoryPillStyles();
                    ApplyFilterAndRender();
                };
                _catPills.Add(pill);
                _catBar.Controls.Add(pill);
            }

            _btnSysCompToggle = new FluentButton
            {
                Text = "显示系统组件：关",
                Height = 32,
                CornerRadius = 16,
                Font = new Font("Microsoft YaHei UI", 8.6f),
                Margin = new Padding(8, 2, 0, 2)
            };
            ResizeButtonToFit(_btnSysCompToggle, 28);
            _btnSysCompToggle.Click += delegate
            {
                _showSystemComponents = !_showSystemComponents;
                _btnSysCompToggle.Text = _showSystemComponents ? "显示系统组件：开" : "显示系统组件：关";
                ResizeButtonToFit(_btnSysCompToggle, 28);
                UpdateCategoryPillStyles();
                StartFullScan();
            };
            _catBar.Controls.Add(_btnSysCompToggle);

            // --- Main SplitContainer ---
            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 8,
                Size = new Size(1280, 650)
            };

            // Left Rounded List Card
            _listCard = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, Padding = new Padding(2, 2, 2, 2) };
            _listView = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                BorderStyle = BorderStyle.None,
                OwnerDraw = true,
                SmallImageList = _rowImageList
            };
            _listView.Columns.Add("程序名称", 265);
            _listView.Columns.Add("来源", 112);
            _listView.Columns.Add("实际磁盘大小 ▼", 136, HorizontalAlignment.Right);
            _listView.Columns.Add("注册表大小", 96, HorizontalAlignment.Right);
            _listView.Columns.Add("版本", 86);
            _listView.Columns.Add("安装日期", 88);
            _listView.Columns.Add("主安装目录", 220);

            _listView.DrawColumnHeader += OnDrawListColumnHeader;
            _listView.DrawItem += delegate { };
            _listView.DrawSubItem += OnDrawListSubItem;
            _listView.MouseMove += OnListViewMouseMove;
            _listView.MouseLeave += delegate { SetHoverRow(-1); };
            _listView.MouseDown += OnListViewMouseDown;
            _listView.Resize += delegate { StretchLastColumn(_listView, 150); };
            _listView.ColumnClick += OnColumnClick;
            _listView.SelectedIndexChanged += delegate { UpdateDetailPanel(); };
            _listView.DoubleClick += delegate { RunUninstallForSelected(); };

            BuildContextMenu();
            _listView.ContextMenuStrip = _contextMenu;
            _listCard.Controls.Add(_listView);

            var listOuter = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 2, 10) };
            listOuter.Controls.Add(_listCard);
            _split.Panel1.Controls.Add(listOuter);

            // --- Right-Hand Inspector Panel ---
            _detailPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 4, 16, 10) };

            // Header Card with 52x52 Icon Well (generous DPI-safe height)
            _detHeaderCard = new RoundedCard { Dock = DockStyle.Top, Height = 128, CornerRadius = 12, Padding = new Padding(14) };
            _iconWell = new RoundedCard { Left = 14, Top = 30, Width = 64, Height = 64, CornerRadius = 14, Padding = new Padding(8) };
            _picDetIcon = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = AppIconLoader.CreateAppBrandIcon(48)
            };
            _iconWell.Controls.Add(_picDetIcon);

            _lblDetName = new Label
            {
                Left = 90,
                Top = 14,
                Width = 300,
                Height = 28,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                Text = "选择一个程序查看详情",
                AutoEllipsis = true
            };
            _lblDetSub = new Label
            {
                Left = 90,
                Top = 44,
                Width = 300,
                Height = 22,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 8.8f),
                Text = "支持多源扫描、真实磁盘占用与深度残留清理",
                AutoEllipsis = true
            };
            _lblDetSource = new Label
            {
                Left = 90,
                Top = 68,
                Width = 300,
                Height = 22,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Text = "",
                AutoEllipsis = true
            };
            _lblDetDate = new Label
            {
                Left = 90,
                Top = 92,
                Width = 300,
                Height = 22,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Text = "下载/安装时间：-",
                AutoEllipsis = true
            };
            _detHeaderCard.Controls.AddRange(new Control[] { _iconWell, _lblDetName, _lblDetSub, _lblDetSource, _lblDetDate });

            // Side-by-side Rounded Metric Cards (generous height so nothing clips at 125%/150% DPI)
            _metricGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 114,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(0, 10, 0, 0)
            };
            _metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            _metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
            _metricGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _cardActual = new RoundedCard
            {
                Dock = DockStyle.Fill,
                CornerRadius = 12,
                Margin = new Padding(0, 0, 6, 0),
                Padding = new Padding(14, 12, 12, 10),
                ShowAccentTop = true,
                AccentTopColor = Color.FromArgb(59, 130, 246)
            };
            _lblActualTitle = new Label { Dock = DockStyle.Top, Height = 22, Font = new Font("Microsoft YaHei UI", 8.5f), Text = "实际磁盘占用" };
            _lblActualVal = new Label { Dock = DockStyle.Top, Height = 34, Font = new Font("Segoe UI", 14f, FontStyle.Bold), Text = "-", TextAlign = ContentAlignment.MiddleLeft };
            _lblActualSub = new Label { Dock = DockStyle.Fill, Font = new Font("Microsoft YaHei UI", 8.2f), Text = "点击左侧列表查看", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            _cardActual.Controls.Add(_lblActualSub);
            _cardActual.Controls.Add(_lblActualVal);
            _cardActual.Controls.Add(_lblActualTitle);

            _cardReg = new RoundedCard
            {
                Dock = DockStyle.Fill,
                CornerRadius = 12,
                Margin = new Padding(6, 0, 0, 0),
                Padding = new Padding(14, 12, 12, 10),
                ShowAccentTop = true,
                AccentTopColor = Color.FromArgb(100, 116, 139)
            };
            _lblRegTitle = new Label { Dock = DockStyle.Top, Height = 22, Font = new Font("Microsoft YaHei UI", 8.5f), Text = "注册表记录大小" };
            _lblRegVal = new Label { Dock = DockStyle.Top, Height = 34, Font = new Font("Segoe UI", 14f, FontStyle.Bold), Text = "-", TextAlign = ContentAlignment.MiddleLeft };
            _lblRegSub = new Label { Dock = DockStyle.Fill, Font = new Font("Microsoft YaHei UI", 8.2f), Text = "EstimatedSize", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            _cardReg.Controls.Add(_lblRegSub);
            _cardReg.Controls.Add(_lblRegVal);
            _cardReg.Controls.Add(_lblRegTitle);

            _metricGrid.Controls.Add(_cardActual, 0, 0);
            _metricGrid.Controls.Add(_cardReg, 1, 0);

            // Balanced 2+3 Edge-to-Edge Action Grid (clean hierarchy & symmetry)
            _actionGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 96,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(0, 12, 0, 4)
            };
            _actionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _actionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            _actionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));

            _actionRow1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 6) };
            _actionRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
            _actionRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
            _actionRow1.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnUninstall = new FluentButton
            {
                Text = "卸载并扫描残留",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 5, 0),
                CornerRadius = 9,
                UseGradient = true,
                NormalColor = Color.FromArgb(59, 130, 246),
                NormalColor2 = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold)
            };
            _btnUninstall.Click += delegate { RunUninstallForSelected(); };

            _btnForceRemove = new FluentButton
            {
                Text = "强制清理",
                Dock = DockStyle.Fill,
                Margin = new Padding(5, 0, 0, 0),
                CornerRadius = 9,
                UseGradient = false,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold)
            };
            _btnForceRemove.Click += delegate { RunForceRemovalForSelected(); };

            _actionRow1.Controls.Add(_btnUninstall, 0, 0);
            _actionRow1.Controls.Add(_btnForceRemove, 1, 0);

            _actionRow2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0) };
            _actionRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            _actionRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            _actionRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            _actionRow2.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnOpenFolder = new FluentButton { Text = "打开目录", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0), CornerRadius = 8, Font = new Font("Microsoft YaHei UI", 8.8f) };
            _btnOpenFolder.Click += delegate { OpenSelectedInstallFolder(); };

            _btnJumpReg = new FluentButton { Text = "定位注册表", Dock = DockStyle.Fill, Margin = new Padding(4, 0, 4, 0), CornerRadius = 8, Font = new Font("Microsoft YaHei UI", 8.8f) };
            _btnJumpReg.Click += delegate { UninstallAndLeftoverEngine.JumpToRegistry(GetSelectedApp()); };

            _btnRecalc = new FluentButton { Text = "重算体积", Dock = DockStyle.Fill, Margin = new Padding(4, 0, 0, 0), CornerRadius = 8, Font = new Font("Microsoft YaHei UI", 8.8f) };
            _btnRecalc.Click += delegate { RecalculateSelectedAppSize(); };

            _actionRow2.Controls.Add(_btnOpenFolder, 0, 0);
            _actionRow2.Controls.Add(_btnJumpReg, 1, 0);
            _actionRow2.Controls.Add(_btnRecalc, 2, 0);

            _actionGrid.Controls.Add(_actionRow1, 0, 0);
            _actionGrid.Controls.Add(_actionRow2, 0, 1);

            _lblPathsHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = 30,
                Text = "关联目录体积明细（双击打开资源管理器）",
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
                TextAlign = ContentAlignment.BottomLeft,
                Padding = new Padding(2, 0, 0, 6)
            };

            _pathsCard = new RoundedCard { Dock = DockStyle.Fill, CornerRadius = 12, Padding = new Padding(2) };
            _lvPaths = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                OwnerDraw = true
            };
            _lvPaths.Columns.Add("类别", 116);
            _lvPaths.Columns.Add("真实大小", 108, HorizontalAlignment.Right);
            _lvPaths.Columns.Add("目录路径", 180);
            _lvPaths.DrawColumnHeader += OnDrawListColumnHeader;
            _lvPaths.DrawItem += delegate { };
            _lvPaths.DrawSubItem += OnDrawPathSubItem;
            _lvPaths.Resize += delegate { StretchLastColumn(_lvPaths, 120); };
            _lvPaths.DoubleClick += delegate
            {
                if (_lvPaths.SelectedItems.Count == 0) return;
                string p = _lvPaths.SelectedItems[0].SubItems[2].Text;
                if (Directory.Exists(p))
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + p + "\"") { UseShellExecute = true }); } catch { }
                }
            };
            _pathsCard.Controls.Add(_lvPaths);

            // Interactive Big Pixel Turtle Companion docked neatly at bottom of inspector
            _turtleWrap = new Panel { Dock = DockStyle.Bottom, Height = 108, Padding = new Padding(0, 10, 0, 0) };
            _turtle = new TurtleMascot { Dock = DockStyle.Fill };
            _turtleWrap.Controls.Add(_turtle);

            _detailPanel.Controls.Add(_pathsCard);
            _detailPanel.Controls.Add(_turtleWrap);
            _detailPanel.Controls.Add(_lblPathsHeader);
            _detailPanel.Controls.Add(_actionGrid);
            _detailPanel.Controls.Add(_metricGrid);
            _detailPanel.Controls.Add(_detHeaderCard);

            _split.Panel2.Controls.Add(_detailPanel);

            // Status bar
            _statusStrip = new StatusStrip
            {
                SizingGrip = false,
                Padding = new Padding(16, 4, 16, 4),
                Renderer = new FlatStripRenderer()
            };
            _lblStatus = new ToolStripStatusLabel { Text = "准备就绪", Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            _progressBar = new ToolStripProgressBar { Width = 180, Visible = false, Style = ProgressBarStyle.Continuous };
            _statusStrip.Items.Add(_lblStatus);
            _statusStrip.Items.Add(_progressBar);

            this.Controls.Add(_split);
            this.Controls.Add(_catBar);
            this.Controls.Add(_topBar);
            this.Controls.Add(_statusStrip);

            this.Shown += delegate
            {
                try { SendMessage(_txtSearch.Handle, EM_SETCUEBANNER, IntPtr.Zero, "搜索程序名称、厂商或路径... (Ctrl+F)"); } catch { }
                try
                {
                    AdjustTopBarLayout();
                    if (_split.Width > 740)
                    {
                        _split.Panel1MinSize = 420;
                        _split.Panel2MinSize = 330;
                        _split.SplitterDistance = (int)(_split.Width * 0.66);
                    }
                    StretchLastColumn(_listView, 150);
                    StretchLastColumn(_lvPaths, 120);
                }
                catch { }
            };
            this.Resize += delegate
            {
                try { AdjustTopBarLayout(); } catch { }
            };
        }

        private void AdjustTopBarLayout()
        {
            if (_topBar == null || _lblBrandTitle == null || _searchCard == null || _toolbarFlow == null) return;
            using (Graphics g = this.CreateGraphics())
            {
                int w1 = TextRenderer.MeasureText(g, _lblBrandTitle.Text, _lblBrandTitle.Font).Width;
                int w2 = TextRenderer.MeasureText(g, _lblBrandSub.Text, _lblBrandSub.Font).Width;
                int bw = Math.Max(w1, w2) + 12;
                _lblBrandTitle.Width = bw;
                _lblBrandSub.Width = bw;

                _searchCard.Left = _lblBrandTitle.Left + bw + 14;
                _toolbarFlow.Left = _searchCard.Right + 12;
                _toolbarFlow.Width = Math.Max(260, _topBar.ClientSize.Width - _toolbarFlow.Left - 12);

                FluentButton[] topBtns = { _btnRefresh, _btnSuites, _btnDiskClean, _btnToolbox, _btnAddPortable, _btnExport, _btnTheme, _btnAdmin };
                foreach (FluentButton b in topBtns)
                {
                    if (b == null) continue;
                    Size sz = TextRenderer.MeasureText(g, b.Text ?? "", b.Font);
                    b.Width = Math.Max(74, sz.Width + 28);
                }

                foreach (FluentButton p in _catPills)
                {
                    Size sz = TextRenderer.MeasureText(g, p.Text ?? "", p.Font);
                    p.Width = Math.Max(72, sz.Width + 30);
                }
                if (_btnSysCompToggle != null)
                {
                    Size sz = TextRenderer.MeasureText(g, _btnSysCompToggle.Text ?? "", _btnSysCompToggle.Font);
                    _btnSysCompToggle.Width = Math.Max(120, sz.Width + 30);
                }
            }
        }

        private FluentButton MakeAutoToolbarButton(string text, bool bold)
        {
            var b = new FluentButton
            {
                Text = text,
                Height = 36,
                CornerRadius = 9,
                Margin = new Padding(0, 1, 8, 1),
                Font = new Font("Microsoft YaHei UI", 8.8f, bold ? FontStyle.Bold : FontStyle.Regular)
            };
            ResizeButtonToFit(b, 26);
            return b;
        }

        private static void ResizeButtonToFit(FluentButton btn, int extraPadding)
        {
            if (btn == null) return;
            Size sz = TextRenderer.MeasureText(btn.Text ?? "", btn.Font);
            btn.Width = Math.Max(68, sz.Width + extraPadding);
        }

        private FluentButton MakeGradientButton(string text, int width, Color c1, Color c2)
        {
            return new FluentButton
            {
                Text = text,
                Width = width,
                Height = 34,
                CornerRadius = 9,
                Margin = new Padding(0, 0, 8, 8),
                UseGradient = true,
                NormalColor = c1,
                NormalColor2 = c2,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold)
            };
        }

        private FluentButton MakeSecondaryActionButton(string text, int width)
        {
            return new FluentButton
            {
                Text = text,
                Width = width,
                Height = 34,
                CornerRadius = 9,
                Margin = new Padding(0, 0, 8, 8),
                Font = new Font("Microsoft YaHei UI", 9f)
            };
        }

        private void BuildContextMenu()
        {
            _contextMenu = new ContextMenuStrip();
            _contextMenu.Items.Add("卸载并扫描残留...", null, delegate { RunUninstallForSelected(); });
            _contextMenu.Items.Add("强制清理 (跳过原厂卸载程序)...", null, delegate { RunForceRemovalForSelected(); });
            _contextMenu.Items.Add("查找同家族 / 全家桶批量卸载...", null, delegate { OpenSuiteUninstallDialog(GetSelectedApp()); });
            _contextMenu.Items.Add("仅移除注册表条目", null, delegate { RemoveRegistryEntryOnly(); });
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add("重新计算真实磁盘大小", null, delegate { RecalculateSelectedAppSize(); });
            _contextMenu.Items.Add("打开安装目录", null, delegate { OpenSelectedInstallFolder(); });
            _contextMenu.Items.Add("在注册表编辑器中定位", null, delegate { UninstallAndLeftoverEngine.JumpToRegistry(GetSelectedApp()); });
        }

        private void ApplyTheme()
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
                _cHeaderBg = Color.FromArgb(27, 32, 42);
                _cRowAlt = Color.FromArgb(25, 30, 39);
                _cRowHover = Color.FromArgb(34, 42, 56);
                _cRowSel = Color.FromArgb(32, 54, 92);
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
                _cHeaderBg = Color.FromArgb(248, 250, 252);
                _cRowAlt = Color.FromArgb(249, 250, 252);
                _cRowHover = Color.FromArgb(238, 244, 255);
                _cRowSel = Color.FromArgb(219, 234, 254);
                _cAccent = Color.FromArgb(37, 99, 235);
            }

            this.BackColor = _cBg;
            this.ForeColor = _cText;
            _topBar.BackColor = _cBg;
            _toolbarFlow.BackColor = _cBg;
            _catBar.BackColor = _cBg;
            _detailPanel.BackColor = _cBg;
            _metricGrid.BackColor = _cBg;
            _actionGrid.BackColor = _cBg;
            _actionRow1.BackColor = _cBg;
            _actionRow2.BackColor = _cBg;
            _split.BackColor = _cBg;
            _statusStrip.BackColor = _cSurface;
            _lblStatus.ForeColor = _cMuted;
            _lblBrandTitle.ForeColor = _cText;
            _lblBrandSub.ForeColor = _cMuted;

            _searchCard.CardBackColor = _cElevated;
            _searchCard.BorderColor = _cBorder;
            _lblSearchGlyph.BackColor = _cElevated;
            _lblSearchGlyph.ForeColor = _cMuted;
            _txtSearch.BackColor = _cElevated;
            _txtSearch.ForeColor = _cText;

            StyleSecondaryButton(_btnRefresh);
            StyleSuiteButton(_btnSuites);
            StyleDiskCleanButton(_btnDiskClean);
            StyleToolboxButton(_btnToolbox);
            StyleSecondaryButton(_btnAddPortable);
            StyleSecondaryButton(_btnExport);
            StyleSecondaryButton(_btnTheme);
            StyleSecondaryButton(_btnAdmin);
            StyleSecondaryButton(_btnOpenFolder);
            StyleSecondaryButton(_btnJumpReg);
            StyleSecondaryButton(_btnRecalc);
            StyleDangerSubtleButton(_btnForceRemove);
            UpdateCategoryPillStyles();

            _listCard.CardBackColor = _cSurface;
            _listCard.BorderColor = _cBorder;
            _listView.BackColor = _cSurface;
            _listView.ForeColor = _cText;

            _pathsCard.CardBackColor = _cSurface;
            _pathsCard.BorderColor = _cBorder;
            _lvPaths.BackColor = _cSurface;
            _lvPaths.ForeColor = _cText;

            _detHeaderCard.CardBackColor = _cCard;
            _detHeaderCard.BorderColor = _cBorder;
            _iconWell.CardBackColor = _cElevated;
            _iconWell.BorderColor = _cBorder;
            _picDetIcon.BackColor = _cElevated;
            _lblDetName.BackColor = _cCard;
            _lblDetName.ForeColor = _cText;
            _lblDetSub.BackColor = _cCard;
            _lblDetSub.ForeColor = _cMuted;
            _lblDetSource.BackColor = _cCard;
            _lblDetSource.ForeColor = _darkMode ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235);
            _lblDetDate.BackColor = _cCard;
            _lblDetDate.ForeColor = _cMuted;

            _cardActual.CardBackColor = _cCard;
            _cardActual.BorderColor = _cBorder;
            _lblActualTitle.BackColor = _cCard;
            _lblActualTitle.ForeColor = _cMuted;
            _lblActualVal.BackColor = _cCard;
            _lblActualSub.BackColor = _cCard;
            _lblActualSub.ForeColor = _cMuted;

            _cardReg.CardBackColor = _cCard;
            _cardReg.BorderColor = _cBorder;
            _lblRegTitle.BackColor = _cCard;
            _lblRegTitle.ForeColor = _cMuted;
            _lblRegVal.BackColor = _cCard;
            _lblRegVal.ForeColor = _cText;
            _lblRegSub.BackColor = _cCard;
            _lblRegSub.ForeColor = _cMuted;

            _lblPathsHeader.ForeColor = _cMuted;
            if (_turtleWrap != null) _turtleWrap.BackColor = _cBg;
            if (_turtle != null)
            {
                _turtle.CardBackColor = _cCard;
                _turtle.BorderColor = _cBorder;
                _turtle.BubbleBackColor = _cElevated;
                _turtle.TextColor = _cText;
                _turtle.MutedColor = _cMuted;
                _turtle.Invalidate();
            }

            try
            {
                int val = _darkMode ? 1 : 0;
                DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref val, sizeof(int));
                string theme = _darkMode ? "DarkMode_Explorer" : "Explorer";
                SetWindowTheme(_listView.Handle, theme, null);
                SetWindowTheme(_lvPaths.Handle, theme, null);
            }
            catch { }

            this.Invalidate(true);
            UpdateDetailPanel();
        }

        private void StyleSecondaryButton(FluentButton b)
        {
            b.UseGradient = false;
            b.NormalColor = _cElevated;
            b.HoverColor = _darkMode ? Color.FromArgb(46, 54, 72) : Color.FromArgb(241, 245, 249);
            b.PressColor = _darkMode ? Color.FromArgb(26, 31, 42) : Color.FromArgb(226, 232, 240);
            b.BorderColor = _cBorder;
            b.ForeColor = _cText;
            b.Invalidate();
        }

        private void StyleDangerSubtleButton(FluentButton b)
        {
            b.UseGradient = false;
            b.NormalColor = _darkMode ? Color.FromArgb(62, 27, 34) : Color.FromArgb(254, 242, 242);
            b.HoverColor = _darkMode ? Color.FromArgb(88, 34, 42) : Color.FromArgb(254, 226, 226);
            b.PressColor = _darkMode ? Color.FromArgb(127, 29, 29) : Color.FromArgb(252, 165, 165);
            b.BorderColor = _darkMode ? Color.FromArgb(153, 47, 58) : Color.FromArgb(248, 113, 113);
            b.ForeColor = _darkMode ? Color.FromArgb(252, 165, 165) : Color.FromArgb(185, 28, 28);
            b.Invalidate();
        }

        private void StyleSuiteButton(FluentButton b)
        {
            b.UseGradient = false;
            b.NormalColor = _darkMode ? Color.FromArgb(64, 44, 24) : Color.FromArgb(255, 247, 237);
            b.HoverColor = _darkMode ? Color.FromArgb(90, 58, 26) : Color.FromArgb(255, 237, 213);
            b.PressColor = _darkMode ? Color.FromArgb(120, 72, 24) : Color.FromArgb(254, 215, 170);
            b.BorderColor = _darkMode ? Color.FromArgb(180, 108, 36) : Color.FromArgb(251, 146, 60);
            b.ForeColor = _darkMode ? Color.FromArgb(253, 186, 116) : Color.FromArgb(194, 65, 12);
            b.Invalidate();
        }

        private void StyleDiskCleanButton(FluentButton b)
        {
            b.UseGradient = false;
            b.NormalColor = _darkMode ? Color.FromArgb(20, 62, 50) : Color.FromArgb(236, 253, 245);
            b.HoverColor = _darkMode ? Color.FromArgb(24, 84, 66) : Color.FromArgb(209, 250, 229);
            b.PressColor = _darkMode ? Color.FromArgb(16, 108, 82) : Color.FromArgb(167, 243, 208);
            b.BorderColor = _darkMode ? Color.FromArgb(34, 150, 114) : Color.FromArgb(52, 211, 153);
            b.ForeColor = _darkMode ? Color.FromArgb(110, 231, 183) : Color.FromArgb(4, 120, 87);
            b.Invalidate();
        }

        private void StyleToolboxButton(FluentButton b)
        {
            b.UseGradient = false;
            b.NormalColor = _darkMode ? Color.FromArgb(52, 34, 82) : Color.FromArgb(245, 243, 255);
            b.HoverColor = _darkMode ? Color.FromArgb(68, 44, 108) : Color.FromArgb(237, 233, 254);
            b.PressColor = _darkMode ? Color.FromArgb(88, 56, 138) : Color.FromArgb(221, 214, 254);
            b.BorderColor = _darkMode ? Color.FromArgb(139, 92, 246) : Color.FromArgb(167, 139, 250);
            b.ForeColor = _darkMode ? Color.FromArgb(196, 181, 253) : Color.FromArgb(109, 40, 217);
            b.Invalidate();
        }

        private void UpdateCategoryPillStyles()
        {
            for (int i = 0; i < _catPills.Count; i++)
            {
                FluentButton p = _catPills[i];
                if (i == _selectedCategory)
                {
                    p.UseGradient = true;
                    p.NormalColor = Color.FromArgb(59, 130, 246);
                    p.NormalColor2 = Color.FromArgb(37, 99, 235);
                    p.ForeColor = Color.White;
                    p.BorderColor = Color.Transparent;
                }
                else
                {
                    p.UseGradient = false;
                    p.NormalColor = _cCard;
                    p.HoverColor = _cElevated;
                    p.PressColor = _cBg;
                    p.BorderColor = _cBorder;
                    p.ForeColor = _cMuted;
                }
                p.Invalidate();
            }

            if (_showSystemComponents)
            {
                _btnSysCompToggle.UseGradient = false;
                _btnSysCompToggle.NormalColor = _darkMode ? Color.FromArgb(30, 58, 108) : Color.FromArgb(219, 234, 254);
                _btnSysCompToggle.HoverColor = _darkMode ? Color.FromArgb(38, 70, 128) : Color.FromArgb(191, 219, 254);
                _btnSysCompToggle.PressColor = _cRowSel;
                _btnSysCompToggle.BorderColor = _cAccent;
                _btnSysCompToggle.ForeColor = _darkMode ? Color.FromArgb(147, 197, 253) : Color.FromArgb(29, 78, 216);
            }
            else
            {
                _btnSysCompToggle.UseGradient = false;
                _btnSysCompToggle.NormalColor = _cCard;
                _btnSysCompToggle.HoverColor = _cElevated;
                _btnSysCompToggle.PressColor = _cBg;
                _btnSysCompToggle.BorderColor = _cBorder;
                _btnSysCompToggle.ForeColor = _cMuted;
            }
            _btnSysCompToggle.Invalidate();
        }

        // --- Smooth Hover & Click Pulse on ListView ---
        private void OnListViewMouseMove(object sender, MouseEventArgs e)
        {
            ListViewHitTestInfo hit = _listView.HitTest(e.Location);
            int idx = hit.Item != null ? hit.Item.Index : -1;
            SetHoverRow(idx);
        }

        private void SetHoverRow(int idx)
        {
            if (_hoverRow == idx) return;
            int old = _hoverRow;
            _hoverRow = idx;
            InvalidateRow(old);
            InvalidateRow(_hoverRow);
        }

        private void OnListViewMouseDown(object sender, MouseEventArgs e)
        {
            ListViewHitTestInfo hit = _listView.HitTest(e.Location);
            if (hit.Item != null)
            {
                _flashRow = hit.Item.Index;
                _flashAlpha = 0.85f;
                _flashTimer.Start();
            }
        }

        private void InvalidateRow(int index)
        {
            if (index >= 0 && index < _listView.Items.Count)
            {
                try
                {
                    Rectangle r = _listView.GetItemRect(index, ItemBoundsPortion.Entire);
                    r.Width = Math.Max(r.Width, _listView.ClientSize.Width);
                    _listView.Invalidate(r);
                }
                catch { }
            }
        }

        // --- OwnerDraw for modern crisp ListView ---
        private void OnDrawListColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var bg = new SolidBrush(_cHeaderBg))
            using (var border = new Pen(_cBorder))
            using (var font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
                e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
                flags |= (e.Header.TextAlign == HorizontalAlignment.Right) ? TextFormatFlags.Right : TextFormatFlags.Left;
                var textRect = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 18), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, font, textRect, _cMuted, flags);
            }
        }

        private void StretchLastColumn(ListView lv, int minWidth)
        {
            if (lv == null || lv.Columns.Count == 0 || lv.ClientSize.Width <= 0) return;
            int used = 0;
            for (int i = 0; i < lv.Columns.Count - 1; i++)
                used += lv.Columns[i].Width;
            int rem = lv.ClientSize.Width - used;
            if (rem < minWidth) rem = minWidth;
            if (lv.Columns[lv.Columns.Count - 1].Width != rem)
                lv.Columns[lv.Columns.Count - 1].Width = rem;
        }

        private void OnDrawListSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            InstalledApp app = e.Item.Tag as InstalledApp;
            Color rowBg = e.Item.Selected ? _cRowSel
                : (e.ItemIndex == _hoverRow ? _cRowHover : (e.ItemIndex % 2 == 1 ? _cRowAlt : _cSurface));

            if (e.ItemIndex == _flashRow && _flashAlpha > 0f)
                rowBg = GfxHelper.LerpColor(rowBg, _cAccent, _flashAlpha * 0.28f);

            Rectangle fillRect = e.Bounds;
            if (e.ColumnIndex == _listView.Columns.Count - 1 && fillRect.Right < _listView.ClientSize.Width)
                fillRect = new Rectangle(fillRect.X, fillRect.Y, _listView.ClientSize.Width - fillRect.X, fillRect.Height);

            using (var brush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(brush, fillRect);

            using (var pen = new Pen(_darkMode ? Color.FromArgb(30, 36, 48) : Color.FromArgb(241, 245, 249)))
                e.Graphics.DrawLine(pen, fillRect.Left, fillRect.Bottom - 1, fillRect.Right, fillRect.Bottom - 1);

            if (e.ColumnIndex == 0)
            {
                // Glowing 3px vertical accent pill on selected row
                if (e.Item.Selected)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath ap = GfxHelper.RoundedRect(new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 6, 3.5f, e.Bounds.Height - 12), 2f))
                    using (var ab = new SolidBrush(_cAccent))
                        e.Graphics.FillPath(ab, ap);
                }

                int iconSize = 22;
                int ix = e.Bounds.X + 12;
                int iy = e.Bounds.Y + (e.Bounds.Height - iconSize) / 2;

                Bitmap iconBmp = GetCachedIcon24(app);
                if (iconBmp != null)
                {
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(iconBmp, ix, iy, iconSize, iconSize);
                }

                var textRect = new Rectangle(ix + iconSize + 10, e.Bounds.Y, Math.Max(1, e.Bounds.Width - iconSize - 26), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, this.Font, textRect, _cText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                return;
            }

            if (e.ColumnIndex == 1 && app != null)
            {
                Color pillBg, pillFg;
                GetSourceBadgeColors(app.SourceType, out pillBg, out pillFg);
                string label = e.SubItem.Text;
                using (var f = new Font("Microsoft YaHei UI", 8f))
                {
                    Size sz = TextRenderer.MeasureText(label, f);
                    int pw = Math.Min(e.Bounds.Width - 10, sz.Width + 12);
                    int ph = 20;
                    int px = e.Bounds.X + 6;
                    int py = e.Bounds.Y + (e.Bounds.Height - ph) / 2;
                    var pillRect = new Rectangle(px, py, Math.Max(22, pw), ph);

                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath pp = GfxHelper.RoundedRect(pillRect, 10f))
                    using (var b = new SolidBrush(pillBg))
                        e.Graphics.FillPath(b, pp);

                    TextRenderer.DrawText(e.Graphics, label, f, pillRect, pillFg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                }
                return;
            }

            // Column 2: Real Disk Size with subtle proportional bar!
            if (e.ColumnIndex == 2 && app != null && app.SizeCalculated && app.ActualDiskBytes > 0)
            {
                double ratio = Math.Min(1.0, (double)app.ActualDiskBytes / (double)Math.Max(1L, _maxAppBytes));
                if (ratio > 0.02)
                {
                    int maxBarW = Math.Max(8, e.Bounds.Width - 16);
                    int barW = Math.Max(4, (int)(maxBarW * ratio));
                    var barRect = new RectangleF(e.Bounds.Right - 8 - barW, e.Bounds.Bottom - 5, barW, 2.5f);
                    Color barCol = app.HasSizeMismatch
                        ? Color.FromArgb(249, 115, 22)
                        : (_darkMode ? Color.FromArgb(59, 130, 246) : Color.FromArgb(37, 99, 235));
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath bp = GfxHelper.RoundedRect(barRect, 1.2f))
                    using (var bb = new SolidBrush(barCol))
                        e.Graphics.FillPath(bb, bp);
                }
            }

            Color textColor = _cText;
            if (e.ColumnIndex == 2 && app != null && app.HasSizeMismatch)
                textColor = _darkMode ? Color.FromArgb(251, 146, 60) : Color.FromArgb(194, 65, 12);
            else if (e.ColumnIndex >= 3)
                textColor = _cMuted;

            var align = (e.Header.TextAlign == HorizontalAlignment.Right) ? TextFormatFlags.Right : TextFormatFlags.Left;
            var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 16), e.Bounds.Height);
            Font drawFont = (e.ColumnIndex == 2 && app != null && app.HasSizeMismatch)
                ? new Font(this.Font, FontStyle.Bold)
                : this.Font;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, drawFont, rect, textColor,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (drawFont != this.Font) drawFont.Dispose();
        }

        private void OnDrawPathSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            Color rowBg = e.Item.Selected ? _cRowSel : (e.ItemIndex % 2 == 1 ? _cRowAlt : _cSurface);
            Rectangle fillRect = e.Bounds;
            if (e.ColumnIndex == _lvPaths.Columns.Count - 1 && fillRect.Right < _lvPaths.ClientSize.Width)
                fillRect = new Rectangle(fillRect.X, fillRect.Y, _lvPaths.ClientSize.Width - fillRect.X, fillRect.Height);

            using (var brush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(brush, fillRect);

            Color fg = e.ColumnIndex == 1 ? (_darkMode ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235)) : (e.ColumnIndex == 2 ? _cMuted : _cText);
            var align = (e.Header.TextAlign == HorizontalAlignment.Right) ? TextFormatFlags.Right : TextFormatFlags.Left;
            var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 14), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, this.Font, rect, fg,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        private void GetSourceBadgeColors(AppSourceType src, out Color bg, out Color fg)
        {
            if (src == AppSourceType.GameRiot || src == AppSourceType.GameWeGame || src == AppSourceType.GameSteam || src == AppSourceType.GameEpic)
            {
                bg = _darkMode ? Color.FromArgb(30, 58, 108) : Color.FromArgb(219, 234, 254);
                fg = _darkMode ? Color.FromArgb(147, 197, 253) : Color.FromArgb(29, 78, 216);
            }
            else if (src == AppSourceType.MicrosoftStore)
            {
                bg = _darkMode ? Color.FromArgb(62, 40, 104) : Color.FromArgb(237, 233, 254);
                fg = _darkMode ? Color.FromArgb(196, 181, 253) : Color.FromArgb(109, 40, 217);
            }
            else if (src == AppSourceType.PortableCustom)
            {
                bg = _darkMode ? Color.FromArgb(20, 74, 72) : Color.FromArgb(204, 251, 241);
                fg = _darkMode ? Color.FromArgb(94, 234, 212) : Color.FromArgb(15, 118, 110);
            }
            else
            {
                bg = _darkMode ? Color.FromArgb(40, 48, 64) : Color.FromArgb(226, 232, 240);
                fg = _darkMode ? Color.FromArgb(203, 213, 225) : Color.FromArgb(51, 65, 85);
            }
        }

        private Bitmap GetCachedIcon24(InstalledApp app)
        {
            if (app == null) return null;
            lock (_iconLock)
            {
                Bitmap bmp;
                if (_iconCache24.TryGetValue(app.Id, out bmp))
                    return bmp;
            }
            if (app.SourceType == AppSourceType.GameRiot || app.SourceType == AppSourceType.GameWeGame ||
                app.SourceType == AppSourceType.GameSteam || app.SourceType == AppSourceType.GameEpic)
                return _rowImageList.Images["def_game"] as Bitmap;
            if (app.SourceType == AppSourceType.MicrosoftStore)
                return _rowImageList.Images["def_store"] as Bitmap;
            if (app.SourceType == AppSourceType.PortableCustom)
                return _rowImageList.Images["def_portable"] as Bitmap;
            return _rowImageList.Images["def_desktop"] as Bitmap;
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && !string.IsNullOrEmpty(_txtSearch.Text))
            {
                _txtSearch.Clear();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F5)
            {
                StartFullScan();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.F)
            {
                _txtSearch.Focus();
                _txtSearch.SelectAll();
                e.Handled = true;
            }
        }

        private void StartFullScan()
        {
            CancelBackgroundTasks();
            _btnRefresh.Enabled = false;
            _lblStatus.Text = "正在扫描已安装程序...";
            if (_turtle != null) _turtle.Say("龟龟正在努力帮你扫描电脑里的软件...");
            _progressBar.Visible = true;
            _progressBar.Style = ProgressBarStyle.Marquee;

            var opts = new DiscoveryOptions
            {
                IncludeSystemComponents = _showSystemComponents,
                IncludeStoreApps = true,
                CustomPortableRoots = new List<string>(_customPortableRoots)
            };

            Task.Factory.StartNew(delegate
            {
                List<InstalledApp> discovered = _discovery.DiscoverAll(opts, delegate(string msg)
                {
                    SafeUi(delegate { _lblStatus.Text = msg; });
                });

                SafeUi(delegate
                {
                    _allApps = discovered;
                    _btnRefresh.Enabled = true;
                    ApplyFilterAndRender();
                    StartBackgroundWorkers();
                });
            });
        }

        private void StartBackgroundWorkers()
        {
            CancelBackgroundTasks();
            _bgCts = new CancellationTokenSource();
            CancellationToken token = _bgCts.Token;

            List<InstalledApp> snapshot = new List<InstalledApp>(_allApps);
            int total = snapshot.Count;
            int done = 0;

            _progressBar.Visible = true;
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Maximum = Math.Max(1, total);
            _progressBar.Value = 0;

            Task.Factory.StartNew(delegate
            {
                int iconCount = 0;
                foreach (InstalledApp app in snapshot)
                {
                    if (token.IsCancellationRequested) return;
                    bool hasCached;
                    lock (_iconLock) { hasCached = _iconCache24.ContainsKey(app.Id); }
                    if (hasCached) continue;

                    Bitmap bmp24 = AppIconLoader.LoadAppIconBitmap(app, 24);
                    if (bmp24 != null)
                    {
                        lock (_iconLock) { _iconCache24[app.Id] = bmp24; }
                        iconCount++;
                        if (iconCount % 12 == 0)
                            SafeUi(delegate { if (!token.IsCancellationRequested) _listView.Invalidate(); });
                    }
                }
                SafeUi(delegate { if (!token.IsCancellationRequested) _listView.Invalidate(); });
            });

            Task.Factory.StartNew(delegate
            {
                var pOpts = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = token };
                try
                {
                    Parallel.ForEach(snapshot, pOpts, delegate(InstalledApp app)
                    {
                        if (token.IsCancellationRequested) return;
                        DiskSizeCalculator.CalculateAppSize(app, token);
                        int cur = Interlocked.Increment(ref done);
                        if (cur % 6 == 0 || cur == total)
                        {
                            SafeUi(delegate
                            {
                                if (token.IsCancellationRequested) return;
                                _progressBar.Value = Math.Min(_progressBar.Maximum, cur);
                                RecomputeMaxSize();
                                UpdateVisibleRowsSizes();
                                UpdateSummaryStatus(cur, total);
                            });
                        }
                    });
                }
                catch (OperationCanceledException) { }

                SafeUi(delegate
                {
                    if (token.IsCancellationRequested) return;
                    _progressBar.Visible = false;
                    RecomputeMaxSize();
                    ApplyFilterAndRender();
                    UpdateDetailPanel();
                    UpdateSummaryStatus(total, total);
                    if (_turtle != null)
                    {
                        int mm = _allApps.Count(a => a.HasSizeMismatch);
                        _turtle.Say(string.Format("扫描完毕！共 {0} 个程序{1}，摸摸我或选个软件看看吧~",
                            total, mm > 0 ? string.Format("，抓到 {0} 个体积异常", mm) : ""), false);
                    }
                });
            });
        }

        private void RecomputeMaxSize()
        {
            long mx = 1L;
            foreach (InstalledApp a in _allApps)
            {
                if (a.ActualDiskBytes > mx) mx = a.ActualDiskBytes;
            }
            _maxAppBytes = mx;
        }

        private void CancelBackgroundTasks()
        {
            if (_bgCts != null)
            {
                try { _bgCts.Cancel(); } catch { }
                _bgCts = null;
            }
        }

        private void UpdateVisibleRowsSizes()
        {
            _listView.BeginUpdate();
            for (int i = 0; i < _listView.Items.Count; i++)
            {
                ListViewItem lvi = _listView.Items[i];
                InstalledApp app = lvi.Tag as InstalledApp;
                if (app == null) continue;
                lvi.SubItems[2].Text = FormatActualSizeCell(app);
            }
            _listView.EndUpdate();
        }

        private void UpdateSummaryStatus(int done, int total)
        {
            long totalActual = 0;
            int mismatchCount = 0;
            foreach (InstalledApp a in _filteredApps)
            {
                totalActual += a.EffectiveBytes;
                if (a.HasSizeMismatch) mismatchCount++;
            }
            string progressNote = done < total ? string.Format("  ·  真实体积计算中 {0}/{1}", done, total) : "  ·  就绪";
            _lblStatus.Text = string.Format("显示 {0} / {1} 个程序   |   累计占用 {2}   |   体积异常 {3} 项{4}",
                _filteredApps.Count, _allApps.Count, FormatHelper.FormatBytes(totalActual), mismatchCount, progressNote);
        }

        private void ApplyFilterAndRender()
        {
            string query = (_txtSearch.Text ?? "").Trim();
            int cat = _selectedCategory;

            IEnumerable<InstalledApp> q = _allApps;
            if (cat == 1) q = q.Where(a => a.SourceType == AppSourceType.RegistryDesktop);
            else if (cat == 2) q = q.Where(a => a.SourceType == AppSourceType.GameRiot || a.SourceType == AppSourceType.GameWeGame || a.SourceType == AppSourceType.GameSteam || a.SourceType == AppSourceType.GameEpic);
            else if (cat == 3) q = q.Where(a => a.SourceType == AppSourceType.MicrosoftStore);
            else if (cat == 4) q = q.Where(a => a.SourceType == AppSourceType.PortableCustom);
            else if (cat == 5) q = q.Where(a => a.HasSizeMismatch);

            if (!string.IsNullOrEmpty(query))
            {
                q = q.Where(a =>
                    a.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.Publisher.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.InstallLocation.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            _filteredApps = SortApps(q.ToList());
            _hoverRow = -1;

            InstalledApp prevSel = GetSelectedApp();
            string prevId = prevSel != null ? prevSel.Id : null;

            _listView.BeginUpdate();
            _listView.Items.Clear();

            foreach (InstalledApp app in _filteredApps)
            {
                var lvi = new ListViewItem(app.DisplayName);
                lvi.SubItems.Add(app.GetSourceCategoryName());
                lvi.SubItems.Add(FormatActualSizeCell(app));
                lvi.SubItems.Add(app.RegistryEstimatedBytes > 0 ? FormatHelper.FormatBytes(app.RegistryEstimatedBytes) : "-");
                lvi.SubItems.Add(app.Version);
                lvi.SubItems.Add(app.InstallDate);
                lvi.SubItems.Add(app.InstallLocation);
                lvi.Tag = app;

                if (prevId != null && app.Id == prevId) lvi.Selected = true;
                _listView.Items.Add(lvi);
            }
            _listView.EndUpdate();
            UpdateSummaryStatus(_allApps.Count(a => a.SizeCalculated), _allApps.Count);
        }

        private string FormatActualSizeCell(InstalledApp app)
        {
            if (app.SizeCalculated)
            {
                if (app.ActualDiskBytes > 0)
                    return FormatHelper.FormatBytes(app.ActualDiskBytes) + (app.HasSizeMismatch ? " !" : "");
                if (app.RelatedPaths.Count == 0)
                    return "无目录";
                return "0 B";
            }
            return app.RelatedPaths.Count > 0 ? "计算中..." : "无目录";
        }

        private List<InstalledApp> SortApps(List<InstalledApp> list)
        {
            Comparison<InstalledApp> cmp = delegate(InstalledApp a, InstalledApp b)
            {
                int r = 0;
                switch (_sortColumn)
                {
                    case 0: r = string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase); break;
                    case 1: r = string.Compare(a.GetSourceCategoryName(), b.GetSourceCategoryName(), StringComparison.CurrentCultureIgnoreCase); break;
                    case 2: r = a.EffectiveBytes.CompareTo(b.EffectiveBytes); break;
                    case 3: r = a.RegistryEstimatedBytes.CompareTo(b.RegistryEstimatedBytes); break;
                    case 4: r = string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase); break;
                    case 5: r = string.Compare(a.InstallDate, b.InstallDate, StringComparison.OrdinalIgnoreCase); break;
                    case 6: r = string.Compare(a.InstallLocation, b.InstallLocation, StringComparison.OrdinalIgnoreCase); break;
                }
                return _sortAscending ? r : -r;
            };
            list.Sort(cmp);
            return list;
        }

        private void OnColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column == _sortColumn)
                _sortAscending = !_sortAscending;
            else
            {
                _sortColumn = e.Column;
                _sortAscending = (e.Column != 2 && e.Column != 3);
            }

            string[] headers = { "程序名称", "来源", "实际磁盘大小", "注册表大小", "版本", "安装日期", "主安装目录" };
            for (int i = 0; i < headers.Length; i++)
            {
                _listView.Columns[i].Text = headers[i] + (i == _sortColumn ? (_sortAscending ? " ▲" : " ▼") : "");
            }
            ApplyFilterAndRender();
        }

        private InstalledApp GetSelectedApp()
        {
            if (_listView.SelectedItems.Count == 0) return null;
            return _listView.SelectedItems[0].Tag as InstalledApp;
        }

        private void UpdateDetailPanel()
        {
            InstalledApp app = GetSelectedApp();
            if (app == null)
            {
                _picDetIcon.Image = AppIconLoader.CreateAppBrandIcon(48);
                _lblDetName.Text = "选择一个程序查看详情";
                _lblDetSub.Text = "支持多源扫描、真实磁盘占用与深度残留清理";
                _lblDetSource.Text = "";
                _lblDetDate.Text = "下载/安装时间：-";
                _lblActualVal.Text = "-";
                _lblActualVal.ForeColor = _cText;
                _cardActual.AccentTopColor = _cAccent;
                _cardActual.Invalidate();
                _lblActualSub.Text = "点击左侧列表查看";
                _lblRegVal.Text = "-";
                _lblRegSub.Text = "EstimatedSize";
                _lvPaths.Items.Clear();
                return;
            }

            Bitmap bmp48 = null;
            lock (_iconLock) { _iconCache48.TryGetValue(app.Id, out bmp48); }
            if (bmp48 == null)
            {
                bmp48 = AppIconLoader.LoadAppIconBitmap(app, 48);
                if (bmp48 != null)
                {
                    lock (_iconLock) { _iconCache48[app.Id] = bmp48; }
                }
            }
            _picDetIcon.Image = bmp48 ?? AppIconLoader.CreateDefaultProgramBitmap(48, app.SourceType);

            _lblDetName.Text = app.DisplayName;
            _lblDetSub.Text = string.Format("{0}  ·  版本 {1}  ·  {2}",
                string.IsNullOrEmpty(app.Publisher) ? "未知发布者" : app.Publisher,
                string.IsNullOrEmpty(app.Version) ? "-" : app.Version,
                string.IsNullOrEmpty(app.Architecture) ? "-" : app.Architecture);
            _lblDetSource.Text = "来源：" + app.SourceLabel;
            _lblDetDate.Text = "下载/安装时间：" + (string.IsNullOrEmpty(app.InstallDate) ? "未知" : app.InstallDate);

            _lblActualVal.Text = app.SizeCalculated ? FormatHelper.FormatBytes(app.ActualDiskBytes) : "计算中...";
            Color actualAccent = app.HasSizeMismatch
                ? (_darkMode ? Color.FromArgb(251, 146, 60) : Color.FromArgb(234, 88, 12))
                : (_darkMode ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235));
            _lblActualVal.ForeColor = actualAccent;
            _cardActual.AccentTopColor = actualAccent;
            _cardActual.Invalidate();

            _lblActualSub.Text = app.SizeCalculated
                ? (app.HasSizeMismatch ? string.Format("{0:N0} 个文件 · 与注册表差异较大", app.TotalFileCount) : string.Format("共 {0:N0} 个文件", app.TotalFileCount))
                : "正在递归扫描真实文件...";

            _lblRegVal.Text = app.RegistryEstimatedBytes > 0 ? FormatHelper.FormatBytes(app.RegistryEstimatedBytes) : "未记录";
            _lblRegSub.Text = app.RegistryEstimatedBytes > 0 ? "来自注册表 EstimatedSize" : "注册表未上报大小";

            _lvPaths.BeginUpdate();
            _lvPaths.Items.Clear();
            foreach (PathSizeEntry rp in app.RelatedPaths)
            {
                var lvi = new ListViewItem(rp.Label);
                lvi.SubItems.Add(app.SizeCalculated ? FormatHelper.FormatBytes(rp.SizeBytes) : "...");
                lvi.SubItems.Add(rp.Path);
                _lvPaths.Items.Add(lvi);
            }
            _lvPaths.EndUpdate();

            _btnJumpReg.Enabled = !string.IsNullOrEmpty(app.RegistryKeyPath);
            _btnOpenFolder.Enabled = !string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation);
            _btnJumpReg.Invalidate();
            _btnOpenFolder.Invalidate();
            if (_turtle != null) _turtle.ReactToApp(app);
        }

        private void RunUninstallForSelected()
        {
            InstalledApp app = GetSelectedApp();
            if (app == null) return;

            if (string.IsNullOrWhiteSpace(app.UninstallString) && string.IsNullOrWhiteSpace(app.QuietUninstallString))
            {
                DialogResult dr = MessageBox.Show(
                    "该程序没有原厂卸载命令（常见于绿色/便携软件或已损坏的卸载项）。\n是否直接执行“强制清理”扫描其目录与残留？",
                    "无原厂卸载命令",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (dr == DialogResult.Yes) RunForceRemovalForSelected();
                return;
            }

            _lblStatus.Text = "正在运行卸载程序：" + app.DisplayName + "（等待进程退出）...";
            this.Cursor = Cursors.WaitCursor;

            Task.Factory.StartNew(delegate
            {
                string err;
                bool ok = UninstallAndLeftoverEngine.RunUninstallerAndWait(app, out err);
                SafeUi(delegate
                {
                    this.Cursor = Cursors.Default;
                    if (!ok)
                    {
                        DialogResult dr = MessageBox.Show(
                            "启动卸载程序失败：" + err + "\n\n是否改用“强制清理”扫描残留？",
                            "卸载失败",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning);
                        if (dr == DialogResult.Yes) RunForceRemovalForSelected();
                        return;
                    }
                    OpenLeftoverWizard(app, true);
                });
            });
        }

        private void OpenToolboxDialog(int initialTab)
        {
            using (var dlg = new ToolboxDialog(_darkMode, initialTab))
            {
                dlg.ShowDialog(this);
                if (dlg.TotalFreedBytes > 0 && _turtle != null)
                {
                    _turtle.RefreshRankHint();
                    _turtle.Say(string.Format("百宝箱立大功！刚刚又腾出了 {0} 空间 ✦", FormatHelper.FormatBytes(dlg.TotalFreedBytes)), true);
                }
            }
        }

        private void OpenDiskCleanerDialog()
        {
            using (var dlg = new DiskCleanerDialog(_darkMode))
            {
                dlg.ShowDialog(this);
                if (dlg.TotalFreedBytes > 0 && _turtle != null)
                {
                    _turtle.RefreshRankHint();
                    _turtle.Say(string.Format("太棒啦！全盘清理释放了 {0}（共 {1:N0} 个无用文件）✦",
                        FormatHelper.FormatBytes(dlg.TotalFreedBytes), dlg.TotalDeletedFiles), true);
                }
            }
        }

        private void OpenSuiteUninstallDialog(InstalledApp focusApp)
        {
            List<AppSuiteGroup> suites = SuiteDetector.DetectSuites(_allApps, focusApp);
            using (var dlg = new SuiteUninstallDialog(suites, _darkMode))
            {
                dlg.ShowDialog(this);
                if (dlg.AnyChanged)
                {
                    if (_turtle != null) _turtle.Say("全家桶批量清理完成！硬盘瞬间清爽啦 ✦", true);
                    _listView.SelectedItems.Clear();
                    UpdateDetailPanel();
                    StartFullScan();
                }
            }
        }

        private void RunForceRemovalForSelected()
        {
            InstalledApp app = GetSelectedApp();
            if (app == null) return;
            OpenLeftoverWizard(app, false);
        }

        private void OpenLeftoverWizard(InstalledApp app, bool alwaysRefreshAfter)
        {
            _lblStatus.Text = "正在扫描残留文件与注册表项：" + app.DisplayName + "...";
            this.Cursor = Cursors.WaitCursor;

            Task.Factory.StartNew(delegate
            {
                List<LeftoverItem> leftovers = UninstallAndLeftoverEngine.ScanLeftovers(app);
                SafeUi(delegate
                {
                    this.Cursor = Cursors.Default;
                    bool shouldRefresh = alwaysRefreshAfter;
                    if (leftovers.Count == 0 && alwaysRefreshAfter)
                    {
                        MessageBox.Show("“" + app.DisplayName + "”已卸载完成，未检测到残留文件或注册表项。",
                            "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        using (var dlg = new LeftoverDialog(app, leftovers, _darkMode))
                        {
                            dlg.ShowDialog(this);
                            if (dlg.CleanedAny)
                                shouldRefresh = true;
                        }
                    }

                    if (shouldRefresh)
                    {
                        if (_turtle != null) _turtle.Say("清理完成！硬盘又变宽敞啦 ✦", true);
                        _listView.SelectedItems.Clear();
                        UpdateDetailPanel();
                        StartFullScan();
                    }
                });
            });
        }

        private void RemoveRegistryEntryOnly()
        {
            InstalledApp app = GetSelectedApp();
            if (app == null || string.IsNullOrEmpty(app.RegistryKeyPath))
            {
                MessageBox.Show("该条目没有对应的注册表卸载项。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show("仅从注册表移除“" + app.DisplayName + "”的卸载条目（不删除磁盘文件）？",
                "确认移除条目", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            if (UninstallAndLeftoverEngine.DeleteRegistryKeyTree(app.RegistryHive, app.RegistryKeyPath, app.RegistryIs64Bit))
                StartFullScan();
            else
                MessageBox.Show("删除失败，请点击右上角“管理员重启”后再试。", "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void OpenSelectedInstallFolder()
        {
            InstalledApp app = GetSelectedApp();
            if (app == null) return;
            string dir = app.InstallLocation;
            if (string.IsNullOrEmpty(dir) && app.RelatedPaths.Count > 0)
                dir = app.RelatedPaths[0].Path;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); } catch { }
            }
            else
            {
                MessageBox.Show("未找到有效的安装目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void RecalculateSelectedAppSize()
        {
            InstalledApp app = GetSelectedApp();
            if (app == null) return;
            _lblStatus.Text = "正在重新计算：" + app.DisplayName + "...";
            Task.Factory.StartNew(delegate
            {
                DiskSizeCalculator.CalculateAppSize(app, CancellationToken.None);
                SafeUi(delegate
                {
                    RecomputeMaxSize();
                    UpdateVisibleRowsSizes();
                    UpdateDetailPanel();
                    UpdateSummaryStatus(_allApps.Count(a => a.SizeCalculated), _allApps.Count);
                });
            });
        }

        private void OnAddPortableDirClick(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择存放绿色/便携软件或游戏的父目录（如 D:\\Software 或 E:\\Games）";
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    string dir = SafePathHelper.NormalizeDir(fbd.SelectedPath);
                    if (!string.IsNullOrEmpty(dir) && !_customPortableRoots.Contains(dir, StringComparer.OrdinalIgnoreCase))
                    {
                        _customPortableRoots.Add(dir);
                        SaveSettings();
                        StartFullScan();
                    }
                }
            }
        }

        private void OnExportHtmlClick(object sender, EventArgs e)
        {
            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "HTML 报告 (*.html)|*.html";
                sfd.FileName = "TurtleClean_Apps_" + DateTime.Now.ToString("yyyyMMdd") + ".html";
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    UninstallAndLeftoverEngine.ExportHtmlReport(_filteredApps, sfd.FileName);
                    MessageBox.Show("报告已导出至：\n" + sfd.FileName, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void OnRestartAsAdminClick(object sender, EventArgs e)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                Application.Exit();
            }
            catch { }
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private void LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    foreach (string line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                    {
                        string p = SafePathHelper.NormalizeDir(line);
                        if (!string.IsNullOrEmpty(p) && Directory.Exists(p))
                            _customPortableRoots.Add(p);
                    }
                }
            }
            catch { }
        }

        private void SaveSettings()
        {
            try { File.WriteAllLines(SettingsPath, _customPortableRoots.ToArray(), Encoding.UTF8); } catch { }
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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WslTray
{
    internal class MonitorForm : Form
    {
        private readonly Func<double> _getMemLimitGb;
        private readonly Action _onRefreshTray;
        private readonly Func<bool> _onShutdownWsl;
        private readonly Func<bool> _onRestartWsl;
        private readonly Action<string> _onOpenVsCode;
        private readonly Action _onPickFolder;

        private Panel _header;
        private SegmentedTabs _tabs;
        private PillBadge _topMemBadge;
        private CheckBox _autoRefreshChk;
        private FluentButton _refreshBtn;

        private Panel _pageHost;
        private Panel _procPage;
        private Panel _diskPage;
        private Panel _projPage;

        // Tab 0: 内存与进程
        private CardPanel _memStrip;
        private Label _memTitle;
        private Label _memMeta;
        private ProgressBarEx _memBar;
        private PillBadge _badgeOc;
        private PillBadge _badgeCx;
        private PillBadge _badgeTm;
        private FluentButton _btnDropCache;

        private TextBox _searchBox;
        private SegmentedTabs _procFilterTabs;
        private DoubleBufferedGrid _procGrid;
        private Label _procStatus;
        private FluentButton _btnKill;
        private FluentButton _btnKillForce;
        private FluentButton _btnCopyCmd;
        private List<WslProcessInfo> _allProcesses = new List<WslProcessInfo>();
        private long _maxProcRssKb = 1;
        private int _sortCol = 2;
        private bool _sortDesc = true;
        private int _pendingFocusPid = -1;

        // Tab 1: 磁盘与清理
        private CardPanel _diskStrip;
        private Label _dfTitle;
        private Label _dfSub;
        private ProgressBarEx _dfBar;
        private FluentButton _btnTrim;
        private SegmentedTabs _diskModeTabs; // 0 = 可清理项, 1 = 大目录排查
        private DoubleBufferedGrid _cleanGrid;
        private DoubleBufferedGrid _largeGrid;
        private Label _cleanSummary;
        private FluentButton _btnCleanSelected;
        private FluentButton _btnOpenDir;
        private long _maxCleanKb = 1;
        private long _maxLargeKb = 1;

        // Tab 2: 项目与设置
        private CardPanel _envCard;
        private Label _envDistro;
        private Label _envInfo;
        private FluentButton _envOpenHome;
        private FluentButton _envOpenExp;
        private FluentButton _envRestart;
        private FluentButton _envStop;
        private CardPanel _recentCard;
        private FlowLayoutPanel _recentList;
        private CardPanel _prefCard;
        private CheckBox _chkAutoStart;

        private System.Windows.Forms.Timer _autoTimer;
        private bool _loadingProc;
        private bool _loadingClean;
        private bool _loadingLarge;
        private bool _powerBusy;
        private int _powerAction;
        private bool _wslRunning;
        private string _memMetaFeedback;
        private DateTime _memMetaFeedbackUntilUtc = DateTime.MinValue;
        private readonly ToolTip _tip = new ToolTip();

        public MonitorForm(
            Func<double> getMemLimitGb,
            Action onRefreshTray,
            Func<bool> onShutdownWsl,
            Func<bool> onRestartWsl,
            Action<string> onOpenVsCode,
            Action onPickFolder)
        {
            _getMemLimitGb = getMemLimitGb;
            _onRefreshTray = onRefreshTray;
            _onShutdownWsl = onShutdownWsl;
            _onRestartWsl = onRestartWsl;
            _onOpenVsCode = onOpenVsCode;
            _onPickFolder = onPickFolder;

            Text = "WSL2 控制中心";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(920, 620);
            MinimumSize = new Size(820, 540);
            DoubleBuffered = true;
            Font = Theme.FontUi(9f);

            try
            {
                string ico = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
                if (File.Exists(ico)) Icon = new Icon(ico);
            }
            catch { }

            BuildUi();
            ApplyTheme();
            SwitchTab(0);

            _autoTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _autoTimer.Tick += (s, e) =>
            {
                if (!Visible) return;
                UpdateHeaderBadge();
                if (_tabs.SelectedIndex == 0 && _autoRefreshChk.Checked) RefreshProcessesAsync();
            };

            VisibleChanged += (s, e) =>
            {
                if (Visible) { ApplyTheme(); _autoTimer.Start(); RefreshActiveTab(); }
                else _autoTimer.Stop();
            };

            FormClosed += (s, e) =>
            {
                _autoTimer.Stop();
                _autoTimer.Dispose();
                _tip.Dispose();
                Native.TrimWorkingSet();
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyWin11Chrome(Handle, Theme.IsDark);
        }

        public void ForceClose()
        {
            _autoTimer.Stop();
            Close();
        }

        public void ShowTab(int tabIndex, int focusPid = -1)
        {
            _pendingFocusPid = focusPid;
            SwitchTab(tabIndex);
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            RefreshActiveTab();
        }

        private void RunBg<T>(Func<T> work, Action<T> onOk, Action<Exception> onError)
        {
            Task.Run(work).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                Action ui = () =>
                {
                    if (IsDisposed) return;
                    if (t.IsFaulted)
                    {
                        var ex = t.Exception != null ? t.Exception.GetBaseException() : new Exception("未知错误");
                        if (onError != null) onError(ex); else ShowBgError(ex);
                        return;
                    }
                    if (t.IsCanceled)
                    {
                        if (onError != null) onError(new OperationCanceledException());
                        return;
                    }
                    onOk(t.Result);
                };
                try { BeginInvoke(ui); }
                catch (InvalidOperationException) { }
            });
        }

        private void ShowBgError(Exception ex)
        {
            try
            {
                MessageBox.Show(this, "操作失败：" + ex.Message, "WSL2 控制中心",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }

        private void BuildUi()
        {
            _header = new Panel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(18, 12, 18, 10) };

            var headerGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 316)); // 3 intent tabs
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 166));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));

            _tabs = new SegmentedTabs
            {
                Items = new[] { "内存与进程", "磁盘与清理", "项目与设置" },
                Size = new Size(310, 34),
                Dock = DockStyle.Left,
                Margin = new Padding(0, 1, 0, 0)
            };
            _tabs.SelectedIndexChanged += (s, e) => { SwitchTab(_tabs.SelectedIndex); RefreshActiveTab(); };

            _topMemBadge = new PillBadge
            {
                Text = "vmmemWSL --",
                Size = new Size(156, 26),
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 5, 8, 0)
            };

            _autoRefreshChk = new CheckBox
            {
                Text = "自动刷新",
                AutoSize = true,
                Checked = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 8, 10, 0),
                Font = Theme.FontUi(8.3f)
            };

            _refreshBtn = new FluentButton
            {
                Text = "刷新",
                Size = new Size(70, 32),
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 2, 0, 0),
                ShowBorder = true,
                CornerRadius = 7
            };
            _refreshBtn.Click += (s, e) => RefreshActiveTab();

            headerGrid.Controls.Add(_tabs, 0, 0);
            headerGrid.Controls.Add(_topMemBadge, 2, 0);
            headerGrid.Controls.Add(_autoRefreshChk, 3, 0);
            headerGrid.Controls.Add(_refreshBtn, 4, 0);
            _header.Controls.Add(headerGrid);

            _pageHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 4, 18, 18) };

            BuildProcessPage();
            BuildDiskPage();
            BuildProjectsPage();

            _pageHost.Controls.Add(_procPage);
            _pageHost.Controls.Add(_diskPage);
            _pageHost.Controls.Add(_projPage);

            Controls.Add(_pageHost);
            Controls.Add(_header);
        }

        private void BuildProcessPage()
        {
            _procPage = new Panel { Dock = DockStyle.Fill };

            // Combined Memory + Live AI tools strip
            _memStrip = new CardPanel { Dock = DockStyle.Top, Height = 82 };
            _memTitle = new Label
            {
                Text = "内存占用: -- / -- GB",
                Font = Theme.FontUi(10.5f, FontStyle.Bold),
                Location = new Point(18, 12),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _badgeOc = new PillBadge { Text = "OpenCode", Size = new Size(98, 22), Location = new Point(260, 13) };
            _badgeCx = new PillBadge { Text = "Codex", Size = new Size(82, 22), Location = new Point(366, 13) };
            _badgeTm = new PillBadge { Text = "tmux", Size = new Size(74, 22), Location = new Point(456, 13) };
            _memMeta = new Label
            {
                Text = "上限来自 .wslconfig 或宿主机内存 50%",
                Font = Theme.FontUi(7.9f),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _memBar = new ProgressBarEx { Location = new Point(18, 48), Size = new Size(680, 9) };
            _btnDropCache = new FluentButton
            {
                Text = "释放系统缓存",
                Size = new Size(116, 32),
                ShowBorder = true,
                CornerRadius = 7,
                Font = Theme.FontUi(8.4f)
            };
            _btnDropCache.Click += (s, e) => RunDropCache();
            _tip.SetToolTip(_btnDropCache, "清除 Linux 文件缓存；不会结束应用进程。Linux 通常也会按需回收缓存，清理后短时间内可能增加磁盘读取。工作集变化仅供参考。");

            Action layoutMemBadges = () =>
            {
                _badgeOc.Location = new Point(_memTitle.Right + 16, 13);
                _badgeCx.Location = new Point(_badgeOc.Right + 8, 13);
                _badgeTm.Location = new Point(_badgeCx.Right + 8, 13);
            };
            _memTitle.SizeChanged += (s, e) => layoutMemBadges();
            _memStrip.Layout += (s, e) =>
            {
                layoutMemBadges();
                _btnDropCache.Location = new Point(_memStrip.ClientSize.Width - 18 - _btnDropCache.Width, 24);
                _memBar.Width = Math.Max(100, _btnDropCache.Left - 36);
                _memMeta.Location = new Point(18, 61);
            };
            _memStrip.Controls.AddRange(new Control[] { _memTitle, _badgeOc, _badgeCx, _badgeTm, _memBar, _memMeta, _btnDropCache });

            var toolbar = new Panel { Dock = DockStyle.Top, Height = 50 };
            var searchFrame = new CardPanel { Location = new Point(0, 10), Size = new Size(276, 34), CornerRadius = 7 };
            _searchBox = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Location = new Point(10, 9),
                Size = new Size(256, 20),
                Font = Theme.FontUi(8.8f)
            };
            _searchBox.HandleCreated += (s, e) => Native.SetCueBanner(_searchBox.Handle, "搜索进程名或命令行...");
            _searchBox.TextChanged += (s, e) => RenderProcessRows();
            searchFrame.Controls.Add(_searchBox);

            _procFilterTabs = new SegmentedTabs
            {
                Items = new[] { "全部", "AI 工具", "高内存" },
                Size = new Size(228, 32),
                Location = new Point(288, 11),
                Font = Theme.FontUi(8.4f, FontStyle.Bold)
            };
            _procFilterTabs.SelectedIndexChanged += (s, e) => RenderProcessRows();
            toolbar.Controls.AddRange(new Control[] { searchFrame, _procFilterTabs });

            var gridCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            _procGrid = new DoubleBufferedGrid { Dock = DockStyle.Fill };
            _procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "PID", FillWeight = 10, MinimumWidth = 62 });
            _procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "进程名", FillWeight = 18, MinimumWidth = 115 });
            _procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "内存", FillWeight = 16, MinimumWidth = 115 });
            _procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "CPU（平均）", FillWeight = 10, MinimumWidth = 78 });
            _procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "命令行", FillWeight = 47, MinimumWidth = 220 });
            _procGrid.Columns[0].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _procGrid.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _procGrid.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _procGrid.CellPainting += OnProcCellPainting;
            _procGrid.ColumnHeaderMouseClick += OnProcHeaderClick;
            _procGrid.SelectionChanged += (s, e) => UpdateProcButtons();
            _procGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) KillSelected(false); };
            gridCard.Controls.Add(_procGrid);

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 52 };
            _procStatus = new Label { Text = "就绪", Location = new Point(0, 17), AutoSize = true, Font = Theme.FontUi(8.2f) };

            _btnCopyCmd = new FluentButton { Text = "复制命令", Size = new Size(92, 32), ShowBorder = true };
            _btnCopyCmd.Click += (s, e) =>
            {
                var p = GetSelectedProcess();
                if (p != null) { Clipboard.SetText(p.Args); _procStatus.Text = "已复制 PID " + p.Pid + " 的命令行"; }
            };

            _btnKillForce = new FluentButton { Text = "强制结束 (-9)", Size = new Size(116, 32), ShowBorder = true };
            _btnKillForce.Click += (s, e) => KillSelected(true);

            _btnKill = new FluentButton
            {
                Text = "结束进程",
                Size = new Size(100, 32),
                NormalColor = Theme.Red,
                HoverColor = Theme.RedHover,
                TextColor = Color.White,
                Font = Theme.FontUi(8.6f, FontStyle.Bold)
            };
            _btnKill.Click += (s, e) => KillSelected(false);

            footer.Layout += (s, e) =>
            {
                int right = footer.ClientSize.Width;
                _btnKill.Location = new Point(right - _btnKill.Width, 12);
                _btnKillForce.Location = new Point(_btnKill.Left - 8 - _btnKillForce.Width, 12);
                _btnCopyCmd.Location = new Point(_btnKillForce.Left - 8 - _btnCopyCmd.Width, 12);
            };
            footer.Controls.AddRange(new Control[] { _procStatus, _btnCopyCmd, _btnKillForce, _btnKill });

            _procPage.Controls.Add(gridCard);
            _procPage.Controls.Add(toolbar);
            _procPage.Controls.Add(_memStrip);
            _procPage.Controls.Add(footer);
        }

        private void BuildDiskPage()
        {
            _diskPage = new Panel { Dock = DockStyle.Fill };

            _diskStrip = new CardPanel { Dock = DockStyle.Top, Height = 80 };
            _dfTitle = new Label
            {
                Text = "WSL 内部空间: 等待扫描",
                Font = Theme.FontUi(10.5f, FontStyle.Bold),
                Location = new Point(18, 13),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _dfSub = new Label
            {
                Text = "镜像实际占用: -- GB",
                Font = Theme.FontUi(8.3f),
                Location = new Point(18, 56),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _dfBar = new ProgressBarEx { Location = new Point(18, 41), Size = new Size(640, 9) };
            _btnTrim = new FluentButton
            {
                Text = "回收镜像 (fstrim)",
                Size = new Size(148, 32),
                ShowBorder = true,
                CornerRadius = 7
            };
            _btnTrim.Click += (s, e) => RunFstrim();

            _diskStrip.Layout += (s, e) =>
            {
                _btnTrim.Location = new Point(_diskStrip.ClientSize.Width - 18 - _btnTrim.Width, 24);
                _dfBar.Width = Math.Max(100, _btnTrim.Left - 36);
            };
            _diskStrip.Controls.AddRange(new Control[] { _dfTitle, _dfBar, _dfSub, _btnTrim });

            var modeBar = new Panel { Dock = DockStyle.Top, Height = 50 };
            _diskModeTabs = new SegmentedTabs
            {
                Items = new[] { "可清理项", "大目录排查 (Top 12)" },
                Size = new Size(292, 32),
                Location = new Point(0, 11),
                Font = Theme.FontUi(8.4f, FontStyle.Bold)
            };
            _diskModeTabs.SelectedIndexChanged += (s, e) => SwitchDiskMode(_diskModeTabs.SelectedIndex);
            var modeHint = new Label
            {
                Text = "「可清理项」不含任何项目目录；/tmp 仅匹配安全白名单垃圾",
                Font = Theme.FontUi(8f),
                AutoSize = true,
                Name = "modeHint"
            };
            modeBar.Layout += (s, e) => { modeHint.Location = new Point(modeBar.ClientSize.Width - modeHint.Width, 19); };
            modeBar.Controls.AddRange(new Control[] { _diskModeTabs, modeHint });

            var gridCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };

            // Mode 0: Checkable safe cleanup list
            _cleanGrid = new DoubleBufferedGrid { Dock = DockStyle.Fill, ReadOnly = false };
            var chkCol = new DataGridViewCheckBoxColumn { HeaderText = "选", FillWeight = 6, MinimumWidth = 42, ReadOnly = false };
            _cleanGrid.Columns.Add(chkCol);
            _cleanGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "可清理项", FillWeight = 26, MinimumWidth = 175, ReadOnly = true });
            _cleanGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "可释放", FillWeight = 20, MinimumWidth = 130, ReadOnly = true });
            _cleanGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "说明", FillWeight = 48, MinimumWidth = 220, ReadOnly = true });
            _cleanGrid.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _cleanGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_cleanGrid.IsCurrentCellDirty) _cleanGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _cleanGrid.CellValueChanged += (s, e) => UpdateCleanSelectionSummary();
            _cleanGrid.CellPainting += OnCleanCellPainting;

            // Mode 1: Read-only Top 12 large directory inspector
            _largeGrid = new DoubleBufferedGrid { Dock = DockStyle.Fill, Visible = false };
            _largeGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "目录", FillWeight = 24, MinimumWidth = 160 });
            _largeGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "占用大小", FillWeight = 22, MinimumWidth = 135 });
            _largeGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Linux 路径", FillWeight = 36, MinimumWidth = 220 });
            _largeGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "分类", FillWeight = 18, MinimumWidth = 115 });
            _largeGrid.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _largeGrid.CellPainting += OnLargeCellPainting;
            _largeGrid.SelectionChanged += (s, e) => _btnOpenDir.Enabled = GetSelectedLargeItem() != null;
            _largeGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) OpenSelectedLargeDir(); };

            gridCard.Controls.Add(_cleanGrid);
            gridCard.Controls.Add(_largeGrid);

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 52 };
            _cleanSummary = new Label { Text = "已选 0 项 · 预计释放 0 MB", Location = new Point(0, 17), AutoSize = true, Font = Theme.FontUi(8.3f) };

            _btnCleanSelected = new FluentButton
            {
                Text = "清理所选",
                Size = new Size(168, 32),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                TextColor = Color.White,
                Font = Theme.FontUi(8.6f, FontStyle.Bold)
            };
            _btnCleanSelected.Click += (s, e) => CleanCheckedItems();

            _btnOpenDir = new FluentButton { Text = "在资源管理器打开", Size = new Size(146, 32), ShowBorder = true, Visible = false };
            _btnOpenDir.Click += (s, e) => OpenSelectedLargeDir();

            footer.Layout += (s, e) =>
            {
                int right = footer.ClientSize.Width;
                _btnCleanSelected.Location = new Point(right - _btnCleanSelected.Width, 12);
                _btnOpenDir.Location = new Point(right - _btnOpenDir.Width, 12);
            };
            footer.Controls.AddRange(new Control[] { _cleanSummary, _btnCleanSelected, _btnOpenDir });

            _diskPage.Controls.Add(gridCard);
            _diskPage.Controls.Add(modeBar);
            _diskPage.Controls.Add(_diskStrip);
            _diskPage.Controls.Add(footer);
        }

        private void BuildProjectsPage()
        {
            _projPage = new Panel { Dock = DockStyle.Fill };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = Padding.Empty
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));

            // Environment Card
            _envCard = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
            _envDistro = new Label
            {
                Text = "WSL2 · " + WslService.Distro,
                Font = Theme.FontUi(12f, FontStyle.Bold),
                Location = new Point(18, 16),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _envInfo = new Label
            {
                Text = string.IsNullOrEmpty(WslService.BaseDir) ? "默认发行版（自动检测）" : "镜像目录：" + WslService.BaseDir,
                Font = Theme.FontUi(8.3f),
                Location = new Point(19, 46),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _envOpenHome = new FluentButton
            {
                Text = "打开 VS Code",
                Size = new Size(122, 34),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                TextColor = Color.White,
                Font = Theme.FontUi(8.6f, FontStyle.Bold),
                CornerRadius = 7
            };
            _envOpenHome.Click += (s, e) => _onOpenVsCode(WslService.DefaultPath);

            _envOpenExp = new FluentButton { Text = "资源管理器", Size = new Size(98, 34), ShowBorder = true, CornerRadius = 7 };
            _envOpenExp.Click += (s, e) => { try { Process.Start("explorer.exe", WslService.HomeUnc); } catch { } };

            _envRestart = new FluentButton { Text = "重启 WSL", Size = new Size(88, 34), ShowBorder = true, CornerRadius = 7 };
            _envRestart.Click += (s, e) => BeginPowerAction(1);

            _envStop = new FluentButton
            {
                Text = "关闭 WSL",
                Size = new Size(96, 34),
                NormalColor = Theme.Red,
                HoverColor = Theme.RedHover,
                TextColor = Color.White,
                Font = Theme.FontUi(8.6f, FontStyle.Bold),
                CornerRadius = 7
            };
            _envStop.Click += (s, e) => BeginPowerAction(2);

            _envCard.Layout += (s, e) =>
            {
                int r = _envCard.ClientSize.Width - 18;
                int y = (_envCard.ClientSize.Height - 34) / 2;
                _envStop.Location = new Point(r - _envStop.Width, y);
                _envRestart.Location = new Point(_envStop.Left - 8 - _envRestart.Width, y);
                _envOpenExp.Location = new Point(_envRestart.Left - 8 - _envOpenExp.Width, y);
                _envOpenHome.Location = new Point(_envOpenExp.Left - 8 - _envOpenHome.Width, y);
            };
            _envCard.Controls.AddRange(new Control[] { _envDistro, _envInfo, _envOpenHome, _envOpenExp, _envRestart, _envStop });

            // Recent projects Card
            _recentCard = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
            var recentTitle = new Label
            {
                Text = "最近打开的 WSL 目录（点击直接用 VS Code 打开）",
                Font = Theme.FontUi(9f, FontStyle.Bold),
                Location = new Point(18, 15),
                AutoSize = true,
                Name = "cap",
                BackColor = Color.Transparent
            };
            var btnPick = new FluentButton { Text = "选择目录...", Size = new Size(96, 28), ShowBorder = true, Font = Theme.FontUi(8.2f) };
            btnPick.Click += (s, e) => { _onPickFolder(); RefreshProjectsPage(); };

            _recentList = new FlowLayoutPanel
            {
                Location = new Point(18, 48),
                Size = new Size(780, 260),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true
            };
            _recentCard.Layout += (s, e) =>
            {
                btnPick.Location = new Point(_recentCard.ClientSize.Width - 18 - btnPick.Width, 11);
                _recentList.SetBounds(18, 48, Math.Max(100, _recentCard.ClientSize.Width - 36), Math.Max(40, _recentCard.ClientSize.Height - 60));
            };
            _recentCard.Controls.AddRange(new Control[] { recentTitle, btnPick, _recentList });

            // Preferences Card
            _prefCard = new CardPanel { Dock = DockStyle.Fill };
            _chkAutoStart = new CheckBox
            {
                Text = "开机自动启动 WslMate 托盘",
                AutoSize = true,
                Location = new Point(18, 19),
                Font = Theme.FontUi(8.8f),
                BackColor = Color.Transparent
            };
            _chkAutoStart.CheckedChanged += (s, e) =>
            {
                try { WslService.SetAutoStart(_chkAutoStart.Checked, Application.ExecutablePath); }
                catch (Exception ex) { ShowBgError(ex); }
            };
            var prefNote = new Label
            {
                Text = "提示：右击托盘图标可快速重启或退出；双击冲突已移除，避免误闪弹窗。",
                Font = Theme.FontUi(8f),
                AutoSize = true,
                BackColor = Color.Transparent,
                Name = "note"
            };
            _prefCard.Layout += (s, e) => { prefNote.Location = new Point(_prefCard.ClientSize.Width - 18 - prefNote.Width, 21); };
            _prefCard.Controls.AddRange(new Control[] { _chkAutoStart, prefNote });

            layout.Controls.Add(_envCard, 0, 0);
            layout.Controls.Add(_recentCard, 0, 1);
            layout.Controls.Add(_prefCard, 0, 2);
            _projPage.Controls.Add(layout);
        }

        private void ApplyTheme()
        {
            BackColor = Theme.WindowBg;
            _header.BackColor = Theme.WindowBg;
            _pageHost.BackColor = Theme.WindowBg;
            _procPage.BackColor = Theme.WindowBg;
            _diskPage.BackColor = Theme.WindowBg;
            _projPage.BackColor = Theme.WindowBg;

            _autoRefreshChk.BackColor = Theme.WindowBg;
            _autoRefreshChk.ForeColor = Theme.TextSecondary;
            _refreshBtn.NormalColor = Theme.Surface;
            _refreshBtn.HoverColor = Theme.SurfaceHover;
            _refreshBtn.TextColor = Theme.TextPrimary;

            foreach (var card in new[] { _memStrip, _diskStrip, _envCard, _recentCard, _prefCard })
            {
                card.FillColor = Theme.Surface;
                card.StrokeColor = Theme.Border;
            }
            _memTitle.ForeColor = Theme.TextPrimary;
            _memMeta.ForeColor = Theme.TextMuted;
            _dfTitle.ForeColor = Theme.TextPrimary;
            _dfSub.ForeColor = Theme.TextSecondary;
            _envDistro.ForeColor = Theme.TextPrimary;
            _envInfo.ForeColor = Theme.TextMuted;
            _recentList.BackColor = Theme.Surface;
            _chkAutoStart.ForeColor = Theme.TextPrimary;
            _procStatus.ForeColor = Theme.TextMuted;
            _cleanSummary.ForeColor = Theme.TextSecondary;

            foreach (Control c in _diskPage.Controls)
                foreach (Control sub in c.Controls)
                    if (sub.Name == "modeHint") sub.ForeColor = Theme.TextMuted;

            foreach (Control sub in _recentCard.Controls) if (sub.Name == "cap") sub.ForeColor = Theme.TextSecondary;
            foreach (Control sub in _prefCard.Controls) if (sub.Name == "note") sub.ForeColor = Theme.TextMuted;

            _searchBox.BackColor = Theme.Surface;
            _searchBox.ForeColor = Theme.TextPrimary;
            if (_searchBox.Parent is CardPanel)
            {
                var p = (CardPanel)_searchBox.Parent;
                p.FillColor = Theme.Surface;
                p.StrokeColor = Theme.Border;
            }

            foreach (var b in new[] { _btnDropCache, _btnCopyCmd, _btnKillForce, _btnTrim, _btnOpenDir, _envOpenExp, _envRestart })
            {
                b.NormalColor = Theme.Surface;
                b.HoverColor = Theme.SurfaceHover;
                b.TextColor = Theme.TextPrimary;
            }

            StyleGrid(_procGrid);
            StyleGrid(_cleanGrid);
            StyleGrid(_largeGrid);
            Native.ApplyWin11Chrome(Handle, Theme.IsDark);
        }

        private static void StyleGrid(DataGridView g)
        {
            g.BackgroundColor = Theme.Surface;
            g.GridColor = Theme.Hairline;
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.SurfaceAlt;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextSecondary;
            g.ColumnHeadersDefaultCellStyle.Font = Theme.FontUi(8.3f, FontStyle.Bold);
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.SurfaceAlt;
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 0, 8, 0);

            g.DefaultCellStyle.BackColor = Theme.Surface;
            g.DefaultCellStyle.ForeColor = Theme.TextPrimary;
            g.DefaultCellStyle.SelectionBackColor = Theme.RowSelected;
            g.DefaultCellStyle.SelectionForeColor = Theme.TextPrimary;
            g.DefaultCellStyle.Font = Theme.FontUi(8.6f);
            g.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        }

        private void SwitchTab(int idx)
        {
            if (_tabs.SelectedIndex != idx) _tabs.SelectedIndex = idx;
            _procPage.Visible = idx == 0;
            _diskPage.Visible = idx == 1;
            _projPage.Visible = idx == 2;
            _autoRefreshChk.Visible = idx == 0;
            _tabs.Invalidate();
        }

        private void SwitchDiskMode(int mode)
        {
            bool isClean = mode == 0;
            _cleanGrid.Visible = isClean;
            _largeGrid.Visible = !isClean;
            _cleanSummary.Visible = isClean;
            _btnCleanSelected.Visible = isClean;
            _btnOpenDir.Visible = !isClean;

            if (isClean) RefreshCleanableAsync();
            else RefreshLargeDirsAsync();
        }

        private void UpdateHeaderBadge()
        {
            var snap = WslService.GetSnapshot(_getMemLimitGb(), false);
            if (!snap.Running)
            {
                _topMemBadge.Text = "WSL 已关闭";
                _topMemBadge.PillBackColor = Theme.GraySoft;
                _topMemBadge.PillTextColor = Theme.TextMuted;

                _memTitle.Text = "内存占用: 0.00 / " + snap.LimitGb.ToString("F0") + " GB";
                _memBar.Value = 0;
                _memMeta.Text = "内存已完全释放";
                _btnDropCache.Enabled = false;
            }
            else
            {
                double gb = snap.MemBytes / (1024.0 * 1024.0 * 1024.0);
                double ratio = snap.LimitGb > 0 ? gb / snap.LimitGb : 0;
                Color accent = ratio >= 0.8 ? Theme.Red : (ratio >= 0.5 ? Theme.Amber : Theme.Green);
                _topMemBadge.Text = string.Format("内存 {0:F2} / {1:F0} GB", gb, snap.LimitGb);
                _topMemBadge.PillBackColor = ratio >= 0.8 ? Theme.RedSoft : (ratio >= 0.5 ? Theme.AmberSoft : Theme.GreenSoft);
                _topMemBadge.PillTextColor = accent;

                _memTitle.Text = string.Format("内存占用: {0:F2} / {1:F0} GB ({2:F0}%)", gb, snap.LimitGb, ratio * 100);
                _memBar.Value = ratio;
                _memBar.FillColor = accent;
                _memMeta.Text = DateTime.UtcNow < _memMetaFeedbackUntilUtc && !string.IsNullOrEmpty(_memMetaFeedback)
                    ? _memMetaFeedback
                    : "上限自动读取自 .wslconfig 或宿主机内存 50%";
                _btnDropCache.Enabled = true;
            }
            _topMemBadge.Invalidate();
            _memBar.Invalidate();
        }

        private void RefreshActiveTab()
        {
            UpdateHeaderBadge();
            if (_tabs.SelectedIndex == 0) RefreshProcessesAsync();
            else if (_tabs.SelectedIndex == 1)
            {
                if (_diskModeTabs.SelectedIndex == 0) RefreshCleanableAsync();
                else RefreshLargeDirsAsync();
            }
            else RefreshProjectsPage();
        }

        private void RefreshProcessesAsync()
        {
            if (_loadingProc) return;
            UpdateHeaderBadge();
            if (WslService.GetVmmemBytes() < 0)
            {
                _allProcesses.Clear();
                _procGrid.Rows.Clear();
                _procStatus.Text = "WSL 未运行";
                SetToolBadge(_badgeOc, "OpenCode", false);
                SetToolBadge(_badgeCx, "Codex", false);
                SetToolBadge(_badgeTm, "tmux", false);
                UpdateProcButtons();
                return;
            }

            _loadingProc = true;
            _refreshBtn.Enabled = false;
            RunBg(
                () => WslService.FetchProcessesAndTools(),
                res =>
                {
                    _loadingProc = false;
                    _refreshBtn.Enabled = true;
                    _allProcesses = res.Item1 ?? new List<WslProcessInfo>();
                    _maxProcRssKb = 1;
                    foreach (var p in _allProcesses) if (p.RssKb > _maxProcRssKb) _maxProcRssKb = p.RssKb;
                    SetToolBadge(_badgeOc, "OpenCode", res.Item2);
                    SetToolBadge(_badgeCx, "Codex", res.Item3);
                    SetToolBadge(_badgeTm, "tmux", res.Item4);
                    RenderProcessRows();
                    UpdateHeaderBadge();
                },
                ex =>
                {
                    _loadingProc = false;
                    _refreshBtn.Enabled = true;
                    _procStatus.Text = "刷新失败：" + ex.Message;
                    UpdateProcButtons();
                });
        }

        private static void SetToolBadge(PillBadge badge, string name, bool active)
        {
            badge.Text = active ? ("● " + name) : name;
            badge.PillBackColor = active ? Theme.AmberSoft : Theme.GraySoft;
            badge.PillTextColor = active ? Theme.Amber : Theme.TextMuted;
            badge.Invalidate();
        }

        private void RenderProcessRows()
        {
            var prev = GetSelectedProcess();
            int targetPid = _pendingFocusPid > 0 ? _pendingFocusPid : (prev != null ? prev.Pid : -1);
            _pendingFocusPid = -1;

            string q = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
            int filter = _procFilterTabs.SelectedIndex;

            var filtered = new List<WslProcessInfo>();
            int aiCount = 0;
            foreach (var p in _allProcesses)
            {
                if (p.IsAiTool) aiCount++;
                double mb = p.RssKb / 1024.0;
                if (filter == 1 && !p.IsAiTool) continue;
                if (filter == 2 && mb < 150) continue;
                if (!string.IsNullOrEmpty(q) &&
                    !p.Comm.ToLowerInvariant().Contains(q) &&
                    !p.Args.ToLowerInvariant().Contains(q)) continue;
                filtered.Add(p);
            }

            filtered.Sort((a, b) =>
            {
                int cmp;
                if (_sortCol == 0) cmp = a.Pid.CompareTo(b.Pid);
                else if (_sortCol == 1) cmp = string.Compare(a.Comm, b.Comm, StringComparison.OrdinalIgnoreCase);
                else if (_sortCol == 3) cmp = a.Cpu.CompareTo(b.Cpu);
                else cmp = a.RssKb.CompareTo(b.RssKb);
                return _sortDesc ? -cmp : cmp;
            });

            string[] baseHeaders = { "PID", "进程名", "内存", "CPU（平均）", "命令行" };
            for (int c = 0; c < 4; c++)
                _procGrid.Columns[c].HeaderText = c == _sortCol ? baseHeaders[c] + (_sortDesc ? " ▼" : " ▲") : baseHeaders[c];

            _procGrid.Rows.Clear();
            long totalMb = 0;
            int selectIdx = -1;
            foreach (var p in filtered)
            {
                int idx = _procGrid.Rows.Add(
                    p.Pid.ToString(),
                    p.IsAiTool ? ("★ " + p.Comm) : p.Comm,
                    WslService.FormatKb(p.RssKb),
                    string.Format("{0:F1}%", p.Cpu),
                    p.Args
                );
                _procGrid.Rows[idx].Tag = p;
                if (p.Pid == targetPid) selectIdx = idx;
                totalMb += (long)Math.Round(p.RssKb / 1024.0);
            }
            if (selectIdx >= 0)
            {
                _procGrid.ClearSelection();
                _procGrid.Rows[selectIdx].Selected = true;
                _procGrid.FirstDisplayedScrollingRowIndex = Math.Max(0, selectIdx - 2);
            }

            _procStatus.Text = string.Format("共 {0} 个进程（AI 工具 {1} 个）· RSS 合计约 {2} MB", filtered.Count, aiCount, totalMb);
            UpdateProcButtons();
        }

        private void OnProcHeaderClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex < 0 || e.ColumnIndex > 3) return;
            if (_sortCol == e.ColumnIndex) _sortDesc = !_sortDesc;
            else { _sortCol = e.ColumnIndex; _sortDesc = (e.ColumnIndex != 1); }
            RenderProcessRows();
        }

        private void OnProcCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 2) return;
            var p = _procGrid.Rows[e.RowIndex].Tag as WslProcessInfo;
            if (p == null) return;
            e.PaintBackground(e.CellBounds, true);
            double mb = p.RssKb / 1024.0;
            double ratio = _maxProcRssKb > 0 ? Math.Min(1.0, (double)p.RssKb / _maxProcRssKb) : 0;
            Color barColor = mb >= 1024 ? Theme.Red : (mb >= 200 ? Theme.Amber : Theme.Accent);
            DrawInlineBar(e.Graphics, e.CellBounds, ratio, barColor, Convert.ToString(e.FormattedValue),
                mb >= 1024 ? Theme.Red : (mb >= 200 ? Theme.Amber : e.CellStyle.ForeColor), e.CellStyle.Font);
            e.Handled = true;
        }

        private static void DrawInlineBar(Graphics g, Rectangle bounds, double ratio, Color barColor, string text, Color textColor, Font font)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int fullW = Math.Max(4, bounds.Width - 16);
            int barW = Math.Max(4, (int)Math.Round(fullW * Math.Max(0, Math.Min(1, ratio))));
            int barY = bounds.Bottom - 7;
            DrawUtil.FillRoundRect(g, new Rectangle(bounds.Left + 8, barY, fullW, 4), 2, Theme.GraySoft);
            DrawUtil.FillRoundRect(g, new Rectangle(bounds.Left + 8, barY, barW, 4), 2, barColor);
            TextRenderer.DrawText(g, text, font,
                new Rectangle(bounds.Left + 4, bounds.Top, bounds.Width - 12, bounds.Height - 6),
                textColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        private WslProcessInfo GetSelectedProcess()
        {
            return _procGrid.SelectedRows.Count == 0 ? null : _procGrid.SelectedRows[0].Tag as WslProcessInfo;
        }

        private void UpdateProcButtons()
        {
            var p = GetSelectedProcess();
            bool canKill = p != null && !p.IsProtected;
            _btnKill.Enabled = canKill;
            _btnKillForce.Enabled = canKill;
            _btnCopyCmd.Enabled = p != null;
        }

        private void KillSelected(bool force)
        {
            var p = GetSelectedProcess();
            if (p == null) return;
            if (p.IsProtected)
            {
                MessageBox.Show("系统核心进程已加保护，请勿单独结束。", "WSL2 控制中心", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string verb = force ? "强制结束 (-9)" : "结束";
            if (MessageBox.Show(string.Format("确定要{0}以下进程？\n\n{1} (PID {2})\n内存：{3}", verb, p.Comm, p.Pid, WslService.FormatKb(p.RssKb)),
                "确认结束进程", MessageBoxButtons.YesNo, force ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;

            RunBg(
                () => WslService.KillProcess(p, force),
                res =>
                {
                    if (!res.Ok) ShowBgError(new Exception("结束失败：" + res.SummaryError()));
                    RefreshProcessesAsync();
                    _onRefreshTray();
                },
                ex => { ShowBgError(new Exception("结束进程失败：" + ex.Message)); RefreshProcessesAsync(); });
        }

        private void RefreshCleanableAsync()
        {
            if (_loadingClean) return;
            double vhdx = WslService.ReadDiskSizeGb(true);
            _dfSub.Text = vhdx >= 0 ? string.Format("镜像实际占用: {0:F2} GB", vhdx) : "镜像实际占用: --";
            bool running = WslService.GetVmmemBytes() >= 0;
            _btnTrim.Enabled = running;
            if (!running)
            {
                _dfTitle.Text = "WSL 未运行（启动后可扫描可清理项）";
                _dfBar.Value = 0; _dfBar.Invalidate();
                _cleanGrid.Rows.Clear();
                UpdateCleanSelectionSummary();
                return;
            }

            _loadingClean = true;
            _refreshBtn.Enabled = false;
            _dfTitle.Text = "正在扫描可安全清理的缓存与临时垃圾...";
            RunBg(
                () => WslService.ScanCleanableItems(),
                res =>
                {
                    _loadingClean = false;
                    _refreshBtn.Enabled = true;
                    if (!string.IsNullOrEmpty(res.Error))
                    {
                        _dfTitle.Text = "扫描失败：" + res.Error;
                        _dfBar.Value = 0;
                        _dfBar.Invalidate();
                        _maxCleanKb = 1;
                        _cleanGrid.Rows.Clear();
                        UpdateCleanSelectionSummary();
                        return;
                    }
                    double usedGb = res.UsedBytes / (1024.0 * 1024.0 * 1024.0);
                    double totalGb = res.TotalBytes / (1024.0 * 1024.0 * 1024.0);
                    _dfTitle.Text = totalGb > 0
                        ? string.Format("WSL 内部已用: {0:F2} GB（虚拟上限 {1:F0} GB）", usedGb, totalGb)
                        : "WSL 内部空间读取失败";
                    _dfSub.Text = res.VhdxGb >= 0 ? string.Format("镜像实际占用: {0:F2} GB", res.VhdxGb) : "镜像实际占用: --";
                    _dfBar.Value = totalGb > 0 ? Math.Min(1.0, usedGb / Math.Max(totalGb, 1.0)) : 0;
                    _dfBar.FillColor = Theme.Accent;
                    _dfBar.Invalidate();

                    _maxCleanKb = 1;
                    foreach (var d in res.Items) if (d.SizeKb > _maxCleanKb) _maxCleanKb = d.SizeKb;
                    _cleanGrid.Rows.Clear();
                    foreach (var d in res.Items)
                    {
                        string desc = d.Path == WslService.TmpJunkPath
                            ? "仅匹配 /tmp 下编译缓存、临时包与日志（不动项目目录）"
                            : d.Path;
                        int idx = _cleanGrid.Rows.Add(true, d.Label, WslService.FormatKb(d.SizeKb), desc);
                        _cleanGrid.Rows[idx].Tag = d;
                    }
                    UpdateCleanSelectionSummary();
                },
                ex =>
                {
                    _loadingClean = false;
                    _refreshBtn.Enabled = true;
                    _dfTitle.Text = "扫描失败：" + ex.Message;
                    UpdateCleanSelectionSummary();
                });
        }

        private void RefreshLargeDirsAsync()
        {
            if (_loadingLarge) return;
            bool running = WslService.GetVmmemBytes() >= 0;
            _btnTrim.Enabled = running;
            if (!running)
            {
                _largeGrid.Rows.Clear();
                _btnOpenDir.Enabled = false;
                _dfTitle.Text = "WSL 未运行（启动后可排查大目录）";
                _dfBar.Value = 0;
                _dfBar.Invalidate();
                return;
            }

            _loadingLarge = true;
            _refreshBtn.Enabled = false;
            _dfTitle.Text = "正在排查占用最大的 Top 12 目录...";
            RunBg(
                () => WslService.ScanTopLargeItems(),
                res =>
                {
                    _loadingLarge = false;
                    _refreshBtn.Enabled = true;
                    var items = res.Items ?? new List<WslDiskItem>();
                    if (!string.IsNullOrEmpty(res.Error))
                    {
                        _dfTitle.Text = "排查失败：" + res.Error;
                        _largeGrid.Rows.Clear();
                        _btnOpenDir.Enabled = false;
                        return;
                    }
                    _dfTitle.Text = string.IsNullOrEmpty(res.Warning)
                        ? "大目录排查完成（双击可在资源管理器打开）"
                        : "排查完成（" + res.Warning + "）";
                    _maxLargeKb = 1;
                    foreach (var d in items) if (d.SizeKb > _maxLargeKb) _maxLargeKb = d.SizeKb;
                    _largeGrid.Rows.Clear();
                    foreach (var d in items)
                    {
                        int idx = _largeGrid.Rows.Add(d.Label, WslService.FormatKb(d.SizeKb), d.Path, d.CleanHint);
                        _largeGrid.Rows[idx].Tag = d;
                    }
                    _btnOpenDir.Enabled = GetSelectedLargeItem() != null;
                },
                ex =>
                {
                    _loadingLarge = false;
                    _refreshBtn.Enabled = true;
                    _dfTitle.Text = "排查失败：" + ex.Message;
                    _largeGrid.Rows.Clear();
                    _btnOpenDir.Enabled = false;
                });
        }

        private void UpdateCleanSelectionSummary()
        {
            int count = 0;
            long totalKb = 0;
            foreach (DataGridViewRow row in _cleanGrid.Rows)
            {
                bool checkedVal = row.Cells[0].Value is bool && (bool)row.Cells[0].Value;
                var d = row.Tag as WslDiskItem;
                if (checkedVal && d != null) { count++; totalKb += d.SizeKb; }
            }
            _cleanSummary.Text = string.Format("已选 {0} 项 · 预计释放 {1}", count, WslService.FormatKb(totalKb));
            _btnCleanSelected.Text = count > 0 ? string.Format("清理所选 ({0})", WslService.FormatKb(totalKb)) : "清理所选";
            _btnCleanSelected.Enabled = count > 0 && WslService.GetVmmemBytes() >= 0;
        }

        private void OnCleanCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 2) return;
            var d = _cleanGrid.Rows[e.RowIndex].Tag as WslDiskItem;
            if (d == null) return;
            e.PaintBackground(e.CellBounds, true);
            double ratio = _maxCleanKb > 0 ? Math.Min(1.0, (double)d.SizeKb / _maxCleanKb) : 0;
            Color barColor = d.SizeKb >= 1024 * 1024 ? Theme.Red : (d.SizeKb >= 300 * 1024 ? Theme.Amber : Theme.Green);
            DrawInlineBar(e.Graphics, e.CellBounds, ratio, barColor, Convert.ToString(e.FormattedValue),
                d.SizeKb >= 1024 * 1024 ? Theme.Red : (d.SizeKb >= 300 * 1024 ? Theme.Amber : e.CellStyle.ForeColor), e.CellStyle.Font);
            e.Handled = true;
        }

        private void OnLargeCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var d = _largeGrid.Rows[e.RowIndex].Tag as WslDiskItem;
            if (d == null) return;
            if (e.ColumnIndex == 1)
            {
                e.PaintBackground(e.CellBounds, true);
                double ratio = _maxLargeKb > 0 ? Math.Min(1.0, (double)d.SizeKb / _maxLargeKb) : 0;
                Color barColor = d.SizeKb >= 1024 * 1024 ? Theme.Red : (d.SizeKb >= 300 * 1024 ? Theme.Amber : Theme.Accent);
                DrawInlineBar(e.Graphics, e.CellBounds, ratio, barColor, Convert.ToString(e.FormattedValue),
                    d.SizeKb >= 1024 * 1024 ? Theme.Red : (d.SizeKb >= 300 * 1024 ? Theme.Amber : e.CellStyle.ForeColor), e.CellStyle.Font);
                e.Handled = true;
            }
            else if (e.ColumnIndex == 3)
            {
                e.PaintBackground(e.CellBounds, true);
                Color bg = d.Category == "safe" ? Theme.GreenSoft : (d.Category == "keep" ? Theme.AmberSoft : Theme.GraySoft);
                Color fg = d.Category == "safe" ? Theme.Green : (d.Category == "keep" ? Theme.Amber : Theme.TextMuted);
                var pill = new Rectangle(e.CellBounds.Left + 8, e.CellBounds.Top + (e.CellBounds.Height - 22) / 2,
                    Math.Min(110, e.CellBounds.Width - 16), 22);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                DrawUtil.FillRoundRect(e.Graphics, pill, 11, bg);
                TextRenderer.DrawText(e.Graphics, d.CleanHint, Theme.FontUi(7.8f, FontStyle.Bold), pill, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                e.Handled = true;
            }
        }

        private void CleanCheckedItems()
        {
            var chosen = new List<WslDiskItem>();
            long totalKb = 0;
            foreach (DataGridViewRow row in _cleanGrid.Rows)
            {
                bool isChk = row.Cells[0].Value is bool && (bool)row.Cells[0].Value;
                var d = row.Tag as WslDiskItem;
                if (isChk && d != null) { chosen.Add(d); totalKb += d.SizeKb; }
            }
            if (chosen.Count == 0) return;

            if (MessageBox.Show(string.Format("确定清理选中的 {0} 项（预计释放 {1}）？\n\n不会影响项目代码。", chosen.Count, WslService.FormatKb(totalKb)),
                "确认清理", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("set -e");
            foreach (var d in chosen)
            {
                string c = WslService.GetCleanCommand(d.Path);
                if (string.IsNullOrEmpty(c)) continue;
                if (d.Path.StartsWith("/var/")) sb.AppendLine("sudo -n " + c);
                else sb.AppendLine(c);
            }

            _btnCleanSelected.Enabled = false;
            _btnCleanSelected.Text = "清理中...";
            RunBg(
                () => WslService.RunScriptResult(sb.ToString(), false, 120000),
                res =>
                {
                    if (!res.Ok) ShowBgError(new Exception(res.SummaryError()));
                    RefreshCleanableAsync();
                },
                ex =>
                {
                    ShowBgError(ex);
                    UpdateCleanSelectionSummary();
                });
        }

        private WslDiskItem GetSelectedLargeItem()
        {
            return _largeGrid.SelectedRows.Count == 0 ? null : _largeGrid.SelectedRows[0].Tag as WslDiskItem;
        }

        private void OpenSelectedLargeDir()
        {
            var d = GetSelectedLargeItem();
            if (d == null) return;
            string unc = @"\\wsl.localhost\" + WslService.Distro + d.Path.Replace('/', '\\');
            try { Process.Start("explorer.exe", unc); } catch { }
        }

        private void BeginPowerAction(int action)
        {
            if (_powerBusy) return;
            bool started = action == 1 ? _onRestartWsl() : _onShutdownWsl();
            if (!started) return;
            _powerBusy = true;
            _powerAction = action;
            RefreshPowerButtons();
        }

        private void RefreshPowerButtons()
        {
            _envRestart.Enabled = !_powerBusy;
            _envRestart.Text = _powerBusy && _powerAction == 1 ? "重启中..." : "重启 WSL";
            _envStop.Enabled = !_powerBusy && _wslRunning;
            _envStop.Text = _powerBusy && _powerAction == 2 ? "关闭中..." : "关闭 WSL";
        }

        public void OnPowerActionFinished()
        {
            _powerBusy = false;
            _powerAction = 0;
            if (IsDisposed) return;
            if (Visible) RefreshActiveTab();
            else RefreshPowerButtons();
        }

        private void RefreshProjectsPage()
        {
            var snap = WslService.GetSnapshot(_getMemLimitGb(), true);
            _wslRunning = snap.Running;
            RefreshPowerButtons();
            _envInfo.Text = string.Format("{0} · {1}",
                string.IsNullOrEmpty(WslService.BaseDir) ? "自动探测" : WslService.BaseDir,
                snap.DiskGb >= 0 ? string.Format("{0:F2} GB", snap.DiskGb) : "--");
            _chkAutoStart.Checked = WslService.IsAutoStartEnabled();

            while (_recentList.Controls.Count > 0)
            {
                var old = _recentList.Controls[0];
                _recentList.Controls.RemoveAt(0);
                _tip.SetToolTip(old, null);
                old.Dispose();
            }

            var recents = WslService.LoadRecentPaths();
            int rowW = Math.Max(300, _recentList.ClientSize.Width - 22);
            if (recents.Count == 0)
            {
                _recentList.Controls.Add(new Label
                {
                    Text = "暂无最近打开的 WSL 目录",
                    ForeColor = Theme.TextMuted,
                    AutoSize = true,
                    Margin = new Padding(2, 8, 0, 0)
                });
                return;
            }
            foreach (var path in recents)
            {
                string captured = path;
                var btn = new FluentButton
                {
                    Text = "  " + WslService.FormatShortName(captured) + "    —    " + captured,
                    Size = new Size(rowW, 34),
                    Margin = new Padding(0, 0, 0, 6),
                    NormalColor = Theme.SurfaceAlt,
                    HoverColor = Theme.SurfaceHover,
                    TextColor = Theme.TextPrimary,
                    CornerRadius = 7,
                    TextAlignFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                };
                _tip.SetToolTip(btn, "点击用 VS Code 打开：" + captured);
                btn.Click += (s, e) => _onOpenVsCode(captured);
                _recentList.Controls.Add(btn);
            }
        }

        private void RunDropCache()
        {
            _btnDropCache.Enabled = false;
            _btnDropCache.Text = "释放中...";
            RunBg(
                () => { double freed; var res = WslService.DropCaches(out freed); return new Tuple<ScriptResult, double>(res, freed); },
                r =>
                {
                    _btnDropCache.Text = "释放系统缓存";
                    if (!r.Item1.Ok)
                    {
                        ShowBgError(new Exception("释放缓存失败：" + r.Item1.SummaryError()));
                    }
                    else
                    {
                        _memMetaFeedback = r.Item2 > 0
                            ? string.Format("操作后工作集约减少 {0:F0} MB（短时观测值）", r.Item2)
                            : "操作已完成；暂未观察到明显工作集变化（数值会波动）";
                        _memMetaFeedbackUntilUtc = DateTime.UtcNow.AddSeconds(12);
                    }
                    UpdateHeaderBadge();
                    _onRefreshTray();
                },
                ex => { _btnDropCache.Text = "释放系统缓存"; UpdateHeaderBadge(); ShowBgError(ex); });
        }

        private void RunFstrim()
        {
            _btnTrim.Enabled = false;
            _btnTrim.Text = "回收中...";
            RunBg(
                () => WslService.RunScriptResult("fstrim -v /", true, 30000),
                res =>
                {
                    _btnTrim.Text = "回收镜像 (fstrim)";
                    RefreshCleanableAsync();
                    if (!res.Ok) { ShowBgError(new Exception("fstrim 失败：" + res.SummaryError())); return; }
                    string output = (res.StdOut ?? "").Trim();
                    MessageBox.Show(string.IsNullOrEmpty(output) ? "已完成 fstrim。" : output,
                        "镜像回收", MessageBoxButtons.OK, MessageBoxIcon.Information);
                },
                ex => { _btnTrim.Text = "回收镜像 (fstrim)"; _btnTrim.Enabled = true; ShowBgError(ex); });
        }

    }
}

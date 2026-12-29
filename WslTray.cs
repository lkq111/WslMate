using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WslTray
{
    internal class QuickPopupForm : Form
    {
        private readonly Action<int, int> _openCenter; // (tabIndex, focusPid)
        private readonly Action<string> _openVsCode;
        private readonly Action _shutdown;
        private readonly Func<WslSnapshot> _getSnapshot;

        private Label _title;
        private PillBadge _statusBadge;
        private Label _memText;
        private ProgressBarEx _memBar;
        private FluentButton _topProcBtn;
        private Label _diskText;
        private Label _toolsText;
        private FlowLayoutPanel _recentPanel;
        private FluentButton _btnCenter;
        private FluentButton _btnStop;
        private int _topProcPid = -1;
        private int _probeSeq;
        private bool _closing;
        private bool _lastRunning;
        private string _recentSignature;
        private readonly ToolTip _tip = new ToolTip();

        public QuickPopupForm(
            Func<WslSnapshot> getSnapshot,
            Action<int, int> openCenter,
            Action<string> openVsCode,
            Action shutdown)
        {
            _getSnapshot = getSnapshot;
            _openCenter = openCenter;
            _openVsCode = openVsCode;
            _shutdown = shutdown;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(324, 344);
            DoubleBuffered = true;
            Font = Theme.FontUi(9f);

            BuildUi();
            ApplyTheme();

            Deactivate += (s, e) => { if (!_closing && Visible) Hide(); };
            Paint += (s, e) =>
            {
                using (var p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyWin11Chrome(Handle, Theme.IsDark);
        }

        private void BuildUi()
        {
            _title = new Label
            {
                Text = "WSL2 · " + WslService.Distro,
                Font = Theme.FontUi(10.2f, FontStyle.Bold),
                Location = new Point(16, 15),
                AutoSize = true
            };

            _statusBadge = new PillBadge
            {
                Text = "● 已关闭",
                Size = new Size(76, 22),
                Location = new Point(232, 14)
            };

            _memText = new Label
            {
                Text = "内存: 0.00 / 8 GB",
                Font = Theme.FontUi(8.6f),
                Location = new Point(16, 48),
                Size = new Size(292, 18)
            };

            _memBar = new ProgressBarEx { Location = new Point(16, 70), Size = new Size(292, 8) };

            // One-line diagnosis: click jumps straight to Tab 0 and highlights the top process
            _topProcBtn = new FluentButton
            {
                Text = "正在检测占用最高的进程...",
                Location = new Point(16, 86),
                Size = new Size(292, 28),
                ShowBorder = true,
                CornerRadius = 6,
                Font = Theme.FontUi(8.1f),
                TextAlignFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
            };
            _topProcBtn.Click += (s, e) => { Hide(); _openCenter(0, _topProcPid); };

            _diskText = new Label
            {
                Text = "镜像: -- GB",
                Font = Theme.FontUi(8.1f),
                Location = new Point(16, 122),
                Size = new Size(128, 18)
            };

            _toolsText = new Label
            {
                Text = "",
                Font = Theme.FontUi(8.1f),
                Location = new Point(146, 122),
                Size = new Size(162, 18),
                TextAlign = ContentAlignment.MiddleRight
            };

            var recentCap = new Label
            {
                Text = "最近项目",
                Font = Theme.FontUi(8f),
                Location = new Point(16, 150),
                Size = new Size(100, 16),
                Name = "cap"
            };

            _recentPanel = new FlowLayoutPanel
            {
                Location = new Point(16, 170),
                Size = new Size(292, 110),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _btnCenter = new FluentButton
            {
                Text = "控制中心",
                Location = new Point(16, 292),
                Size = new Size(142, 36),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                TextColor = Color.White,
                Font = Theme.FontUi(8.8f, FontStyle.Bold),
                CornerRadius = 7
            };
            _btnCenter.Click += (s, e) => { Hide(); _openCenter(0, -1); };

            _btnStop = new FluentButton
            {
                Text = "关闭 WSL",
                Location = new Point(166, 292),
                Size = new Size(142, 36),
                NormalColor = Theme.Red,
                HoverColor = Theme.RedHover,
                TextColor = Color.White,
                Font = Theme.FontUi(8.8f, FontStyle.Bold),
                CornerRadius = 7
            };
            _btnStop.Click += (s, e) => { Hide(); _shutdown(); };

            Controls.AddRange(new Control[]
            {
                _title, _statusBadge, _memText, _memBar, _topProcBtn,
                _diskText, _toolsText, recentCap, _recentPanel,
                _btnCenter, _btnStop
            });
        }

        private void ApplyTheme()
        {
            BackColor = Theme.WindowBg;
            _title.ForeColor = Theme.TextPrimary;
            _memText.ForeColor = Theme.TextPrimary;
            _diskText.ForeColor = Theme.TextMuted;
            _toolsText.ForeColor = Theme.TextMuted;
            _recentPanel.BackColor = Theme.WindowBg;
            _topProcBtn.NormalColor = Theme.Surface;
            _topProcBtn.HoverColor = Theme.SurfaceHover;
            _topProcBtn.TextColor = Theme.TextSecondary;
            _recentSignature = null;
            foreach (Control c in Controls)
                if (c.Name == "cap") c.ForeColor = Theme.TextMuted;
            Native.ApplyWin11Chrome(Handle, Theme.IsDark);
        }

        public void ShowNearTray()
        {
            ApplyTheme();
            var snap = _getSnapshot();
            UpdateContent(snap);

            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
            if (!Visible) Show();
            Activate();

            if (snap.Running) StartProbe();
        }

        private void StartProbe()
        {
            _topProcPid = -1;
            _toolsText.Text = "检测工具...";
            _toolsText.ForeColor = Theme.TextMuted;
            _topProcBtn.Text = "正在检测占用最高的进程...";
            _topProcBtn.TextColor = Theme.TextSecondary;
            _topProcBtn.Enabled = true;
            _topProcBtn.Invalidate();
            int seq = ++_probeSeq;

            Task.Run(() => WslService.ProbePopupSummary()).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated || !Visible) return;
                Action ui = () =>
                {
                    if (IsDisposed || !Visible || seq != _probeSeq) return;
                    if (t.IsFaulted || t.IsCanceled)
                    {
                        _topProcPid = -1;
                        _toolsText.Text = "检测失败";
                        _topProcBtn.Text = "点击进入「内存与进程」查看详情 →";
                        _topProcBtn.TextColor = Theme.TextSecondary;
                        _topProcBtn.Invalidate();
                        return;
                    }
                    var tags = new List<string>();
                    if (t.Result.Item1) tags.Add("OpenCode");
                    if (t.Result.Item2) tags.Add("Codex");
                    if (t.Result.Item3) tags.Add("tmux");
                    _toolsText.Text = tags.Count > 0 ? string.Join(" · ", tags.ToArray()) : "后台空闲";
                    _toolsText.ForeColor = tags.Count > 0 ? Theme.Amber : Theme.TextMuted;

                    var top = t.Result.Item4;
                    if (top != null)
                    {
                        _topProcPid = top.Pid;
                        _topProcBtn.Text = string.Format("  最高：{0} ({1})   查看 →", top.Comm, WslService.FormatKb(top.RssKb));
                        _topProcBtn.TextColor = top.RssKb >= 500 * 1024 ? Theme.Amber : Theme.TextPrimary;
                    }
                    else
                    {
                        _topProcPid = -1;
                        _topProcBtn.Text = "  点击查看 WSL 进程明细 →";
                        _topProcBtn.TextColor = Theme.TextSecondary;
                    }
                    _topProcBtn.Invalidate();
                };
                try { BeginInvoke(ui); } catch (InvalidOperationException) { }
            });
        }

        public void UpdateContent(WslSnapshot snap)
        {
            bool wasRunning = _lastRunning;
            _lastRunning = snap.Running;
            double memGb = snap.Running ? snap.MemBytes / (1024.0 * 1024.0 * 1024.0) : 0;
            double ratio = snap.Running && snap.LimitGb > 0 ? memGb / snap.LimitGb : 0;
            Color accent = !snap.Running ? Theme.Gray : (ratio >= 0.8 ? Theme.Red : (ratio >= 0.5 ? Theme.Amber : Theme.Green));

            _statusBadge.Text = snap.Running ? "● 运行中" : "● 已关闭";
            _statusBadge.PillBackColor = !snap.Running ? Theme.GraySoft : (ratio >= 0.8 ? Theme.RedSoft : (ratio >= 0.5 ? Theme.AmberSoft : Theme.GreenSoft));
            _statusBadge.PillTextColor = accent;
            _statusBadge.Invalidate();

            _memText.Text = snap.Running
                ? string.Format("内存: {0:F2} / {1:F0} GB ({2:F0}%)", memGb, snap.LimitGb, ratio * 100)
                : string.Format("内存: 已释放 (上限 {0:F0} GB)", snap.LimitGb);
            _memBar.Value = ratio;
            _memBar.FillColor = accent;
            _memBar.Invalidate();

            _diskText.Text = snap.DiskGb > 0 ? string.Format("镜像: {0:F2} GB", snap.DiskGb) : "镜像: --";
            _btnStop.Enabled = snap.Running;

            if (!snap.Running)
            {
                ++_probeSeq;
                _topProcPid = -1;
                _toolsText.Text = "内存已释放";
                _toolsText.ForeColor = Theme.Green;
                _topProcBtn.Text = "  WSL 当前已停止，点击打开控制中心";
                _topProcBtn.TextColor = Theme.TextMuted;
                _topProcBtn.Enabled = true;
                _topProcBtn.Invalidate();
            }
            else if (!wasRunning && Visible)
            {
                StartProbe();
            }

            var recents = WslService.LoadRecentPaths();
            int count = Math.Min(3, recents.Count);
            string signature = count == 0 ? "<empty>" : string.Join("\n", recents.GetRange(0, count).ToArray());
            if (signature == _recentSignature) return;
            _recentSignature = signature;

            while (_recentPanel.Controls.Count > 0)
            {
                var old = _recentPanel.Controls[0];
                _recentPanel.Controls.RemoveAt(0);
                _tip.SetToolTip(old, null);
                old.Dispose();
            }

            if (count == 0)
            {
                _recentPanel.Controls.Add(new Label
                {
                    Text = "暂无最近打开的 WSL 项目",
                    ForeColor = Theme.TextMuted,
                    Size = new Size(292, 28),
                    TextAlign = ContentAlignment.MiddleLeft
                });
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    string path = recents[i];
                    var btn = new FluentButton
                    {
                        Text = "  " + WslService.FormatShortName(path),
                        Size = new Size(292, 31),
                        Margin = new Padding(0, 0, 0, 5),
                        NormalColor = Theme.Surface,
                        HoverColor = Theme.SurfaceHover,
                        TextColor = Theme.TextPrimary,
                        ShowBorder = true,
                        CornerRadius = 7,
                        Font = Theme.FontUi(8.5f),
                        TextAlignFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                    };
                    _tip.SetToolTip(btn, "用 VS Code 打开：" + path);
                    btn.Click += (s, e) => { Hide(); _openVsCode(path); };
                    _recentPanel.Controls.Add(btn);
                }
            }
        }

        public void ForceClose() { _closing = true; _tip.Dispose(); Close(); }
    }

    internal class TrayMenuForm : Form
    {
        private readonly Func<WslSnapshot> _getSnapshot;
        private readonly Action _openCenter;
        private readonly Action _restart;
        private readonly Action _toggleAutoStart;
        private readonly Action _exit;

        private Label _statusLabel;
        private Panel _sep1;
        private Panel _sep2;
        private FluentButton _btnCenter;
        private FluentButton _btnRestart;
        private FluentButton _btnAutoStart;
        private FluentButton _btnExit;
        private bool _closing;

        public TrayMenuForm(
            Func<WslSnapshot> getSnapshot,
            Action openCenter,
            Action restart,
            Action toggleAutoStart,
            Action exit)
        {
            _getSnapshot = getSnapshot;
            _openCenter = openCenter;
            _restart = restart;
            _toggleAutoStart = toggleAutoStart;
            _exit = exit;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(206, 190);
            DoubleBuffered = true;
            Font = Theme.FontUi(8.8f);

            BuildUi();
            ApplyTheme();

            Deactivate += (s, e) => { if (!_closing && Visible) Hide(); };
            Paint += (s, e) =>
            {
                using (var p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyWin11Chrome(Handle, Theme.IsDark);
        }

        private void BuildUi()
        {
            _statusLabel = new Label
            {
                Text = "● 检测中...",
                Location = new Point(12, 10),
                Size = new Size(182, 22),
                Font = Theme.FontUi(8.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _sep1 = new Panel { Location = new Point(12, 36), Size = new Size(182, 1) };
            _btnCenter = MakeItem("打开控制中心", 42, (s, e) => { Hide(); _openCenter(); });
            _btnRestart = MakeItem("重启 WSL", 76, (s, e) => { Hide(); _restart(); });
            _sep2 = new Panel { Location = new Point(12, 112), Size = new Size(182, 1) };
            _btnAutoStart = MakeItem("开机自动启动", 118, (s, e) => { _toggleAutoStart(); RefreshState(); });
            _btnExit = MakeItem("退出托盘", 152, (s, e) => { Hide(); _exit(); });

            Controls.AddRange(new Control[] { _statusLabel, _sep1, _btnCenter, _btnRestart, _sep2, _btnAutoStart, _btnExit });
        }

        private FluentButton MakeItem(string text, int y, EventHandler onClick)
        {
            var b = new FluentButton
            {
                Text = text,
                Location = new Point(8, y),
                Size = new Size(190, 32),
                CornerRadius = 6,
                Font = Theme.FontUi(8.8f),
                TextAlignFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
            };
            b.Click += onClick;
            return b;
        }

        private void ApplyTheme()
        {
            BackColor = Theme.Surface;
            _sep1.BackColor = Theme.Hairline;
            _sep2.BackColor = Theme.Hairline;
            foreach (var b in new[] { _btnCenter, _btnRestart, _btnAutoStart, _btnExit })
            {
                b.NormalColor = Theme.Surface;
                b.HoverColor = Theme.SurfaceHover;
                b.PressColor = Theme.Border;
                b.TextColor = Theme.TextPrimary;
            }
            Native.ApplyWin11Chrome(Handle, Theme.IsDark);
        }

        public void ShowAtCursor()
        {
            ApplyTheme();
            RefreshState();
            var pt = Cursor.Position;
            var wa = Screen.FromPoint(pt).WorkingArea;
            Location = new Point(Math.Min(pt.X, wa.Right - Width - 8), Math.Max(wa.Top + 8, Math.Min(pt.Y - Height, wa.Bottom - Height - 8)));
            if (!Visible) Show();
            Activate();
        }

        private void RefreshState()
        {
            var snap = _getSnapshot();
            if (snap.Running)
            {
                double memGb = snap.MemBytes / (1024.0 * 1024.0 * 1024.0);
                double ratio = snap.LimitGb > 0 ? memGb / snap.LimitGb : 0;
                _statusLabel.Text = string.Format("● 运行中 · {0:F2} / {1:F0} GB", memGb, snap.LimitGb);
                _statusLabel.ForeColor = ratio >= 0.8 ? Theme.Red : (ratio >= 0.5 ? Theme.Amber : Theme.Green);
            }
            else
            {
                _statusLabel.Text = "● 已关闭";
                _statusLabel.ForeColor = Theme.TextMuted;
            }
            bool auto = WslService.IsAutoStartEnabled();
            _btnAutoStart.Text = auto ? "✓  开机自动启动" : "     开机自动启动";
            _btnAutoStart.TextColor = auto ? Theme.Accent : Theme.TextPrimary;
            _btnAutoStart.Invalidate();
        }

        public void ForceClose() { _closing = true; Close(); }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            try { Native.SetProcessDPIAware(); } catch { }
            bool createdNew;
            using (var mutex = new Mutex(true, "Global\\WslMateTraySingleton", out createdNew))
            {
                if (!createdNew) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayContext());
            }
        }

        private class TrayContext : ApplicationContext
        {
            private readonly NotifyIcon _trayIcon;
            private readonly QuickPopupForm _popup;
            private readonly TrayMenuForm _rightMenu;
            private MonitorForm _monitorForm;
            private readonly Icon _grayIcon;
            private Icon _dynamicIcon;
            private int _lastIconKey = -999;

            private readonly System.Windows.Forms.Timer _timer;
            private readonly double _memLimitGb;
            private bool _isBusy;

            public TrayContext()
            {
                _memLimitGb = WslService.ReadMemoryLimitGb();
                _grayIcon = CreateStatusIcon(Theme.Gray, 0);

                _popup = new QuickPopupForm(
                    () => WslService.GetSnapshot(_memLimitGb, true),
                    OpenMonitor,
                    OpenVsCode,
                    () => { RequestShutdownWsl(); }
                );

                _rightMenu = new TrayMenuForm(
                    () => WslService.GetSnapshot(_memLimitGb, true),
                    () => OpenMonitor(0, -1),
                    () => { RequestRestartWsl(); },
                    OnToggleAutoStart,
                    OnExit
                );

                _trayIcon = new NotifyIcon { Icon = _grayIcon, Text = "WSL 状态检测中...", Visible = true };
                _trayIcon.MouseUp += (s, e) =>
                {
                    if (e.Button == MouseButtons.Left)
                    {
                        if (_rightMenu.Visible) _rightMenu.Hide();
                        if (_popup.Visible) _popup.Hide();
                        else _popup.ShowNearTray();
                    }
                    else if (e.Button == MouseButtons.Right)
                    {
                        if (_popup.Visible) _popup.Hide();
                        if (_rightMenu.Visible) _rightMenu.Hide();
                        else _rightMenu.ShowAtCursor();
                    }
                };

                _timer = new System.Windows.Forms.Timer { Interval = 3000 };
                _timer.Tick += (s, e) => RefreshStatus();
                _timer.Start();

                RefreshStatus();
                Native.TrimWorkingSet();
            }

            private static Icon CreateStatusIcon(Color bg, double memRatio)
            {
                using (var bmp = new Bitmap(32, 32))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var brush = new SolidBrush(bg)) g.FillEllipse(brush, 2, 1, 28, 25);
                    using (var font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var textBrush = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("W", font, textBrush, new RectangleF(2, 1, 28, 25), sf);

                    if (memRatio > 0)
                    {
                        using (var track = new SolidBrush(Color.FromArgb(145, 24, 24, 27))) g.FillRectangle(track, 3, 27, 26, 4);
                        int barW = Math.Max(3, (int)Math.Round(26 * Math.Min(1.0, memRatio)));
                        using (var fill = new SolidBrush(bg)) g.FillRectangle(fill, 3, 27, barW, 4);
                    }

                    IntPtr hIcon = bmp.GetHicon();
                    try { using (var temp = Icon.FromHandle(hIcon)) return (Icon)temp.Clone(); }
                    finally { Native.DestroyIcon(hIcon); }
                }
            }

            private void RefreshStatus()
            {
                var snap = WslService.GetSnapshot(_memLimitGb, false);
                if (snap.Running)
                {
                    double memGb = snap.MemBytes / (1024.0 * 1024.0 * 1024.0);
                    double ratio = _memLimitGb > 0 ? memGb / _memLimitGb : 0;
                    int bucket = Math.Min(20, Math.Max(1, (int)Math.Round(ratio * 20)));
                    Color c = ratio >= 0.8 ? Theme.Red : (ratio >= 0.5 ? Theme.Amber : Theme.Green);
                    int key = bucket * 10 + (ratio >= 0.8 ? 3 : (ratio >= 0.5 ? 2 : 1));
                    if (_lastIconKey != key)
                    {
                        var old = _dynamicIcon;
                        _dynamicIcon = CreateStatusIcon(c, ratio);
                        _trayIcon.Icon = _dynamicIcon;
                        if (old != null) old.Dispose();
                        _lastIconKey = key;
                    }
                    string tip = string.Format("WSL 运行中 {0:F2}/{1:F0}GB", memGb, _memLimitGb);
                    _trayIcon.Text = tip.Length > 60 ? tip.Substring(0, 60) : tip;
                }
                else
                {
                    if (_lastIconKey != 0) { _trayIcon.Icon = _grayIcon; _lastIconKey = 0; }
                    _trayIcon.Text = "WSL 已关闭";
                }
                if (_popup.Visible) _popup.UpdateContent(snap);
            }

            private void OpenVsCode(string linuxPath)
            {
                try { WslService.OpenInVsCode(linuxPath); }
                catch (Exception ex) { MessageBox.Show("启动 VS Code 失败: " + ex.Message, "WSL 托盘", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }

            private void OnPickFolder()
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择要在 VS Code 中打开的 WSL 目录（也支持 Windows 盘目录）";
                    dlg.ShowNewFolderButton = false;
                    if (Directory.Exists(WslService.HomeUnc)) dlg.SelectedPath = WslService.HomeUnc;
                    if (dlg.ShowDialog() != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
                    string linuxPath = WslService.ConvertWindowsPathToWsl(dlg.SelectedPath);
                    if (linuxPath == null)
                    {
                        MessageBox.Show("无法识别该路径对应的 WSL 目录: " + dlg.SelectedPath, "WSL 托盘", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    OpenVsCode(linuxPath);
                }
            }

            private void OpenMonitor(int tabIndex, int focusPid)
            {
                if (_monitorForm == null || _monitorForm.IsDisposed)
                {
                    _monitorForm = new MonitorForm(
                        () => _memLimitGb,
                        RefreshStatus,
                        RequestShutdownWsl,
                        RequestRestartWsl,
                        OpenVsCode,
                        OnPickFolder);
                    _monitorForm.FormClosed += (s, e) => { _monitorForm = null; };
                }
                _monitorForm.ShowTab(tabIndex, focusPid);
            }

            private bool RequestShutdownWsl()
            {
                if (_isBusy) return false;
                _isBusy = true;
                RunWslPowerAction(false);
                return true;
            }

            private bool RequestRestartWsl()
            {
                if (_isBusy) return false;
                _isBusy = true;
                RunWslPowerAction(true);
                return true;
            }

            private async void RunWslPowerAction(bool restart)
            {
                try
                {
                    ScriptResult workCheck = await Task.Run(() => WslService.CheckActiveWorkProcesses());
                    if (!workCheck.Ok)
                    {
                        string prompt = "无法确认 WSL 中是否仍有 AI 工具或 tmux 会话正在运行。\n\n检测错误：" +
                            workCheck.SummaryError() + "\n\n仍要继续" + (restart ? "重启" : "关闭") + " WSL 吗？";
                        var answer = MessageBox.Show(prompt,
                            restart ? "重启前无法完成安全检查" : "关闭前无法完成安全检查",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                        if (answer != DialogResult.Yes) return;
                    }
                    else
                    {
                        var active = new List<string>();
                        foreach (var line in (workCheck.StdOut ?? "").Split('\n'))
                        {
                            string name = line.Trim();
                            if (!string.IsNullOrEmpty(name) && !active.Contains(name)) active.Add(name);
                        }
                        if (active.Count > 0)
                        {
                            string prompt = "检测到以下程序或会话仍在 WSL 中运行：\n\n• " +
                                string.Join("\n• ", active.ToArray()) + "\n\n继续后它们都会被终止。确定要" +
                                (restart ? "重启" : "关闭") + " WSL 吗？";
                            var answer = MessageBox.Show(prompt,
                                restart ? "安全重启确认" : "安全关闭确认",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                            if (answer != DialogResult.Yes) return;
                        }
                    }
                    ScriptResult result = await Task.Run(() => restart ? WslService.RestartWsl() : WslService.ShutdownWsl());
                    RefreshStatus();
                    if (!result.Ok)
                    {
                        MessageBox.Show((restart ? "重启 WSL 失败：" : "关闭 WSL 失败：") + result.SummaryError(),
                            "WSL 托盘", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (restart) _trayIcon.ShowBalloonTip(2500, "WSL 已重启", "WSL 已重新启动就绪。", ToolTipIcon.Info);
                    else _trayIcon.ShowBalloonTip(3000, "WSL 已安全关闭", "WSL 虚拟机已停止，内存已完全释放。", ToolTipIcon.Info);
                }
                catch (Exception ex)
                {
                    MessageBox.Show((restart ? "重启 WSL 失败：" : "关闭 WSL 失败：") + ex.Message,
                        "WSL 托盘", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    _isBusy = false;
                    RefreshStatus();
                    if (_monitorForm != null && !_monitorForm.IsDisposed) _monitorForm.OnPowerActionFinished();
                }
            }

            private void OnToggleAutoStart()
            {
                try { WslService.SetAutoStart(!WslService.IsAutoStartEnabled(), Application.ExecutablePath); }
                catch (Exception ex) { MessageBox.Show("设置开机自启失败: " + ex.Message, "WSL 托盘", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }

            private void OnExit()
            {
                _timer.Stop();
                if (_monitorForm != null && !_monitorForm.IsDisposed) _monitorForm.ForceClose();
                _rightMenu.ForceClose();
                _popup.ForceClose();
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                if (_dynamicIcon != null) _dynamicIcon.Dispose();
                _grayIcon.Dispose();
                Application.Exit();
            }
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WslTray
{
    internal static class DrawUtil
    {
        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRoundRect(Graphics g, Rectangle r, int radius, Color color)
        {
            using (var path = RoundRect(r, radius))
            using (var b = new SolidBrush(color))
            {
                g.FillPath(b, path);
            }
        }

        public static void DrawRoundRect(Graphics g, Rectangle r, int radius, Color color, float width = 1f)
        {
            using (var path = RoundRect(r, radius))
            using (var p = new Pen(color, width))
            {
                g.DrawPath(p, path);
            }
        }
    }

    internal class FluentButton : Control
    {
        private Color _normalColor;
        private Color _hoverColor;
        private Color _pressColor;
        private Color _borderColor;
        private Color _textColor;
        private int _cornerRadius;
        private bool _showBorder;
        private TextFormatFlags _textAlignFlags;

        public Color NormalColor { get { return _normalColor; } set { if (_normalColor != value) { _normalColor = value; Redraw(); } } }
        public Color HoverColor { get { return _hoverColor; } set { if (_hoverColor != value) { _hoverColor = value; Redraw(); } } }
        public Color PressColor { get { return _pressColor; } set { if (_pressColor != value) { _pressColor = value; Redraw(); } } }
        public Color BorderColor { get { return _borderColor; } set { if (_borderColor != value) { _borderColor = value; Redraw(); } } }
        public Color TextColor { get { return _textColor; } set { if (_textColor != value) { _textColor = value; Redraw(); } } }
        public int CornerRadius { get { return _cornerRadius; } set { if (_cornerRadius != value) { _cornerRadius = value; Redraw(); } } }
        public bool ShowBorder { get { return _showBorder; } set { if (_showBorder != value) { _showBorder = value; Redraw(); } } }
        public TextFormatFlags TextAlignFlags { get { return _textAlignFlags; } set { if (_textAlignFlags != value) { _textAlignFlags = value; Redraw(); } } }

        private bool _hover;
        private bool _press;

        private void Redraw()
        {
            if (IsHandleCreated) Invalidate();
        }

        public FluentButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            CornerRadius = 6;
            ShowBorder = false;
            BorderColor = Color.Transparent;
            Font = Theme.FontUi(8.8f);
            NormalColor = Theme.SurfaceAlt;
            HoverColor = Theme.SurfaceHover;
            PressColor = Theme.Border;
            TextColor = Theme.TextPrimary;
            TextAlignFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Redraw(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Redraw(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _press = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _press = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _press = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent is CardPanel ? ((CardPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.WindowBg));

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = !Enabled ? Theme.GraySoft : (_press ? PressColor : (_hover ? HoverColor : NormalColor));
            DrawUtil.FillRoundRect(g, rect, CornerRadius, fill);
            if (ShowBorder && Enabled)
            {
                DrawUtil.DrawRoundRect(g, rect, CornerRadius, BorderColor == Color.Transparent ? Theme.Border : BorderColor, 1f);
            }

            Color fg = !Enabled ? Theme.TextMuted : TextColor;
            var textRect = new Rectangle(6, 0, Math.Max(1, Width - 12), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, fg, TextAlignFlags);
        }
    }

    internal class CardPanel : Panel
    {
        public int CornerRadius { get; set; }
        private Color _fillColor = Theme.Surface;
        public Color FillColor
        {
            get { return _fillColor; }
            set { _fillColor = value; Invalidate(); }
        }
        public Color StrokeColor { get; set; }

        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            CornerRadius = 10;
            _fillColor = Theme.Surface;
            StrokeColor = Theme.Border;
            BackColor = Theme.WindowBg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent is CardPanel ? ((CardPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.WindowBg));
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            DrawUtil.FillRoundRect(g, rect, CornerRadius, FillColor);
            DrawUtil.DrawRoundRect(g, rect, CornerRadius, StrokeColor, 1f);
        }
    }

    internal class ProgressBarEx : Control
    {
        private double _value;
        private Color _fillColor;
        private Color _trackColor;

        public double Value { get { return _value; } set { if (_value != value) { _value = value; Redraw(); } } } // 0..1
        public Color FillColor { get { return _fillColor; } set { if (_fillColor != value) { _fillColor = value; Redraw(); } } }
        public Color TrackColor { get { return _trackColor; } set { if (_trackColor != value) { _trackColor = value; Redraw(); } } }

        private void Redraw()
        {
            if (IsHandleCreated) Invalidate();
        }

        public ProgressBarEx()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FillColor = Theme.Accent;
            TrackColor = Theme.GraySoft;
            Height = 8;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent is CardPanel ? ((CardPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.Surface));

            int r = Height / 2;
            var full = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            DrawUtil.FillRoundRect(g, full, r, TrackColor);

            double clamped = Math.Max(0.0, Math.Min(1.0, Value));
            int w = (int)Math.Round(Width * clamped);
            if (w >= Height / 2 && w > 2)
            {
                DrawUtil.FillRoundRect(g, new Rectangle(0, 0, w - 1, Math.Max(1, Height - 1)), r, FillColor);
            }
        }
    }

    internal class PillBadge : Control
    {
        private Color _pillBackColor;
        private Color _pillTextColor;

        public Color PillBackColor { get { return _pillBackColor; } set { if (_pillBackColor != value) { _pillBackColor = value; Redraw(); } } }
        public Color PillTextColor { get { return _pillTextColor; } set { if (_pillTextColor != value) { _pillTextColor = value; Redraw(); } } }

        private void Redraw()
        {
            if (IsHandleCreated) Invalidate();
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Redraw(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Redraw(); }

        public PillBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Font = Theme.FontUi(8f, FontStyle.Bold);
            PillBackColor = Theme.GraySoft;
            PillTextColor = Theme.TextMuted;
            Size = new Size(72, 22);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent is CardPanel ? ((CardPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.Surface));
            DrawUtil.FillRoundRect(g, new Rectangle(0, 0, Width - 1, Height - 1), Height / 2, PillBackColor);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, PillTextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal class SegmentedTabs : Control
    {
        private string[] _items;
        private int _selectedIndex;

        public string[] Items { get { return _items; } set { _items = value; Redraw(); } }
        public int SelectedIndex { get { return _selectedIndex; } set { if (_selectedIndex != value) { _selectedIndex = value; Redraw(); } } }
        public event EventHandler SelectedIndexChanged;

        private int _hoverIndex = -1;

        private void Redraw()
        {
            if (IsHandleCreated) Invalidate();
        }

        public SegmentedTabs()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Items = new[] { "概览", "进程", "磁盘" };
            SelectedIndex = 0;
            Font = Theme.FontUi(9f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            Size = new Size(240, 34);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTest(e.X);
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverIndex = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int idx = HitTest(e.X);
            if (idx >= 0 && idx != SelectedIndex)
            {
                SelectedIndex = idx;
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
            base.OnMouseDown(e);
        }

        private int HitTest(int x)
        {
            if (Items == null || Items.Length == 0) return -1;
            int innerW = Width - 6;
            int segW = innerW / Items.Length;
            int idx = (x - 3) / Math.Max(1, segW);
            return Math.Max(0, Math.Min(Items.Length - 1, idx));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent is CardPanel ? ((CardPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : Theme.WindowBg));

            DrawUtil.FillRoundRect(g, new Rectangle(0, 0, Width - 1, Height - 1), 8, Theme.SurfaceAlt);
            DrawUtil.DrawRoundRect(g, new Rectangle(0, 0, Width - 1, Height - 1), 8, Theme.Border, 1f);

            if (Items == null || Items.Length == 0) return;
            float segW = (Width - 6f) / Items.Length;

            for (int i = 0; i < Items.Length; i++)
            {
                var r = new Rectangle((int)Math.Round(3 + i * segW), 3, (int)Math.Round(segW), Height - 6);
                if (i == SelectedIndex)
                {
                    DrawUtil.FillRoundRect(g, r, 6, Theme.Accent);
                }
                else if (i == _hoverIndex)
                {
                    DrawUtil.FillRoundRect(g, r, 6, Theme.SurfaceHover);
                }

                Color fg = i == SelectedIndex ? Color.White : Theme.TextSecondary;
                TextRenderer.DrawText(g, Items[i], Font, r, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    internal class DoubleBufferedGrid : DataGridView
    {
        public DoubleBufferedGrid()
        {
            DoubleBuffered = true;
            EnableHeadersVisualStyles = false;
            BorderStyle = BorderStyle.None;
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            RowHeadersVisible = false;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            ReadOnly = true;
            MultiSelect = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight = 34;
            RowTemplate.Height = 36;
        }

        protected override void OnColumnAdded(DataGridViewColumnEventArgs e)
        {
            base.OnColumnAdded(e);
            // 排序由各页面自行处理，禁用内置排序避免 process 表被字符串排序二次打乱、
            // 以及只读表误按格式化文本排序。
            e.Column.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
    }
}

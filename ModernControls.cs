using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GeekPlus
{
    public static class GfxHelper
    {
        public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            float r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f);
            float d = r * 2f;
            var path = new GraphicsPath();
            if (r <= 0.5f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Color LerpColor(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Color AdjustBrightness(Color c, int delta)
        {
            return Color.FromArgb(
                c.A,
                Math.Max(0, Math.Min(255, c.R + delta)),
                Math.Max(0, Math.Min(255, c.G + delta)),
                Math.Max(0, Math.Min(255, c.B + delta)));
        }
    }

    public class RoundedCard : Panel
    {
        public int CornerRadius { get; set; }
        public Color CardBackColor { get; set; }
        public Color BorderColor { get; set; }
        public Color AccentTopColor { get; set; }
        public bool ShowAccentTop { get; set; }

        public RoundedCard()
        {
            CornerRadius = 12;
            CardBackColor = Color.FromArgb(30, 35, 46);
            BorderColor = Color.FromArgb(48, 56, 72);
            AccentTopColor = Color.Transparent;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = this.Parent != null ? this.Parent.BackColor : Color.FromArgb(17, 20, 26);
            g.Clear(parentBg);

            var rect = new RectangleF(0.5f, 0.5f, this.Width - 1.5f, this.Height - 1.5f);
            using (GraphicsPath path = GfxHelper.RoundedRect(rect, CornerRadius))
            {
                using (var fill = new SolidBrush(CardBackColor))
                    g.FillPath(fill, path);

                if (ShowAccentTop && AccentTopColor != Color.Transparent)
                {
                    Region oldClip = g.Clip;
                    g.SetClip(path);
                    using (var ab = new SolidBrush(AccentTopColor))
                        g.FillRectangle(ab, 0, 0, this.Width, 3);
                    g.Clip = oldClip;
                }

                using (var pen = new Pen(BorderColor, 1f))
                    g.DrawPath(pen, path);
            }
        }
    }

    public class FluentButton : Control
    {
        public int CornerRadius { get; set; }
        public Color NormalColor { get; set; }
        public Color NormalColor2 { get; set; }
        public Color HoverColor { get; set; }
        public Color PressColor { get; set; }
        public Color BorderColor { get; set; }
        public bool UseGradient { get; set; }
        public bool IsActivePill { get; set; }

        private float _hoverAnim = 0f;
        private bool _isHovered = false;
        private bool _isPressed = false;

        // Ripple animation state
        private bool _rippleActive = false;
        private Point _rippleOrigin;
        private float _rippleProgress = 0f;

        private readonly System.Windows.Forms.Timer _animTimer;

        public FluentButton()
        {
            CornerRadius = 8;
            NormalColor = Color.FromArgb(39, 45, 58);
            NormalColor2 = Color.FromArgb(39, 45, 58);
            HoverColor = Color.FromArgb(52, 60, 78);
            PressColor = Color.FromArgb(30, 36, 48);
            BorderColor = Color.FromArgb(56, 66, 86);
            this.ForeColor = Color.White;
            this.Cursor = Cursors.Hand;
            this.Size = new Size(96, 34);
            this.Font = new Font("Microsoft YaHei UI", 9f);
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += OnAnimTick;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _animTimer != null)
            {
                _animTimer.Stop();
                _animTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            bool needMore = false;
            float targetHover = _isHovered ? 1f : 0f;
            if (Math.Abs(_hoverAnim - targetHover) > 0.02f)
            {
                _hoverAnim += (targetHover - _hoverAnim) * 0.25f;
                needMore = true;
            }
            else
            {
                _hoverAnim = targetHover;
            }

            if (_rippleActive)
            {
                _rippleProgress += 0.075f;
                if (_rippleProgress >= 1f)
                {
                    _rippleActive = false;
                    _rippleProgress = 0f;
                }
                else
                {
                    needMore = true;
                }
            }

            this.Invalidate();
            if (!needMore) _animTimer.Stop();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            _animTimer.Start();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            _isPressed = false;
            _animTimer.Start();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && this.Enabled)
            {
                _isPressed = true;
                _rippleOrigin = e.Location;
                _rippleProgress = 0.05f;
                _rippleActive = true;
                _animTimer.Start();
                this.Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_isPressed)
            {
                _isPressed = false;
                this.Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = this.Parent != null ? this.Parent.BackColor : Color.FromArgb(17, 20, 26);
            if (this.Parent is RoundedCard)
                parentBg = ((RoundedCard)this.Parent).CardBackColor;
            g.Clear(parentBg);

            int pressOffset = _isPressed ? 1 : 0;
            var rect = new RectangleF(0.5f, 0.5f + pressOffset, this.Width - 1.5f, this.Height - 1.5f - pressOffset);

            using (GraphicsPath path = GfxHelper.RoundedRect(rect, CornerRadius))
            {
                if (!this.Enabled)
                {
                    using (var disBrush = new SolidBrush(Color.FromArgb(110, NormalColor)))
                        g.FillPath(disBrush, path);
                }
                else if (UseGradient)
                {
                    Color c1 = _isPressed ? GfxHelper.AdjustBrightness(NormalColor, -18) : GfxHelper.LerpColor(NormalColor, GfxHelper.AdjustBrightness(NormalColor, 18), _hoverAnim);
                    Color c2 = _isPressed ? GfxHelper.AdjustBrightness(NormalColor2, -18) : GfxHelper.LerpColor(NormalColor2, GfxHelper.AdjustBrightness(NormalColor2, 18), _hoverAnim);
                    using (var lg = new LinearGradientBrush(rect, c1, c2, 35f))
                        g.FillPath(lg, path);
                }
                else
                {
                    Color bg = _isPressed ? PressColor : GfxHelper.LerpColor(NormalColor, HoverColor, _hoverAnim);
                    using (var fill = new SolidBrush(bg))
                        g.FillPath(fill, path);
                }

                // Expanding translucent click ripple
                if (_rippleActive && this.Enabled)
                {
                    Region oldClip = g.Clip;
                    g.SetClip(path);
                    float maxR = (float)Math.Sqrt(this.Width * this.Width + this.Height * this.Height);
                    float curR = maxR * _rippleProgress;
                    int alpha = (int)((1f - _rippleProgress) * 95);
                    if (alpha > 0)
                    {
                        using (var rb = new SolidBrush(Color.FromArgb(alpha, Color.White)))
                            g.FillEllipse(rb, _rippleOrigin.X - curR, _rippleOrigin.Y - curR, curR * 2, curR * 2);
                    }
                    g.Clip = oldClip;
                }

                if (BorderColor != Color.Transparent && !UseGradient)
                {
                    Color bCol = _isHovered && this.Enabled ? GfxHelper.AdjustBrightness(BorderColor, 26) : BorderColor;
                    using (var pen = new Pen(bCol, 1f))
                        g.DrawPath(pen, path);
                }
            }

            Color txtColor = this.Enabled ? this.ForeColor : Color.FromArgb(120, this.ForeColor);
            var txtRect = new Rectangle(4, pressOffset, this.Width - 8, this.Height - pressOffset);
            TextRenderer.DrawText(g, this.Text, this.Font, txtRect, txtColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }
}

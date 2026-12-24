using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GeekPlus
{
    internal class FloatingParticle
    {
        public float X, Y, Vx, Vy, Life, MaxLife, Size;
        public string Glyph;
        public Color Color;
    }

    public class TurtleMascot : Control
    {
        public Color CardBackColor { get; set; }
        public Color BorderColor { get; set; }
        public Color BubbleBackColor { get; set; }
        public Color TextColor { get; set; }
        public Color MutedColor { get; set; }

        private readonly Bitmap _turtleImg;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Random _rng = new Random();
        private readonly List<FloatingParticle> _particles = new List<FloatingParticle>();

        private float _time = 0f;
        private float _bounce = 0f;
        private float _bounceVel = 0f;
        private float _spinAngle = 0f;
        private bool _spinning = false;
        private bool _isTurtleHovered = false;
        private int _petCount = 0;
        private RectangleF _lastTurtleRect = new RectangleF(10, 10, 76, 76);

        private string _speech = "嗨！我是龟龟，点我本体摸摸头，右键可以投喂我哦 ✦";
        private string _subHint = "左键摸乌龟 · 右键投喂 · 双击转圈";

        private static readonly string[] PetQuotes =
        {
            "好舒服~ 龟龟开心得冒泡啦！",
            "再摸一下，龟壳就要发光了 ✦",
            "帮你盯着硬盘里的虚标大户呢！",
            "嘿嘿，今天也要保持硬盘清爽哦~",
            "龟龟虽然慢，但算体积可是超快的！",
            "摸摸头，烦恼和垃圾文件统统飞走~"
        };

        private static readonly string[] FeedQuotes =
        {
            "啊呜！星星味的小零食真好吃 ★",
            "能量满满！随时准备帮你清理残留！",
            "谢谢投喂~ 龟龟给你比个心 ♥",
            "嚼嚼嚼... 比清理缓存还解压！"
        };

        public TurtleMascot()
        {
            this.Height = 96;
            this.Cursor = Cursors.Default;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            CardBackColor = Color.FromArgb(27, 32, 42);
            BorderColor = Color.FromArgb(46, 55, 72);
            BubbleBackColor = Color.FromArgb(34, 41, 55);
            TextColor = Color.FromArgb(241, 245, 249);
            MutedColor = Color.FromArgb(148, 163, 184);

            _turtleImg = LoadTurtleSprite();
            _petCount = TurtleStats.TotalPets;
            RefreshRankHint();

            _timer = new System.Windows.Forms.Timer { Interval = 25 };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        public void RefreshRankHint()
        {
            string rank = TurtleStats.GetTitleRank();
            long freed = TurtleStats.TotalFreedBytes;
            if (freed > 0)
                _subHint = string.Format("称号：{0} · 累计释放 {1} · 摸头 {2} 次", rank, FormatHelper.FormatBytes(freed), _petCount);
            else
                _subHint = string.Format("称号：{0} · 左键摸乌龟 · 右键投喂 · 双击转圈", rank);
            this.Invalidate();
        }

        private static Bitmap LoadTurtleSprite()
        {
            try
            {
                using (System.IO.Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("turtle_sprite.png"))
                {
                    if (s != null)
                    {
                        using (Image img = Image.FromStream(s))
                            return new Bitmap(img);
                    }
                }
            }
            catch { }
            return AppIconLoader.CreateAppBrandIcon(128);
        }

        private bool IsPointOnTurtle(Point pt)
        {
            if (!_lastTurtleRect.Contains(pt)) return false;
            if (_turtleImg == null) return true;
            try
            {
                float relX = (pt.X - _lastTurtleRect.X) / _lastTurtleRect.Width;
                float relY = (pt.Y - _lastTurtleRect.Y) / _lastTurtleRect.Height;
                int px = Math.Max(0, Math.Min(_turtleImg.Width - 1, (int)(relX * _turtleImg.Width)));
                int py = Math.Max(0, Math.Min(_turtleImg.Height - 1, (int)(relY * _turtleImg.Height)));
                return _turtleImg.GetPixel(px, py).A > 20;
            }
            catch { return true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null) { _timer.Stop(); _timer.Dispose(); }
                if (_turtleImg != null) _turtleImg.Dispose();
            }
            base.Dispose(disposing);
        }

        public void Say(string message, bool celebrate = false)
        {
            if (string.IsNullOrEmpty(message)) return;
            _speech = message;
            if (celebrate)
            {
                TriggerBounce(6.5f);
                SpawnParticles(48, 46, new[] { "✦", "★", "♥" }, 6);
            }
            this.Invalidate();
        }

        public void ReactToApp(InstalledApp app)
        {
            if (app == null) return;
            if (app.HasSizeMismatch)
            {
                Say(string.Format("抓到啦！「{0}」实际占了 {1}，注册表只报了 {2}！",
                    Truncate(app.DisplayName, 12),
                    FormatHelper.FormatBytes(app.ActualDiskBytes),
                    FormatHelper.FormatBytes(app.RegistryEstimatedBytes)), true);
            }
            else if (app.ActualDiskBytes >= 10L * 1024L * 1024L * 1024L)
            {
                Say(string.Format("哇，「{0}」占了 {1}，是个超级大家伙！",
                    Truncate(app.DisplayName, 12),
                    FormatHelper.FormatBytes(app.ActualDiskBytes)), false);
                TriggerBounce(4f);
            }
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            return s.Substring(0, max) + "…";
        }

        private void TriggerBounce(float impulse)
        {
            _bounceVel = impulse;
        }

        private void SpawnParticles(float cx, float cy, string[] glyphs, int count)
        {
            Color[] colors =
            {
                Color.FromArgb(250, 204, 21),
                Color.FromArgb(244, 114, 182),
                Color.FromArgb(96, 165, 250),
                Color.FromArgb(74, 222, 128)
            };
            for (int i = 0; i < count; i++)
            {
                _particles.Add(new FloatingParticle
                {
                    X = cx + (float)(_rng.NextDouble() * 34 - 17),
                    Y = cy + (float)(_rng.NextDouble() * 14 - 7),
                    Vx = (float)(_rng.NextDouble() * 2.2 - 1.1),
                    Vy = -(float)(1.3 + _rng.NextDouble() * 1.6),
                    Life = 1f,
                    MaxLife = 1f,
                    Size = 11f + (float)_rng.NextDouble() * 5f,
                    Glyph = glyphs[_rng.Next(glyphs.Length)],
                    Color = colors[_rng.Next(colors.Length)]
                });
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hit = IsPointOnTurtle(e.Location);
            if (hit != _isTurtleHovered)
            {
                _isTurtleHovered = hit;
                this.Cursor = hit ? Cursors.Hand : Cursors.Default;
                if (hit) TriggerBounce(2.8f);
                this.Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_isTurtleHovered)
            {
                _isTurtleHovered = false;
                this.Cursor = Cursors.Default;
                this.Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!IsPointOnTurtle(e.Location)) return;

            if (e.Button == MouseButtons.Left)
            {
                _petCount = TurtleStats.IncrementPets();
                TriggerBounce(7.5f);
                SpawnParticles(48, 44, new[] { "♥", "✦", "♪" }, 6);
                string q = PetQuotes[_petCount % PetQuotes.Length];
                _speech = q;
                RefreshRankHint();
            }
            else if (e.Button == MouseButtons.Right)
            {
                TriggerBounce(8.5f);
                SpawnParticles(48, 44, new[] { "★", "✦", "♥" }, 9);
                _speech = FeedQuotes[_rng.Next(FeedQuotes.Length)];
                _subHint = "投喂成功！龟龟好感度 +1";
                this.Invalidate();
            }
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            Point pt = this.PointToClient(Cursor.Position);
            if (!IsPointOnTurtle(pt)) return;

            _spinning = true;
            _spinAngle = 0f;
            TriggerBounce(9f);
            SpawnParticles(48, 44, new[] { "✦", "★", "♥", "♪" }, 12);
            _speech = "芜湖~ 龟龟开心到原地转圈圈！";
            this.Invalidate();
        }

        private void OnTick(object sender, EventArgs e)
        {
            _time += 0.08f;

            // Spring bounce physics
            if (Math.Abs(_bounce) > 0.05f || Math.Abs(_bounceVel) > 0.05f)
            {
                _bounce += _bounceVel;
                _bounceVel -= _bounce * 0.28f;
                _bounceVel *= 0.78f;
            }
            else
            {
                _bounce = 0f;
                _bounceVel = 0f;
            }

            // Celebratory spin
            if (_spinning)
            {
                _spinAngle += 24f;
                if (_spinAngle >= 360f)
                {
                    _spinAngle = 0f;
                    _spinning = false;
                }
            }

            // Update floating particles
            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                FloatingParticle p = _particles[i];
                p.X += p.Vx;
                p.Y += p.Vy;
                p.Vy *= 0.96f;
                p.Life -= 0.032f;
                if (p.Life <= 0f)
                    _particles.RemoveAt(i);
            }

            this.Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            Color parentBg = this.Parent != null ? this.Parent.BackColor : Color.FromArgb(15, 18, 24);
            g.Clear(parentBg);

            // Outer Rounded Card
            var cardRect = new RectangleF(0.5f, 0.5f, this.Width - 1.5f, this.Height - 1.5f);
            using (GraphicsPath cardPath = GfxHelper.RoundedRect(cardRect, 12f))
            {
                using (var fill = new SolidBrush(CardBackColor))
                    g.FillPath(fill, cardPath);
                Color bCol = _isTurtleHovered ? Color.FromArgb(74, 222, 128) : BorderColor;
                using (var pen = new Pen(bCol, _isTurtleHovered ? 1.2f : 1f))
                    g.DrawPath(pen, cardPath);
            }

            // Soft ground shadow under the cutout turtle (shrinks slightly when jumping!)
            float jumpLift = Math.Max(0f, _bounce * 1.1f);
            float bobY = (float)Math.Sin(_time) * 2.2f;
            float cx = 50f;
            float cy = this.Height / 2f + bobY - jumpLift;
            float baseSize = 78f;

            float shadowScale = Math.Max(0.55f, 1f - jumpLift * 0.025f);
            float sw = 52f * shadowScale;
            float sh = 10f * shadowScale;
            using (var sb = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
                g.FillEllipse(sb, cx - sw / 2f, this.Height - 16f, sw, sh);

            // Animated Cutout Pixel Turtle (no square background!)
            float scaleX = 1f - (_bounce * 0.015f);
            float scaleY = 1f + (_bounce * 0.018f);
            scaleX = Math.Max(0.82f, Math.Min(1.22f, scaleX));
            scaleY = Math.Max(0.82f, Math.Min(1.25f, scaleY));

            _lastTurtleRect = new RectangleF(cx - baseSize / 2f, cy - baseSize / 2f, baseSize, baseSize);

            GraphicsState st = g.Save();
            g.TranslateTransform(cx, cy);
            if (_spinning) g.RotateTransform(_spinAngle);
            g.ScaleTransform(scaleX, scaleY);

            if (_turtleImg != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                var imgRect = new RectangleF(-baseSize / 2f, -baseSize / 2f, baseSize, baseSize);
                g.DrawImage(_turtleImg, imgRect);
            }
            g.Restore(st);

            // Speech Bubble on the right
            int bx = 94;
            int bw = Math.Max(60, this.Width - bx - 12);
            var bubbleRect = new RectangleF(bx, 10, bw, this.Height - 36);
            using (GraphicsPath bp = GfxHelper.RoundedRect(bubbleRect, 10f))
            using (var bb = new SolidBrush(BubbleBackColor))
            {
                g.FillPath(bb, bp);
            }

            var speechRect = new Rectangle(bx + 10, 14, Math.Max(20, bw - 18), Math.Max(20, this.Height - 44));
            using (var sf = new Font("Microsoft YaHei UI", 8.8f))
            {
                TextRenderer.DrawText(g, _speech, sf, speechRect, TextColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            }

            // Subtle interaction hint underneath bubble
            var hintRect = new Rectangle(bx + 4, this.Height - 22, Math.Max(20, bw - 6), 18);
            using (var hf = new Font("Microsoft YaHei UI", 7.8f))
            {
                TextRenderer.DrawText(g, _subHint, hf, hintRect, MutedColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }

            // Floating Particles (hearts & stars)
            foreach (FloatingParticle p in _particles)
            {
                int alpha = Math.Max(0, Math.Min(255, (int)(p.Life * 255)));
                using (var pf = new Font("Segoe UI Symbol", p.Size, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var pb = new SolidBrush(Color.FromArgb(alpha, p.Color)))
                {
                    g.DrawString(p.Glyph, pf, pb, p.X, p.Y);
                }
            }
        }
    }
}

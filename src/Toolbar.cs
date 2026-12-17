using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace YouTubeMini
{
    class BarButton
    {
        public string Glyph, Tip;
        public Action Click;
        public bool Right, On, Danger;
        public Rectangle Bounds;
    }

    // The slim bar along the top: drag area, title and buttons. All custom drawn.
    class Toolbar : Control
    {
        public readonly List<BarButton> Buttons = new List<BarButton>();
        readonly ToolTip tip = new ToolTip();
        readonly Timer messageTimer = new Timer();
        readonly string iconFontName;
        Font iconFont, textFont;
        float scale = 1f;
        BarButton hot;
        string title = "YouTube", message;

        public Toolbar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.FromArgb(24, 24, 24);
            using (var f = new Font("Segoe Fluent Icons", 10f))
                iconFontName = f.Name == "Segoe Fluent Icons" ? f.Name : "Segoe MDL2 Assets";
            SetScale(1f);
            messageTimer.Interval = 2500;
            messageTimer.Tick += delegate { messageTimer.Stop(); message = null; Invalidate(); };
        }

        public bool ShowingMessage { get { return message != null; } }

        public void SetScale(float s)
        {
            scale = s;
            if (iconFont != null) { iconFont.Dispose(); textFont.Dispose(); }
            iconFont = new Font(iconFontName, 14f * s, GraphicsUnit.Pixel);
            textFont = new Font("Segoe UI", 12.5f * s, GraphicsUnit.Pixel);
            Invalidate();
        }

        public void SetTitle(string t) { title = t; Invalidate(); }

        public void Flash(string text)
        {
            message = text;
            messageTimer.Stop();
            messageTimer.Start();
            Invalidate();
        }

        Rectangle LayoutButtons()
        {
            int w = (int)(34 * scale), left = 0, right = Width;
            foreach (var b in Buttons)
                if (!b.Right) { b.Bounds = new Rectangle(left, 0, w, Height); left += w; }
            for (int i = Buttons.Count - 1; i >= 0; i--)
                if (Buttons[i].Right) { right -= w; Buttons[i].Bounds = new Rectangle(right, 0, w, Height); }
            int pad = (int)(8 * scale);
            return Rectangle.FromLTRB(left + pad, 0, Math.Max(left + pad, right - pad), Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle text = LayoutButtons();
            e.Graphics.Clear(BackColor);
            foreach (var b in Buttons)
            {
                if (b == hot)
                    using (var brush = new SolidBrush(b.Danger ? Color.FromArgb(196, 43, 28) : Color.FromArgb(56, 56, 56)))
                        e.Graphics.FillRectangle(brush, b.Bounds);
                Color c = b.On ? Color.FromArgb(255, 92, 92) : b == hot ? Color.White : Color.FromArgb(200, 200, 200);
                TextRenderer.DrawText(e.Graphics, b.Glyph, iconFont, b.Bounds, c,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            TextRenderer.DrawText(e.Graphics, message ?? title, textFont, text,
                message != null ? Color.White : Color.FromArgb(170, 170, 170),
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        BarButton HitButton(Point p)
        {
            LayoutButtons();
            return Buttons.Find(delegate(BarButton b) { return b.Bounds.Contains(p); });
        }

        // The window has no title bar, so the top few pixels act as its resize edge.
        int HitEdge(Point p)
        {
            if (p.Y >= (int)(4 * scale)) return 0;
            int corner = (int)(12 * scale);
            return p.X < corner ? Native.HTTOPLEFT : p.X > Width - corner ? Native.HTTOPRIGHT : Native.HTTOP;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int edge = HitEdge(e.Location);
            Cursor = edge == 0 ? Cursors.Default
                : edge == Native.HTTOP ? Cursors.SizeNS
                : edge == Native.HTTOPLEFT ? Cursors.SizeNWSE : Cursors.SizeNESW;
            SetHot(edge == 0 ? HitButton(e.Location) : null);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHot(null); }

        void SetHot(BarButton b)
        {
            if (b == hot) return;
            hot = b;
            tip.SetToolTip(this, b == null ? null : b.Tip);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int edge = HitEdge(e.Location);
            if (edge == 0 && HitButton(e.Location) != null) return;
            Native.ReleaseCapture();
            Native.SendMessage(FindForm().Handle, Native.WM_NCLBUTTONDOWN,
                new IntPtr(edge == 0 ? Native.HTCAPTION : edge), IntPtr.Zero);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || HitEdge(e.Location) != 0) return;
            BarButton b = HitButton(e.Location);
            if (b != null && b == hot) b.Click();
        }
    }

    class DarkColors : ProfessionalColorTable
    {
        static readonly Color Back = Color.FromArgb(32, 32, 32), Hover = Color.FromArgb(60, 60, 60), Line = Color.FromArgb(70, 70, 70);
        public override Color ToolStripDropDownBackground { get { return Back; } }
        public override Color ImageMarginGradientBegin { get { return Back; } }
        public override Color ImageMarginGradientMiddle { get { return Back; } }
        public override Color ImageMarginGradientEnd { get { return Back; } }
        public override Color MenuBorder { get { return Line; } }
        public override Color MenuItemBorder { get { return Hover; } }
        public override Color MenuItemSelected { get { return Hover; } }
        public override Color SeparatorDark { get { return Line; } }
        public override Color SeparatorLight { get { return Back; } }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(235, 235, 235) : Color.FromArgb(120, 120, 120);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.FromArgb(200, 200, 200);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "\u2713", e.Item.Font, new Rectangle(0, 0, e.ImageRectangle.Right + 4, e.Item.Height), Color.FromArgb(255, 92, 92),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

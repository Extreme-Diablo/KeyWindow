using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    // Owned by the main UI thread. The game is only queried for its foreground
    // state and client bounds. The overlay has no relationship to its HWND.
    internal sealed class HudOverlay : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point origin);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { internal int Left, Top, Right, Bottom; }

        StatusPanel panel;
        bool disposed;

        internal void Update(Target game, string text)
        {
            if (disposed) return;
            if (game == null || game.Demo || !game.IsGame || !game.Foreground || !game.StillOwned ||
                game.Minimized || game.Hidden || game.Hung || !game.Valid || string.IsNullOrWhiteSpace(text))
            {
                Hide();
                return;
            }
            try
            {
                // Measure, create and position in the same physical coordinate
                // space, including on displays left of the primary monitor.
                IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
                if (previous == IntPtr.Zero) { Hide(); return; }
                try
                {
                    Rect rect;
                    Point origin = Point.Empty;
                    int dpi = (int)GetDpiForWindow(game.Window);
                    if (dpi <= 0 || !GetClientRect(game.Window, out rect) || !ClientToScreen(game.Window, ref origin))
                    {
                        Hide();
                        return;
                    }
                    var client = new Rectangle(origin, new Size(rect.Right - rect.Left, rect.Bottom - rect.Top));
                    var area = Rectangle.Intersect(client, Screen.FromHandle(game.Window).Bounds);
                    if (panel == null || panel.IsDisposed) panel = new StatusPanel();
                    if (!panel.Place(area, dpi, text) || !game.Foreground || !game.StillOwned ||
                        game.Minimized || game.Hidden) Hide();
                    else if (!panel.Visible) panel.Show();
                }
                finally { SetThreadDpiAwarenessContext(previous); }
            }
            catch (EntryPointNotFoundException) { Hide(); }
            catch (ExternalException) { Hide(); }
            catch (InvalidOperationException) { Hide(); }
        }

        internal void Hide()
        {
            if (panel != null && !panel.IsDisposed && panel.Visible) panel.Hide();
        }

        public void Dispose()
        {
            disposed = true;
            if (panel != null) panel.Dispose();
            panel = null;
        }

        sealed class StatusPanel : Form
        {
            const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix;
            Font statusFont;
            int scale, inset, stripe;
            Size measured;
            string status;

            internal StatusPanel()
            {
                AutoScaleMode = AutoScaleMode.None;
                StartPosition = FormStartPosition.Manual;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                DoubleBuffered = ResizeRedraw = true;
                BackColor = Color.FromArgb(18, 24, 32);
                Opacity = 0.90;
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    var p = base.CreateParams;
                    // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT | TOPMOST.
                    // Form.TopMost would call SetWindowPos without NOACTIVATE
                    // when creating the handle. Set the style at creation.
                    p.ExStyle |= 0x080800A8;
                    return p;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // WM_NCHITTEST: HTTRANSPARENT
                if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }  // WM_MOUSEACTIVATE: MA_NOACTIVATE
                base.WndProc(ref m);
            }

            static int Pixels(int value, int dpi) { return (value * dpi + 48) / 96; }

            internal bool Place(Rectangle area, int dpi, string text)
            {
                int gap = Pixels(12, dpi);
                area.Inflate(-gap, -gap);
                if (area.Width < Pixels(64, dpi) || area.Height < Pixels(24, dpi)) return false;
                if (scale != dpi || status != text)
                {
                    if (scale != dpi)
                    {
                        var next = new Font("Malgun Gothic", Pixels(14, dpi), FontStyle.Bold, GraphicsUnit.Pixel);
                        if (statusFont != null) statusFont.Dispose();
                        statusFont = next;
                        scale = dpi;
                        inset = Pixels(8, dpi);
                        stripe = Pixels(3, dpi);
                    }
                    measured = TextRenderer.MeasureText(text, statusFont, new Size(int.MaxValue, int.MaxValue), Flags);
                    status = text;
                    Invalidate();
                }
                int height = measured.Height + Pixels(12, dpi);
                if (area.Height < height) return false;
                int width = Math.Min(area.Width, measured.Width + 2 * inset + stripe);
                var bounds = new Rectangle(area.Location, new Size(width, height));
                if (Bounds != bounds) Bounds = bounds;
                return true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (var brush = new SolidBrush(Color.FromArgb(125, 202, 255)))
                    e.Graphics.FillRectangle(brush, 0, 0, stripe, ClientSize.Height);
                var rect = new Rectangle(inset + stripe, 0, ClientSize.Width - 2 * inset - stripe, ClientSize.Height);
                TextRenderer.DrawText(e.Graphics, status, statusFont, rect, Color.White, Flags | TextFormatFlags.EndEllipsis);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && statusFont != null) { statusFont.Dispose(); statusFont = null; }
                base.Dispose(disposing);
            }
        }
    }
}

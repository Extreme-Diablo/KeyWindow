using System;
using System.Drawing;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KeyWindow
{
    // Retain the color's purpose when a control changes state or the palette changes.
    internal sealed class Tone
    {
        readonly Color dark,light;
        internal Tone(int darkRgb,int lightRgb)
        {
            dark=Color.FromArgb(unchecked((int)0xff000000)|darkRgb);
            light=Color.FromArgb(unchecked((int)0xff000000)|lightRgb);
        }
        internal Color Value { get { return Surface.Dark ? dark : light; } }
    }

    internal interface IThemed
    {
        void ApplyTheme();
    }

    internal sealed class RecentMenuRenderer : ToolStripSystemRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Surface.Block.Value);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            ControlPaint.DrawBorder(e.Graphics,e.ToolStrip.ClientRectangle,Surface.Border.Value,ButtonBorderStyle.Solid);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var fill=e.Item.Selected && e.Item.Enabled ? Surface.Armed : Surface.Block;
            using(var brush=new SolidBrush(fill.Value))e.Graphics.FillRectangle(brush,new Rectangle(Point.Empty,e.Item.Size));
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if(!e.Item.Enabled){
                var tone=e.Item.Tag as Tone;
                TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,
                    (tone ?? Surface.Subdued).Value,e.TextFormat);
                return;
            }
            e.TextColor=Surface.Ink.Value;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor=(e.Item.Enabled ? Surface.Ink : Surface.Subdued).Value;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y=e.Item.Height/2;
            using(var line=new Pen(Surface.Border.Value))e.Graphics.DrawLine(line,5,y,e.Item.Width-5,y);
        }
    }

    internal partial class Surface
    {
        internal static readonly Tone Back=new Tone(0x363636,0xf4f6f9);
        internal static readonly Tone Block=new Tone(0x3e3e3e,0xffffff);
        internal static readonly Tone Edge=new Tone(0x505050,0xe1e7ef);
        internal static readonly Tone Ink=new Tone(0xf7f7f7,0x172435);
        internal static readonly Tone Muted=new Tone(0xd1d1d1,0x42556d);
        internal static readonly Tone Accent=new Tone(0x7dcaff,0x005ca6);
        internal static readonly Tone Amber=new Tone(0xffc47b,0x914403);
        internal static readonly Tone Subdued=new Tone(0xc0c0c0,0x526175);
        internal static readonly Tone Border=new Tone(0x646464,0xa6b3c4);
        internal static readonly Tone Input=new Tone(0x3d3d3d,0xffffff);
        internal static readonly Tone Inactive=new Tone(0x414141,0xe9edf2);
        internal static readonly Tone Armed=new Tone(0x2f526c,0xbcdfff);
        internal static readonly Tone Hover=new Tone(0x616161,0xcbd9ea);
        internal static readonly Tone Selected=new Tone(0x2c649a,0x0964aa);
        internal static readonly Tone Primary=new Tone(0x0067af,0x0067af);
        internal static readonly Tone Connected=new Tone(0x325e7d,0x326084);
        internal static readonly Tone StopFill=new Tone(0x9f482f,0xa53927);
        internal static readonly Tone OnColor=new Tone(0xffffff,0xffffff);

        internal static bool Dark { get; private set; }
        internal static bool SystemDark()
        {
            try{
                object light=Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",null);
                if(light is int)return (int)light==0;
            }catch(SecurityException){ }
            catch(UnauthorizedAccessException){ }
            catch(IOException){ }
            return SystemColors.Window.GetBrightness()<0.5f;
        }
        // One UI thread and one main window. Repaint its open dialogs without
        // reconstructing them, changing focus, or disturbing input in progress.
        internal void SetStylePreference(AppStyle style,Func<bool> systemDark)
        {
            bool dark=style==AppStyle.Dark || (style==AppStyle.System && systemDark());
            if(Dark==dark && BackColor==Back.Value)return;
            Dark=dark;
            RefreshTheme();
        }
        internal virtual void RefreshTheme()
        {
            BackColor=Back.Value;
            ForeColor=Ink.Value;
            ApplyTitleBar();
            ApplyChildren(this);
            Invalidate(true);
            foreach(Form form in OwnedForms){
                var child=form as Surface;
                if(child!=null && !child.IsDisposed)child.RefreshTheme();
            }
        }
        static void ApplyChildren(Control parent)
        {
            foreach(Control child in parent.Controls){
                var themed=child as IThemed;
                if(themed!=null)themed.ApplyTheme();
                if(child.HasChildren)ApplyChildren(child);
            }
        }
    }
}

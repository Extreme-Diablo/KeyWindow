// Rebuild with the .NET Framework compiler. Run from the assets directory.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Collections.Generic;

static class MakeIcon
{
    static Color C(int n) {return Color.FromArgb(255,n>>16,(n>>8)&255,n&255);}
    static GraphicsPath Rounded(float x,float y,float w,float h,float r)
    {
        var p=new GraphicsPath();
        p.AddArc(x,y,2*r,2*r,180,90);
        p.AddArc(x+w-2*r,y,2*r,2*r,270,90);
        p.AddArc(x+w-2*r,y+h-2*r,2*r,2*r,0,90);
        p.AddArc(x,y+h-2*r,2*r,2*r,90,90);
        p.CloseFigure();
        return p;
    }
    static void Layer(Graphics g,float x,float y,float w,float h,float r,float angle,params int[] colors)
    {
        using(var shape=Rounded(x,y,w,h,r))
        using(var b=new LinearGradientBrush(new RectangleF(x-1,y-1,w+2,h+2),Color.White,Color.Black,angle)){
            var blend=new ColorBlend(colors.Length);
            for(int i=0;i<colors.Length;i++){
                blend.Positions[i]=i/(colors.Length-1f);
                blend.Colors[i]=C(colors[i]);
            }
            b.InterpolationColors=blend;
            g.FillPath(b,shape);
        }
    }
    static GraphicsPath Lightning()
    {
        var p=new GraphicsPath();
        p.AddLine(131,39,184,39);
        p.AddBezier(184,39,187,39,188,42,186,45);
        p.AddLine(186,45,147,95);
        p.AddLine(147,95,187,95);
        p.AddBezier(187,95,192,95,193,99,190,102);
        p.AddLine(190,102,91,190);
        p.AddBezier(91,190,88,193,84,190,86,186);
        p.AddLine(86,186,112,126);
        p.AddLine(112,126,68,126);
        p.AddBezier(68,126,64,126,63,123,66,119);
        p.AddLine(66,119,123,43);
        p.AddBezier(123,43,125,40,127,39,131,39);
        p.CloseFigure();
        return p;
    }
    static Bitmap Render(int size)
    {
        bool small=size<=24;
        int factor=size<=64 ? 10 : 4;
        int side=size*factor;
        var result=new Bitmap(size,size,PixelFormat.Format32bppArgb);
        using(var source=new Bitmap(side,side,PixelFormat.Format32bppArgb))
        {
            using(var g=Graphics.FromImage(source))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(side/256f,side/256f);
                // Sculpted key skirt with a blue-violet front edge.
                Layer(g,9,12,238,231,54,90,0x83f7ff,0x3567d5,0x191143);
                Layer(g,10,11,236,226,53,8,0x0959ae,0x238ef1,0x5862eb,0x793bed,0x3d1790);
                Layer(g,12,12,232,216,50,90,0xb3ffff,0x24baff,0x394ed6,0x152675);
                Layer(g,14,12,228,210,50,37,0x68f6ff,0x1e84fd,0x3035b1,0x883cee);
                Layer(g,17,13,222,202,48,53,0xebffff,0x42d5ff,0x4565ff,0xb49bff);
                if(!small)Layer(g,20,16,216,196,45,62,0x62dfff,0x0777d5,0x3f41db,0x8e57fc);
                float rim=small?4:0;
                Layer(g,24+rim,19+rim,208-2*rim,189-2*rim,42,60,0x52bfff,0x244885,0x15204b,0x29103e);
                Layer(g,27+rim,22+rim,202-2*rim,182-2*rim,39,58,0x133d71,0x102347,0x131935,0x201641);
                if(!small){
                    using(var field=Rounded(28,23,200,180,39))
                    using(var gloss=new LinearGradientBrush(new Point(80,12),new Point(116,104),
                        Color.FromArgb(64,114,233,255),Color.Transparent)){
                        g.SetClip(field);
                        g.FillEllipse(gloss,-130,-116,416,245);
                        g.ResetClip();
                    }
                }
                using(var bolt=Lightning()){
                    if(small){
                        using(var m=new Matrix(1.11f,0,0,1.065f,-14,-7))bolt.Transform(m);
                    }
                    if(!small){
                        for(int i=7;i>0;i--){
                            using(var pen=new Pen(Color.FromArgb(6,255,181,34),i*4)){
                                pen.LineJoin=LineJoin.Round;g.DrawPath(pen,bolt);
                            }
                        }
                    }
                    g.TranslateTransform(0,small?5:6);
                    using(var b=new SolidBrush(C(0xe77512)))g.FillPath(b,bolt);
                    g.TranslateTransform(0,small?-5:-6);
                    using(var b=new LinearGradientBrush(new Rectangle(60,39,135,154),C(0xfffcb5),C(0xff960b),70)){
                        b.InterpolationColors=new ColorBlend{Positions=new[]{0f,0.44f,0.75f,1f},Colors=new[]{C(0xffffeb),C(0xffed74),C(0xffc129),C(0xff9612)}};
                        g.FillPath(b,bolt);
                    }
                    if(!small){
                        using(var pen=new Pen(Color.FromArgb(168,255,255,206),1.8f))g.DrawPath(pen,bolt);
                    }
                }
            }
            // Average in premultiplied alpha so small icons keep crisp, transparent edges.
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                int a=0,r=0,g=0,b=0;
                for(int j=0;j<factor;j++)for(int k=0;k<factor;k++){
                    var c=source.GetPixel(x*factor+k,y*factor+j);
                    a+=c.A;r+=c.R*c.A;g+=c.G*c.A;b+=c.B*c.A;
                }
                if(a!=0)result.SetPixel(x,y,Color.FromArgb(a/(factor*factor),r/a,g/a,b/a));
            }
        }
        return result;
    }
    static byte[] Frame(Bitmap b)
    {
        int n=b.Width;
        using(var ms=new MemoryStream())
        using(var w=new BinaryWriter(ms)){
            if(n>=96)b.Save(ms,ImageFormat.Png);
            else{
                int pitch=((n+31)/32)*4;
                w.Write(40);w.Write(n);w.Write(n*2);w.Write((short)1);w.Write((short)32);
                w.Write(0);w.Write(n*n*4);w.Write(0);w.Write(0);w.Write(0);w.Write(0);
                for(int y=n-1;y>=0;y--)for(int x=0;x<n;x++)w.Write(b.GetPixel(x,y).ToArgb());
                for(int y=n-1;y>=0;y--){
                    var row=new byte[pitch];
                    for(int x=0;x<n;x++)if(b.GetPixel(x,y).A==0)row[x/8]|=(byte)(128>>(x%8));
                    w.Write(row);
                }
            }
            return ms.ToArray();
        }
    }
    public static void Main()
    {
        int[] sizes={16,20,24,32,40,48,64,96,128,256};
        var frames=new List<byte[]>();
        foreach(int n in sizes)using(var image=Render(n)){
            frames.Add(Frame(image));
            if(n==128)image.Save("KeyWindow.png",ImageFormat.Png);
        }
        using(var w=new BinaryWriter(File.Create("KeyWindow.ico"))){
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++){
                w.Write((byte)sizes[i]);w.Write((byte)sizes[i]);w.Write((short)0);
                w.Write((short)1);w.Write((short)32);w.Write(frames[i].Length);w.Write(offset);
                offset+=frames[i].Length;
            }
            foreach(var frame in frames)w.Write(frame);
        }
    }
}

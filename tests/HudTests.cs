using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class HudTests
    {
        static void Check(bool value,string message)
        {
            if(!value)throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }

        static void Policy()
        {
            var policy=new HudPolicy();
            Check(!policy.Update(HudReading.Uncertain,0) && policy.Update(HudReading.Field,100) &&
                policy.Update(HudReading.Uncertain,500) && policy.Update(HudReading.Uncertain,2100) &&
                policy.Allows(2499) && !policy.Allows(2500) && !policy.Update(HudReading.Uncertain,2500),
                "Only field starts a run, and repeated uncertainty cannot extend 2 seconds");
            Check(policy.Update(HudReading.Field,3000) && policy.Update(HudReading.Uncertain,3400) &&
                policy.Update(HudReading.Field,5300) && policy.Update(HudReading.Uncertain,5700) &&
                policy.Allows(7699) && !policy.Allows(7700),"A new colored frame clears the old deadline");
            foreach(var state in new[]{HudReading.Mounted,HudReading.Town,HudReading.NoHud,
                                       HudReading.BarMissing,HudReading.Empty}){
                policy.Update(HudReading.Field,8000);
                policy.Update(HudReading.Uncertain,8100);
                Check(!policy.Update(state,8200) && !policy.Update(HudReading.Uncertain,8300),
                    state+" cancels grace immediately");
            }
        }

        static void Freshness()
        {
            var feed=new HudFeed(new HudSettings());
            Check(feed.BlockReason(0)!=null,"No frame blocks the first input");
            feed.Publish(HudReading.Field,100,true);
            feed.Publish(HudReading.Uncertain,300,true);
            feed.Publish(HudReading.Field,299,true);
            Check(feed.BlockReason(1299)==null && feed.BlockReason(1300)!=null,
                "A stale image expires even during grace");
            feed.Publish(HudReading.Uncertain,1300,true);
            Check(feed.BlockReason(1300)!=null,"A gap in capture invalidates field history");
            feed.Publish(HudReading.Field,1500,true);
            Check(feed.BlockReason(1495)==null,"A small presentation timestamp lead is tolerated");
            feed.Publish(HudReading.Uncertain,1700,true);
            feed.Publish(HudReading.Uncertain,2500,true);
            feed.Publish(HudReading.Uncertain,3300,true);
            Check(feed.BlockReason(3699)==null && feed.BlockReason(3700)!=null,
                "A 2-second timeout applies between frame arrivals");
            feed.Publish(HudReading.Field,4100,true);
            feed.Publish(HudReading.Uncertain,4150,false);
            Check(feed.BlockReason(4150)!=null && feed.Center==false,"A different HUD cannot reuse the earlier layout's grace");
            feed.Publish(HudReading.Field,4170,false);
            feed.Reset("retry");
            feed.Publish(HudReading.Uncertain,4200,false);
            Check(feed.BlockReason(4200)!=null,"Restarted capture cannot inherit field permission");
        }

        static void Detector()
        {
            var detector=new HudDetector();
            foreach(Size size in new[]{new Size(1280,720),new Size(1024,768),new Size(2560,1080),
                                       new Size(1,1),new Size(960,600)}){
                using(var image=new Bitmap(size.Width,size.Height)){
                    using(var g=Graphics.FromImage(image))g.Clear(Color.OrangeRed);
                    var pixels=image.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.ReadOnly,
                        PixelFormat.Format32bppArgb);
                    try{
                        Check(detector.Read(pixels.Scan0,pixels.Stride,size.Width,size.Height)==HudReading.NoHud,
                            "Flat saturated pixels cannot replace the required HUD "+size);
                    }finally{image.UnlockBits(pixels);}
                }
            }
        }

        // Build small, artificial regions from the embedded weights. No archived
        // game frames or additional files are needed for the normal test run.
        static int Level(BinaryReader data) { return 128+data.ReadInt16()/260; }

        static HudReading ReadStrip(Bitmap strip)
        {
            var pixels=strip.LockBits(new Rectangle(Point.Empty,strip.Size),ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try{
                bool center;
                var reading=new HudDetector().ReadStrip(pixels.Scan0,pixels.Stride,strip.Width,strip.Height,out center);
                if(center)throw new Exception("Expected the left HUD");
                return reading;
            }finally{strip.UnlockBits(pixels);}
        }

        static void DrawSlot(Bitmap strip,BinaryReader data,int slot,int inset=0)
        {
            for(int y=36+inset;y<64-inset;y++)
                for(int x=240+slot*42+inset;x<268+slot*42-inset;x++){
                    int v=Level(data);
                    strip.SetPixel(x,y,Color.FromArgb(v,v,v));
                }
        }

        static void DrawRegion(Bitmap strip,Size size,bool center,int x,int y,Color[] pattern,int width)
        {
            double scale=size.Height/720.0, left=center ? size.Width*.5-640*scale : 0;
            for(int row=0;row<strip.Height;row++){
                int j=(int)Math.Floor((size.Height-strip.Height+row+.5)/scale)-y;
                if(j<0 || j>=pattern.Length/width)continue;
                for(int col=0;col<strip.Width;col++){
                    int i=(int)Math.Floor((col+.5-left)/scale)-x;
                    if(i>=0 && i<width)strip.SetPixel(col,row,pattern[j*width+i]);
                }
            }
        }

        static void ShiftedHud()
        {
            var detector=new HudDetector();
            using(var data=new BinaryReader(typeof(HudDetector).Assembly.GetManifestResourceStream("HudTemplates.bin")))
            foreach(bool center in new[]{false,true}){
                data.BaseStream.Position=4+2*(7*8+22*22+50*28+(center ? 239*10+22*22+42*26 : 0));
                var stripe=new Color[2390];
                for(int i=0;i<stripe.Length;i++){
                    int v=Level(data);
                    stripe[i]=Color.FromArgb(v,v,v);
                }
                if(!center)data.BaseStream.Position+=2*(22*22+42*26+239*10);
                var badge=new Color[400];
                for(int i=0;i<badge.Length;i++){
                    int b=Level(data),g=Level(data),r=Level(data);
                    badge[i]=Color.FromArgb(r,g,b);
                }
                foreach(var size in new[]{new Size(1280,720),new Size(1902,973)})
                using(var strip=new Bitmap(size.Width,150)){
                    double scale=size.Height/720.0;
                    double left=center ? size.Width*.5-640*scale : 0;
                    int sx=center ? 535 : 254, sy=center ? 669 : 670;
                    foreach(int dy in new[]{-2,2,8,0}){
                        using(var g=Graphics.FromImage(strip)){
                            g.Clear(Color.Gray);
                            g.FillRectangle(Brushes.OrangeRed,(float)(left+(sx-10)*scale),
                                (float)(strip.Height+(sy-730)*scale),(float)(20*scale),(float)(20*scale));
                        }
                        DrawRegion(strip,size,center,sx-13,sy-30+dy,stripe,239);
                        var pixels=strip.LockBits(new Rectangle(Point.Empty,strip.Size),ImageLockMode.ReadOnly,
                            PixelFormat.Format32bppArgb);
                        try{
                            bool detected;
                            var actual=detector.ReadStrip(pixels.Scan0,pixels.Stride,strip.Width,strip.Height,out detected,
                                size.Width,size.Height);
                            bool far=dy==8;
                            Check(actual==(far ? HudReading.BarMissing : HudReading.Field) &&
                                (far || detected==center) && detector.BarOffsetY==(far ? 0 : dy),
                                "Stripe offset "+dy+" center="+center+" "+size+" detected="+actual+" offset="+detector.BarOffsetY);
                        }finally{strip.UnlockBits(pixels);}
                    }
                    if(scale<=1)continue;
                    // The same reference height is three units above the left
                    // anchor and one above the center anchor on a windowed HUD.
                    DrawRegion(strip,size,center,sx-15,636,badge,20);
                    var mounted=strip.LockBits(new Rectangle(Point.Empty,strip.Size),ImageLockMode.ReadOnly,
                        PixelFormat.Format32bppArgb);
                    try{
                        bool detected;
                        var actual=detector.ReadStrip(mounted.Scan0,mounted.Stride,strip.Width,strip.Height,out detected,
                            size.Width,size.Height);
                        Check(actual==HudReading.Mounted && detected==center && detector.BarOffsetY==0,
                            "Shifted mount overrides the colored skill on a scaled HUD, center="+center+" got "+actual);
                    }finally{strip.UnlockBits(mounted);}
                }
            }
        }

        static void MountPriority()
        {
            using(var strip=new Bitmap(1280,100))
            using(var data=new BinaryReader(typeof(HudDetector).Assembly.GetManifestResourceStream("HudTemplates.bin"))){
                using(var g=Graphics.FromImage(strip)){
                    g.Clear(Color.Gray);
                    g.FillRectangle(Brushes.OrangeRed,366,36,28,28);
                }
                // Skip clock, left potion and orb. The lower strip starts at y=620.
                data.BaseStream.Position=4+2*(7*8+22*22+50*28);
                for(int y=640;y<650;y++)
                    for(int x=241;x<480;x++){
                        int v=Level(data);
                        strip.SetPixel(x,y-620,Color.FromArgb(v,v,v));
                    }
                Check(ReadStrip(strip)==HudReading.Field,"Left HUD accepts color in just the fourth skill");
                data.BaseStream.Position+=2*(22*22+42*26+239*10);
                long badge=data.BaseStream.Position;
                for(int slot=0;slot<3;slot++){
                    data.BaseStream.Position=badge+2*20*20*3;
                    DrawSlot(strip,data,slot);
                }
                data.BaseStream.Position=data.BaseStream.Length-2*2*20*20;
                DrawSlot(strip,data,4,4);
                Check(ReadStrip(strip)==HudReading.Field,"One matching mount control never delays a colored skill");
                DrawSlot(strip,data,5,4);
                var transition=ReadStrip(strip);
                Check(transition==HudReading.Mounted,"Both controls identify a mounting bar before the badge appears");
                var feed=new HudFeed(new HudSettings());
                for(int i=1;i<=3;i++)feed.Publish(HudReading.Town,i*300,false);
                feed.Publish(transition,1200,false);
                Check(feed.BlockReason(1200)!=null,"A mounting transition cannot release the town pause");
                feed.Publish(HudReading.Mounted,1500,false);
                feed.Publish(HudReading.Mounted,1800,false);
                Check(feed.BlockReason(1800)!=null,"The regular badge takes over without a skill between states");
                using(var g=Graphics.FromImage(strip))g.FillRectangle(Brushes.Gray,240,36,28,28);
                feed.Publish(ReadStrip(strip),2100,false);
                Check(feed.BlockReason(2100)==null,"A regular bar with an equipped first slot still passes immediately");
                data.BaseStream.Position=badge;
                for(int y=639;y<659;y++)
                    for(int x=239;x<259;x++){
                        int b=Level(data),g=Level(data),r=Level(data);
                        strip.SetPixel(x,y-620,Color.FromArgb(r,g,b));
                    }
                Check(ReadStrip(strip)==HudReading.Mounted,"Left mount overrides a visible stripe and colored fourth skill");
            }
        }

        static void PanelPriority()
        {
            var scenes=new HudScene();
            using(var image=new Bitmap(1280,720))
            using(var data=new BinaryReader(typeof(HudScene).Assembly.GetManifestResourceStream("HudScenes.bin"))){
                data.ReadUInt32();
                for(int i=0;i<4;i++){
                    int x=data.ReadUInt16(),y=data.ReadUInt16(),w=data.ReadUInt16(),h=data.ReadUInt16();
                    if(i<2){data.BaseStream.Position+=w*h/4;continue;}
                    for(int row=0;row<h;row+=2)
                        for(int col=0;col<w;col+=2){
                            int v=128+data.ReadSByte();
                            for(int j=0;j<4;j++)
                                image.SetPixel(x+col+j%2,y+row+j/2,Color.FromArgb(v,v,v));
                        }
                    var pixels=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,
                        PixelFormat.Format32bppArgb);
                    try{
                        foreach(var raw in new[]{HudReading.Town,HudReading.Field,HudReading.Mounted}){
                            var actual=scenes.Refine(raw,pixels.Scan0,pixels.Stride,image.Width,image.Height);
                            bool panel=i==3 && raw!=HudReading.Mounted;
                            Check(actual==(panel ? HudReading.Inventory : raw) &&
                                (scenes.MatchedRegions!=null)==panel,
                                raw+" with "+(i-1)+" trade panel feature(s) respects mount and dual-feature priority");
                        }
                    }finally{image.UnlockBits(pixels);}
                }
            }
        }

        static void Input()
        {
            using(var receiver=new ReceiverForm()){
                var profile=TestProfiles.WithRules();
                profile.MinPress=profile.MaxPress=20;
                foreach(var row in profile.Rules)row.Pause=false;
                var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                TestHud source=null;
                int opens=0;
                bool focus=true;
                var engine=new Engine(Target.ForTest(receiver.Handle),profile,null,()=>focus);
                engine.OpenHud=delegate{
                    opens++;
                    return source=new TestHud{Block="waiting",Center=true};
                };
                engine.StartSequence(seq,0);
                Check(engine.Running && engine.Count==0 && engine.Progress(seq,0).Value.Paused,
                    "Starting a standalone sequence cannot leak its first press");
                engine.Start(10);
                Check(engine.Count==0 && opens==1 && engine.HudBlock=="waiting",
                    "Adding regular keys also waits for the same capture");
                source.Block=null;
                engine.Tick(100,false);
                Check(engine.FourHeld && engine.PressCount(Keys.A)==1 && engine.CenterHud==true,
                    "First field reading starts both paths");
                engine.Tick(120,false);
                source.Block="town";
                engine.Tick(140,false);
                int count=engine.Count;
                engine.Tick(2000,false);
                Check(!engine.FourHeld && engine.Count==count && engine.Progress(seq,2000).Value.RemainingMs==80,
                    "Town releases exempt holds and freezes sequence delays");
                source.Block=null;
                focus=false;
                engine.Tick(2100,false);
                Check(engine.FocusPaused && engine.Count==count && source.Closed && engine.HudStatus==null,
                    "Direct play drops capture and stays paused when focus is lost");
                focus=true;
                engine.Tick(2190,false);
                Check(opens==2 && engine.Count==count && engine.HudBlock=="waiting",
                    "Direct play waits for a new reading after focus returns");
                source.Block=null;
                source.Center=false;
                engine.Tick(2200,false);
                engine.Tick(2279,false);
                Check(engine.FourHeld && engine.FourCount==2 && engine.PressCount(Keys.B)==0 &&
                    engine.CenterHud==false,"Left HUD resumes ordinary holds and the remaining sequence wait");
                engine.Tick(2280,false);
                Check(engine.PressCount(Keys.B)==1,"The next sequence step runs at its remaining deadline");
                engine.Tick(2290,false,false,true);
                count=engine.Count;
                engine.Tick(2600,false,false,true);
                Check(source.Closed && !engine.FourHeld && engine.Count==count && opens==2,
                    "Tray pause disposes capture and holds all keys up");
                engine.Tick(2700,false);
                Check(opens==3 && engine.Count==count,"Tray resume requires a fresh positive");
                engine.Stop();
                Check(source.Closed && !engine.Running,"Stopping releases capture without waiting for another frame");
                engine.Start(3000);
                Check(opens==4 && engine.Count==0,"Starting ordinary keys alone also waits for capture");
                engine.Stop();
                Application.DoEvents();
            }
        }

        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Policy();
                Freshness();
                Detector();
                ShiftedHud();
                MountPriority();
                PanelPriority();
                Input();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}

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
            var bar=new HudPolicy();
            Check(!bar.Update(HudReading.BarMissing,0) && bar.Update(HudReading.Field,100) &&
                bar.Update(HudReading.BarMissing,400) && bar.Update(HudReading.Uncertain,1300) &&
                bar.Update(HudReading.BarMissing,2399) && !bar.Update(HudReading.BarMissing,2400) &&
                !bar.Update(HudReading.Uncertain,2401),"A missing bar only retains a field grant and shares the uncertainty deadline");
            Check(bar.Update(HudReading.Field,2500) && bar.Update(HudReading.Uncertain,2800) &&
                bar.Update(HudReading.BarMissing,4700) && !bar.Allows(4800),
                "A missing bar cannot extend a deadline that started with unclear colors");
            foreach(var state in new[]{HudReading.Mounted,HudReading.Town,HudReading.NoHud,
                                       HudReading.Empty,HudReading.Menu,HudReading.Inventory,HudReading.Death}){
                policy.Update(HudReading.Field,8000);
                policy.Update(HudReading.BarMissing,8100);
                Check(!policy.Update(state,8200) && !policy.Update(HudReading.Uncertain,8300) &&
                    !policy.Update(HudReading.BarMissing,8400),
                    state+" cancels grace immediately");
            }
        }

        static void Freshness()
        {
            var feed=new HudFeed(new HudSettings());
            Check(feed.BlockReason(0)!=null,"No frame blocks the first regular input");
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
            feed.Publish(HudReading.Field,4300,false);
            feed.Publish(HudReading.BarMissing,4600,false);
            Check(feed.BlockReason(5599)==null && feed.BlockReason(5600)!=null,
                "A frozen capture expires before the missing bar grace");
            feed.Publish(HudReading.BarMissing,5600,false);
            Check(feed.BlockReason(5600)!=null,"An old missing bar cannot grant permission after a capture gap");
            feed.Publish(HudReading.Field,5900,false);
            feed.Publish(HudReading.BarMissing,6200,false);
            feed.Publish(HudReading.Uncertain,6500,true);
            Check(feed.BlockReason(6500)!=null,"A missing stripe cannot carry permission into a different layout");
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

        static void DrawRegion(Bitmap strip,Size size,bool center,int x,double y,Color[] pattern,int width)
        {
            double scale=size.Height/720.0, left=center ? size.Width*.5-640*scale : 0;
            for(int row=0;row<strip.Height;row++){
                int j=(int)Math.Floor((size.Height-strip.Height+row+.5)/scale-y);
                if(j<0 || j>=pattern.Length/width)continue;
                for(int col=0;col<strip.Width;col++){
                    int i=(int)Math.Floor((col+.5-left)/scale)-x;
                    if(i>=0 && i<width)strip.SetPixel(col,row,pattern[j*width+i]);
                }
            }
        }

        static void EffectMessages(HudDetector detector,Bitmap strip,Size size,bool center,Color[] stripe)
        {
            int x=center ? 522 : 241, top=center ? 639 : 640;
            const int width=HudDetector.BarEndWidth;
            var start=new Color[width*HudDetector.BarEndHeight];
            var end=new Color[start.Length];
            for(int j=0;j<HudDetector.BarEndHeight;j++){
                Array.Copy(stripe,239*j,start,width*j,width);
                Array.Copy(stripe,239*(j+1)-width,end,width*j,width);
            }
            // Only the upper ends are visible. The stripe center is covered,
            // and the lower rows cannot provide any evidence.
            foreach(string pattern in new[]{"both","gray","left","right","split","half"}){
                bool half=pattern=="half";
                if(half && (!center || size.Height<=720))continue;
                double y=top-(half ? 1.5 : 0);
                using(var g=Graphics.FromImage(strip))g.Clear(Color.Gray);
                if(pattern!="right")DrawRegion(strip,size,center,x,y,start,width);
                if(pattern!="left")DrawRegion(strip,size,center,x+239-width,y+(pattern=="split"?2:0),end,width);
                if(half){
                    // A thin shadow crosses the scaled stripe. Neither integer
                    // position reproduces the two ends at the same height.
                    int row=strip.Height-size.Height+(int)Math.Floor((y+3)*size.Height/720.0);
                    using(var g=Graphics.FromImage(strip))g.DrawLine(Pens.DimGray,0,row,strip.Width-1,row);
                }
                if(pattern!="gray"){
                    var skill=new Color[28*28];
                    for(int i=0;i<skill.Length;i++)skill[i]=Color.OrangeRed;
                    DrawRegion(strip,size,center,x+42*4-1,top+16,skill,28);
                }
                var pixels=strip.LockBits(new Rectangle(Point.Empty,strip.Size),ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try{
                    bool detected;
                    var reading=detector.ReadStrip(pixels.Scan0,pixels.Stride,strip.Width,strip.Height,out detected,
                        size.Width,size.Height);
                    bool both=pattern=="both" || pattern=="gray" || half;
                    var expected=!both ? HudReading.BarMissing : pattern=="gray" ? HudReading.Town : HudReading.Field;
                    Check(reading==expected && detector.UsedBarEnds==both && detector.RecoveredBar==both &&
                        (!both || detected==center),"Covered stripe "+pattern+" center="+center+" "+size+" got "+reading);
                    if(half)Check(detector.BarOffsetY==-1.5,"Covered center stripe preserves the half-row offset "+detector.BarOffsetY);
                    if(pattern=="both" || half){
                        // Start under continuous text with no previous field permission.
                        var feed=new HudFeed(new HudSettings());
                        for(int t=0;t<60000;t+=300){
                            feed.Publish(reading,t,detected);
                            if(feed.BlockReason(t)!=null)throw new Exception("Covered field interrupted at "+t);
                        }
                        Check(feed.Recent(59700)[4].Reading==HudReading.Field,
                            "Sustained effect messages keep field permission for a full minute, center="+center+" "+size);
                    }
                }finally{strip.UnlockBits(pixels);}
            }
        }

        static void GaugeStripe(HudDetector detector, bool center, Color[] stripe)
        {
            // Simulate a dark gauge row above the five stable rows. No middle
            // pixels are available to the full-width matcher.
            const int width = HudDetector.BarEndWidth;
            var left = new Color[width * 6];
            var right = new Color[left.Length];
            for (int i = 0; i < width; i++) left[i] = right[i] = Color.FromArgb(120, 120, 120);
            for (int j = 1; j < 6; j++)
            {
                Array.Copy(stripe, 239 * j, left, width * j, width);
                Array.Copy(stripe, 239 * (j + 1) - width, right, width * j, width);
            }
            int x = center ? 522 : 241, top = center ? 639 : 640;
            foreach (var size in new[] { new Size(1280, 720), new Size(1360, 768), new Size(1600, 900) })
            using (var strip = new Bitmap(size.Width, 150))
            foreach (string test in new[] { "field", "town", "split", "one" })
            {
                double dy = size.Height == 720 ? 0 : size.Height == 768 ? -.5 : .5;
                using (var g = Graphics.FromImage(strip)) g.Clear(Color.Gray);
                DrawRegion(strip, size, center, x, top + dy, left, width);
                if (test != "one")
                    DrawRegion(strip, size, center, x + 239 - width,
                        top + (test == "split" ? (dy == 0 ? 1 : -dy) : dy), right, width);
                if (test != "town")
                {
                    var skill = new Color[28 * 28];
                    for (int i = 0; i < skill.Length; i++) skill[i] = Color.OrangeRed;
                    DrawRegion(strip, size, center, x - 1, top + 16, skill, 28);
                }
                var data = strip.LockBits(new Rectangle(Point.Empty, strip.Size), ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    bool detected;
                    var actual = detector.ReadStrip(data.Scan0, data.Stride, strip.Width, strip.Height,
                        out detected, size.Width, size.Height);
                    bool valid = test == "field" || test == "town";
                    var expected = !valid ? HudReading.BarMissing : test == "town" ? HudReading.Town : HudReading.Field;
                    Check(actual == expected && detector.UsedInnerBarEnds == valid && detector.UsedBarEnds == valid &&
                        detector.RecoveredBar == valid && detector.BarOffsetY == (valid ? dy : 0) &&
                        (!valid || detected == center), "Gauge " + test + " center=" + center + " " + size +
                        " got " + actual + " dy=" + detector.BarOffsetY);
                }
                finally { strip.UnlockBits(data); }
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
                GaugeStripe(detector,center,stripe);
                if(!center)data.BaseStream.Position+=2*(22*22+42*26+239*10);
                var badge=new Color[400];
                for(int i=0;i<badge.Length;i++){
                    int b=Level(data),g=Level(data),r=Level(data);
                    badge[i]=Color.FromArgb(r,g,b);
                }
                foreach(var size in new[]{new Size(1280,720),new Size(1902,973)})
                using(var strip=new Bitmap(size.Width,150)){
                    EffectMessages(detector,strip,size,center,stripe);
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
                // Only the lower key shape survives the bright tab animation.
                using(var g=Graphics.FromImage(image))g.FillRectangle(Brushes.White,1226,450,24,12);
                foreach(bool hasClose in new[]{true,false}){
                    if(!hasClose)using(var g=Graphics.FromImage(image))g.FillRectangle(Brushes.Black,1253,38,24,24);
                    var pixels=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,
                        PixelFormat.Format32bppArgb);
                    try{
                        foreach(var raw in new[]{HudReading.Town,HudReading.Field,HudReading.NoHud,HudReading.Mounted}){
                            var actual=scenes.Refine(raw,pixels.Scan0,pixels.Stride,image.Width,image.Height);
                            bool panel=hasClose && raw!=HudReading.Mounted;
                            Check(actual==(panel ? HudReading.Inventory : raw) &&
                                (panel ? scenes.MatchedRegions[1]==new Rectangle(1226,462,24,12) : scenes.MatchedRegions==null),
                                raw+" glowing keys tab requires the close button, present="+hasClose);
                        }
                    }finally{image.UnlockBits(pixels);}
                }
            }
        }

        static void MissingBarInput()
        {
            using(var receiver=new ReceiverForm()){
                var feed=new HudFeed(new HudSettings());
                var source=new TestHud();
                var engine=new Engine(Target.ForTest(receiver.Handle),TestProfiles.WithRules(),null,()=>true);
                engine.OpenHud=()=>source;
                feed.Publish(HudReading.Field,0,false);
                source.Block=feed.BlockReason(0);
                engine.Start(0);
                try{
                    // A brief loss, a field frame, then a longer loss starting at 2100 ms.
                    for(int t=10;t<=4100;t+=10){
                        if(t%300==0)feed.Publish(t==1800 ? HudReading.Field : HudReading.BarMissing,t,false);
                        source.Block=feed.BlockReason(t);
                        engine.Tick(t,false);
                        if(t<4100 && (!engine.FourHeld || engine.FourCount!=1))
                            throw new Exception("Interrupted hold during missing stripe at "+t);
                        if(t==1500)Check(engine.PressCount(Keys.D1)>1 && engine.HudBlock==null,
                            "Repeated skills continue during a short bar loss after three missing readings");
                    }
                    Check(!engine.FourHeld && engine.HudBlock==HudSettings.Describe(HudReading.BarMissing),
                        "The held skill releases exactly two seconds after the second bar loss");
                    feed.Publish(HudReading.Field,4200,false);
                    source.Block=feed.BlockReason(4200);
                    engine.Tick(4200,false);
                    Check(engine.FourHeld && engine.FourCount==2,"A field frame resumes the held skill after expiry");
                }finally{engine.Stop();}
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
                Check(engine.SequenceOnly && engine.PressCount(Keys.A)==1 && engine.Progress(seq,0).Value.Down,
                    "A standalone sequence starts before the first frame");
                engine.Start(10);
                Check(engine.Count==1 && opens==1 && engine.HudBlock=="waiting",
                    "Adding regular keys waits for capture without restarting the sequence");
                engine.Tick(20,false);
                source.Block=null;
                engine.Tick(100,false);
                Check(engine.FourHeld && engine.Progress(seq,100).Value.RemainingMs==20 && engine.CenterHud==true,
                    "First field reading starts regular keys without resetting the sequence wait");
                engine.Tick(120,false);
                source.Block="town";
                engine.Tick(130,false);
                Check(!engine.FourHeld && engine.Progress(seq,130).Value.Down && engine.PressCount(Keys.B)==1,
                    "Town releases exempt regular holds without cutting short a sequence press");
                engine.Tick(140,false);
                int count=engine.Count;
                engine.Tick(239,false);
                Check(engine.Count==count && engine.Progress(seq,239).Value.RemainingMs==1,
                    "Sequence wait keeps its deadline in town");
                engine.Tick(240,false);
                Check(engine.Count==count+1 && engine.PressCount(Keys.A)==2 && engine.HudBlock=="town",
                    "Only the sequence repeats in town");
                engine.Tick(260,false);
                count=engine.Count;
                focus=false;
                engine.Tick(280,false);
                engine.Tick(2100,false);
                Check(engine.FocusPaused && engine.Count==count && source.Closed && engine.HudStatus==null &&
                    engine.Progress(seq,2100).Value.RemainingMs==80,
                    "Direct play drops capture and freezes the sequence on focus loss");
                focus=true;
                engine.Tick(2190,false);
                engine.Tick(2269,false);
                Check(opens==2 && engine.Count==count && engine.HudBlock=="waiting" &&
                    engine.Progress(seq,2269).Value.RemainingMs==1,
                    "Focus return resumes the remaining wait before any new frame");
                engine.Tick(2270,false);
                Check(engine.Count==count+1 && engine.PressCount(Keys.B)==2,
                    "The next sequence step runs at its remaining deadline");
                source.Block=null;
                source.Center=false;
                engine.Tick(2280,false);
                Check(engine.FourHeld && engine.FourCount==2 && engine.CenterHud==false,
                    "Left HUD resumes ordinary holds");
                engine.Tick(2290,false,false,true);
                count=engine.Count;
                engine.Tick(2600,false,false,true);
                Check(source.Closed && !engine.FourHeld && engine.Count==count && opens==2 &&
                    engine.Progress(seq,2600).Value.Paused && !engine.Progress(seq,2600).Value.Down,
                    "Tray pause disposes capture and holds all keys up");
                engine.Tick(2700,false);
                engine.Tick(2800,false);
                Check(opens==3 && engine.Count==count+1 && engine.PressCount(Keys.A)==3 && !engine.FourHeld,
                    "Tray resume restarts the sequence while regular keys wait for a fresh frame");
                engine.Stop();
                Check(source.Closed && !engine.Running,"Stopping releases capture without waiting for another frame");
                engine.Start(3000);
                Check(opens==4 && engine.Count==0,"Starting ordinary keys alone also waits for capture");
                source.Block="town";
                engine.StartSequence(seq,3010);
                engine.Tick(3010,false);
                Check(engine.Count==1 && engine.PressCount(Keys.A)==1 && engine.HudBlock=="town",
                    "A sequence can start while regular keys are already waiting in town");
                engine.StartSequence(seq,3020);
                engine.Tick(3400,false);
                Check(engine.Running && !engine.IsSequenceRunning(seq) && engine.Count==1,
                    "Toggling the sequence off leaves regular keys waiting in town");
                engine.Stop();
                Application.DoEvents();
            }
        }

        static void SequenceGuards()
        {
            using(var receiver=new ReceiverForm()){
                var profile=TestProfiles.WithRules();
                profile.MinPress=profile.MaxPress=20;
                var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100}}};
                var source=new TestHud{Reading=HudReading.NoHud,Block=HudSettings.Describe(HudReading.NoHud)};
                var engine=new Engine(Target.ForTest(receiver.Handle),profile,null,()=>true){OpenHud=()=>source};
                engine.StartSequence(seq,0);
                try{
                    engine.Tick(10,true);
                    Check(engine.Progress(seq,10).Value.Down && engine.HudBlock==source.Block,
                        "A pause key does not release an active sequence press with no HUD");
                    engine.Tick(20,true);
                    engine.Tick(120,true);
                    Check(engine.PressCount(Keys.A)==2 && !engine.Progress(seq,120).Value.Paused,
                        "An entire sequence wait elapses while a pause key is held with no HUD");
                    engine.Tick(130,false,protectReturn:true);
                    engine.Tick(500,false,protectReturn:true);
                    var progress=engine.Progress(seq,500).Value;
                    Check(progress.Paused && !progress.Down && progress.RemainingMs==100 && engine.Count==2,
                        "Return protection releases the sequence and preserves the wait");
                    engine.Tick(600,false,waitForAim:true);
                    engine.Tick(900,false,waitForAim:true);
                    Check(engine.Progress(seq,900).Value.Paused && engine.Count==2,
                        "Aim transfer keeps the sequence suspended after return protection");
                    engine.Tick(1000,false);
                    engine.Tick(1100,false);
                    Check(engine.Progress(seq,1100).Value.Down && engine.Count==3,
                        "The sequence resumes after both protections clear without a HUD");
                    source.Reading=HudReading.Death;
                    source.Block=HudSettings.Describe(HudReading.Death);
                    source.Action=HudAction.Stop;
                    engine.Tick(1110,false);
                    Check(engine.HudRequest==HudAction.Stop && !engine.Progress(seq,1110).Value.Down,
                        "A confirmed death stop releases the sequence immediately");
                    engine.Tick(1400,false);
                    Check(engine.Count==3,"No further presses follow a confirmed death stop");
                }finally{engine.Stop();}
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
                MissingBarInput();
                Input();
                SequenceGuards();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}

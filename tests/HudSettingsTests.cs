using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class HudSettingsTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Get<T>(object obj,string name)
        {
            return (T)obj.GetType().GetField(name,Private).GetValue(obj);
        }
        static void Check(bool value,string label)
        {
            if(!value)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static void Click(IButtonControl button)
        {
            typeof(Button).GetMethod("OnClick",Private).Invoke(button,new object[]{EventArgs.Empty});
        }
        static void Draw(Form dialog,string file)
        {
            typeof(Control).GetMethod("CreateControl",Private,null,new[]{typeof(bool)},null)
                .Invoke(dialog,new object[]{true});
            dialog.PerformLayout();
            using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){
                dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,dialog.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file));
            }
        }
        static void Options()
        {
            var original=new HudSettings();
            Check(original.Serialize()=="1,300,3,111111111" && !original.ShowOsd,
                "Screen recognition and return checks default on, OSD defaults off");
            using(var dialog=new HudSettingsDialog(original,()=>null)){
                var test=dialog.Controls.OfType<ActionControl>().Single(b=>b.Text=="인식 테스트");
                var enable=Get<OptionCheck>(dialog,"enabled");
                var ms=Get<TimeField>(dialog,"interval");
                var count=Get<TimeField>(dialog,"confirmations");
                var save=(Button)dialog.AcceptButton;
                Draw(dialog,"hud-settings.png");
                Check(!dialog.Visible && test.Enabled && enable.Checked && ms.Text=="300" && count.Text=="3",
                    "One live test entry point is available with default timing");
                ms.Text="99";
                Check(!save.Enabled,"A too-short interval blocks saving");
                ms.Text="1000";
                count.Text="6";
                Check(!save.Enabled,"A too-large confirmation count blocks saving");
                enable.Checked=false;
                Check(save.Enabled && test.Enabled && !ms.Enabled && !Get<OptionCheck>(dialog,"verify").Enabled,
                    "Disabling automatic capture keeps the explicit test available");
                enable.Checked=true;
                ms.Text="500";
                count.Text="2";
                Get<OptionCheck>(dialog,"inventory").Checked=false;
                Get<OptionCheck>(dialog,"resume").Checked=false;
                Get<OptionCheck>(dialog,"verify").Checked=false;
                Click(save);
                Check(dialog.DialogResult==DialogResult.OK && dialog.Settings.Serialize()=="1,500,2,111101010" &&
                    original.PauseInventory && original.VerifyReturn && original.AutoResume,"Save applies an independent settings snapshot");
            }
            using(var dialog=new HudSettingsDialog(original,()=>null)){
                Get<OptionCheck>(dialog,"showOsd").Checked=true;
                Get<OptionCheck>(dialog,"enabled").Checked=false;
                Click(dialog.CancelButton);
                Check(dialog.DialogResult==DialogResult.Cancel && dialog.Settings.Enabled && !dialog.Settings.ShowOsd,
                    "Cancel discards pending recognition and OSD edits");
            }
            HudSettings withOsd;
            using(var dialog=new HudSettingsDialog(original,()=>null)){
                var osd=Get<OptionCheck>(dialog,"showOsd");
                var enable=Get<OptionCheck>(dialog,"enabled");
                Check(osd.Enabled && !osd.Checked && osd.Text=="OSD 표시","OSD is an explicit opt-in");
                osd.Checked=true;
                enable.Checked=false;
                Check(!osd.Enabled && osd.Checked,"The master switch disables OSD without erasing the selection");
                Click(dialog.AcceptButton);
                withOsd=dialog.Settings;
                Check(!withOsd.Enabled && withOsd.ShowOsd && !original.ShowOsd,
                    "Save preserves a dormant OSD preference independently of the original settings");
            }
            using(var dialog=new HudSettingsDialog(withOsd,()=>null)){
                var osd=Get<OptionCheck>(dialog,"showOsd");
                Check(!osd.Enabled && osd.Checked,"Reopening restores the dormant OSD preference");
                Get<OptionCheck>(dialog,"enabled").Checked=true;
                Check(osd.Enabled && osd.Checked,"Turning recognition back on restores OSD");
                Click(dialog.AcceptButton);
                withOsd=dialog.Settings;
                Check(withOsd.Enabled && withOsd.ShowOsd,"Save enables OSD for an active game");
            }
            using(var dialog=new HudSettingsDialog(withOsd,()=>null)){
                Get<OptionCheck>(dialog,"showOsd").Checked=false;
                Click(dialog.AcceptButton);
                Check(dialog.Settings.Serialize()==original.Serialize() && withOsd.ShowOsd,
                    "Clearing OSD returns to the original nine-flag format");
            }
            using(var f=new MainForm()){
                Get<Timer>(f,"timer").Stop();
                Draw(f,"hud-main.png");
                typeof(MainForm).GetMethod("BuildTrayMenu",Private).Invoke(f,null);
                typeof(MainForm).GetMethod("RefreshTrayMenu",Private).Invoke(f,new object[]{0L});
                Check(Get<Button>(f,"hudButton").Enabled && Get<ToolStripMenuItem>(f,"hudItem").Enabled,
                    "Settings are available from both the main form and the tray when unbound");
            }
        }
        static void EditWhileRunning()
        {
            using(var receiver=new ReceiverForm())
            using(var f=new MainForm()){
                Get<Timer>(f,"timer").Stop();
                var profile=TestProfiles.WithRules();
                profile.MinPress=profile.MaxPress=20;
                var seq=new KeySequence{Trigger=Keys.F5,Slot=1,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                profile.Sequences.Add(seq);
                f.Display(profile,null);
                typeof(MainForm).GetField("target",Private).SetValue(f,Target.ForTest(receiver.Handle));
                var front=Target.GetForegroundWindow();
                f.SampleControls(true,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F1,20);
                var engine=Get<Engine>(f,"engine");
                var button=Get<Button>(f,"hudButton");
                var run=Get<Button>(f,"run");
                Check(engine.FourHeld && button.Enabled,"The main screen settings button stays enabled during input");
                Click(button);
                var dialog=Get<HudSettingsDialog>(f,"hudEditor");
                Check(dialog.Visible && !dialog.Modal && f.Enabled && run.Enabled && !dialog.ContainsFocus &&
                    Target.GetForegroundWindow()==front,"Opening screen settings leaves the main window and stop button usable");
                Get<TimeField>(dialog,"interval").Text="500";
                // The demo receiver always follows the disconnected preview path, without opening WGC.
                dialog.Controls.OfType<ActionControl>().Single(b=>b.Text=="인식 테스트").PerformClick();
                var preview=Get<Form>(Get<HudPreview>(dialog,"preview"),"regions");
                int count=engine.Count;
                f.SampleControls(true,k=>false,40);
                f.SampleControls(true,k=>false,700);
                Check(preview.Visible && !preview.ContainsFocus && Target.GetForegroundWindow()==front &&
                    dialog.PreviewStatus=="연결된 게임 창이 없습니다." && f.hudSettings.IntervalMs==300 &&
                    engine.Count>count && engine.FourHeld && engine.FourCount==1,
                    "The preview neither interrupts running input nor applies pending edits");
                f.SampleControls(true,k=>k==Keys.F2,740);
                Check(!engine.Running && !engine.FourHeld && dialog.Visible && preview.Visible && run.Enabled,
                    "F2 stops input without dismissing the settings or preview");
                Click(run);
                engine=Get<Engine>(f,"engine");
                Check(engine.Running && engine.FourHeld && dialog.Visible && preview.Visible,
                    "The main start button works without closing either window");
                Click(run);
                Check(!engine.Running && !engine.FourHeld && preview.Visible,
                    "The main stop button leaves the preview open");
                f.SampleControls(true,k=>false,760);
                f.SampleControls(true,k=>k==Keys.F5,780);
                engine=Get<Engine>(f,"engine");
                Check(engine.SequenceOnly && engine.IsSequenceRunning(seq) && engine.PressCount(Keys.A)==1,
                    "A standalone sequence can start while the preview is open");
                f.SampleControls(true,k=>false,800);
                f.SampleControls(true,k=>k==Keys.F1,820);
                Check(engine.FourHeld && engine.IsSequenceRunning(seq) && preview.Visible && f.hudSettings.IntervalMs==300,
                    "F1 restarts ordinary input alongside the sequence using only confirmed settings");
                dialog.CancelButton.PerformClick();
                Check(dialog.IsDisposed && preview.IsDisposed && Get<HudSettingsDialog>(f,"hudEditor")==null &&
                    f.hudSettings.IntervalMs==300 && engine==Get<Engine>(f,"engine") && engine.FourHeld &&
                    engine.IsSequenceRunning(seq),"Cancel closes both windows and keeps the original run and settings");
                f.SampleControls(true,k=>false,840);
                Click(button);
                dialog=Get<HudSettingsDialog>(f,"hudEditor");
                Get<TimeField>(dialog,"interval").Text="500";
                dialog.AcceptButton.PerformClick();
                f.SampleControls(true,k=>false,900);
                Check(dialog.IsDisposed && Get<HudSettingsDialog>(f,"hudEditor")==null && f.hudSettings.IntervalMs==500 &&
                    engine==Get<Engine>(f,"engine") && engine.FourHeld && engine.FourCount==1 &&
                    engine.PressCount(Keys.B)==1 && Get<long?>(f,"startedAt")==780 && Target.GetForegroundWindow()==front,
                    "Confirm changes settings without restarting holds, sequence timing or the run clock");
                Click(run);
            }
        }
        static void State()
        {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N")+".state");
            try{
                var session=new WindowSession();
                session.Save(path);
                var defaults=WindowSession.Read(path).Hud;
                Check(File.ReadAllLines(path).Length==4 && defaults.Enabled && !defaults.ShowOsd,
                    "A legacy state file uses default recognition and requires no migration");
                session.Hud.ShowOsd=true;
                session.Save(path);
                Check(File.ReadAllLines(path).Last()=="Hud=2,300,3,1111111111" && WindowSession.Read(path).Hud.ShowOsd,
                    "OSD alone persists in the optional version 2 state line");
                session.Hud.ShowOsd=false;
                session.Save(path);
                Check(File.ReadAllLines(path).Length==4 && !WindowSession.Read(path).Hud.ShowOsd,
                    "Clearing OSD alone restores the minimal legacy state");
                session.Hud=HudSettings.Parse("1,1000,5,010101010");
                session.Save(path);
                var saved=WindowSession.Read(path).Hud;
                Check(saved.Serialize()=="1,1000,5,010101010" && !saved.Enabled && saved.PauseTown &&
                    !saved.PauseMounted && saved.PauseMissing && !saved.PauseInventory && saved.PauseMenu &&
                    !saved.AutoResume && saved.StopOnDeath && !saved.VerifyReturn && !saved.ShowOsd,
                    "Version 1 settings retain every option and leave OSD off");
                session.Hud.ShowOsd=true;
                session.Save(path);
                saved=WindowSession.Read(path).Hud;
                Check(saved.Serialize()=="2,1000,5,0101010101" && saved.ShowOsd && !saved.Enabled &&
                    HudSettings.Parse("2,1000,5,0101010100").Serialize()=="1,1000,5,010101010",
                    "OSD round-trips with custom options and a disabled master switch");
                File.AppendAllText(path,"Hud="+saved.Serialize()+Environment.NewLine);
                try{WindowSession.Read(path);throw new Exception("Duplicate Hud accepted");}
                catch(InvalidDataException){}
                foreach(string invalid in new[]{"","1,99,1,111111111","1,1001,1,111111111","1,100,0,111111111",
                    "1,100,6,111111111","1,100,1,111111112","2,100,1,111111111","1,100,1,11111111",
                    "1,100,1,1111111111","2,100,1,1111111112","2,100,1,11111111111","3,100,1,1111111111"}){
                    try{HudSettings.Parse(invalid);throw new Exception("Invalid Hud accepted "+invalid);}
                    catch(InvalidDataException){}
                }
                Check(true,"Duplicate, malformed and out-of-range settings are rejected");
            }finally{if(File.Exists(path))File.Delete(path);}
        }
        const string FirstStatus="일시정지 \"마을\"\n입력 대기";
        static void CheckSavedPreview(Label status,string root,string[] previous,Color original)
        {
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while(!status.Text.Contains("저장 완료") && wait.ElapsedMilliseconds<6000){
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
            Check(status.Text.Contains("저장 완료"),"The status save completes after the preview has been cleared");
            // Inspect only this click's new files at the top level of capture. Leave all output in place.
            var added=Directory.GetFiles(root).Except(previous,StringComparer.OrdinalIgnoreCase).ToArray();
            var png=added.SingleOrDefault(path=>Path.GetExtension(path)==".png" &&
                status.Text.EndsWith(@"capture\"+Path.GetFileNameWithoutExtension(path),StringComparison.Ordinal));
            Check(png!=null && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(png),
                @"^[0-9]{8}-[0-9]{6}-[0-9]{3}(?:-[1-9][0-9]*)?$"),
                "The completion label identifies a new timestamped PNG directly under capture");
            string json=Path.ChangeExtension(png,".json");
            Check(added.Contains(json) && !added.Contains(Path.ChangeExtension(png,".txt")),
                "The saved pair uses only PNG and JSON with the same timestamp");
            using(var image=new Bitmap(png)){
                Check(image.Size==new Size(1280,720) && image.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Png.Guid,
                    "Status saves the full-resolution PNG instead of the preview thumbnail");
                var data=image.LockBits(new Rectangle(Point.Empty,image.Size),System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try{
                    int[] row=new int[image.Width];
                    int expected=original.ToArgb();
                    for(int y=0;y<image.Height;y++){
                        System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                        if(row.Any(pixel=>pixel!=expected))throw new Exception("Saved frame changed at row "+y);
                    }
                }finally{image.UnlockBits(data);}
            }
            var doc=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(json));
            var frame=(Dictionary<string,object>)doc["frame"];
            var result=(Dictionary<string,object>)doc["result"];
            var settings=(Dictionary<string,object>)doc["settings"];
            var input=(Dictionary<string,object>)doc["input"];
            Check((int)doc["schema"]==2 && (string)doc["version"]==BuildVersion.Number &&
                (string)result["final"]=="NoHud" && (string)result["hud"]=="NoHud" && result["layout"]==null &&
                !(bool)result["usedBarEnds"] && !(bool)result["usedInnerBarEnds"] &&
                (int)frame["width"]==1280 && (int)frame["height"]==720 && (int)frame["index"]==7 &&
                (bool)frame["overlay"] && (int)frame["previewMs"]==300 && (int)settings["intervalMs"]==500 &&
                (string)input["status"]==FirstStatus && (string)input["autoReading"]=="Town" && (bool)input["paused"],
                "JSON separates the clicked frame, input decision, test rate and applied settings");
            var recent=((System.Collections.IList)doc["history"]).Cast<Dictionary<string,object>>().ToArray();
            var auto=((System.Collections.IList)input["history"]).Cast<Dictionary<string,object>>().ToArray();
            Check(recent.Length==5 && (int)result["consecutive"]==7 && recent.Select(r=>(int)r["consecutive"]).SequenceEqual(new[]{3,4,5,6,7}) &&
                recent.All(r=>(string)r["final"]=="NoHud" && (string)r["hud"]=="NoHud" && r["layout"]==null) &&
                recent.Select(r=>(int)r["offsetMs"]).SequenceEqual(new[]{-1200,-900,-600,-300,0}),
                "Only the last five preview frames up to the saved PNG remain, with the full run length");
            Check(auto.Length==5 && (int)input["autoConsecutive"]==3 && (int)settings["confirmations"]==3 &&
                auto.Select(r=>(int)r["offsetMs"]).SequenceEqual(new[]{-1220,-920,-620,-320,-20}) &&
                auto.Select(r=>(int)r["consecutive"]).SequenceEqual(new[]{3,1,2,3,3}) &&
                (string)auto[0]["final"]=="Field" && (string)auto[4]["final"]=="Town" && (string)auto[4]["layout"]=="left",
                "The independent monitor's frames retain their timing and capped confirmation counts");
            foreach(string side in new[]{"left","center"}){
                var layout=(Dictionary<string,object>)doc[side];
                var colors=(System.Collections.IList)layout["colorPixels"];
                var cooldown=(System.Collections.IList)layout["cooldown"];
                Check(((System.Collections.IList)layout["barEnds"]).Count==3 &&
                    ((System.Collections.IList)layout["barInnerEnds"]).Count==3 &&
                    colors.Count==6 && (int)colors[5]==784 && cooldown.Count==6 &&
                    ((System.Collections.IList)cooldown[0]).Count==4 && ((System.Collections.IList)layout["mountIcons"]).Count==2,
                    "Ordered slot diagnostics and mount controls saved for "+side);
            }
            var scenes=(Dictionary<string,object>)doc["scenes"];
            var close=(System.Collections.IList)scenes["close"];
            var lower=(System.Collections.IList)scenes["keysLower"];
            Check(scenes.Count==9 && lower.Count==6 && (int)lower[3]==462 && (int)lower[5]==12 &&
                close.Count==6 && close[0]==null && (string)close[1]=="lowContrast" &&
                (int)close[2]==1253 && (int)close[3]==38 && ((System.Collections.IList)doc["clock"]).Count==3,
                "Scene scores distinguish a low-contrast sample from zero and retain source coordinates");
        }
        static void DrawSceneFeature(Bitmap image,BinaryReader data,int w,int h,double left,double top,double scale)
        {
            for(int row=0;row<h;row+=2)
                for(int col=0;col<w;col+=2){
                    int v=128+data.ReadSByte();
                    for(int py=(int)Math.Round(top+row*scale);py<Math.Round(top+(row+2)*scale);py++)
                        for(int px=(int)Math.Round(left+col*scale);px<Math.Round(left+(col+2)*scale);px++)
                            image.SetPixel(px,py,Color.FromArgb(v,v,v));
                }
        }
        static void ScaledMenu()
        {
            var scene=new HudScene();
            var json=new JavaScriptSerializer();
            foreach(int height in new[]{720,900})
            foreach(int navigation in new[]{0,11})
            foreach(int social in new[]{0,11})
            using(var image=new Bitmap(height*16/9,height))
            using(var data=new BinaryReader(typeof(HudScene).Assembly.GetManifestResourceStream("HudScenes.bin"))){
                using(var g=Graphics.FromImage(image))g.Clear(Color.Gray);
                double scale=height/720.0;
                var expected=new Rectangle[2];
                data.ReadUInt32();
                // Draw the navigation and social tabs independently. A match must
                // use one shared layout even if each tab is visible on its own.
                for(int i=0;i<6;i++){
                    int x=data.ReadUInt16(),y=data.ReadUInt16(),w=data.ReadUInt16(),h=data.ReadUInt16();
                    if(i<4){data.BaseStream.Position+=w*h/4;continue;}
                    double left=(x+(i==4 ? navigation : social))*scale;
                    DrawSceneFeature(image,data,w,h,left,y*scale,scale);
                    expected[i-4]=new Rectangle((int)Math.Round(left),(int)Math.Round(y*scale),
                        (int)Math.Round(w*scale),(int)Math.Round(h*scale));
                }
                var p=image.LockBits(new Rectangle(Point.Empty,image.Size),System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try{
                    var actual=scene.Refine(HudReading.NoHud,p.Scan0,p.Stride,image.Width,image.Height);
                    var regions=scene.MatchedRegions;
                    var doc=json.Deserialize<Dictionary<string,object>>(json.Serialize(
                        scene.MeasureFrame(p.Scan0,p.Stride,image.Width,image.Height)));
                    var tabs=new[]{(System.Collections.IList)doc["navigation"],(System.Collections.IList)doc["social"]};
                    bool both=tabs.All(t=>(string)t[1]=="pass" && Convert.ToDouble(t[0])>=.80);
                    bool paired=navigation==social;
                    Check(actual==(paired ? HudReading.Menu : HudReading.NoHud) && both==paired &&
                        (paired ? regions!=null && regions.SequenceEqual(expected) &&
                            tabs.Select(t=>new Rectangle((int)t[2],(int)t[3],(int)t[4],(int)t[5])).SequenceEqual(expected)
                            : regions==null),
                        "Menu detection, preview and snapshot share a tab layout, height="+height+
                        " navigation="+navigation+" social="+social);
                }finally{image.UnlockBits(p);}
            }
        }
        static void ScaledInventory()
        {
            var scene=new HudScene();
            using(var image=new Bitmap(1360,768))
            using(var data=new BinaryReader(typeof(HudScene).Assembly.GetManifestResourceStream("HudScenes.bin"))){
                using(var g=Graphics.FromImage(image))g.Clear(Color.Gray);
                double scale=image.Height/720.0;
                data.ReadUInt32();
                // The X is at the horizontal search boundary and half a row down.
                // A narrow shadow makes the original sample grids miss it.
                for(int i=0;i<4;i++){
                    int x=data.ReadUInt16(),y=data.ReadUInt16(),w=data.ReadUInt16(),h=data.ReadUInt16();
                    if(i<2){data.BaseStream.Position+=w*h/4;continue;}
                    double left=image.Width+(x-1280+(i==2 ? -2 : 0))*scale;
                    double top=(y+(i==2 ? .5 : 0))*scale;
                    DrawSceneFeature(image,data,w,h,left,top,scale);
                    if(i==2)using(var g=Graphics.FromImage(image))g.DrawLine(Pens.Black,1336,41,1336,66);
                }
                foreach(bool full in new[]{true,false}){
                    if(!full)using(var g=Graphics.FromImage(image))g.FillRectangle(Brushes.White,1302,480,26,13);
                    var p=image.LockBits(new Rectangle(Point.Empty,image.Size),System.Drawing.Imaging.ImageLockMode.ReadOnly,
                        System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try{
                        var actual=scene.Refine(HudReading.NoHud,p.Scan0,p.Stride,image.Width,image.Height);
                        var json=new JavaScriptSerializer();
                        var doc=json.Deserialize<Dictionary<string,object>>(json.Serialize(
                            scene.MeasureFrame(p.Scan0,p.Stride,image.Width,image.Height)));
                        Check(actual==(full ? HudReading.Inventory : HudReading.NoHud) &&
                            (string)((System.Collections.IList)doc["close"])[1]==(full ? "pass" : "fail") &&
                            (string)((System.Collections.IList)doc["keysLower"])[1]=="pass",
                            "Scaled close button needs the complete keys tab in detection and diagnostics, full="+full);
                    }finally{image.UnlockBits(p);}
                }
            }
        }
        static void Preview()
        {
            // Exercise the presentation path without showing a window or requesting WGC access.
            Type window=typeof(HudPreview).GetNestedType("Regions",BindingFlags.NonPublic);
            Type frame=typeof(HudPreview).GetNestedType("Sample",BindingFlags.NonPublic);
            using(var parent=new HudSettingsDialog(new HudSettings{IntervalMs=500},()=>null))
            using(var view=(Form)Activator.CreateInstance(window,Private,null,new object[]{parent},null))
            using(var blank=new Bitmap(1280,720)){
                var overlay=(CheckBox)view.Controls["HudRegions"];
                var detail=view.Controls["HudDetail"];
                var result=view.Controls["HudResult"];
                var save=(Button)view.Controls["HudSave"];
                var status=(Label)view.Controls["HudSaveStatus"];
                var clear=window.GetMethod("Clear",Private);
                var update=window.GetMethod("UpdateFrame",Private);
                Check(save.Text=="상태저장" && !save.Enabled,"Saving waits for a real preview frame");
                clear.Invoke(view,new object[]{"연결된 게임 창이 없습니다."});
                Draw(view,"hud-preview.png");
                Check(!view.Visible && overlay.Checked && !overlay.Enabled && detail.Text.Contains("예시") &&
                    !save.Enabled && !result.Text.Contains("인식 결과"),"Disconnected examples cannot be saved as a live verdict");
                var detector=new HudDetector();
                var scenes=new HudScene();
                string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"capture");
                var previous=Directory.Exists(root) ? Directory.GetFiles(root) : new string[0];
                var original=Color.FromArgb(23,57,91);
                var feed=new HudFeed(new HudSettings());
                var session=Activator.CreateInstance(typeof(HudPreview).GetNestedType("Session",BindingFlags.NonPublic),
                    Private,null,new object[]{null,300},null);
                long savedStamp=(long)(System.Diagnostics.Stopwatch.GetTimestamp()*(1000.0/System.Diagnostics.Stopwatch.Frequency));
                for(int i=0;i<8;i++){
                    int interval=i==7 ? 900 : 300;
                    using(var g=Graphics.FromImage(blank))g.Clear(i==6 ? original : Color.FromArgb(91,53,i));
                    long stamp=savedStamp+(i-6)*300;
                    feed.Publish(i<3 || i==7 ? HudReading.Field : HudReading.Town,stamp-20,false);
                    parent.InputStatus=()=>new HudSnapshot.InputState{status=i==6 ? FirstStatus : "다른 화면의 입력 상태",
                        running=true,monitoring=true,paused=i==6,History=feed.Recent(stamp)};
                    var data=blank.LockBits(new Rectangle(Point.Empty,blank.Size),System.Drawing.Imaging.ImageLockMode.ReadOnly,
                        System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try{
                        var sample=Activator.CreateInstance(frame,Private,null,new object[]{data.Scan0,data.Stride,
                            blank.Width,blank.Height,stamp,detector,scenes,session},null);
                        update.Invoke(view,new object[]{sample,interval});
                    }finally{blank.UnlockBits(data);}
                    if(i==6){
                        Check(save.Enabled,"A fresh source frame enables saving with the overlay visible");
                        Click(save);
                        Check(!save.Enabled,"A pending save cannot be started a second time");
                    }
                    overlay.Checked=!overlay.Checked;
                    Check(Get<bool>(view.Controls["HudImage"],"Overlay")==overlay.Checked && overlay.Enabled &&
                        detail.Text.Contains("1280 × 720") && detail.Text.Contains(interval+" ms") &&
                        detail.Text.EndsWith((i+1)+"회") && result.Text.Contains("게임 HUD 확인 대기"),
                        "Live image, result, count and outline toggle update in the same window "+(i+1));
                }
                clear.Invoke(view,new object[]{"최소화"});
                feed.Reset("clear");
                Check(result.Text=="최소화" && detail.Text.Contains("예시") && !overlay.Enabled && !save.Enabled,
                    "Losing the source removes the last verdict");
                CheckSavedPreview(status,root,previous,original);
                Check(!save.Enabled && !view.Visible,"Save completion does not enable or display a cleared preview");
            }
        }
        static void History()
        {
            var frames=new HudHistory(1000);
            frames.Record(100,HudReading.Field,HudReading.Field,true);
            frames.Record(100,HudReading.Town,HudReading.Town,true);
            frames.Record(90,HudReading.Town,HudReading.Town,false);
            var first=frames.Copy();
            frames.Record(400,HudReading.Field,HudReading.Field,true);
            frames.Record(700,HudReading.Field,HudReading.Field,false);
            frames.Record(1000,HudReading.NoHud,HudReading.Menu,null);
            var recent=frames.Copy();
            Check(first.Length==1 && first[0].Reading==HudReading.Field && first[0].Consecutive==1 &&
                recent.Select(f=>f.Consecutive).SequenceEqual(new[]{1,2,1,1}) &&
                recent[2].Layout=="left" && recent[3].Hud==HudReading.NoHud && recent[3].Reading==HudReading.Menu,
                "Duplicate and older stamps are ignored, layout and verdict changes start new runs");
            frames.Record(2000,HudReading.NoHud,HudReading.Menu,null);
            Check(frames.Copy().Single().Consecutive==1 && recent.Length==4,"A capture gap resets history without changing old frames");
            var feed=new HudFeed(new HudSettings{Confirmations=2});
            feed.Publish(HudReading.Town,10,true);
            feed.Publish(HudReading.Town,310,true);
            feed.Publish(HudReading.Town,610,false);
            feed.Publish(HudReading.Inventory,910,false,HudReading.NoHud);
            var copy=feed.Recent(910);
            Check(copy.Select(f=>f.Consecutive).SequenceEqual(new[]{1,2,1,1}) &&
                copy[3].Hud==HudReading.NoHud && copy[3].Reading==HudReading.Inventory && feed.Recent(1910)==null,
                "Monitor history uses real confirmation resets, raw scene results and freshness checks");
            feed.Reset("offline");
            Check(feed.Recent(910)==null && copy.Length==4,"Capture reset leaves no prior monitor readings");
            var json=new JavaScriptSerializer();
            var idle=json.Deserialize<Dictionary<string,object>>(json.Serialize(new HudSnapshot.InputState().Describe(0)));
            Check(idle["autoReading"]==null && idle["autoConsecutive"]==null && ((System.Collections.IList)idle["history"]).Count==0,
                "An inactive input monitor has no fabricated verdict, count or frame");
        }
        static void MissingBarGrace()
        {
            foreach(int required in new[]{1,3,5}){
                var feed=new HudFeed(new HudSettings{Confirmations=required});
                feed.Publish(HudReading.BarMissing,0,false);
                Check(feed.BlockReason(0)!=null,"No missing-bar grace at startup, confirmations="+required);
                feed.Publish(HudReading.Field,100,false);
                for(int t=400;t<=2200;t+=300){
                    feed.Publish(HudReading.BarMissing,t,false);
                    if(feed.BlockReason(t)!=null)throw new Exception("Interrupted field at "+t);
                }
                var frames=feed.Recent(2399);
                Check(frames.Length==5 && frames[4].Reading==HudReading.BarMissing && frames[4].Consecutive==required &&
                    feed.BlockReason(2399)==null && feed.BlockReason(2400)==HudSettings.Describe(HudReading.BarMissing) &&
                    feed.Action==HudAction.None,"First missing stripe starts two seconds, raw readings preserved, confirmations="+required);
                feed.Publish(HudReading.Field,2500,false);
                Check(feed.BlockReason(2500)==null,"Field resumes immediately after bar timeout, confirmations="+required);
            }
            var slow=new HudFeed(new HudSettings{Confirmations=5,IntervalMs=1000});
            slow.Publish(HudReading.Field,0,true);
            slow.Publish(HudReading.BarMissing,1000,true);
            slow.Publish(HudReading.BarMissing,2000,true);
            Check(slow.BlockReason(2999)==null && slow.BlockReason(3000)!=null,
                "The deadline does not wait for a fifth sample at a one-second polling interval");
            foreach(bool enabled in new[]{true,false}){
                var manual=new HudFeed(new HudSettings{AutoResume=false,PauseMissing=enabled});
                manual.Publish(HudReading.Field,100,true);
                for(int t=400;t<=2200;t+=300)manual.Publish(HudReading.BarMissing,t,true);
                Check(manual.BlockReason(2399)==null && manual.Action==HudAction.None,
                    "Manual resume never latches during grace, pause missing="+enabled);
                manual.Publish(HudReading.Field,2500,true);
                Check((manual.BlockReason(2500)!=null)==enabled && manual.Action==(enabled ? HudAction.Pause : HudAction.None),
                    "Only an enabled missing-HUD pause latches on expiry before the next field frame");
            }
        }
        static void Samples()
        {
            foreach(var reading in new[]{HudReading.Town,HudReading.Mounted,HudReading.Inventory,HudReading.Menu,
                HudReading.NoHud,HudReading.Empty,HudReading.Death}){
                var feed=new HudFeed(new HudSettings());
                feed.Publish(HudReading.Field,0,true);
                feed.Publish(HudReading.BarMissing,100,true);
                feed.Publish(reading,400,true);
                feed.Publish(reading,400,true);
                feed.Publish(reading,700,true);
                Check(feed.BlockReason(700)==null && feed.Action==HudAction.None,reading+" needs three distinct frames");
                feed.Publish(reading,1000,true,reading==HudReading.Menu ? HudReading.BarMissing : reading);
                Check(feed.BlockReason(1000)!=null && feed.Action==(reading==HudReading.Death ? HudAction.Stop : HudAction.None),
                    reading+" applies its configured action");
                feed.Publish(HudReading.Field,1300,true);
                Check((feed.BlockReason(1300)==null)==(reading!=HudReading.Death),reading+" resumes immediately unless stopped");
            }
            var off=new HudSettings{PauseTown=false,PauseMounted=false,PauseMenu=false,PauseInventory=false,
                PauseMissing=false,Confirmations=1,StopOnDeath=false};
            foreach(var item in new[]{HudReading.Town,HudReading.Mounted,HudReading.Inventory,HudReading.Menu,
                HudReading.NoHud,HudReading.BarMissing}){
                var feed=new HudFeed(off);
                feed.Publish(item,100,false);
                Check(feed.BlockReason(100)==null && feed.BlockReason(1100)!=null,item+" optional pause respects stale frames");
            }
            var death=new HudFeed(off);
            death.Publish(HudReading.Death,10,false);
            Check(death.BlockReason(10)!=null && death.Action==HudAction.None,"Death can pause without stopping the run");
            var manual=new HudFeed(new HudSettings{AutoResume=false,Confirmations=1});
            manual.Publish(HudReading.Uncertain,0,true);
            Check(manual.BlockReason(0)!=null && manual.Action==HudAction.None,"Initial uncertainty is not a manual pause");
            manual.Publish(HudReading.Field,100,true);
            for(int i=400;i<=2200;i+=300)manual.Publish(HudReading.Uncertain,i,true);
            Check(manual.BlockReason(2399)==null && manual.Action==HudAction.None && manual.BlockReason(2400)!=null &&
                manual.Action==HudAction.Pause,"An expired combat grace requests manual resume even between frames");
            manual.Publish(HudReading.Field,2500,true);
            Check(manual.BlockReason(2500)!=null && manual.Action==HudAction.Pause,"A new field frame cannot consume a manual pause");
            manual.Publish(HudReading.Death,2800,true);
            Check(manual.Action==HudAction.Stop,"Confirmed death takes priority over a pending regular resume");
        }
        static void Actions()
        {
            foreach(var action in new[]{HudAction.Stop,HudAction.Pause}){
                using(var receiver=new ReceiverForm())
                using(var f=new MainForm()){
                    Get<Timer>(f,"timer").Stop();
                    var p=TestProfiles.WithRules();
                    p.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.X,Steps={
                        new SequenceStep{Key=Keys.A,WaitMs=100}}});
                    f.Display(p,null);
                    var target=Target.ForTest(receiver.Handle);
                    var test=new TestHud{Action=action,Block="blocked"};
                    var engine=new Engine(target,p,null,()=>true){OpenHud=()=>test.Closed ? new TestHud() : test};
                    typeof(MainForm).GetField("target",Private).SetValue(f,target);
                    typeof(MainForm).GetField("engine",Private).SetValue(f,engine);
                    int alerts=0;
                    f.ProblemReported+=delegate{alerts++;};
                    engine.Start(0);
                    f.SampleControls(true,k=>false,100);
                    f.SampleControls(true,k=>false,200);
                    bool stopped=action==HudAction.Stop;
                    Check(engine.Count==0 && engine.Running!=stopped && !Get<bool>(f,"trayPaused") &&
                        alerts==(stopped ? 1 : 0) && test.Closed==stopped && engine.RegularResumeRequired!=stopped,
                        action+" blocks regular input without simulating a global tray pause");
                    if(stopped)continue;
                    typeof(MainForm).GetMethod("BuildTrayMenu",Private).Invoke(f,null);
                    f.SampleControls(true,k=>k==Keys.X,300);
                    f.SampleControls(true,k=>false,400);
                    f.SampleControls(true,k=>false,600);
                    Check(!engine.FourHeld && engine.PressCount(Keys.A)==2 && f.TaskbarState==4 &&
                        !f.PreviewInputStatus().paused && f.PreviewInputStatus().status.Contains("연속 실행 중"),
                        "A shared trigger starts and repeats while regular rules await explicit resume");
                    typeof(MainForm).GetMethod("RefreshTrayMenu",Private).Invoke(f,new object[]{600L});
                    var resume=Get<ToolStripMenuItem>(f,"resumeRegularItem");
                    Check(resume.Available && Get<ToolStripMenuItem>(f,"pauseItem").Text=="전체 일시정지",
                        "Regular resume and global pause remain separate commands");
                    resume.PerformClick();
                    f.SampleControls(true,k=>false,700);
                    Check(test.Closed && !engine.RegularResumeRequired && engine.FourHeld && engine.SequenceCount==1,
                        "Regular resume checks a fresh frame without restarting sequences");
                    engine.Stop();
                }
            }
        }

        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Options();
                EditWhileRunning();
                ScaledInventory();
                ScaledMenu();
                Preview();
                History();
                State();
                MissingBarGrace();
                Samples();
                Actions();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
